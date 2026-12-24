#nullable enable
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Types;

namespace Deltin.Deltinteger.Parse;

// Patterns and 'when' guards in switches (backlog #34).
//
// In a switch over one of the project's enums whose members hold values (enum Shape { Circle(Number), Square(Number,
// Number) }), an arm or a case names a member and its values: Shape.Circle(radius) => radius * 2. A name in the
// parentheses is given the member's value at that place, for the arm's 'when' and result (a case's 'when' and
// statements); '_' skips a place; anything else is a value the member's value there must equal: Shape.Square(_, 0).
// The enum's name can be left out, as with 'is': Circle(radius); or written with its namespace: Geo.Shape.Circle(radius).
// Fewer places than values leaves the rest unread. The names are 'is' names: in a switch statement over a variable,
// setting one sets the variable's value. A switch expression's can't be set, as nothing in an expression sets.
//
// 'when' after an arm's patterns, or a case's, is a condition that must be true too: Circle(radius) when radius > 5.
// An arm with 'when', or with a value to equal, handles only some of its member's values, so it doesn't count toward
// handling every member; '_ when …' isn't the '_' a switch needs either. An arm with 'or' can't give names: they'd
// have no value when its other pattern matched.
//
// In the workshop a member pattern is the member's key compared, as 'is' does it, And each value to equal, And the
// 'when'. A switch statement with patterns or 'when' finds its case by those tests, not by its value:
// Skip(Array(…)[Index Of Array Value(Array(test1, test2, …), True) + 1]). Without them it is the jump table it always
// was. Every test is worked out at the start, so a 'when' can't run actions; and a value that isn't a variable is kept
// in one first when names read it later, or when it is random, so every test and name sees the same value.

/// <summary>Member patterns of switch arms and cases.</summary>
static class SwitchPatterns
{
    /// <summary>The enum a switch's arms and cases name members of, with their values: one of the project's whose members hold values.</summary>
    public static EnumType? ValuesEnumOf(CodeType? type) => type is EnumType { EnumKind: not EnumKind.NoInnerValues } enumType ? enumType : null;

    /// <summary>
    /// The member pattern of a switch's arm or case over an enum whose members hold values: Circle(radius),
    /// Shape.Square(_, 0), Shape.Empty. Null when the pattern is a value to compare with instead (a variable holding a
    /// Shape), or when it names a member the enum doesn't have: <paramref name="named"/> tells them apart.
    /// </summary>
    /// <param name="mutable">The switch is over a variable that can be set: setting a name sets it.</param>
    /// <param name="namesAllowed">False in an arm with 'or'.</param>
    public static MemberPattern? Member(ParseInfo parseInfo, Scope scope, IParseExpression pattern, EnumType enumType, bool mutable, bool namesAllowed, out bool named)
    {
        named = false;
        IParseExpression memberPart = pattern;
        ParseType? qualifier = null;
        if (pattern is BinaryOperatorExpression dot && dot.IsDotExpression())
        {
            // Shape.Circle(radius), or Geo.Shape.Circle(radius): the enum's own name, with its namespace or without.
            // Anything else before the dot is a value to compare with.
            if (NameParts(dot.Left) is not { } parts || parts[^1].Text != enumType.Name)
                return null;
            qualifier = new ParseType(parts[^1], [], 0) { Qualifier = parts.GetRange(0, parts.Count - 1) };
            memberPart = dot.Right;
        }
        var function = memberPart as FunctionExpression;
        if ((function is null ? memberPart : function.Target) is not Identifier { Token: not null } nameIdentifier)
            return null;

        string name = nameIdentifier.Token.Text;
        int index = System.Array.FindIndex(enumType.EnumMembers, member => member.Name == name);
        // A name alone that isn't a member is a variable whose value is compared; Shape.Name and Name(…) mean a member.
        if (index < 0 && qualifier is null && function is null)
            return null;

        named = true;
        // The enum's name and its namespace's, for hover and rename; the member's place offers the enum's members.
        if (qualifier is not null)
            TypeFromContext.GetCodeTypeFromContext(parseInfo, scope, (ITypeContextHandler)qualifier);
        parseInfo.Script.AddCompletionRange(ICompletionRange.New(nameIdentifier.Range,
            completion => enumType.ReturningScope().GetCompletion(parseInfo.TranslateInfo, completion.Pos, completion.Immediate)));
        if (index < 0)
        {
            parseInfo.Error($"{enumType.GetName()} has no member called {name}", nameIdentifier.Range);
            return null;
        }

        var member = enumType.EnumMembers[index];
        parseInfo.Script.AddToken(nameIdentifier.Range, SemanticTokenType.EnumMember);
        // A use of the member, for find-references and rename.
        if (member.Link is not null)
            parseInfo.Script.Elements.AddDeclarationCall(member.Link, new DeclarationCall(nameIdentifier.Range, false));

        var values = new List<MemberPatternValue>();
        if (function is not null)
            for (int i = 0; i < function.Parameters.Count; i++)
            {
                var parameter = function.Parameters[i];
                if (i == member.Items.Length)
                {
                    parseInfo.Error(member.Items.Length == 0
                        ? $"{enumType.GetName()}.{name} holds no values"
                        : $"{enumType.GetName()}.{name} holds {ValuesText(member.Items.Length)}: this pattern gives {function.Parameters.Count}", parameter.Expression.Range);
                    break;
                }
                if (parameter.PickyParameter is not null)
                    parseInfo.Error("A pattern's values go by place: leave out the name and ':'", parameter.PickyParameter.Range);

                var itemType = member.Items[i];
                // '_': this place isn't read.
                if (parameter.Expression is Identifier { Token.Text: "_" })
                    values.Add(default);
                // A name: given the value at this place.
                else if (parameter.Expression is Identifier { Token: not null } binding)
                {
                    if (!namesAllowed)
                        parseInfo.Error("An arm with 'or' can't give names: they'd have no value when its other pattern matched. Give each pattern its own arm", binding.Range);
                    var variable = new PatternMatching.PatternBindingVariable(
                        itemType, scope, new PatternMatching.PatternBindingVariableContextHandler(parseInfo, binding), mutable).GetVar();
                    values.Add(new(variable, null, null));
                }
                // Any other value: the value at this place must equal it.
                else
                {
                    var expected = parseInfo.ClearExpectations().GetExpression(scope, parameter.Expression);
                    var expectedType = expected.Type();
                    var equality = itemType.Operations.GetOperation(TypeOperator.Equal, expectedType);
                    equality?.Validate(parseInfo, parameter.Expression.Range, new Properties.ParsedValue(Element.Num(0), itemType), expected);
                    if (equality is null && !(CodeTypeHelpers.IsCompatibleWithAny(itemType) && CodeTypeHelpers.IsCompatibleWithAny(expectedType)))
                        parseInfo.Error($"A {itemType.GetNameOrAny()} can't be compared with a {expectedType.GetNameOrAny()}", parameter.Expression.Range);
                    values.Add(new(null, expected, equality));
                }
            }
        return new MemberPattern(enumType, index, [.. values]);
    }

    /// <summary>The names of a chain of names, Geo.Shape: [Geo, Shape]. Null for anything else.</summary>
    static List<Token>? NameParts(IParseExpression expression) => expression switch
    {
        Identifier { Token: not null } name => [name.Token],
        BinaryOperatorExpression dot when dot.IsDotExpression() && dot.Right is Identifier { Token: not null } right && NameParts(dot.Left) is { } left
            => [.. left, right.Token],
        _ => null
    };

    /// <summary>"1 value", "2 values".</summary>
    static string ValuesText(int count) => count == 1 ? "1 value" : $"{count} values";

    /// <summary>A workshop value with a random part (Random Integer, Random Value In Array…): worked out twice, it can differ.</summary>
    public static bool IsRandom(IWorkshopTree? value) => value switch
    {
        Element element => element.Function.Name.StartsWith("Random") || element.ParameterValues.Any(IsRandom),
        IStructValue structValue => structValue.GetAllValues().Any(IsRandom),
        _ => false
    };
}

/// <summary>A pattern naming an enum member and its values: Circle(radius, _, 5).</summary>
sealed class MemberPattern(EnumType enumType, int memberIndex, MemberPatternValue[] values)
{
    public EnumType EnumType { get; } = enumType;
    /// <summary>The member's place in the enum.</summary>
    public int MemberIndex { get; } = memberIndex;
    public EnumMember Member => EnumType.EnumMembers[MemberIndex];
    /// <summary>The places given, in order.</summary>
    public MemberPatternValue[] Values { get; } = values;
    /// <summary>A place is given a name.</summary>
    public bool HasNames => Values.Any(value => value.Name is not null);
    /// <summary>Names and '_' only: it matches every value of its member.</summary>
    public bool NamesOnly => Values.All(value => value.Expected is null);

    /// <summary>Gives the names their values (in actionSet's index assigner), and returns the test: the member's key
    /// compared, And each value to equal.</summary>
    public IWorkshopTree Compile(ActionSet actionSet, IWorkshopTree value, SwitchOperand operand)
    {
        IWorkshopTree test = Element.Compare(EnumType.KeyOf(value), Operator.Equal, Member.GetKey(actionSet));
        if (Values.Length == 0)
            return test;

        var unfolder = operand.Unfolder(actionSet, EnumType.EnumKind is EnumKind.Parallel);
        for (int i = 0; i < Values.Length; i++)
        {
            var itemType = Member.Items[i];
            var gettable = itemType.GetGettableAssigner(AssigningAttributes.Empty).Unfold(unfolder);
            if (Values[i].Name is Var name)
                actionSet.IndexAssigner.Add(name, gettable);
            else if (Values[i].Expected is IExpression expected)
            {
                var slot = gettable.GetVariable();
                var expectedValue = expected.Parse(actionSet);
                var same = Values[i].Equality?.Resolve(actionSet, new Properties.ParsedValue(slot, itemType), new Properties.ParsedValue(expectedValue, expected.Type()))
                    ?? Element.Compare(slot, Operator.Equal, expectedValue);
                test = Element.And(test, same);
            }
        }
        return test;
    }
}

/// <summary>A place of a member pattern: the name its value is given to, '_' (both null), or a value it must equal.</summary>
readonly record struct MemberPatternValue(Var? Name, IExpression? Expected, ITypeOperation? Equality);

/// <summary>
/// The value a switch is over, as its member patterns read it: the variable it is (so setting a name sets the variable),
/// the variable it was kept in, or the value itself.
/// </summary>
sealed class SwitchOperand(IWorkshopTree value, VariableResolve? variable, IGettable? kept)
{
    public IUnfoldGettable Unfolder(ActionSet actionSet, bool parallel)
    {
        if (kept is not null)
            return parallel ? new ParallelEnumUnfolder((IStructValue)kept, null) : new SingleEnumUnfolder(kept);
        if (variable is not null)
        {
            var elements = variable.ParseElements(actionSet);
            return parallel
                ? new ParallelEnumUnfolder((IStructValue)elements.IndexReference, elements.Target)
                : new SingleEnumUnfolder(elements.AsGettable());
        }
        return parallel ? new ParallelEnumUnfolder((IStructValue)value, null) : new SingleEnumUnfolder(new WorkshopElementReference(value));
    }
}

/// <summary>Passes restricted calls on, and refuses actions: for what a switch works out whichever arm or case is chosen.</summary>
sealed class NoActions(ParseInfo parseInfo, IRestrictedCallHandler? outer, string message) : IRestrictedCallHandler
{
    readonly HashSet<DocRange> _reported = [];

    public void AddRestrictedCall(RestrictedCall restrictedCall)
    {
        outer?.AddRestrictedCall(restrictedCall);
        if (restrictedCall.CallType == RestrictedCallType.Action && _reported.Add(restrictedCall.CallRange.range))
            parseInfo.Error(message, restrictedCall.CallRange.range);
    }
}
