#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Overload;
using Deltin.Deltinteger.Parse.Types.Constructors;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse;

// Null safety: "Player? target;" says target may be null. Such a value (a variable, field or parameter declared with
// '?', or what a method declared "Player? Find()" gives back) must be checked before it is used as if it couldn't be:
// reading through it (target.score, zombie.Hurt()), giving it to an action or a value that needs a player, or putting it
// where '?' isn't (a variable, a parameter, what a method gives back). Each such use is a warning that says how to check.
//
// A check holds where it is known: the block of "if (target != null)" (or EntityExists(target), IsAlive(target), target
// alone), the rest of the block after "if (target == null) return;" (or break, continue, Abort(), Loop()), the right of
// "target != null &&", a branch of "target != null ? … : …", and a rule whose conditions check it. "target = new …",
// "target = EventPlayer()" and the like say it isn't null; any other assignment says it may be again. "target ?? other"
// is target, or other when target is null; "target!" says target isn't null here, and is target in the workshop.
//
// Values not declared with '?' are as they always were: no checks, no warnings. So code that doesn't use '?' compiles
// and warns as before.

/// <summary>What code knows is not null at a point: the keys (NullSafety.KeyOf) of values checked, or assigned a value
/// that can't be null.</summary>
public class NullFlow
{
    readonly HashSet<string> _nonNull;

    /// <summary>The keys this flow assigned: after a branch, what was known of them before may not hold.</summary>
    public HashSet<string> Assigned { get; } = [];

    public NullFlow(IEnumerable<string>? nonNull = null) => _nonNull = [.. nonNull ?? []];

    public bool IsNonNull(string key) => _nonNull.Contains(key);

    /// <summary>A branch of this flow, with what a check says there.</summary>
    public NullFlow Branch(IEnumerable<string>? checkedKeys = null) => new(_nonNull.Concat(checkedKeys ?? []));

    public void Add(IEnumerable<string> keys)
    {
        foreach (var key in keys)
            _nonNull.Add(key);
    }

    /// <summary>A value was assigned: it isn't null when the value can't be. What reads through it isn't known now.</summary>
    public void Assign(string key, bool nonNull)
    {
        Forget(key);
        Assigned.Add(key);
        if (nonNull)
            _nonNull.Add(key);
    }

    /// <summary>After a branch that may not have run: what it assigned isn't known now.</summary>
    public void AfterBranch(NullFlow branch)
    {
        foreach (var key in branch.Assigned)
        {
            Forget(key);
            Assigned.Add(key);
        }
    }

    void Forget(string key) => _nonNull.RemoveWhere(known => known == key || known.StartsWith(key + "."));
}

public static class NullSafety
{
    static readonly ConditionalWeakTable<IVariable, StrongBox<int>> ids = new();
    static int lastId;

    static string Id(IVariable variable) => "v" + ids.GetValue(variable, _ => new(Interlocked.Increment(ref lastId))).Value;

    /// <summary>Whether a type's values can be null and be checked: a player, an object of a class, an interface.</summary>
    public static bool CanBeNull(CodeType? type) => type is PlayerType or ClassType or Interfaces.InterfaceType;

    /// <summary>The key a value is known by: a variable, or variables read through one another (zombie.Target, with
    /// "this." left out). Null for any other value.</summary>
    public static string? KeyOf(IExpression? expression) => expression switch
    {
        CallVariableAction { Index.Length: 0 } call => Id(call.Calling.Provider),
        ExpressionTree { Completed: true } tree => KeyOfParts(tree.Tree, tree.Tree.Length),
        NonNullAction nonNull => KeyOf(nonNull.Value),
        _ => null
    };

    /// <summary>The key of the first <paramref name="count"/> parts of a dotted value.</summary>
    public static string? KeyOfParts(IExpression[] parts, int count)
    {
        var keys = new List<string>();
        for (int i = 0; i < count; i++)
        {
            if (i == 0 && parts[i] is ThisAction)
                continue;
            if (parts[i] is not CallVariableAction { Index.Length: 0 } call)
                return null;
            keys.Add(Id(call.Calling.Provider));
        }
        return keys.Count == 0 ? null : string.Join(".", keys);
    }

    /// <summary>Why a value may be null where it is used: what it is ("target", "zombie.Target", "Find()"); null when
    /// it can't be, or nothing says it can.</summary>
    public static string? MaybeNull(IExpression? expression, NullFlow? flow)
    {
        switch (expression)
        {
            case null:
            case NonNullAction:
                return null;
            case NullCoalesceAction coalesce:
                return MaybeNull(coalesce.Fallback, flow);
            case TernaryConditionalAction ternary:
                var (whenTrue, whenFalse) = Checks(ternary.Condition);
                return MaybeNull(ternary.Consequent, (flow ?? new()).Branch(whenTrue)) ?? MaybeNull(ternary.Alternative, (flow ?? new()).Branch(whenFalse));
            case CallMethodAction { CallingMethod: DefinedMethodInstance { Provider.ReturnsNullable: true } method }:
                return method.Name + "()";
            case ExpressionTree { Completed: true } tree:
                return PartMaybeNull(tree.Tree, tree.Tree.Length - 1, flow);
            case CallVariableAction call:
                return call.Calling.Provider is Var { Nullable: true } && (KeyOf(call) is not string key || flow?.IsNonNull(key) != true) ? Describe(call) : null;
            default:
                return null;
        }
    }

    /// <summary>Why part <paramref name="index"/> of a dotted value may be null: zombie.Target in zombie.Target.score.</summary>
    static string? PartMaybeNull(IExpression[] parts, int index, NullFlow? flow)
    {
        switch (parts[index])
        {
            case CallVariableAction call when call.Calling.Provider is Var { Nullable: true }:
                var key = KeyOfParts(parts, index + 1);
                return key is not null && flow?.IsNonNull(key) == true ? null : DescribeParts(parts, index + 1);
            case CallMethodAction { CallingMethod: DefinedMethodInstance { Provider.ReturnsNullable: true } method }:
                return method.Name + "()";
            case CallVariableAction:
                return null;
            default:
                return index == 0 ? MaybeNull(parts[0], flow) : null;
        }
    }

    /// <summary>A value that can't be null: a new object, this, a value said not to be, a checked value, Event Player
    /// and the like.</summary>
    public static bool KnownNonNull(IExpression? expression, NullFlow? flow) => expression switch
    {
        CreateObjectAction or ThisAction or NonNullAction => true,
        NullCoalesceAction coalesce => KnownNonNull(coalesce.Fallback, flow),
        CallMethodAction { CallingMethod: ElementList element } => neverNull.Contains(element.Name),
        _ => KeyOf(expression) is string key && flow?.IsNonNull(key) == true
    };

    static readonly HashSet<string> neverNull = ["EventPlayer", "Attacker", "Victim", "Healer", "Healee", "HostPlayer"];

    /// <summary>The workshop functions and actions that take a value that may be null and handle it.</summary>
    static readonly HashSet<string> takeNull = ["EntityExists", "IsAlive", "IsDead", "HasSpawned", "ArrayContains", "IndexOfArrayValue",
        "Append", "AppendToArray", "RemoveFromArray", "CountOf", "CustomString", "String", "LogToInspector", "IsTrueForAny", "IsTrueForAll", "Compare"];

    /// <summary>What a condition says when it is true, and when it is false: the keys of the values it checks aren't null.</summary>
    public static (string[] WhenTrue, string[] WhenFalse) Checks(IExpression? condition)
    {
        switch (condition)
        {
            case OperatorAction { Operation.Operator: TypeOperator.NotEqual or TypeOperator.Equal } comparison:
            {
                var key = comparison.Right is NullAction ? KeyOf(comparison.Left) : comparison.Left is NullAction ? KeyOf(comparison.Right) : null;
                if (key is null) return ([], []);
                return comparison.Operation.Operator == TypeOperator.NotEqual ? ([key], []) : ([], [key]);
            }
            case OperatorAction { Operation.Operator: TypeOperator.And } and:
            {
                var (leftTrue, leftFalse) = Checks(and.Left);
                var (rightTrue, rightFalse) = Checks(and.Right);
                return ([.. leftTrue, .. rightTrue], [.. leftFalse.Intersect(rightFalse)]);
            }
            case OperatorAction { Operation.Operator: TypeOperator.Or } or:
            {
                var (leftTrue, leftFalse) = Checks(or.Left);
                var (rightTrue, rightFalse) = Checks(or.Right);
                return ([.. leftTrue.Intersect(rightTrue)], [.. leftFalse, .. rightFalse]);
            }
            case UnaryOperatorAction { Operator: "!" } not:
            {
                var (whenTrue, whenFalse) = Checks(not.Value);
                return (whenFalse, whenTrue);
            }
            case CallMethodAction { CallingMethod: ElementList element, Result: FunctionInvokeResult invoke }
                when element.Name is "EntityExists" or "IsAlive" or "HasSpawned":
            {
                var key = KeyOf(invoke.Match?.OrderedParameters.FirstOrDefault()?.GivenExpression);
                return key is null ? ([], []) : ([key], []);
            }
            default:
            {
                // A value alone: true when it is something.
                var key = KeyOf(condition);
                return key is null ? ([], []) : ([key], []);
            }
        }
    }

    /// <summary>Whether a statement always leaves the code after it: return, break, continue, Abort() or Loop() (also as a
    /// block's last statement).</summary>
    public static bool AlwaysLeaves(IStatement? statement) => statement switch
    {
        ReturnAction or BreakAction or ContinueAction => true,
        BlockAction block => block.Statements.Length > 0 && AlwaysLeaves(block.Statements[^1]),
        CallMethodAction { CallingMethod: ElementList { Name: "Abort" or "Loop" } } => true,
        _ => false
    };

    // ~ The warnings ~

    static string HowToCheck(string what) => what.EndsWith("()")
        ? $"keep it in a variable declared with ? and check that, or give a value for null, as in {what} ?? …"
        : $"check it first, as in if ({what} != null), or give a value for null, as in {what} ?? …";

    /// <summary>Reading through part <paramref name="index"/> of a dotted value: target in target.score.</summary>
    public static void CheckReadThrough(ParseInfo parseInfo, IExpression[] parts, int index, DocRange range)
    {
        // An extension method whose first parameter takes null (this Player? player) is called on the value, not through it.
        if (index + 1 < parts.Length && parts[index + 1] is CallMethodAction { Extension.TakesNull: true })
            return;
        var what = PartMaybeNull(parts, index, parseInfo.NullFlow);
        if (what is not null)
            parseInfo.Script.Diagnostics.Warning($"{what} may be null here: {HowToCheck(what)}", range);
    }

    /// <summary>The values given to a method, an action or a workshop value: a value that may be null, where null isn't taken.</summary>
    public static void CheckArguments(ParseInfo parseInfo, IParameterCallable callable, PickyParameter[] given)
    {
        for (int i = 0; i < given.Length && i < callable.Parameters.Length; i++)
        {
            if (given[i]?.GivenExpression is not IExpression value || TakesNull(callable, i))
                continue;
            var what = MaybeNull(value, parseInfo.NullFlow);
            if (what is not null && given[i].ExpressionRange is DocRange range)
                parseInfo.Script.Diagnostics.Warning($"{what} may be null here, and {NameOf(callable)}'s {callable.Parameters[i].Name} can't be: {HowToCheck(what)}", range);
        }
    }

    static string NameOf(IParameterCallable callable) => callable switch
    {
        INamed named => named.Name,
        _ => "this"
    };

    static bool TakesNull(IParameterCallable callable, int index) => callable switch
    {
        DefinedMethodInstance method => method.ParameterVars[index].Provider is Var { Nullable: true },
        DefinedConstructorInstance constructor => constructor.ParameterVars[index].Provider is Var { Nullable: true },
        ElementList element => takeNull.Contains(element.Name),
        // Events, sequences, lambdas...: not checked.
        _ => true
    };

    /// <summary>An assignment: a value that may be null into a variable without '?'; then what the variable is known to be.</summary>
    public static void OnAssign(ParseInfo parseInfo, VariableResolve target, IExpression? value, bool plainAssignment, DocRange valueRange)
    {
        if (target.SetVariable is null || value is null)
            return;
        if (plainAssignment && target.SetVariable.Calling.Provider is Var { Nullable: false } var && CanBeNull(var.CodeType))
        {
            var what = MaybeNull(value, parseInfo.NullFlow);
            if (what is not null)
                parseInfo.Script.Diagnostics.Warning($"{what} may be null here, and {var.Name} can't hold null: {HowToCheck(what)}, or declare {var.Name} as {var.CodeType.GetName()}?", valueRange);
        }
        var key = KeyOf(target.Tree is not null ? target.Tree : target.SetVariable);
        if (key is not null)
            parseInfo.NullFlow?.Assign(key, !plainAssignment || KnownNonNull(value, parseInfo.NullFlow));
    }

    /// <summary>A variable defined with a value: as an assignment of it.</summary>
    public static void OnDefine(ParseInfo parseInfo, Var var, VariableDeclaration declaration) =>
        OnDefineValue(parseInfo, var, var.InitialValueExpression, declaration.InitialValue?.Range);

    /// <summary>A new variable given a value: its declaration's, or its part of a tuple taken apart (Destructuring.cs),
    /// null when that isn't written in a tuple value.</summary>
    public static void OnDefineValue(ParseInfo parseInfo, Var var, IExpression? value, DocRange? range)
    {
        if (value is null)
            return;
        if (!var.Nullable && CanBeNull(var.CodeType))
        {
            var what = MaybeNull(value, parseInfo.NullFlow);
            if (what is not null && range is not null)
                parseInfo.Script.Diagnostics.Warning($"{what} may be null here, and {var.Name} can't hold null: {HowToCheck(what)}, or declare {var.Name} as {var.CodeType.GetName()}?", range);
        }
        parseInfo.NullFlow?.Assign(Id(var), KnownNonNull(value, parseInfo.NullFlow));
    }

    /// <summary>A value given back by a method that doesn't say '?'.</summary>
    public static void CheckReturn(ParseInfo parseInfo, IExpression? value, DocRange range)
    {
        if (value is null || parseInfo.ReturnNullable || !CanBeNull(parseInfo.ReturnType))
            return;
        var what = MaybeNull(value, parseInfo.NullFlow);
        if (what is not null)
            parseInfo.Script.Diagnostics.Warning($"{what} may be null here, and this gives back a {parseInfo.ReturnType!.GetName()} that can't be: {HowToCheck(what)}, or give back {parseInfo.ReturnType.GetName()}?", range);
    }

    // ~ Names ~

    static string Describe(IExpression expression) => expression switch
    {
        CallVariableAction call => call.Calling.Name,
        ExpressionTree tree => DescribeParts(tree.Tree, tree.Tree.Length),
        _ => "this value"
    };

    static string DescribeParts(IExpression[] parts, int count) => string.Join(".", parts.Take(count).Select(part => part switch
    {
        ThisAction => "this",
        CallVariableAction call => call.Calling.Name,
        CallMethodAction { CallingMethod: IMethod method } => method.Name + "()",
        _ => "…"
    }));
}

/// <summary>A declaration whose type says '?': its values may be null.</summary>
class NullableComponent(DocRange range) : IVariableComponent
{
    public DocRange Range => range;
    public bool WasRejected { get; set; }
    public string RejectMessage() => "This can't be marked ? here";
    public bool CheckConflicts(VariableComponentCollection componentCollection) => true;
    public void Validate(VariableComponentCollection componentCollection) { }
    public void Apply(VarInfo varInfo) => varInfo.Nullable = true;
}

/// <summary><c>value ?? fallback</c>: the value, or the fallback when the value is null.</summary>
public class NullCoalesceAction : IExpression
{
    public IExpression Value { get; }
    public IExpression Fallback { get; }
    readonly CodeType _type;

    public NullCoalesceAction(ParseInfo parseInfo, Scope scope, BinaryOperatorExpression context)
    {
        Value = parseInfo.GetExpression(scope, context.Left);
        Fallback = parseInfo.SetExpectType(Value.Type()).GetExpression(scope, context.Right);
        _type = CodeTypeHelpers.UnionWith(Fallback.Type(), Value.Type());
    }

    public CodeType Type() => _type;

    public IWorkshopTree Parse(ActionSet actionSet)
    {
        var value = Value.Parse(actionSet);
        return Element.TernaryConditional(Element.Compare(value, Operator.NotEqual, Element.Null()), value, Fallback.Parse(actionSet));
    }
}

/// <summary><c>value!</c>: the value, said not to be null. Only the null checks see the '!'.</summary>
public class NonNullAction(ParseInfo parseInfo, Scope scope, NonNullExpression context) : IExpression
{
    public IExpression Value { get; } = parseInfo.GetExpression(scope, context.Value);
    public CodeType Type() => Value.Type();
    public Scope ReturningScope() => Value.ReturningScope();
    public IWorkshopTree Parse(ActionSet actionSet) => Value.Parse(actionSet);
}
