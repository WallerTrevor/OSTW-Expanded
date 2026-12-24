"""Mutation check for patterns and 'when' in switches (#34: Parse/SwitchPatterns.cs, SwitchExpressions.cs, Switch.cs and
the parser's guards): breaks one place of the compiler at a time, builds the tests, runs PatternsTest with the other
switch suites and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_patterns.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- The editor's parts (UiSyntax's guard, the rows, help, picker and "Add missing cases") are left to the browser test,
  test_patterns.py.
- GuardArrow's ',' and ';': they only stop the search early. A guard is read up to its ',' anyway, so an arrow found
  past it is never reached.
- "if (Values.Length == 0) return test;" in Compile: with no places the loop runs no times, and making the unfolder
  adds no actions.
- SwitchOperand's kept branch: the value it is given is the kept variable already, read the same way.
- "Element.False()" for a member the enum doesn't have, and the last arm's Null: both are only reached in code with an
  error.

Survive, and kept:
- "a case's when ends at an arrow": a case's 'when' ends at its ':', before any arrow the scan could find. The scan is
  left out for cases as there is nothing for it to find.
- "GuardArrow: a closing bracket doesn't end it" and "IsLambda: the when's arrow alone is a lambda": only code with an
  error reaches them (an arm without its '=>', or a 'when' without a condition).
- The two "keeps the expectations" (a value to equal, an arm's when): nothing in them depends on what the switch's value
  is expected to be. Kept as #7's patterns clear them too.
- "NoActions: a place is said twice": nothing was found that reports one place twice. Kept from #7.
- "Translate: a named case shares the action set": a case's statements are a block, which has names of its own, and a
  switch statement is never compiled twice into one. Kept as a guard: the arms' is needed (a parameter's default value
  is compiled at each call, CompiledTwice).

The first run (112 mutations) left 30. Four were code that did nothing, now gone: a switch expression kept the variable
it is over and made its names settable (nothing in an expression sets), and the completion range started at the dot
(the name's range is the same but for spaces). Most of the rest got tests: a 'when' inside a 'when', a switch statement
over an enum without values (the jump table still), a qualifier that isn't the enum's name, a misnamed member said once
(the Mistakes test counts every message now), the enum's name linked for rename, a name set over a value that isn't a
variable, a struct's == with actions and a value that can't be compared, random inside a value and inside a struct, the
struct's own == in a value to equal, setting a single enum's name, a restricted value in a 'when', 'true when …',
a case with a value to equal, running on into a case without names, the scope of the case after a named one, a kept
value in a player rule, and a switch expression compiled twice. Namespaces (Geo.Shape.Circle(radius)) came after, with
two mutations of their own; the rerun left the 7 above.
"""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~PatternsTest|FullyQualifiedName~SwitchesTest|FullyQualifiedName~OperatorsTest|FullyQualifiedName~TuplesTest'

P = 'Compiler/Parse/Parser.cs'
SP = 'Parse/SwitchPatterns.cs'
SE = 'Parse/SwitchExpressions.cs'
SW = 'Parse/Switch.cs'

NO_GUARD = '((Token)null, (IParseExpression)null)'
EQUAL_TEXT = 'parseInfo.Error($"A {itemType.GetNameOrAny()} can\'t be compared with a {expectedType.GetNameOrAny()}", parameter.Expression.Range);'
TAKES_NAMES = 'section.Cases.Any(element => element.Member?.HasNames == true) ? actionSet.ContainVariableAssigner() : actionSet'
KEEP_IF = 'if (_variable == null && (paths.Any(section => section.Cases.Any(element => element.Member?.HasNames == true)) || SwitchPatterns.IsRandom(expression)))'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Reading them.
    ("'_ when' is not a discard", P, 'if (IsWord("_") && (Is(TokenType.Arrow, 1) || IsWord("when", 1)))', 'if (IsWord("_") && Is(TokenType.Arrow, 1))'),
    ('arms have no when', P, 'var (when, guard) = ParseOptionalGuard(true);', f'var (when, guard) = {NO_GUARD};'),
    ('cases have no when', P, 'var (when, guard) = ParseOptionalGuard(false);', f'var (when, guard) = {NO_GUARD};'),
    ("an arm's when doesn't end at its arrow", P, '_guardArrow = endsAtArrow ? GuardArrow() : -1;', '_guardArrow = -1;'),
    ("a case's when ends at an arrow", P, '_guardArrow = endsAtArrow ? GuardArrow() : -1;', '_guardArrow = GuardArrow();'),
    ("the outer when's arrow isn't put back", P, '            _guardArrow = outerArrow;\n', ''),
    ("GuardArrow: an arrow in brackets counts", P, 'case TokenType.Arrow when depth == 0:', 'case TokenType.Arrow:'),
    ("GuardArrow: a closing bracket doesn't end it", P, '                        if (depth == 0)\n                            return -1;\n                        depth--;', '                        depth--;'),
    ("IsLambda: the when's arrow alone is a lambda", P, '(Is(TokenType.Arrow) && Token != _guardArrow)', 'Is(TokenType.Arrow)'),
    ("IsLambdaArrow: the when's arrow is a lambda's", P, 'bool IsLambdaArrow() => Token != _guardArrow && ParseExpected(TokenType.Arrow);', 'bool IsLambdaArrow() => ParseExpected(TokenType.Arrow);'),

    # Which switches have member patterns.
    ('ValuesEnumOf: every enum has values', SP, 'type is EnumType { EnumKind: not EnumKind.NoInnerValues } enumType ? enumType : null;', 'type is EnumType enumType ? enumType : null;'),
    ('ValuesEnumOf: no enum has values', SP, 'type is EnumType { EnumKind: not EnumKind.NoInnerValues } enumType ? enumType : null;', 'null;'),
    ('EnumOf: enums with values too', SE, 'type is EnumType { EnumKind: EnumKind.NoInnerValues } enumType ? enumType : null;', 'type as EnumType;'),
    ('CoveredEnumOf: only enums without values', SE, 'public static EnumType? CoveredEnumOf(CodeType? type) => type as EnumType;',
     'public static EnumType? CoveredEnumOf(CodeType? type) => EnumOf(type);'),

    # Member: what a pattern names.
    ('Member: any qualifier is the enum', SP, ' || parts[^1].Text != enumType.Name)\n                return null;', ')\n                return null;'),
    ('Member: a qualified pattern is a value', SP, ' || parts[^1].Text != enumType.Name)\n                return null;', ' || true)\n                return null;'),
    ("Member: a namespace before the enum's name isn't read", SP,
     '        BinaryOperatorExpression dot when dot.IsDotExpression() && dot.Right is Identifier { Token: not null } right && NameParts(dot.Left) is { } left\n            => [.. left, right.Token],\n', ''),
    ("Member: the enum's namespace isn't looked up", SP, ' { Qualifier = parts.GetRange(0, parts.Count - 1) }', ''),
    ("Member: a call's target isn't the name", SP, '(function is null ? memberPart : function.Target) is not Identifier', '(function is null ? memberPart : memberPart) is not Identifier'),
    ("Member: a name alone that isn't a member is one", SP, '        if (index < 0 && qualifier is null && function is null)\n            return null;\n', ''),
    ('Member: a call that is not a member is a value', SP, 'if (index < 0 && qualifier is null && function is null)', 'if (index < 0 && qualifier is null)'),
    ('Member: no error for a member it lacks', SP, '            parseInfo.Error($"{enumType.GetName()} has no member called {name}", nameIdentifier.Range);\n', ''),
    ('Member: named is not said', SP, '        named = true;\n', ''),
    ("Member: the enum's name isn't looked up", SP, '        if (qualifier is not null)\n            TypeFromContext', '        if (false)\n            TypeFromContext'),
    ('Member: no completion', SP, '        parseInfo.Script.AddCompletionRange(', '        if (false) parseInfo.Script.AddCompletionRange('),
    ('Member: no enum member token', SP, '        parseInfo.Script.AddToken(nameIdentifier.Range, SemanticTokenType.EnumMember);\n', ''),
    ('Member: no rename link', SP, '        if (member.Link is not null)\n            parseInfo.Script', '        if (false)\n            parseInfo.Script'),

    # Member: its places.
    ('Member: too many places is no error', SP, '                    parseInfo.Error(member.Items.Length == 0\n', '                    if (false) parseInfo.Error(member.Items.Length == 0\n'),
    ("Member: 'holds no values' is not said", SP, 'parseInfo.Error(member.Items.Length == 0\n', 'parseInfo.Error(false\n'),
    ("ValuesText: '1 values'", SP, 'count == 1 ? "1 value" : $"{count} values"', '$"{count} values"'),
    ("Member: a place's name and ':' is no error", SP, '                if (parameter.PickyParameter is not null)\n                    parseInfo.Error(', '                if (false)\n                    parseInfo.Error('),
    ("Member: '_' is a name", SP, 'parameter.Expression is Identifier { Token.Text: "_" }', 'parameter.Expression is Identifier { Token.Text: "__" }'),
    ("Member: names after 'or' are no error", SP, '                    if (!namesAllowed)\n', '                    if (false)\n'),
    ('Member: names can never be set', SP, 'new PatternMatching.PatternBindingVariableContextHandler(parseInfo, binding), mutable).GetVar();',
     'new PatternMatching.PatternBindingVariableContextHandler(parseInfo, binding), false).GetVar();'),
    ('Member: names can always be set', SP, 'new PatternMatching.PatternBindingVariableContextHandler(parseInfo, binding), mutable).GetVar();',
     'new PatternMatching.PatternBindingVariableContextHandler(parseInfo, binding), true).GetVar();'),
    ('Member: a name is a value to equal', SP, '                else if (parameter.Expression is Identifier { Token: not null } binding)\n',
     '                else if (parameter.Expression is Identifier { Token: not null } binding && false)\n'),
    ('Member: a value to equal keeps the expectations', SP, 'var expected = parseInfo.ClearExpectations().GetExpression(scope, parameter.Expression);',
     'var expected = parseInfo.GetExpression(scope, parameter.Expression);'),
    ("Member: a value to equal's == is not checked", SP,
     '                    equality?.Validate(parseInfo, parameter.Expression.Range, new Properties.ParsedValue(Element.Num(0), itemType), expected);\n', ''),
    ("Member: a value that can't be compared is no error", SP, EQUAL_TEXT, '{ }'),
    ('IsRandom: never', SP, 'element.Function.Name.StartsWith("Random") || element.ParameterValues.Any(IsRandom)', 'false'),
    ("IsRandom: a random value inside isn't looked for", SP, 'element.Function.Name.StartsWith("Random") || element.ParameterValues.Any(IsRandom)', 'element.Function.Name.StartsWith("Random")'),
    ("IsRandom: a struct's values aren't looked in", SP, '        IStructValue structValue => structValue.GetAllValues().Any(IsRandom),\n', ''),
    ('HasNames: never', SP, 'public bool HasNames => Values.Any(value => value.Name is not null);', 'public bool HasNames => false;'),
    ('NamesOnly: always', SP, 'public bool NamesOnly => Values.All(value => value.Expected is null);', 'public bool NamesOnly => true;'),

    # Compile.
    ("Compile: the member's key isn't compared", SP, 'IWorkshopTree test = Element.Compare(EnumType.KeyOf(value), Operator.Equal, Member.GetKey(actionSet));', 'IWorkshopTree test = Element.True();'),
    ('Compile: every enum is a struct', SP, 'operand.Unfolder(actionSet, EnumType.EnumKind is EnumKind.Parallel)', 'operand.Unfolder(actionSet, true)'),
    ('Compile: a name is not given its value', SP, '                actionSet.IndexAssigner.Add(name, gettable);\n', '                { }\n'),
    ('Compile: values to equal are not tested', SP, '                test = Element.And(test, same);\n', ''),
    ('Compile: a value to equal is Or', SP, '                test = Element.And(test, same);\n', '                test = Element.Or(test, same);\n'),
    ("Compile: the type's == is not used", SP, 'var same = Values[i].Equality?.Resolve(', 'var same = ((ITypeOperation?)null)?.Resolve('),
    ("Compile: a place that isn't read takes no value", SP,
     '            var gettable = itemType.GetGettableAssigner(AssigningAttributes.Empty).Unfold(unfolder);\n',
     '            if (Values[i].Name is null && Values[i].Expected is null) continue;\n            var gettable = itemType.GetGettableAssigner(AssigningAttributes.Empty).Unfold(unfolder);\n'),
    ("Unfolder: the variable isn't read", SP, '        if (variable is not null)\n        {', '        if (false)\n        {'),
    ('NoActions: actions are allowed', SP, 'if (restrictedCall.CallType == RestrictedCallType.Action && _reported.Add(restrictedCall.CallRange.range))', 'if (false)'),
    ("NoActions: the outer handler isn't told", SP, '        outer?.AddRestrictedCall(restrictedCall);\n', ''),
    ('NoActions: a place is said twice', SP, '&& _reported.Add(restrictedCall.CallRange.range))', ')'),

    # Which members are handled.
    ("Tracker: a member handled twice isn't said", SE, '            if (_handled.Contains(member))\n                return false;\n', ''),
    ('Tracker: a member handled in part is handled', SE, '(all ? _handled : _some).Add(member);', '_handled.Add(member);'),
    ('Tracker: a member handled in part is handled already', SE, 'if (_handled.Contains(member))', 'if (_handled.Contains(member) || _some.Contains(member))'),
    ('Problem: the old message is never used', SE, '            if (some.Length == 0)\n                return missing', '            if (false)\n                return missing'),
    ('Problem: none are handled in part', SE, 'var some = Names(index => !_handled.Contains(index) && _some.Contains(index));', 'var some = Names(index => false);'),
    ('Problem: handled in part, as missing', SE, 'var missing = Names(index => !_handled.Contains(index) && !_some.Contains(index));', 'var missing = Names(index => !_handled.Contains(index));'),
    ('Problem: all handled, some in part, is fine', SE, '? $"This switch doesn\'t handle every {List(some)}: {why}. Add {add} without them, or {other}"', '? null'),

    # Switch expressions.
    ("an arm's names are in the switch's scope", SE, 'var armScope = valuesEnum is null ? scope : scope.Child();', 'var armScope = scope;'),
    ("names after 'or' are in the arm's scope", SE, 'i == 0 || valuesEnum is null ? armScope : scope.Child()', 'armScope'),
    ("names are allowed after 'or'", SE, 'valuesEnum, armContext.Patterns.Count == 1)', 'valuesEnum, true)'),
    ("an arm's when can run actions", SE, 'var guard = armContext.Guard is null ? null : armParseInfo.ClearExpectations()', 'var guard = armContext.Guard is null ? null : parseInfo.ClearExpectations()'),
    ("an arm's when keeps the expectations", SE, ': armParseInfo.ClearExpectations().GetExpression(armScope, armContext.Guard);', ': armParseInfo.GetExpression(armScope, armContext.Guard);'),
    ("an arm's when can't read its names", SE, 'GetExpression(armScope, armContext.Guard);', 'GetExpression(scope, armContext.Guard);'),
    ('an arm with when handles every value', SE, 'coverage.Add(patterns[i].MemberIndex, guard is null && patterns[i].Member?.NamesOnly != false)',
     'coverage.Add(patterns[i].MemberIndex, patterns[i].Member?.NamesOnly != false)'),
    ('an arm with a value to equal handles every value', SE, 'coverage.Add(patterns[i].MemberIndex, guard is null && patterns[i].Member?.NamesOnly != false)',
     'coverage.Add(patterns[i].MemberIndex, guard is null)'),
    ("'_ when' is a catch-all for 'never chosen'", SE, '            if (armContext.Discard is not null && guard is null)\n', '            if (armContext.Discard is not null)\n'),
    ("CatchAll: '_ when' is one", SE, 'public bool CatchAll => Discard && Guard is null;', 'public bool CatchAll => Discard;'),
    ('a true-or-false switch counts arms with when', SE, '_arms.Where(arm => arm.Guard is null).SelectMany(arm => arm.Patterns)', '_arms.SelectMany(arm => arm.Patterns)'),
    ('GetPattern: a member pattern is about no member', SE, 'return new(null, null, member, member.MemberIndex);', 'return new(null, null, member, -1);'),
    ('GetPattern: a misnamed member is read as a value', SE, '            if (named)\n                return new(null, null, null, -1);\n', ''),
    ('Parse: arms with names share the action set', SE, 'arm.HasNames ? actionSet.ContainVariableAssigner() : actionSet', 'actionSet'),
    ("Parse: tests aren't worked out before results", SE, 'arm.HasNames ? Matches(armSets[i], value, operand, arm) : null', '(IWorkshopTree)null'),
    ('Lookup: with when', SE, ' || _arms.Any(arm => arm.Guard is not null))', ')'),
    ('Matches: when is left out', SE, '        if (arm.Guard is null)\n            return any', '        if (true)\n            return any'),
    ('Matches: when is Or', SE, 'return any is null ? guard : Element.And(any, guard);', 'return any is null ? guard : Element.Or(any, guard);'),
    ("Matches: '_ when' is always chosen", SE, 'return any is null ? guard : Element.And(any, guard);', 'return any is null ? Element.True() : Element.And(any, guard);'),
    ('Matches: a pattern after or replaces the one before', SE, 'any = any is null ? test : Element.Or(any, test);', 'any = test;'),

    # Switch statements.
    ("_tests: member patterns don't make tests", SW, '(element.Member != null || element.Guard != null)', '(element.Guard != null)'),
    ("_tests: when doesn't make tests", SW, '(element.Member != null || element.Guard != null)', '(element.Member != null)'),
    ("a statement's variable isn't found", SW, '_variable = PatternMatching.GetPatternOperand(parseInfo, Expression).LinkedVariable;', '_variable = null;'),
    ("a statement's names can't be set", SW, '_mutable = _variable != null && _variable.SetVariable.Calling.Attributes.CanBeSet;', '_mutable = false;'),
    ('a case with when handles every value', SW, 'coverage.Add(element.MemberIndex, element.Guard == null && element.Member?.NamesOnly != false);',
     'coverage.Add(element.MemberIndex, element.Member?.NamesOnly != false);'),
    ('a case with a value to equal handles every value', SW, 'coverage.Add(element.MemberIndex, element.Guard == null && element.Member?.NamesOnly != false);',
     'coverage.Add(element.MemberIndex, element.Guard == null);'),
    ('running on into a case is not said', SW, 'for (int i = 1; i < paths.Length; i++)', 'for (int i = paths.Length; i < paths.Length; i++)'),
    ('running on into any case is said', SW, 'paths[i].Cases.FirstOrDefault(element => element.Member?.HasNames == true)', 'paths[i].Cases.FirstOrDefault()'),
    ("EndsAway: return and continue don't end a case", SW, 'is BreakAction or ReturnAction or ContinueAction;', 'is BreakAction;'),
    ("a named case after another label isn't said", SW, '                        if (labels > 1)\n', '                        if (false)\n'),
    ("a case after a named case isn't said", SW, '                    else if (labelNames)\n', '                    else if (false)\n'),
    ("a default after a named case isn't said", SW, '                    if (labelNames)\n                        parseInfo.Error("This default', '                    if (false)\n                        parseInfo.Error("This default'),
    ("labels aren't counted afresh", SW, '                    if (!afterLabel)\n                    {\n                        labels = 0;', '                    if (false)\n                    {\n                        labels = 0;'),
    ("the statements' scope isn't put back", SW, '                        labelNames = false;\n                        statementScope = scope;\n', '                        labelNames = false;\n'),
    ("a named case's statements can't read its names", SW, '                        statementScope = caseScope;\n', ''),
    ("a case's names are in the switch's scope", SW, '                caseScope = scope.Child();\n', ''),
    ("a case's value of a struct is no error", SW, 'if (value != null && (Expression.Type().Attributes.IsStruct || value.Type().Attributes.IsStruct))', 'if (false)'),
    ("a case's when can run actions", SW, 'guardParseInfo.GetExpression(caseScope, switchCase.Guard)', 'parseInfo.GetExpression(caseScope, switchCase.Guard)'),
    ("a case's when can't read its names", SW, 'guardParseInfo.GetExpression(caseScope, switchCase.Guard)', 'guardParseInfo.GetExpression(scope, switchCase.Guard)'),
    ("Translate: a random value isn't kept", SW, KEEP_IF, KEEP_IF.replace(' || SwitchPatterns.IsRandom(expression)', '')),
    ("Translate: a value names read isn't kept", SW, KEEP_IF, KEEP_IF.replace('paths.Any(section => section.Cases.Any(element => element.Member?.HasNames == true)) || ', '')),
    ('Translate: a variable is kept too', SW, KEEP_IF, KEEP_IF.replace('_variable == null && ', '')),
    ("Translate: the tests don't read the kept value", SW, '                expression = kept.GetVariable();\n', ''),
    ("Translate: the kept value isn't set", SW, '                kept.Set(actionSet, expression);\n', ''),
    ("Translate: the kept value is the game's", SW, 'new AssigningAttributes("switchValue", actionSet.IsGlobal, false)', 'new AssigningAttributes("switchValue", true, false)'),
    ('Translate: a named case shares the action set', SW, TAKES_NAMES, 'actionSet'),
    ('Translate: the cases are found by the value', SW, 'switchBuilder.Finish(Element.True());', 'switchBuilder.Finish((Element)expression);'),
    ("Test: a case's when is left out", SW, 'return switchCase.Guard == null ? test : Element.And(test, switchCase.Guard.Parse(actionSet));', 'return test;'),
    ("Test: a case's value isn't compared", SW, ': switchCase.Condition != null ? Element.Compare(value, Operator.Equal, switchCase.Condition.Parse(actionSet))',
     ': switchCase.Condition != null ? Element.True()'),
]


def run(command, cwd):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True)


def places(number):
    entry = MUTATIONS[number - 1]
    return entry[2] if len(entry) == 3 else [(entry[2], entry[3])]


def mutated(number):
    """The file's path, its bytes, and its text with the mutation made (None when a place is not there once), and the
    counts of each place."""
    label, relative = MUTATIONS[number - 1][:2]
    path = SRC / relative
    original = path.read_bytes()
    text = original.decode()
    # The files may be CRLF: match either.
    crlf = '\r\n' in text
    counts = []
    for old, new in places(number):
        old_text, new_text = (old.replace('\n', '\r\n'), new.replace('\n', '\r\n')) if crlf else (old, new)
        counts.append(text.count(old_text))
        text = text.replace(old_text, new_text)
    return path, original, (text if all(count == 1 for count in counts) else None), counts


def main():
    args = [arg for arg in sys.argv[1:] if arg != '--check']
    chosen = [int(arg) for arg in args] or range(1, len(MUTATIONS) + 1)
    if '--check' in sys.argv:
        for number in chosen:
            counts = mutated(number)[3]
            if any(count != 1 for count in counts):
                print(f'{number:3} {MUTATIONS[number - 1][0]}: the place is there {counts} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    for number in chosen:
        label = MUTATIONS[number - 1][0]
        path, original, text, counts = mutated(number)
        if text is None:
            print(f'{number:3} {label}: the place is not there once ({counts})', flush=True)
            survived.append(number)
            continue
        try:
            path.write_bytes(text.encode())
            build = run(['dotnet', 'build'], TESTS)
            if build.returncode != 0:
                print(f'{number:3} {label}: KILLED (does not build)', flush=True)
                continue
            test = run(['timeout', '600', 'dotnet', 'test', '--no-build', '--filter', FILTER], TESTS)
            failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith('Failed ')]
            if test.returncode != 0:
                print(f'{number:3} {label}: KILLED by {len(failed)}: {"; ".join(failed)[:300]}', flush=True)
            else:
                print(f'{number:3} {label}: SURVIVED', flush=True)
                survived.append(number)
        finally:
            path.write_bytes(original)
    print('survived:', survived or 'none', flush=True)
    run(['dotnet', 'build'], TESTS)


if __name__ == '__main__':
    main()
