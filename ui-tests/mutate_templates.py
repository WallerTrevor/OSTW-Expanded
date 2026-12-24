"""Mutation check for rule templates (#26: for … in [list], Parse/RuleTemplates.cs): breaks one place of the compiler
at a time, builds the tests, runs TemplatesTest, ObjectRulesTest and the recursion tests, and reports whether the
tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_templates.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- ReadSettings's "if (!_resolved) return;" and the callback's "if (_settings is { } settings) ReadSettings(settings)":
  a macro's value is ready before rules are read (StagedInitiation runs first), so the list is always resolved first.
- "A rule's Player can't be … yet": every hero of the workshop's data has a Player filter in this compiler.
The editor's parts (UiSyntax's and UiCompile's exports, the MADE FOR EACH card, For each…, the Team and Player
drop-downs and the picker's entries) are left to the browser test, test_templates.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~TemplatesTest|FullyQualifiedName~ObjectRulesTest|FullyQualifiedName~RecursionTest'

R = 'Parse/RuleTemplates.cs'
A = 'Parse/RuleAction.cs'
T = 'Parse/TranslateRule.cs'
L = 'Parse/Translate.cs'
C = 'Parse/CodeLens.cs'
P = 'Compiler/Parse/Parser.cs'
O = 'Parse/ObjectRules.cs'
N = 'Parse/Types/Semantics/CreateObjectAction.cs'
V = 'Parse/Variables/User/Var.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # The list.
    ('the list may run actions', R, '''            if (restrictedCall.CallType == RestrictedCallType.Action)
                restrictedCall.AddDiagnostic(parseInfo.Script.Diagnostics);
            else
                callInfo?.AddRestrictedCall(restrictedCall);''', '''            if (restrictedCall.CallType != RestrictedCallType.Action)
                callInfo?.AddRestrictedCall(restrictedCall);'''),
    ("the list's restricted values aren't checked against the event", R, '''            else
                callInfo?.AddRestrictedCall(restrictedCall);''', '''            else { }'''),
    ('a list that is no array has no error', R,
     'else if (listType is not null && !CodeTypeHelpers.IsUnknown(listType) && !MissingVariable.Is(_list))\n            parseInfo.Error($"A rule template makes',
     'else if (false)\n            parseInfo.Error($"A rule template makes'),
    ("the names aren't typed from the list", R, '            valueType = ofType;', '            valueType = null;'),
    ('a list not written out has no error', R, 'else if (written is not null && !MissingVariable.Is(_list) && listType is ArrayType)', 'else if (false)'),
    ('an empty list has no warning', R, 'if (array.Values.Length == 0)', 'if (false)'),
    ("a macro's value's problem is shown where the macro is", R, 'here ? array.ValueRanges[i] : syntax.List.Range', 'array.ValueRanges[i]'),
    ("the macro isn't named", R, '''                if (!here)
                    Macro = MacroName(_list);''', ''),
    ("a class's static macro isn't named", R, 'ExpressionTree tree => MacroName(tree.Result),', 'ExpressionTree tree => null,'),
    ("dots aren't followed", R, 'case ExpressionTree tree when depth < 32:', 'case ExpressionTree tree when false:'),
    ("macros aren't followed", R, 'case CallVariableAction { Calling: VariableInstance { Var: { IsMacro: true } macro } } when depth < 32:',
     'case CallVariableAction { Calling: VariableInstance { Var: { IsMacro: true } macro } } when false:'),
    ('a macro that is its own value is followed forever', R,
     [('case ExpressionTree tree when depth < 32:', 'case ExpressionTree tree when depth < 1000000:'),
      ('case CallVariableAction { Calling: VariableInstance { Var: { IsMacro: true } macro } } when depth < 32:',
       'case CallVariableAction { Calling: VariableInstance { Var: { IsMacro: true } macro } } when depth < 1000000:')]),

    # The names, and the rule's name.
    ('an unknown {name} has no warning', R, '''                else
                    parseInfo.Warning($"{placeholder.Value} isn't one''', '''                else if (false)
                    parseInfo.Warning($"{placeholder.Value} isn't one'''),
    ('a nested name is no setting', R, 'element.Nested is not null ? NamesOf(element.Nested) :', 'element.Nested is not null ? Enumerable.Empty<string>() :'),
    ("a pattern's names aren't given their values", R, '            _pattern.AddForeachValues(actionSet, value);', '            { }'),
    ("a record's values aren't read", R,
     '            CreateObjectAction creation when creation.Type() is DefinedStructInstance { Provider.IsRecord: true } => creation.Arguments,\n', ''),
    ('a tuple with fewer values is read anyway', R, 'var part = values is not null && values.Length == pattern.Elements.Count ? values[i] : null;',
     'var part = values is not null ? values[i] : null;'),
    ("a workshop enum member gives its code name", R, 'CallVariableAction { Calling: EnumValuePair pair } => pair.Member.Name,',
     'CallVariableAction { Calling: EnumValuePair pair } => pair.Member.CodeName(),'),
    ("a project enum member gives no words", R, '        CallVariableAction call when call.Type() is EnumType => call.Calling.Name,\n', ''),
    ('a number gives whole words', R, 'NumberAction number => number.Value.ToString(CultureInfo.InvariantCulture),',
     'NumberAction number => ((int)number.Value).ToString(CultureInfo.InvariantCulture),'),
    ('a text gives no words', R, '        StringAction { FormatParameters.Length: 0 } text => text.Value,\n', ''),
    ('true and false give no words', R, '        BoolAction boolean => boolean.Value ? "True" : "False",\n', ''),
    ("a value's place counts from 0", R, '?? entry.Position.ToString(CultureInfo.InvariantCulture);', '?? (entry.Position - 1).ToString(CultureInfo.InvariantCulture);'),
    ("a name without {…} doesn't get the first value's words", R, ': _ruleName + " " + WordsOf(0);', ': _ruleName;'),
    ('an empty name gets a space first', R, 'return _ruleName.Length == 0 ? WordsOf(0) : _ruleName + " " + WordsOf(0);', 'return _ruleName + " " + WordsOf(0);'),
    ('an unknown {name} is taken out', R, 'return index < 0 ? placeholder.Value : WordsOf(index);', 'return index < 0 ? "" : WordsOf(index);'),

    # Team.team and Player.slot.
    ('any member is a team', R, 'if (member?.Enum.Name == "Team")', 'if (member is not null)'),
    ('a value that is no team has no error', R,
     '                else\n                    _parseInfo.Error($"Team.{teamName} gives each rule', '                else if (false)\n                    _parseInfo.Error($"Team.{teamName} gives each rule'),
    ('a slot one past its number', R, '"Slot" + number.Value.ToString(CultureInfo.InvariantCulture)', '"Slot" + (number.Value + 1).ToString(CultureInfo.InvariantCulture)'),
    ("a hero is read by its name, not its code's (Soldier: 76)", R, '? member.CodeName() :', '? member.Name :'),
    ("a hero isn't a player filter", R, 'string? code = member?.Enum.Name == "Hero" ? member.CodeName() :', 'string? code = member?.Enum.Name == "Hero" ? null :'),
    ('a value that is no player has no error', R,
     '                else\n                    _parseInfo.Error($"Player.{playerName} gives each rule', '                else if (false)\n                    _parseInfo.Error($"Player.{playerName} gives each rule'),

    # The rule (RuleAction).
    ("the settings don't know the names", A, 'GetRuleSettings(parseInfo, scope, ruleContext, RuleTemplate.NamesOf(ruleContext.Template));',
     'GetRuleSettings(parseInfo, scope, ruleContext, null);'),
    ("the conditions and actions don't see the names", A, '                scope = Template.Scope;\n', ''),
    ("each rule's Team and Player aren't read", A, '            Template?.ReadSettings(_settings);\n', ''),
    ('Team.team is an invalid team', A, '''                            if (templateNames?.Contains(name) == true)
                                teamFromName = setting;''', '''                            if (false)
                                teamFromName = setting;'''),
    ('Player.slot is an invalid player', A, '''                            if (templateNames?.Contains(name) == true)
                                playerFromName = setting;''', '''                            if (false)
                                playerFromName = setting;'''),
    ("Team.team doesn't make player rules", A, "(Team != Team.All || teamFromName is not null))))", '(Team != Team.All))))'),
    ("Player.slot doesn't make player rules", A, '(Player != PlayerSelector.All || playerFromName is not null)) ||', '(Player != PlayerSelector.All)) ||'),
    ('Team.team in a global rule has no error', A, 'if (Team != Team.All || teamFromName is not null)', 'if (Team != Team.All)'),
    ('Player.slot in a global rule has no error', A, 'if (Player != PlayerSelector.All || playerFromName is not null)', 'if (Player != PlayerSelector.All)'),

    # Each rule made (TranslateRule, Translate).
    ("each rule has the template's name", T, 'Name = entry?.Name ?? ruleAction.Name;', 'Name = ruleAction.Name;'),
    ("each rule has the template's team", T, 'Team = entry?.Team ?? ruleAction.Team;', 'Team = ruleAction.Team;'),
    ("each rule has the template's player", T, 'Player = entry?.Player ?? ruleAction.Player;', 'Player = ruleAction.Player;'),
    ("the names are bound for every rule", T, '                ActionSet = ActionSet.ContainVariableAssigner();\n', ''),
    ('only the first value makes a rule', L, 'ostwRule.Template is null ? [null] : ostwRule.Template.Entries)',
     'ostwRule.Template is null ? [null] : ostwRule.Template.Entries.Take(1))'),
    ("the code lens doesn't count the rules", L, 'ostwRule.ElementCountLens?.RulesParsed(made, ostwRule.Template is not null);',
     'ostwRule.ElementCountLens?.RulesParsed(made, false);'),
    ('the code lens counts the last rule\'s elements', C, 'elementCount = rules.Sum(rule => rule.ElementCount());', 'elementCount = rules.Last().ElementCount();'),
    ("the code lens counts the first rule's actions", C, 'actionCount = rules.Sum(rule => rule.Actions.Length);', 'actionCount = rules[0].Actions.Length;'),
    ('one rule is "1 rules"', C, '(ruleCount == 1 ? " rule, " : " rules, ")', '" rules, "'),

    # Reading the head, and where a template can't go.
    ('for name in [...] is no template', P, '(Is(TokenType.Parentheses_Open, 1) || (Is(TokenType.Identifier, 1) && Is(TokenType.In, 2)))',
     'Is(TokenType.Parentheses_Open, 1)'),
    ('a template in a class has no error', O, 'if (context.Template is not null)\n            parseInfo.Error(RuleTemplate.InClass',
     'if (false)\n            parseInfo.Error(RuleTemplate.InClass'),

    # new for a class's object (CreateObjectAction, Var).
    ('new in a condition has no error', N, 'if (CreatingObjectOf is ClassType)\n                parseInfo.RestrictedCallHandler',
     'if (false)\n                parseInfo.RestrictedCallHandler'),
    ("new isn't marked as making an object", N, ' { MakesObject = true });', ');'),
    ('a starting value can\'t make an object', V, 'if (!call.MakesObject && (VariableType == VariableType.Global ||', 'if ((VariableType == VariableType.Global ||'),
    # {name} in the rule's name is a use of the name.
    ("{name} in the rule's name isn't a use of it", R, 'named.GetDefaultInstance(null).Call(parseInfo, use);', '{ }'),
    ('the use is the whole {name}, braces too', R, 'if (InName(nameRange, placeholder.Groups[1]) is DocRange use)', 'if (InName(nameRange, placeholder) is DocRange use)'),
    ("an unknown {name}'s warning is on the whole name", R, 'InName(nameRange, placeholder) ?? nameRange);', 'nameRange);'),
    ("the name's text is counted from its quote", R, 'int start = nameRange.Start.Character + 1 + part.Index;', 'int start = nameRange.Start.Character + part.Index;'),
    ("a taken-apart name's hover doesn't say what it is", R, 'inForeach: true, NameDocumentation());', 'inForeach: true);'),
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
                print(f'{number:2} {MUTATIONS[number - 1][0]}: the place is there {counts} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    for number in chosen:
        label = MUTATIONS[number - 1][0]
        path, original, text, counts = mutated(number)
        if text is None:
            print(f'{number:2} {label}: the place is not there once ({counts})', flush=True)
            survived.append(number)
            continue
        try:
            path.write_bytes(text.encode())
            build = run(['dotnet', 'build'], TESTS)
            if build.returncode != 0:
                print(f'{number:2} {label}: KILLED (does not build)', flush=True)
                continue
            test = run(['dotnet', 'test', '--no-build', '--filter', FILTER], TESTS)
            failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith('Failed ')]
            if test.returncode != 0:
                print(f'{number:2} {label}: KILLED by {len(failed)}: {"; ".join(failed)[:300]}', flush=True)
            else:
                print(f'{number:2} {label}: SURVIVED', flush=True)
                survived.append(number)
        finally:
            path.write_bytes(original)
    print('survived:', survived or 'none', flush=True)
    run(['dotnet', 'build'], TESTS)


if __name__ == '__main__':
    main()
