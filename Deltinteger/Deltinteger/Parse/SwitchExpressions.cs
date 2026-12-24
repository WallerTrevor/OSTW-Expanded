#nullable enable
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Types;

namespace Deltin.Deltinteger.Parse;

// Switch expressions, and switches over the project's enums.
//
// "part switch { BossPart.Cannon => 10, BossPart.Shield or BossPart.Core => 20, _ => 0 }" gives the result of the first
// arm whose value matches; '_' matches anything. In the workshop it is nested If-Then-Else, a value like any other (rule
// conditions too). When the value is one of the project's enums, numbered 0, 1, 2... as enums are unless their members
// say otherwise, and every result is a constant, it is the lookup a workshop maker writes instead:
// Value In Array(Array(10, 20, 20), part). Every result is worked out, whichever is chosen, so a result can't run actions.
//
// A switch over one of the project's enums must handle every member, or have '_' (a default, in a switch statement): a
// missing member is an error that names it. Members that hold values are named by member patterns, Circle(radius)
// (SwitchPatterns.cs); an arm with 'when', or with a value to equal, handles only some of a member's values, so it
// doesn't count. Workshop enums such as Hero are not checked: a switch picks a few heroes, and the others are meant to
// do nothing.

/// <summary>Which members of a project enum a switch handles.</summary>
static class SwitchCoverage
{
    /// <summary>The project enum whose members a switch over this value compares with as values: one whose members hold no values.</summary>
    public static EnumType? EnumOf(CodeType? type) => type is EnumType { EnumKind: EnumKind.NoInnerValues } enumType ? enumType : null;

    /// <summary>The project enum a switch over this value must cover: any of the project's (members with values are
    /// named by member patterns, SwitchPatterns.cs).</summary>
    public static EnumType? CoveredEnumOf(CodeType? type) => type as EnumType;

    /// <summary>The member of the enum a pattern names (BossPart.Cannon), by its place; -1 for any other value.</summary>
    public static int MemberIndex(IExpression pattern, EnumType enumType)
    {
        var variable = pattern switch
        {
            ExpressionTree { Completed: true } tree => tree.Result as CallVariableAction,
            CallVariableAction call => call,
            _ => null
        };
        if (variable?.Type() is not EnumType type || type.Provider != enumType.Provider)
            return -1;
        return System.Array.FindIndex(enumType.EnumMembers, member => member.Name == variable.Calling.Name);
    }

    /// <summary>"A", "A and B", "A, B and C".</summary>
    public static string List(string[] names) => names.Length == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    /// <summary>
    /// Follows the members a switch's arms or cases handle, in order. A pattern with 'when', or with a value to equal
    /// (Circle(5)), handles only some of its member's values: it doesn't count.
    /// </summary>
    public sealed class Tracker(EnumType? enumType)
    {
        readonly HashSet<int> _handled = [];
        readonly HashSet<int> _some = [];

        /// <summary>Notes a pattern for a member (-1 for none); false when the member is handled already, by one before.</summary>
        /// <param name="all">It matches every value of the member: no 'when', and no value to equal.</param>
        public bool Add(int member, bool all)
        {
            if (member < 0)
                return true;
            if (_handled.Contains(member))
                return false;
            (all ? _handled : _some).Add(member);
            return true;
        }

        /// <summary>What a switch that must handle every member doesn't, for its error; null when it handles them all.</summary>
        /// <param name="arm">"an arm" and "_ => …" for a switch expression; "a case" and "a default" for a switch statement.</param>
        public string? Problem(bool arm)
        {
            if (enumType is null)
                return null;
            string[] Names(System.Func<int, bool> which) => enumType.EnumMembers
                .Where((member, index) => which(index)).Select(member => enumType.GetName() + "." + member.Name).ToArray();
            var missing = Names(index => !_handled.Contains(index) && !_some.Contains(index));
            var some = Names(index => !_handled.Contains(index) && _some.Contains(index));
            string add = arm ? "an arm" : "a case", other = arm ? "_ => …" : "a default";
            if (some.Length == 0)
                return missing.Length == 0 ? null : $"This switch doesn't handle {List(missing)}: add {add} for {(missing.Length == 1 ? "it" : "each")}, or {other}";
            const string why = "'when' or a value to equal leaves some out";
            return missing.Length == 0
                ? $"This switch doesn't handle every {List(some)}: {why}. Add {add} without them, or {other}"
                : $"This switch doesn't handle {List(missing)}, or every {List(some)} ({why}): add {add} for each, or {other}";
        }
    }
}

/// <summary><c>value switch { A => x, B or C => y, Circle(radius) when radius > 5 => w, _ => z }</c>.</summary>
public class SwitchExpressionAction : IExpression
{
    readonly IExpression _value;
    readonly Arm[] _arms;
    readonly CodeType _type;
    /// <summary>The project enum without values it is over, for the lookup.</summary>
    readonly EnumType? _enum;
    /// <summary>The arms handle every value without '_': the last needs no test.</summary>
    readonly bool _exhaustive;

    sealed record Arm(ArmPattern[] Patterns, bool Discard, IExpression? Guard, IExpression Result)
    {
        /// <summary>A member pattern gives names: its test is worked out before its result, which reads them.</summary>
        public bool HasNames => Patterns.Any(pattern => pattern.Member?.HasNames == true);
        /// <summary>'_' without 'when': it matches every value.</summary>
        public bool CatchAll => Discard && Guard is null;
    }

    /// <summary>A value to compare with (with the type's ==, else Compare), or a member pattern; and the project enum
    /// member it is about (-1 for none). Neither, for a member the enum doesn't have.</summary>
    sealed record ArmPattern(IExpression? Value, ITypeOperation? Equality, MemberPattern? Member, int MemberIndex);

    public SwitchExpressionAction(ParseInfo parseInfo, Scope scope, SwitchExpression context)
    {
        _value = parseInfo.ClearExpectations().GetExpression(scope, context.Value);
        var valueType = _value.Type();
        _enum = SwitchCoverage.EnumOf(valueType);
        var valuesEnum = SwitchPatterns.ValuesEnumOf(valueType);
        var coveredEnum = SwitchCoverage.CoveredEnumOf(valueType);

        // Every pattern, 'when' and result is worked out, whichever arm is chosen: none may run actions.
        var armParseInfo = parseInfo.SetRestrictedCallHandler(new NoActions(parseInfo, parseInfo.RestrictedCallHandler,
            "A switch expression's arms can't run actions: every arm is worked out, whichever is chosen. Use a switch statement"));

        var arms = new List<Arm>();
        CodeType? type = null;
        bool afterCatchAll = false;
        var coverage = new SwitchCoverage.Tracker(coveredEnum);
        foreach (var armContext in context.Arms)
        {
            if (afterCatchAll)
                parseInfo.Error("This arm is never chosen: the '_' before it matches every value", armContext.Range);

            // An arm's names are its own, for its 'when' and its result, and can't be set: nothing in an expression sets. Names
            // after an 'or' are an error, and kept in a scope of their own so a name used twice isn't a second error.
            var armScope = valuesEnum is null ? scope : scope.Child();
            var patterns = armContext.Patterns.Select((pattern, i) =>
                GetPattern(armParseInfo, i == 0 || valuesEnum is null ? armScope : scope.Child(), pattern, valueType, valuesEnum, armContext.Patterns.Count == 1)).ToArray();
            var guard = armContext.Guard is null ? null : armParseInfo.ClearExpectations().GetExpression(armScope, armContext.Guard);

            for (int i = 0; i < patterns.Length; i++)
                if (!coverage.Add(patterns[i].MemberIndex, guard is null && patterns[i].Member?.NamesOnly != false))
                    parseInfo.Error($"{coveredEnum!.GetName()}.{coveredEnum.EnumMembers[patterns[i].MemberIndex].Name} is handled already, by an arm before this one", armContext.Patterns[i].Range);

            var result = armParseInfo.GetExpression(armScope, armContext.Result);
            type = type is null ? result.Type() : CodeTypeHelpers.UnionWith(result.Type(), type, parseInfo.Types);
            arms.Add(new(patterns, armContext.Discard is not null, guard, result));
            if (armContext.Discard is not null && guard is null)
                afterCatchAll = true;
        }
        _arms = [.. arms];
        _type = type ?? parseInfo.Types.Any();

        if (_arms.Length == 0)
            parseInfo.Error("A switch expression needs at least one arm, such as _ => 0", context.SwitchToken);
        else if (!_arms.Any(arm => arm.CatchAll))
        {
            if (coveredEnum is not null)
            {
                if (coverage.Problem(arm: true) is string problem)
                    parseInfo.Error(problem, context.SwitchToken);
                _exhaustive = true;
            }
            else if (CodeTypeHelpers.IsBoolean(valueType) && _arms.Where(arm => arm.Guard is null).SelectMany(arm => arm.Patterns)
                .Select(pattern => pattern.Value).OfType<BoolAction>().Select(pattern => pattern.Value).Distinct().Count() == 2)
                _exhaustive = true;
            else
                parseInfo.Error($"This switch on a {valueType.GetNameOrAny()} needs a '_ => …' arm, for the values its arms don't name", context.SwitchToken);
        }
    }

    /// <summary>An arm's pattern: a member pattern in a switch over an enum with values (SwitchPatterns.cs), else a value to compare with.</summary>
    ArmPattern GetPattern(ParseInfo parseInfo, Scope scope, IParseExpression context, CodeType valueType, EnumType? valuesEnum, bool namesAllowed)
    {
        if (valuesEnum is not null)
        {
            var member = SwitchPatterns.Member(parseInfo, scope, context, valuesEnum, false, namesAllowed, out bool named);
            if (member is not null)
                return new(null, null, member, member.MemberIndex);
            if (named)
                return new(null, null, null, -1);
        }

        var pattern = parseInfo.ClearExpectations().GetExpression(scope, context);
        var patternType = pattern.Type();
        var equality = valueType.Operations.GetOperation(TypeOperator.Equal, patternType);
        // A struct's == is a call (OperatorOverloads.cs): no arm may run actions.
        equality?.Validate(parseInfo, context.Range, _value, pattern);
        if (equality is null && !(CodeTypeHelpers.IsCompatibleWithAny(valueType) && CodeTypeHelpers.IsCompatibleWithAny(patternType)))
            parseInfo.Error($"A {valueType.GetNameOrAny()} can't be compared with a {patternType.GetNameOrAny()}", context.Range);
        return new(pattern, equality, null, _enum is null ? -1 : SwitchCoverage.MemberIndex(pattern, _enum));
    }

    public CodeType Type() => _type;

    public IWorkshopTree Parse(ActionSet actionSet)
    {
        var value = _value.Parse(actionSet);
        var operand = new SwitchOperand(value, null, null);
        // An arm with names has them to itself, and works its test out first: that gives the names their values.
        var armSets = _arms.Select(arm => arm.HasNames ? actionSet.ContainVariableAssigner() : actionSet).ToArray();
        var tests = _arms.Select((arm, i) => arm.HasNames ? Matches(armSets[i], value, operand, arm) : null).ToArray();
        var results = _arms.Select((arm, i) => arm.Result.Parse(armSets[i])).ToArray();
        if (_arms.Length == 0)
            return Element.Null();

        var lookup = Lookup(actionSet, value, results);
        if (lookup is not null)
            return lookup;

        // From the last arm back: it is chosen when none before it is (with '_', or when the arms handle everything).
        int last = _arms.Length - 1;
        IWorkshopTree chosen = _arms[last].CatchAll || _exhaustive ? results[last] : Element.Null();
        for (int i = last - 1; i >= 0; i--)
            chosen = Choose(tests[i] ?? Matches(armSets[i], value, operand, _arms[i]), results[i], chosen);
        return chosen;
    }

    /// <summary>If-Then-Else; value by value for structs, such as tuples (Tuples.cs).</summary>
    static IWorkshopTree Choose(IWorkshopTree condition, IWorkshopTree consequent, IWorkshopTree alternative) =>
        consequent is IStructValue consequentStruct && alternative is IStructValue alternativeStruct
            ? new TernaryConditionalAction.TernaryConditionalStruct(condition, consequentStruct, alternativeStruct)
            : Element.TernaryConditional(condition, consequent, alternative);

    /// <summary>The arm's patterns ('or' between them; '_' matches anything), And its 'when'.</summary>
    IWorkshopTree Matches(ActionSet actionSet, IWorkshopTree value, SwitchOperand operand, Arm arm)
    {
        IWorkshopTree? any = null;
        if (!arm.Discard)
        {
            foreach (var pattern in arm.Patterns)
            {
                IWorkshopTree test;
                if (pattern.Member is not null)
                    test = pattern.Member.Compile(actionSet, value, operand);
                // true and false, for a true-or-false value: the value itself, or Not of it.
                else if (pattern.Value is BoolAction boolean && CodeTypeHelpers.IsBoolean(_value.Type()))
                    test = boolean.Value ? value : Element.Not(value);
                else if (pattern.Value is not null)
                {
                    var parsed = pattern.Value.Parse(actionSet);
                    test = pattern.Equality?.Resolve(actionSet, new Properties.ParsedValue(value, _value.Type()), new Properties.ParsedValue(parsed, pattern.Value.Type()))
                        ?? Element.Compare(value, Operator.Equal, parsed);
                }
                // A member the enum doesn't have (an error).
                else
                    test = Element.False();
                any = any is null ? test : Element.Or(any, test);
            }
            any ??= Element.False();
        }
        if (arm.Guard is null)
            return any ?? Element.True();
        var guard = arm.Guard.Parse(actionSet);
        return any is null ? guard : Element.And(any, guard);
    }

    /// <summary>
    /// Value In Array(Array(…), value), for a switch over a project enum numbered 0, 1, 2… with constant results and
    /// three members or more (with fewer, If-Then-Else is as short). Null when it doesn't apply.
    /// </summary>
    IWorkshopTree? Lookup(ActionSet actionSet, IWorkshopTree value, IWorkshopTree[] results)
    {
        if (_enum is null || _enum.EnumMembers.Length < 3 || !results.All(IsConstant) || _arms.Any(arm => arm.Guard is not null))
            return null;
        for (int i = 0; i < _enum.EnumMembers.Length; i++)
            if (_enum.EnumMembers[i].GetKey(actionSet) is not NumberElement key || key.Value != i)
                return null;

        var slots = new IWorkshopTree[_enum.EnumMembers.Length];
        for (int member = 0; member < slots.Length; member++)
        {
            int arm = System.Array.FindIndex(_arms, arm => arm.Patterns.Any(pattern => pattern.MemberIndex == member));
            if (arm < 0)
                arm = System.Array.FindIndex(_arms, arm => arm.Discard);
            if (arm < 0)
                return null;
            slots[member] = results[arm];
        }
        return Element.ValueInArray(Element.CreateArray(slots), value);
    }

    // Workshop values that are the same wherever they are worked out: numbers, true, a hero, a vector of numbers...
    static readonly HashSet<string> constantFunctions = ["True", "False", "Null", "Vector", "Array", "Empty Array", "Hero", "Button", "Color", "Team",
        "Custom Color", "Custom String", "String", "Up", "Down", "Left", "Right", "Forward", "Backward", "Map", "Game Mode"];

    static bool IsConstant(IWorkshopTree value) => value switch
    {
        NumberElement => true,
        ElementEnumMember => true,
        Element element => constantFunctions.Contains(element.Function.Name) && element.ParameterValues.All(IsConstant),
        _ => false
    };
}
