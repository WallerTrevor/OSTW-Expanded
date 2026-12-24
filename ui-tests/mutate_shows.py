"""Mutation check for shows (#23: declarative HUD and effects, Parse/Shows.cs): breaks one place of the compiler at a
time, builds the tests, runs ShowsTest and RuleTest and reports whether the tests caught it. The files are put back after
each, and at the end.
Usage: python3 mutate_shows.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- The semantic tokens and the hover of the words show, each and player and of a show's name (colors and tooltips in VS
  Code): Lifetime and GetLabel are the hover's text.
- "Extension: null" in the check for a create action: a workshop action is never an extension call, so it only says so.
The language server's parts (go to definition) are left to VS Code, and the editor's (UiSyntax's export of shows,
UiCompile's list of them, the outline, page, dialogs and picker) to the browser test, test_shows.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~ShowsTest|FullyQualifiedName~Tests.RuleTest'

P = 'Compiler/Parse/Parser.cs'
S = 'Parse/Shows.cs'
T = 'Parse/Translate.cs'
V = 'Parse/Variables/Semantics/SetVariable.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Reading a show.
    ('show at the top of a file is not read', P, '                    else if (IsShow())\n                        context.RootItems.Add(new(ParseShow()));\n', ''),
    ("'show Name for ...' is not a show", P, '(Is(TokenType.For, start + 2) || Is(TokenType.While, start + 2) ||', '(Is(TokenType.While, start + 2) ||'),
    ("'show Name while ...' is not a show", P, '(Is(TokenType.For, start + 2) || Is(TokenType.While, start + 2) ||', '(Is(TokenType.For, start + 2) ||'),
    ("'show Name { get' is a show", P, ' && !IsWord("get", start + 3)', ''),
    ("'show Name { set' is a show", P, ' && !IsWord("set", start + 3)', ''),
    ("'show Name { private set' is a show", P,
     '                  !Is(TokenType.Public, start + 3) && !Is(TokenType.Protected, start + 3) && !Is(TokenType.Private, start + 3) &&\n', ''),
    ("'show name {\"target\"}' is a show", P, ' &&\n                  !Is(TokenType.String, start + 3)));', '));'),
    ("'for' reads no 'each'", P, '                if (IsWord("each")) eachToken = Consume();\n', ''),
    ("'for each' without 'player' is fine", P, 'if (eachToken is null || playerToken is null)', 'if (eachToken is null)'),
    ("'for' without 'each player' says nothing", P,
     '                    AddError(IParserError.New(CurrentOrLast.Range, "Write \'for each player\', or nothing for one for the game"));\n', '                    { }\n'),
    ("'while' reads no condition", P,
     'if (ParseOptional(TokenType.While, out whileToken))\n            {\n                ParseExpected(TokenType.Parentheses_Open);\n                condition = GetContainExpression();\n',
     'if (ParseOptional(TokenType.While, out whileToken))\n            {\n                ParseExpected(TokenType.Parentheses_Open);\n'),
    ('a show in a class is not an error', P,
     '                    AddError(IParserError.New(Lexer.ScanTokenAt(Token + MetaCommentLength()).Range, "Shows go at the top of a file, outside classes and structs"));\n', ''),

    # Checking a show.
    ('a condition may run actions', S, 'parseInfo.Error(Shows.ConditionActions, restrictedCall.CallRange.range);', 'CallInfo.AddRestrictedCall(restrictedCall);'),
    ("the condition's restricted values are not checked", S, '                else\n                    CallInfo.AddRestrictedCall(restrictedCall);\n', ''),
    ('a constant condition is allowed', S,
     '            if (!CodeTypeHelpers.IsCompatibleWithAny(Condition.Type()))\n                parseInfo.Error("The value of a condition cannot be a constant or parallel value", Context.Condition.Range);\n', ''),
    ('any statement goes in a show', S, '                else\n                    parseInfo.Error(Shows.OnlyCreates, Context.Block.Statements[i].Range);\n', ''),
    ("a create action is not kept", S, '                    Creates.Add(new(call, element.WorkshopFunction.Name, create.Suffix, create.Kind));\n', ''),
    ('the Joiners warning is not given', S, '                        Shows.CheckJoiners(parseInfo, written, element);\n', '                        { }\n'),
    ('an empty show is not a warning', S, '                parseInfo.Warning(Shows.Empty(Name), Context.Identifier.Range);\n', '                { }\n'),
    ("restricted values aren't checked against its event", S, '        CallInfo.CheckRestrictedCalls(RuleEvent);\n', ''),
    ("each player's show is the game's", S, 'public RuleEvent RuleEvent => ForEachPlayer ? RuleEvent.OngoingPlayer : RuleEvent.OngoingGlobal;',
     'public RuleEvent RuleEvent => RuleEvent.OngoingGlobal;'),
    ('a left-out Visible To is not everyone', S, 'if (visibleTo is null || visibleTo is FunctionExpression', 'if (visibleTo is FunctionExpression'),
    ('a reevaluation starting with VisibleTo still warns', S, ' || member.Token.Text.StartsWith("VisibleTo"))', ')'),
    ('named arguments are not found by name', S, 'if (string.Equals(picky.Text, parameters[index].Name, StringComparison.OrdinalIgnoreCase))', 'if (false)'),
    ('AllLivingPlayers is not everyone', S, '"AllPlayers", "AllLivingPlayers", ', '"AllPlayers", '),
    ('one player seeing it warns', S, ' && everyone.Contains(name))', ')'),
    ('two shows can share a name', S, '            parseInfo.Error(Shows.Taken(provider.Name), context.Identifier.Range);\n', '            { }\n'),
    ("a show's name isn't its namespace's", S, '_shows.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider)', '_shows.TryAdd(provider.Name, provider)'),

    # Its rule.
    ('a show that makes nothing gets a rule', S, '        if (Creates.Count == 0) return;\n', ''),
    ("a compare isn't split into the condition", S, 'rule.Conditions.Add(condition is { Function.Name: "Compare" }', 'rule.Conditions.Add(condition is { Function.Name: "No Compare" }'),
    ("the game's ids are kept with no condition", S, 'bool kept = ForEachPlayer || condition is not null;', 'bool kept = true;'),
    ("a lone create's id isn't named after the show", S, '                if (Creates.Count == 1) return variables.Assign(Name, true, false);\n', ''),
    ('two of a kind share a name', S, '(taken[create.Suffix] == 1 ? "" : taken[create.Suffix].ToString())', '""'),
    ('the arrays do not start empty', S,
     '                foreach (var array in Ids.Append(Owners))\n                    deltinScript.InitialGlobal.ActionSet.AddAction(array.SetVariable(Element.EmptyArray()));\n', ''),
    ("a game show's id is appended", S, '                : Ids[i].SetVariable((Element)id));', '                : Ids[i].ModifyVariable(Operation.AppendToArray, id));'),
    ('the owners are not kept', S, '            actionSet.AddAction(Owners.ModifyVariable(Operation.AppendToArray, Element.EventPlayer()));\n', '            { }\n'),
    ('no wait for the condition to stop', S, '            actionSet.AddAction(Element.Part("Wait Until", Element.Not(condition), Element.Num(9999)));\n', ''),
    ("a game show's are not destroyed", S, '                    actionSet.AddAction(Element.Part(Creates[i].Kind.Destroy, Ids[i].Get()));\n', ''),
    ("a player's is destroyed from the front", S, 'Element.ValueInArray(Ids[i].Get(), place)', 'Element.ValueInArray(Ids[i].Get(), Element.Num(0))'),
    ("a player's id is not removed", S, '                actionSet.AddAction(Ids[i].ModifyVariable(Operation.RemoveFromArrayByIndex, place));\n', ''),
    ("a player's id is removed from the front", S, 'Ids[i].ModifyVariable(Operation.RemoveFromArrayByIndex, place)', 'Ids[i].ModifyVariable(Operation.RemoveFromArrayByIndex, Element.Num(0))'),
    ('the owner is not removed', S, '                actionSet.AddAction(Owners.ModifyVariable(Operation.RemoveFromArrayByValue, Element.EventPlayer()));\n', '                { }\n'),
    ('no loop', S, '            actionSet.AddAction(Element.LoopIfConditionIsTrue());\n', ''),

    # "Show: a player left".
    ('nobody cleans up after players who leave', S, '        foreach (var show in forEachPlayer)\n            show.CleanUp(actionSet, index);\n', ''),
    ('only the first show is cleaned up', S, 'foreach (var show in forEachPlayer)', 'foreach (var show in forEachPlayer.Take(1))'),
    ("everyone's are destroyed", S, 'actionSet.AddAction(Element.If(Element.Not(Element.Part("Entity Exists", Element.ValueInArray(Owners.Get(), index.Get())))));',
     'actionSet.AddAction(Element.If(Element.True()));'),
    ("the ids aren't filtered", S,
     '            actionSet.AddAction(Ids[i].SetVariable(Element.Filter(Ids[i].Get(), Element.Part("Entity Exists", Element.ValueInArray(Owners.Get(), Element.ArrayIndex())))));\n',
     '            { }\n'),
    ("the owners aren't filtered", S, '        actionSet.AddAction(Owners.SetVariable(Element.Filter(Owners.Get(), Element.Part("Entity Exists", Element.ArrayElement()))));\n', ''),

    # Wiring.
    ('shows are not declared', T, 'show: showContext => GetComponent<ShowsComponent>().Declare(parseInfo, Namespaces.ScopeFor(script, item.Namespace), showContext)',
     'show: showContext => { }'),
    ('shows make no rules', T, '            if (IsComponent<ShowsComponent>(out var shows))\n                shows.ToWorkshop(WorkshopConverter);\n', ''),

    # The upstream fix found on the way: x++ is an action.
    ('x++ is not an action', V, '            parseInfo.NotifyCreatesAction(increment.Range ?? increment.VariableExpression.Range);\n', ''),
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
