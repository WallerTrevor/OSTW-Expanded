"""Mutation check for tests (#29: test "..." { assert(...); } run in the fork's emulator when compiling, Parse/Tests.cs,
with the assert it shares with the game's code since #30, Parse/Asserts.cs; the game's side is in mutate_asserts.py):
breaks one place of the compiler at a time, builds the tests, runs TestsTest (and PackagesTest.OwnTests, EmulatorTest)
and reports whether the tests caught it. The files are put back after each, and at the end. A run that hangs past
TIMEOUT seconds counts as caught.
Usage: python3 mutate_tests.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- The semantic tokens of the words test and players, and the hover being added to the name (VS Code): the hover's text
  is Label, which is tested.
- The checks for a crashed compile or test build ("An exception was thrown..."), a test build with an error the
  project's build doesn't have, and a test build whose tests don't match: none can be made happen from code.
- Distinct() on the notes, and a stopped rule not running again (RuleInstance.Broken, StartRule): a rule that stops
  again stops for the same reason, which Distinct hides, so they only save time.
- PackageUse not measuring packages in the test build: the main build measures them already, so it only saves time.
- The pathfinder's tracking gated by CountsUses (DeltinScript.ExecOnComponent): only the pathfinder's hooks and
  attributes use it, which need a pathmap; the gate is the one the other CountsUses places have.
- A number told with "R": .NET's default ToString is the same shortest round-trip text, in the invariant culture.
- AssertInfo.Failure's ValuesKept check (Asserts.cs, #30): the runner reads the sides' values only from a failure that
  kept them (TestFailed has 4 items), so the check never decides anything alone; it stays as a guard.
The language server's parts (code lens and hover shown in VS Code) are left to VS Code, and the editor's (UiSyntax's
export of tests, UiCompile's results, the outline, page, dialogs and picker) to the browser test, test_tests.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~Deltinteger.Tests.TestsTest.|FullyQualifiedName~PackagesTest.OwnTests|FullyQualifiedName~EmulatorTest'
TIMEOUT = 300

P = 'Compiler/Parse/Parser.cs'
T = 'Parse/Tests.cs'
TR = 'Parse/Translate.cs'
PI = 'Parse/ParseInfo.cs'
OA = 'Parse/OperatorAction.cs'
EM = 'Emulator/Emulate.cs'
EV = 'Emulator/EmulateValue.cs'
OP = 'Elements/Optimize.cs'
A = 'Parse/Asserts.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Reading a test.
    ('a test at the top of a file is not read', P, '                    else if (IsTest())\n                        context.RootItems.Add(new(ParseTest()));\n', ''),
    ("'test \"x\" for ...' is not a test", P, '(Is(TokenType.CurlyBracket_Open, start + 2) || Is(TokenType.For, start + 2))', 'Is(TokenType.CurlyBracket_Open, start + 2)'),
    ("'for' reads no count", P, '                if (Is(TokenType.Number)) playerCount = Consume();\n', ''),
    ("'for 1 player' is not read", P, 'if (IsWord("players") || IsWord("player")) playersToken = Consume();', 'if (IsWord("players")) playersToken = Consume();'),
    ("'for players' without a count says nothing", P, 'if (playerCount is null || playersToken is null)', 'if (playersToken is null)'),
    ("'for 2' without 'players' says nothing", P, 'if (playerCount is null || playersToken is null)', 'if (playerCount is null)'),

    # Checking a test.
    ('a test needs no name', T, '            parseInfo.Error(Tests.NoName, context.Name.Range);\n', '            { }\n'),
    ('0 players are fine', T, 'players >= 1 && players <= Tests.MaxPlayers', 'players >= 0 && players <= Tests.MaxPlayers'),
    ('13 players are fine', T, 'players >= 1 && players <= Tests.MaxPlayers', 'players >= 1 && players <= 99'),
    ('a bad player count says nothing', T, '                parseInfo.Error(Tests.BadPlayers(context.PlayerCount.Text), context.PlayerCount.Range);\n', '                { }\n'),
    ("a test's asserts are the game's", T, 'Block = parseInfo.SetCallInfo(callInfo).SetTest(this).GetStatement(scope, context.Block);', 'Block = parseInfo.SetCallInfo(callInfo).GetStatement(scope, context.Block);'),
    ("a test's restricted values aren't checked", T, '        callInfo.CheckRestrictedCalls(RuleEvent.OngoingGlobal);\n', ''),
    ('two tests can share a name', T, '                            parseInfo.Error(Tests.Taken(test.Name), context.Name.Range);\n', '                            { }\n'),
    ("a test in a namespace doesn't see its names", T, 'deltinScript.Namespaces.ScopeFor(script, item.Namespace)', 'deltinScript.Namespaces.ScopeFor(script, (NamespaceSyntax?)null)'),
    ("a package's tests are the project's", T, '                if (deltinScript.PackageUse.Packages?.PackageOf(script.Uri.LocalPath) is not null)\n                    continue;\n', ''),
    ("what tests use counts", T, '        deltinScript.AnalyzingTests = true;\n', ''),
    ("assert outside a test is an unknown variable", PI,
     '            if (variable == null && name == "assert")\n                variable = TranslateInfo.GetComponent<AssertsComponent>().Group;\n', ''),

    # What an assert keeps for its message.
    ('== tells no values', A, 'syntax.Operator.Text is "==" or "!=" or "<" or "<=" or ">" or ">="', 'syntax.Operator.Text is "!=" or "<" or "<=" or ">" or ">="'),
    ('< tells no values', A, '"!=" or "<" or "<="', '"!=" or "<="'),
    ('>= tells no values', A, 'or ">" or ">="', 'or ">"'),
    ("an operator keeps no syntax", OA, '            Syntax = context;\n', ''),
    ('a written-out left side is told', A, 'LeftIsLiteral = Tests.IsLiteral(syntax.Left),', 'LeftIsLiteral = false,'),
    ('a written-out right side is told', A, 'RightIsLiteral = Tests.IsLiteral(syntax.Right)', 'RightIsLiteral = false'),
    ('a condition over lines keeps its line breaks', T, "        text.Contains('\\n') ? string.Join(\" \", text.Split('\\n').Select(line => line.Trim()).Where(line => line.Length > 0)) : text;", '        text;'),
    ('(9) is not written out', T, '        ExpressionGroup group => IsLiteral(group.Expression),\n', ''),
    ('text is not written out', T, 'NumberExpression or StringExpression or BooleanExpression or NullExpression => true', 'NumberExpression or BooleanExpression or NullExpression => true'),
    ('a message ending with ? gets a period', A, "message.EndsWith('!') || message.EndsWith('?') ? \" \" : \". \"", "message.EndsWith('!') ? \" \" : \". \""),
    ("the sides' values are read swapped", T, 'kept ? failure.ValueInArray(2) : null, kept ? failure.ValueInArray(3) : null', 'kept ? failure.ValueInArray(3) : null, kept ? failure.ValueInArray(2) : null'),

    # An assert in the test build.
    ('a comparison keeps no values', T, 'if (info?.Operator is not null && condition is { Function.Name: "Compare" })', 'if (false)'),
    ('the values are not set', T, '            actionSet.AddAction(_values.SetVariable(Element.CreateArray(condition.ParameterValues[0], condition.ParameterValues[2])));\n', ''),
    ('the sides are swapped in the check', T,
     'check = Element.Compare(left, ((OperatorElement)condition.ParameterValues[1]).Operator, right);',
     'check = Element.Compare(right, ((OperatorElement)condition.ParameterValues[1]).Operator, left);'),
    ('an assert fails when true', T, 'actionSet.AddAction(Element.If(Element.Not(check)));', 'actionSet.AddAction(Element.If(check));'),
    ('every failure is the first assert', T, 'Element.CreateArray([Element.Num(number), message, .. kept])', 'Element.CreateArray([Element.Num(1), message, .. kept])'),
    ('a failed assert does not end the test', T, '        if (info?.Test is not null)\n            actionSet.AddAction(Element.Part("Abort"));\n', ''),
    ('asserts are not numbered', T, '        _compiled.Add(info);\n', ''),

    # Running them.
    ('a compile that only analyzes runs them', T, '        if (settings.AnalyzeOnly)\n        {\n            NotRun(script, "the compile only analyzed the code");\n            return;\n        }\n', ''),
    ('the test build runs its own tests', T, '                    TestBuild = true\n', '                    TestBuild = false\n'),
    ("a test's game has the other tests' rules", T, 'build.WorkshopRules.Where(rule => rule == test.Rule || !testRules.Contains(rule))', 'build.WorkshopRules.Where(rule => true)'),
    ('players are not added', T, 'for (int i = 0; i < test.Players; i++)', 'for (int i = 0; i < 0; i++)'),
    ('the host is the last player', T, 'emulation.AddPlayer(Tests.PlayerName(i), i == 0);', 'emulation.AddPlayer(Tests.PlayerName(i), i == test.Players - 1);'),
    ('a failed assert is not seen', T, 'if (failedName is not null && emulation.GetGlobalVariableValue(failedName) is { } failure && failure.CountOf() > 0)',
     'if (false && emulation.GetGlobalVariableValue(failedName!) is { } failure && failure.CountOf() > 0)'),
    ('an unset TestFailed is a failure', T, 'failure.CountOf() > 0', 'failure.CountOf() >= 0'),
    ("a test's own loop limit is not a failure", T, 'return own.Limit\n                    ? Result(TestStatus.Failed', 'return !own.Limit\n                    ? Result(TestStatus.Failed'),
    ("a test's own stop is not seen", T, 'if (emulation.Stopped.FirstOrDefault(stop => stop.Rule == test.Rule) is RuleStop own)', 'if (emulation.Stopped.FirstOrDefault(stop => false) is RuleStop own)'),
    ('a test never passes', T, '            if (!emulation.IsRunning(test.Rule!))\n                return Result(TestStatus.Passed, null);\n', ''),
    ('no time limit', T, '            if (emulation.Ticks >= limit)\n', '            if (false)\n'),
    ('no action limit', T, '            if (emulation.ActionsRun > Tests.MaxActions)\n', '            if (false)\n'),
    ("its own stop is a note", T, 'Stopped = emulation.Stopped.Where(stop => stop.Rule != test.Rule)', 'Stopped = emulation.Stopped.Where(stop => true)'),
    ("a player rule's stop doesn't say whose", T, '$"{(stop.Player is null ? "" : " for " + stop.Player.Describe())} stopped', '$" stopped'),
    ('a started subroutine is called a rule', T, 'stop.Rule.RuleEvent == RuleEvent.Subroutine ? "The subroutine "', 'false ? "The subroutine "'),
    ("conditions aren't said", T, 'stop.InConditions ? " (in its conditions)" : ', ''),
    ("a subroutine a rule called isn't said", T, 'stop.Subroutine is { } subroutine ? $" (in the subroutine {subroutine.Subroutine ?? subroutine.Name})" : ""', '""'),

    # How it went.
    ('a failed assert is a warning', T, '                diagnostics.Error(result.Message!, at.Item2);\n', '                diagnostics.Warning(result.Message!, at.Item2);\n'),
    ("a test that can't run is an error", T, '                diagnostics.Warning(result.Message!, at.Item2);\n', '                diagnostics.Error(result.Message!, at.Item2);\n'),
    ('the error is on the name, not the assert', T, 'var at = result.FailedAssert is { } failed ? (failed.Script.Uri, failed.Range) : (Script.Uri, Context.Name.Range);',
     'var at = (Script.Uri, Context.Name.Range);'),
    ('the hover tells no notes', T, '        if (Result.Stopped.Count > 0)\n            builder.NewSection().Add(string.Join(" ", Result.Stopped));\n', ''),
    ('the hover tells nothing left out', T, '        if (Result.LeftOut.Count > 0)\n', '        if (false)\n'),
    ("the hover's message has no period before the time", T, '            _ => Tests.Sentence(Result.Message) + (Result.Ticks', '            _ => Result.Message + (Result.Ticks'),
    ('the code lens tells no time', T, 'TestStatus.Passed => "Passed: " + Result.Time,', 'TestStatus.Passed => "Passed",'),
    ('a long time has no thousands separator', T, '({Ticks:N0} {', '({Ticks} {'),
    ("the code lens doesn't say why it wasn't run", T, 'TestStatus.NotRun => "Not run: " + Result.Message,', 'TestStatus.NotRun => "Not run",'),

    # Wiring: the two builds.
    ('tests are not collected', TR, '                GetComponent<TestsComponent>().Collect(this);\n', '                { }\n'),
    ('the test build has no test rules', TR, 'if (TestBuild && IsComponent<TestsComponent>(out var tests))', 'if (false && IsComponent<TestsComponent>(out var tests))'),
    ('the workshop code has the test rules', TR, 'if (TestBuild && IsComponent<TestsComponent>(out var tests))', 'if (IsComponent<TestsComponent>(out var tests))'),
    ('tests are not run', TR, '                tests.Run(translateSettings, this);\n', '                { }\n'),
    ("in the test build, what tests use doesn't count", TR, 'public bool CountsUses => TestBuild || (!AnalyzingTests && AnalyzingLeftOut == 0);', 'public bool CountsUses => !AnalyzingTests && AnalyzingLeftOut == 0;'),
    ('a start only a test makes counts', 'Parse/Sequences/Sequences.cs',
     'if (_kind == SequenceMethodKind.Start && parseInfo.TranslateInfo.CountsUses)', 'if (_kind == SequenceMethodKind.Start)'),
    ("a machine only a test starts counts", 'Parse/Machines/Machines.cs',
     '(_kind is MachineMethodKind.Start or MachineMethodKind.GoTo) && parseInfo.TranslateInfo.CountsUses', '(_kind is MachineMethodKind.Start or MachineMethodKind.GoTo)'),
    ('work only a test adds counts', 'Parse/WorkSpread.cs',
     'if (_kind == WorkQueueMethodKind.Add && parseInfo.TranslateInfo.CountsUses)', 'if (_kind == WorkQueueMethodKind.Add)'),
    ("a generic function's types only a test uses count", 'Parse/Functions/Semantics/IInvokeInfo.cs',
     'overloadChooser.Match.TypeArgs.All(t => t != null) && parseInfo.TranslateInfo.CountsUses', 'overloadChooser.Match.TypeArgs.All(t => t != null)'),
    ('a class only a test uses counts', 'Parse/Types/Semantics/TypeFromContext.cs',
     '                if (parseInfo.TranslateInfo.CountsUses)\n                    parseInfo.Script.Elements.AddTypeArgCall(new TypeArgCall(provider, typeArgs));',
     '                    parseInfo.Script.Elements.AddTypeArgCall(new TypeArgCall(provider, typeArgs));'),
    ('a lambda type only a test uses counts', 'Parse/Types/Semantics/TypeFromContext.cs',
     '            if (parseInfo.TranslateInfo.CountsUses)\n                parseInfo.Script.Elements.AddTypeArgCall(LambdaTracker.CreateTrackingCall(',
     '                parseInfo.Script.Elements.AddTypeArgCall(LambdaTracker.CreateTrackingCall('),

    # The emulator, for tests.
    ('a failure stops the whole emulation', EM, '        if (!Options.ForTests)\n            return run();\n', '        return run();\n'),
    ("a rule over the tick's actions isn't stopped", EM, '            if (result != RuleTickResult.Ok)\n                Stop(instance, result == RuleTickResult.TooManyActions',
     '            if (false)\n                Stop(instance, result == RuleTickResult.TooManyActions'),
    ("the tick's count doesn't start over after a stop", EM,
     '        Stopped.Add(new(instance.Rule, instance.EventPlayer, reason, frame is null || frame == instance.Rule ? null : frame, inConditions, Ticks, limit));\n        actionsThisTick = 0;\n',
     '        Stopped.Add(new(instance.Rule, instance.EventPlayer, reason, frame is null || frame == instance.Rule ? null : frame, inConditions, Ticks, limit));\n'),
    ("a rule's own actions are told as a subroutine", EM, 'frame is null || frame == instance.Rule ? null : frame', 'frame'),
    ("a failure in conditions isn't said", EM, 'throw new EmulateFailure(exception.Message, Rule, true);', 'throw new EmulateFailure(exception.Message, Rule, false);'),
    ("a failure in a called subroutine isn't said", EM, 'throw new EmulateFailure(exception.Message, rule, false);', 'throw new EmulateFailure(exception.Message, null!, false);'),
    ('Destroy All does nothing', EM, '                state.Entities.DestroyAll(destroyAll);\n', ''),
    ("Stop All of a player's is left out", EM, '            case var stopAll when EmulateEntities.IsStopAllOfPlayer(stopAll):\n', '            case var stopAll when false:\n'),
    ('an action that changes values is left out', EM, '&& !mustRun.Contains(act.Function.Name))', ')'),
    ("left-out actions aren't told", EM, '                    script.LeaveOut(act.Function.Name);\n', ''),
    ("world actions aren't left out in tests", EM, 'if (state.Script is { Options.ForTests: true } script && !mustRun.Contains(act.Function.Name))',
     'if (state.Script is { Options.ForTests: false } script && !mustRun.Contains(act.Function.Name))'),
    ("actions aren't counted in all", EM, '        ActionsRun++;\n', ''),

    # The emulator's values.
    ("vectors aren't added", EV, 'NumOp(left, right, (a, b) => a + b) ?? VectorOp(left, right, (a, b) => a + b, false) ?? Default', 'NumOp(left, right, (a, b) => a + b) ?? Default'),
    ("a number times a vector isn't worked out", EV, '        if (numberFirst && left is Number or Boolean && right is Vector scaled)\n',
     '        if (false && left is Number or Boolean && right is Vector scaled)\n'),
    ("modulo by zero isn't 0", EV, 'NumOp(left, right, (a, b) => b == 0 ? 0 : a % b)', 'NumOp(left, right, (a, b) => a % b)'),
    ("division by zero isn't 0", EV, 'static double Ratio(double a, double b) => b == 0 ? 0 : a / b;', 'static double Ratio(double a, double b) => a / b;'),
    ('Angle Difference has no sign', EV, '        if (difference > 180) difference -= 360;\n        else if (difference <= -180) difference += 360;\n        return difference;',
     '        difference = Math.Abs(difference);\n        return difference > 180 ? 360 - difference : difference;'),
    ("Square Root isn't worked out", EV, '                ("Square Root", 1) => one(value => Math.Sqrt(value.AsNumber())),\n', ''),
    ('Distance Between is squared', EV, 'start.AsVertex().DistanceTo(end.AsVertex())', 'Math.Pow(start.AsVertex().DistanceTo(end.AsVertex()), 2)'),
    ("Dot Product isn't worked out", EV, '                ("Dot Product", 2) => arithmetic((a, b) => a.AsVertex().DotProduct(b.AsVertex())),\n', ''),
    ('Cross Product is backwards', EV, 'FromVertex(a.AsVertex().CrossProduct(b.AsVertex()).RemoveNaNs())', 'FromVertex(b.AsVertex().CrossProduct(a.AsVertex()).RemoveNaNs())'),
    ('Left is Right', EV, '("Left", 0) => From(1, 0, 0),', '("Left", 0) => From(-1, 0, 0),'),
    ('String Contains is backwards', EV, 'text.AsText().Contains(part.AsText(), StringComparison.Ordinal)', 'part.AsText().Contains(text.AsText(), StringComparison.Ordinal)'),
    ("String Split doesn't split", EV, 'text_separator.a.AsText().Split(text_separator.b.AsText())', 'new[] { text_separator.a.AsText() }'),
    ('Remove From Array removes nothing', EV, '            values.RemoveAll(item => AreEqual(item, value));\n', ''),
    ('a value the array has twice is removed', EV, '            if (copies > 1)\n', '            if (false)\n'),
    ("Randomized Array isn't worked out", EV, '                ("Randomized Array", 1) => one(array => Shuffled(array, state)),\n', ''),
    ('every hero is the same', EV, 'evalEnumMember(0).MapValue(hero => (EmulateValue)new GroupValue("Hero", hero))', 'evalEnumMember(0).MapValue(hero => (EmulateValue)new GroupValue("Hero", "Ana"))'),
    ('every color is the same', EV, 'evalEnumMember(0).MapValue(color => (EmulateValue)new GroupValue("Color", color))', 'evalEnumMember(0).MapValue(color => (EmulateValue)new GroupValue("Color", "Red"))'),
    ('Number Of Players counts nobody', EV, 'Result<EmulateValue, string>.Ok(From(state.PlayerList.Players.Count()))', 'Result<EmulateValue, string>.Ok(From(0))'),
    ("Team.All isn't All Teams", EV, 'new GroupValue("Team", value == "All" ? "All Teams" : value)', 'new GroupValue("Team", value)'),
    ("text isn't quoted", EV, '        public override string Describe() => "\\"" + Value + "\\"";\n', ''),
    ("a player isn't told by name", EV, '        public override string Describe() => Name;\n', ''),

    # The upstream fix found on the way: Angle Difference folded with its sign.
    ('the Angle Difference fold has no sign', OP,
     '                    if (difference > 180) difference -= 360;\n                    else if (difference <= -180) difference += 360;\n                    return difference;',
     '                    difference = Math.Abs(difference);\n                    return difference > 180 ? 360 - difference : difference;'),
]


def run(command, cwd, timeout=None):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True, timeout=timeout)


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
            try:
                test = run(['dotnet', 'test', '--no-build', '--filter', FILTER], TESTS, timeout=TIMEOUT)
            except subprocess.TimeoutExpired:
                print(f'{number:2} {label}: KILLED (the tests hang)', flush=True)
                continue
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
