#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Parse.Functions.Builder.User;
using Deltin.Deltinteger.Parse.Types;
using Deltin.Deltinteger.Parse.Types.Constructors;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse;

// Class modifiers:
//   abstract class Enemy { public abstract void Attack(); }  only the classes that extend Enemy are made, and each of
//                                                            them that is not abstract itself overrides Attack.
//   sealed class Boss : Enemy { ... }                        no class can extend Boss.
//   public sealed override void Attack() { ... }             the classes that extend this one can't override it again.
//   public readonly Number MaxHealth;                        set by its starting value and the constructors of its class
//                                                            and of the classes that extend it only.
//   const Number MaxZombies = 20;                            a value known when the code compiles: each use is the value.
//
// All of them compile to what was written without them: they add checks, not workshop code. An abstract method has no
// body of its own, so a call runs one of the bodies the classes give it (one body: no class check at all).
// 'abstract', 'sealed' and 'readonly' are words, not keywords (Parser.IsModifierWord): code that uses them as names
// still parses.

/// <summary>The messages and rules of the class modifiers.</summary>
public static class ClassModifiers
{
    public const string ReadonlyPlace = "readonly goes on a field, a globalvar or a playervar";
    public const string ConstPlace = "const goes on a variable with a value, as in const Number MaxZombies = 20;";
    public const string AbstractPlace = "abstract goes on a class or a method: for a value each class gives, use an abstract method, as in public abstract Number Speed();";
    public const string SealedPlace = "sealed goes on a class, or on an override to stop the classes that extend its class from overriding it again";

    /// <summary>Whether a value is known when the code compiles: numbers, strings, true and false, null, enum members,
    /// other consts, Vectors and directions of those, and what operators make of them.</summary>
    public static bool IsConstant(IExpression? expression) => expression switch
    {
        NumberAction or BoolAction or NullAction => true,
        StringAction text => text.FormatParameters is null || text.FormatParameters.All(IsConstant),
        UnaryOperatorAction unary => IsConstant(unary.Value),
        OperatorAction binary => IsConstant(binary.Left) && IsConstant(binary.Right),
        TernaryConditionalAction ternary => IsConstant(ternary.Condition) && IsConstant(ternary.Consequent) && IsConstant(ternary.Alternative),
        // Zombie.MaxHealth, Hero.Ana, Difficulty.Hard: the last part decides (the parts before it name types).
        ExpressionTree { Completed: true } tree => tree.Tree.Length > 0 && tree.Tree[..^1].All(part => part is not CallVariableAction and not CallMethodAction) && IsConstant(tree.Result),
        CallVariableAction call => IsConstantVariable(call),
        // Vector(1, 2, 3), Up(): a parameter left out has the function's own default.
        CallMethodAction { CallingMethod: { } method, Result: FunctionInvokeResult result } => ConstantFunctions.Contains(method.Name)
            && result.Match.OrderedParameters.All(parameter => parameter.GivenExpression is null || IsConstant(parameter.GivenExpression)),
        TypeConvertAction convert => IsConstant(convert.Expression),
        _ => false
    };

    /// <summary>The workshop functions whose value depends on nothing but their parameters' (and directions).</summary>
    static readonly HashSet<string> ConstantFunctions = ["Vector", "Up", "Down", "Left", "Right", "Forward", "Backward", "CustomColor"];

    static bool IsConstantVariable(CallVariableAction call) =>
        call.Calling is EnumValuePair
        || call.Calling is VariableInstance { Var.IsConst: true }
        // A member of one of the project's enums.
        || (call.Type() is EnumType enumType && enumType.EnumMembers is { } members
            && members.Any(member => member.Link is not null && (ReferenceEquals(member.Link, call.Calling) || ReferenceEquals(member.Link, call.Calling.Provider))));

    /// <summary>The error for a const whose value is not known when the code compiles, or null.</summary>
    public static string? ConstValueProblem(string name, IExpression? value, CodeType? type)
    {
        if (value is null || IsConstant(value))
            return null;
        if (value is CreateArrayAction || type is ArrayType)
            return $"{name} is const, so it can't be an array: each use would write the whole array out again. Keep it in a variable instead, such as readonly globalvar";
        return $"{name} is const, so its value must be known when the code compiles (numbers, strings, true and false, enum members, Vectors of those and other consts): use readonly for a value worked out when the game starts";
    }

    /// <summary>
    /// Whether code can set a readonly variable here: a field of an object, in a constructor of the class that declares
    /// it or of a class that extends it, set by its name alone or as this.Name. Nothing else sets one but its starting
    /// value. A class that extends it may set it because in OSTW, new runs only the constructor of the class it makes,
    /// never the ones of the classes it extends (DefinedClass.New): without this, a readonly field of an abstract class
    /// could only ever have its starting value.
    /// </summary>
    public static bool CanSetReadonly(ParseInfo parseInfo, VariableInstance variable, ExpressionTree? tree)
    {
        if (variable.Var.Static || variable.Attributes.ContainingType is not ClassType { Provider: DefinedClassInitializer declaring })
            return false;
        bool ownField = tree is null || (tree.Tree.Length == 2 && tree.Tree[0] is ThisAction);
        if (!ownField || parseInfo.CurrentCallInfo is null)
            return false;
        return parseInfo.TranslateInfo.Types.DefinedTypes.OfType<DefinedClassInitializer>().Any(type =>
            (type == declaring || Extends(type, declaring)) && type.Constructors is not null &&
            type.Constructors.OfType<DefinedConstructorProvider>().Any(constructor => constructor.CallInfo == parseInfo.CurrentCallInfo));
    }

    /// <summary>Why a readonly variable can't be set here.</summary>
    public static string ReadonlyMessage(VariableInstance variable) => variable.Attributes.ContainingType switch
    {
        ClassType { Provider: DefinedClassInitializer declaring } when !variable.Var.Static =>
            $"{variable.Name} is readonly: only its starting value and the constructors of {declaring.Name} and the classes that extend it can set it",
        StructInstance structType when !variable.Var.Static =>
            $"{variable.Name} is readonly: it is set when a {structType.GetName()} is made, as in {{ {variable.Name}: ... }}, and can't change after",
        _ => $"{variable.Name} is readonly: only its starting value can set it"
    };

    /// <summary>A class that extends <paramref name="abstractClass"/> and can be made, for the message of new on an
    /// abstract class; null when there is none.</summary>
    public static string? ConcreteSubclass(DeltinScript deltinScript, DefinedClassInitializer abstractClass) =>
        deltinScript.Types.DefinedTypes.OfType<DefinedClassInitializer>()
            .FirstOrDefault(candidate => !candidate.IsAbstract && candidate != abstractClass && Extends(candidate, abstractClass))?.Name;

    /// <summary>Whether <paramref name="candidate"/> extends <paramref name="ancestor"/>, directly or through others.</summary>
    public static bool Extends(DefinedClassInitializer candidate, DefinedClassInitializer ancestor)
    {
        var current = (candidate.Extends as ClassType)?.Provider;
        for (int depth = 0; current is not null && depth < 100; depth++)
        {
            if (current == ancestor)
                return true;
            current = (current.Extends as ClassType)?.Provider;
        }
        return false;
    }

    /// <summary>Whether <paramref name="method"/> overrides <paramref name="target"/>, directly or through overrides.</summary>
    public static bool Overrides(DefinedMethodProvider method, DefinedMethodProvider target)
    {
        var current = method.OverridingFunction?.Provider;
        for (int depth = 0; current is not null && depth < 100; depth++)
        {
            if (current == target)
                return true;
            current = current.OverridingFunction?.Provider;
        }
        return false;
    }

    /// <summary>"public override void Attack(Number amount) { ... }": what to add to override an abstract method.</summary>
    public static string OverrideText(DefinedMethodProvider method) =>
        $"{method.AccessLevel.ToString().ToLower()} override {method.ReturnType?.GetName() ?? "void"} {method.Name}(" +
        string.Join(", ", method.ParameterProviders.Select(parameter => parameter.Type?.GetName() + " " + parameter.Name)) + ") { ... }";
}

/// <summary>'const': the variable is a macro (each use is its value), whose value is known when the code compiles.</summary>
class ConstComponent(DocRange range) : IVariableComponent
{
    public DocRange Range { get; } = range;
    public bool WasRejected { get; set; }
    public string RejectMessage() => ClassModifiers.ConstPlace;
    public bool CheckConflicts(VariableComponentCollection componentCollection) => true;

    public void Validate(VariableComponentCollection componentCollection)
    {
        if (WasRejected)
            return;
        foreach (var attribute in componentCollection.Components.OfType<AttributeComponent>().Where(attribute => !attribute.WasRejected))
        {
            string? problem = attribute.Attribute switch
            {
                AttributeType.Static => "A const is already static: remove static",
                AttributeType.GlobalVar or AttributeType.PlayerVar or AttributeType.TeamVar or AttributeType.Persist =>
                    $"A const is a value, not a variable: remove {attribute.Attribute.ToString().ToLower()}",
                AttributeType.Virtual or AttributeType.Override =>
                    "A const can't be overridden: for a value each class gives, use a virtual macro, as in public virtual Number Speed: 5;",
                _ => null
            };
            if (problem is not null)
            {
                componentCollection.Diagnostics.Error(problem, attribute.Range);
                attribute.WasRejected = true;
            }
        }
        // A const is fixed when the code compiles, and a lobby setting isn't.
        foreach (var tag in componentCollection.Components.OfType<TagComponent>().Where(tag => !tag.WasRejected && tag.Kind == TagKind.Setting))
        {
            componentCollection.Diagnostics.Error("A const is fixed when the code compiles, so it can't be a lobby setting: use a macro, as in Number MaxZombies: 20;", tag.Range);
            tag.WasRejected = true;
        }
        if (!componentCollection.IsComponent<InitialValueComponent>())
            componentCollection.Diagnostics.Error("A const needs its value, as in const Number MaxZombies = 20;", Range);
    }

    public void Apply(VarInfo varInfo) => varInfo.IsConst = true;
}

/// <summary>'readonly': set by its starting value and, for an object's field, its class's constructors only.</summary>
class ReadonlyComponent(DocRange range) : IVariableComponent
{
    public DocRange Range { get; } = range;
    public bool WasRejected { get; set; }
    public string RejectMessage() => ClassModifiers.ReadonlyPlace;
    public bool CheckConflicts(VariableComponentCollection componentCollection) => true;

    public void Validate(VariableComponentCollection componentCollection)
    {
        if (WasRejected)
            return;
        string? problem =
            componentCollection.IsComponent<ConstComponent>() ? "A const can't change anyway: remove readonly"
            : componentCollection.IsComponent<Properties.PropertyComponent>() ? "A property can't be set without a set anyway: remove readonly"
            : componentCollection.IsComponent<MacroComponent>() ? "A macro can't be set anyway: remove readonly"
            : null;
        if (problem is not null)
        {
            componentCollection.Diagnostics.Error(problem, Range);
            WasRejected = true;
        }
    }

    public void Apply(VarInfo varInfo) => varInfo.Readonly = true;
}

/// <summary>
/// Once every class is known: each class that can be made overrides every abstract method it gets. An abstract method
/// one of whose overrides has a body runs as actions, which a rule's condition can't hold.
/// </summary>
public class AbstractMethodsComponent : IComponent
{
    readonly List<DefinedMethodProvider> _abstractMethods = new();
    DeltinScript? _deltinScript;
    bool _checkQueued;

    public void Init(DeltinScript deltinScript) => _deltinScript = deltinScript;

    public void Add(ParseInfo parseInfo, DefinedMethodProvider method)
    {
        _abstractMethods.Add(method);
        if (!_checkQueued)
        {
            _checkQueued = true;
            parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.PostMeta, CheckAll);
        }
    }

    void CheckAll()
    {
        var classes = _deltinScript!.Types.DefinedTypes.OfType<DefinedClassInitializer>().ToArray();
        var allMethods = classes.SelectMany(type => type.DeclaredElements.OfType<DefinedMethodProvider>()).ToArray();

        // Calling an abstract method runs one of its overrides' bodies: actions.
        foreach (var method in _abstractMethods)
            if (allMethods.Any(other => other.Context.Block is not null && ClassModifiers.Overrides(other, method)))
                method.CallInfo.AddRestrictedCall(new(RestrictedCallType.Action, method.Script.GetLocation(method.Context.Identifier.Range), "Function generates actions"));

        foreach (var type in classes.Where(type => !type.IsAbstract))
            CheckClass(type);
    }

    /// <summary>Every abstract method the class gets must be overridden by it or by a class between it and the method.</summary>
    static void CheckClass(DefinedClassInitializer type)
    {
        if (type.Context.Identifier is null)
            return;
        var chain = new List<DefinedClassInitializer>();
        for (var current = type; current is not null && chain.Count < 100 && !chain.Contains(current); current = (current.Extends as ClassType)?.Provider as DefinedClassInitializer)
            chain.Add(current);

        for (int place = 1; place < chain.Count; place++)
            // A static or private abstract method is an error of its own, and no class could override it.
            foreach (var method in chain[place].DeclaredElements.OfType<DefinedMethodProvider>().Where(method => method.IsAbstract && !method.Static && method.AccessLevel != AccessLevel.Private))
            {
                bool overridden = chain.Take(place).Any(lower => lower.DeclaredElements.OfType<DefinedMethodProvider>().Any(other => ClassModifiers.Overrides(other, method)));
                if (!overridden)
                    type.Script.Diagnostics.Error($"{type.Name} doesn't override {chain[place].Name}.{method.Name}, which is abstract: add {ClassModifiers.OverrideText(method)} to {type.Name}, or make {type.Name} abstract", type.Context.Identifier.Range);
            }
    }
}
