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
// A switch over one of the project's enums (one whose members hold no values) must handle every member, or have '_' (a
// default, in a switch statement): a missing member is an error that names it. Workshop enums such as Hero are not
// checked: a switch picks a few heroes, and the others are meant to do nothing.

/// <summary>Which members of a project enum a switch handles.</summary>
static class SwitchCoverage
{
    /// <summary>The enum a switch over this value must cover: one of the project's whose members hold no values.</summary>
    public static EnumType? EnumOf(CodeType? type) => type is EnumType { EnumKind: EnumKind.NoInnerValues } enumType ? enumType : null;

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

    /// <summary>The members no pattern names, as BossPart.Shield.</summary>
    public static string[] Missing(EnumType enumType, IEnumerable<IExpression> patterns)
    {
        var handled = patterns.Select(pattern => MemberIndex(pattern, enumType)).ToHashSet();
        return enumType.EnumMembers.Where((member, index) => !handled.Contains(index)).Select(member => enumType.GetName() + "." + member.Name).ToArray();
    }

    /// <summary>"A", "A and B", "A, B and C".</summary>
    public static string List(string[] names) => names.Length == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    /// <summary>A switch statement over a project enum, without a default, must have a case for every member.</summary>
    public static void CheckStatement(ParseInfo parseInfo, IExpression value, IEnumerable<IExpression> cases, bool hasDefault, DocRange range)
    {
        if (hasDefault || EnumOf(value.Type()) is not EnumType enumType)
            return;
        var missing = Missing(enumType, cases);
        if (missing.Length > 0)
            parseInfo.Error($"This switch doesn't handle {List(missing)}: add a case for {(missing.Length == 1 ? "it" : "each")}, or a default", range);
    }
}

/// <summary><c>value switch { A => x, B or C => y, _ => z }</c>.</summary>
public class SwitchExpressionAction : IExpression
{
    readonly IExpression _value;
    readonly Arm[] _arms;
    readonly CodeType _type;
    readonly EnumType? _enum;
    /// <summary>The arms handle every value without '_': the last needs no test.</summary>
    readonly bool _exhaustive;

    sealed record Arm(IExpression[] Patterns, ITypeOperation?[] Equality, bool Discard, IExpression Result, int[] Members);

    public SwitchExpressionAction(ParseInfo parseInfo, Scope scope, SwitchExpression context)
    {
        _value = parseInfo.ClearExpectations().GetExpression(scope, context.Value);
        var valueType = _value.Type();
        _enum = SwitchCoverage.EnumOf(valueType);

        // Every pattern and result is worked out, whichever arm is chosen: none may run actions.
        var armParseInfo = parseInfo.SetRestrictedCallHandler(new NoActions(parseInfo, parseInfo.RestrictedCallHandler));

        var arms = new List<Arm>();
        CodeType? type = null;
        bool afterDiscard = false;
        var handled = new HashSet<int>();
        foreach (var armContext in context.Arms)
        {
            if (afterDiscard)
                parseInfo.Error("This arm is never chosen: the '_' before it matches every value", armContext.Range);

            var patterns = armContext.Patterns.Select(pattern => armParseInfo.ClearExpectations().GetExpression(scope, pattern)).ToArray();
            var equality = new ITypeOperation?[patterns.Length];
            var members = new int[patterns.Length];
            for (int i = 0; i < patterns.Length; i++)
            {
                var patternType = patterns[i].Type();
                equality[i] = valueType.Operations.GetOperation(TypeOperator.Equal, patternType);
                // A struct's == is a call (OperatorOverloads.cs): no arm may run actions.
                equality[i]?.Validate(armParseInfo, armContext.Patterns[i].Range, _value, patterns[i]);
                if (equality[i] is null && !(CodeTypeHelpers.IsCompatibleWithAny(valueType) && CodeTypeHelpers.IsCompatibleWithAny(patternType)))
                    parseInfo.Error($"A {valueType.GetNameOrAny()} can't be compared with a {patternType.GetNameOrAny()}", armContext.Patterns[i].Range);

                members[i] = _enum is null ? -1 : SwitchCoverage.MemberIndex(patterns[i], _enum);
                if (members[i] >= 0 && !handled.Add(members[i]))
                    parseInfo.Error($"{_enum!.GetName()}.{_enum.EnumMembers[members[i]].Name} is handled already, by an arm before this one", armContext.Patterns[i].Range);
            }

            var result = armParseInfo.GetExpression(scope, armContext.Result);
            type = type is null ? result.Type() : CodeTypeHelpers.UnionWith(result.Type(), type);
            arms.Add(new(patterns, equality, armContext.Discard is not null, result, members));
            if (armContext.Discard is not null)
                afterDiscard = true;
        }
        _arms = [.. arms];
        _type = type ?? parseInfo.Types.Any();

        if (_arms.Length == 0)
            parseInfo.Error("A switch expression needs at least one arm, such as _ => 0", context.SwitchToken);
        else if (!_arms.Any(arm => arm.Discard))
        {
            var patterns = _arms.SelectMany(arm => arm.Patterns).ToArray();
            if (_enum is not null)
            {
                var missing = SwitchCoverage.Missing(_enum, patterns);
                if (missing.Length > 0)
                    parseInfo.Error($"This switch doesn't handle {SwitchCoverage.List(missing)}: add an arm for {(missing.Length == 1 ? "it" : "each")}, or _ => …", context.SwitchToken);
                _exhaustive = true;
            }
            else if (CodeTypeHelpers.IsBoolean(valueType) && patterns.OfType<BoolAction>().Select(pattern => pattern.Value).Distinct().Count() == 2)
                _exhaustive = true;
            else
                parseInfo.Error($"This switch on a {valueType.GetNameOrAny()} needs a '_ => …' arm, for the values its arms don't name", context.SwitchToken);
        }
    }

    public CodeType Type() => _type;

    public IWorkshopTree Parse(ActionSet actionSet)
    {
        var value = _value.Parse(actionSet);
        var results = _arms.Select(arm => arm.Result.Parse(actionSet)).ToArray();
        if (_arms.Length == 0)
            return Element.Null();

        var lookup = Lookup(actionSet, value, results);
        if (lookup is not null)
            return lookup;

        // From the last arm back: it is chosen when none before it is (with '_', or when the arms handle everything).
        int last = _arms.Length - 1;
        IWorkshopTree chosen = _arms[last].Discard || _exhaustive ? results[last] : Element.Null();
        for (int i = last - 1; i >= 0; i--)
            chosen = Choose(Matches(actionSet, value, _arms[i]), results[i], chosen);
        return chosen;
    }

    /// <summary>If-Then-Else; value by value for structs, such as tuples (Tuples.cs).</summary>
    static IWorkshopTree Choose(IWorkshopTree condition, IWorkshopTree consequent, IWorkshopTree alternative) =>
        consequent is IStructValue consequentStruct && alternative is IStructValue alternativeStruct
            ? new TernaryConditionalAction.TernaryConditionalStruct(condition, consequentStruct, alternativeStruct)
            : Element.TernaryConditional(condition, consequent, alternative);

    /// <summary>The arm's values compared with the switch's value ('or' between them); '_' matches anything.</summary>
    IWorkshopTree Matches(ActionSet actionSet, IWorkshopTree value, Arm arm)
    {
        if (arm.Discard)
            return Element.True();
        IWorkshopTree? any = null;
        for (int i = 0; i < arm.Patterns.Length; i++)
        {
            // true and false, for a true-or-false value: the value itself, or Not of it.
            if (arm.Patterns[i] is BoolAction boolean && CodeTypeHelpers.IsBoolean(_value.Type()))
            {
                var test = boolean.Value ? value : Element.Not(value);
                any = any is null ? test : Element.Or(any, test);
                continue;
            }
            var pattern = arm.Patterns[i].Parse(actionSet);
            var same = arm.Equality[i]?.Resolve(actionSet, new Properties.ParsedValue(value, _value.Type()), new Properties.ParsedValue(pattern, arm.Patterns[i].Type()))
                ?? Element.Compare(value, Operator.Equal, pattern);
            any = any is null ? same : Element.Or(any, same);
        }
        return any ?? Element.False();
    }

    /// <summary>
    /// Value In Array(Array(…), value), for a switch over a project enum numbered 0, 1, 2… with constant results and
    /// three members or more (with fewer, If-Then-Else is as short). Null when it doesn't apply.
    /// </summary>
    IWorkshopTree? Lookup(ActionSet actionSet, IWorkshopTree value, IWorkshopTree[] results)
    {
        if (_enum is null || _enum.EnumMembers.Length < 3 || !results.All(IsConstant))
            return null;
        for (int i = 0; i < _enum.EnumMembers.Length; i++)
            if (_enum.EnumMembers[i].GetKey(actionSet) is not NumberElement key || key.Value != i)
                return null;

        var slots = new IWorkshopTree[_enum.EnumMembers.Length];
        for (int member = 0; member < slots.Length; member++)
        {
            int arm = System.Array.FindIndex(_arms, arm => arm.Members.Contains(member));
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

    /// <summary>Passes restricted calls on, and refuses actions: a switch expression works out every arm.</summary>
    sealed class NoActions(ParseInfo parseInfo, IRestrictedCallHandler? outer) : IRestrictedCallHandler
    {
        readonly HashSet<DocRange> _reported = [];

        public void AddRestrictedCall(RestrictedCall restrictedCall)
        {
            outer?.AddRestrictedCall(restrictedCall);
            if (restrictedCall.CallType == RestrictedCallType.Action && _reported.Add(restrictedCall.CallRange.range))
                parseInfo.Error("A switch expression's arms can't run actions: every arm is worked out, whichever is chosen. Use a switch statement", restrictedCall.CallRange.range);
        }
    }
}
