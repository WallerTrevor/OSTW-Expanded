"""Mutation check for asserts (#30: assert(condition, message) in the game's own code, checked in builds with DEBUG and
left out of the others, Parse/Asserts.cs): breaks one place of the compiler at a time, builds the tests, runs AssertsTest
and TestsTest (which share assert) and reports whether the tests caught it. The files are put back after each, and at
the end. A run that hangs past TIMEOUT seconds counts as caught.
Usage: python3 mutate_asserts.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- LeavesOut's "not in a test": a test's asserts are analyzed in a test, whose uses don't count in the project's build
  anyway (AnalyzingTests), and the test build checks every assert.
- The method's documentation and parameter texts: the hover's first line, which is tested, is made from them.
- The 3 values a custom string holds: an assert has at most 3 (its message and two sides), so a fourth never comes.
The ones #29 has (a test's assert failing it, its sides and message in the failure, the fallback that finds assert
outside a test) are in mutate_tests.py. The language server's hover is tested through the script's hovers, as VS Code
gets them; the editor's parts (UiCompile's asserts, the rows, the Build box, the picker) are left to test_asserts.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~Deltinteger.Tests.AssertsTest.|FullyQualifiedName~Deltinteger.Tests.TestsTest.'
TIMEOUT = 300

A = 'Parse/Asserts.cs'
T = 'Parse/Tests.cs'
TR = 'Parse/Translate.cs'
PI = 'Parse/ParseInfo.cs'
II = 'Parse/Functions/Semantics/IInvokeInfo.cs'
LS = 'Language Server/Model/IScriptCompiler.cs'
EV = 'Emulator/EmulateValue.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Which builds check them.
    ('the symbol is DEBUGGING', A, 'public const string Symbol = "DEBUG";', 'public const string Symbol = "DEBUGGING";'),
    ('every build is a debug build', A, 'public bool IsDebug => _deltinScript.ParserSettings.Symbols.Contains(Symbol);', 'public bool IsDebug => true;'),
    ("the test build doesn't check the game's", A, 'public bool Checked => IsDebug || _deltinScript.TestBuild;', 'public bool Checked => IsDebug;'),
    ("tests' asserts are the game's", A, 'public IEnumerable<AssertInfo> Game => _asserts.Where(info => info.Test is null);', 'public IEnumerable<AssertInfo> Game => _asserts;'),
    ("a test doesn't list its asserts", A, '        info.Test?.Add(info);\n', ''),
    ('any built-in function is assert', A, '&& method == asserts.Method;', '&& true;'),
    ("a debug build doesn't count what its asserts use", A,
     '&& parseInfo.Test is null && !parseInfo.TranslateInfo.GetComponent<AssertsComponent>().Checked;', '&& parseInfo.Test is null;'),
    ('a left-out assert is compiled', A, 'Is(deltinScript, method) && !deltinScript.GetComponent<AssertsComponent>().Checked;', 'false;'),
    ('the test build checks as a debug build does', A, '        if (_deltinScript.TestBuild)\n            _deltinScript.GetComponent<TestsComponent>()', '        if (false)\n            _deltinScript.GetComponent<TestsComponent>()'),

    # A debug build's check.
    ('a random left side is told', A, 'if (!info.LeftIsLiteral && !SequenceProvider.UsesRandom(condition.ParameterValues[0]))', 'if (!info.LeftIsLiteral)'),
    ('a random right side is told', A, 'if (!info.RightIsLiteral && !SequenceProvider.UsesRandom(condition.ParameterValues[2]))', 'if (!info.RightIsLiteral)'),
    ('a written-out left side is told', A, 'if (!info.LeftIsLiteral && !SequenceProvider', 'if (!SequenceProvider'),
    ('a written-out right side is told', A, 'if (!info.RightIsLiteral && !SequenceProvider', 'if (!SequenceProvider'),
    ('no sides are told', A, '''        IWorkshopTree? left = null, right = null;
        if (info?.Operator is not null && condition is { Function.Name: "Compare" })''', '''        IWorkshopTree? left = null, right = null;
        if (false)'''),
    ("constants aren't worked out", A, 'bool? always = _deltinScript.Settings.OptimizeOutput && fails.Optimized().TryGetConstant(out bool constant) ? constant : null;',
     'bool? always = null;'),
    ('a build that doesn\'t optimize works out constants', A, 'bool? always = _deltinScript.Settings.OptimizeOutput && fails.Optimized()', 'bool? always = fails.Optimized()'),
    ('one that always holds tells', A, '            false => [],\n', '            false => tell,\n'),
    ('assert(false) has an If', A, '            true => tell,\n', '            true => [Element.If(fails), .. tell, Element.End()],\n'),
    ('the Inspector is not told', A, '            Element.LogToInspector(CheckText(info, message, left, right)),\n', ''),
    ('the players are not told', A, '''            Element.LogToInspector(CheckText(info, message, left, right)),
            Element.Part("Small Message", Element.Part("All Players"), CheckText(info, message, left, right))''', '''            Element.LogToInspector(CheckText(info, message, left, right))'''),
    ('only the host is told', A, 'Element.Part("Small Message", Element.Part("All Players")', 'Element.Part("Small Message", Element.Part("Host Player")'),
    ('times compiled are not counted', A, '            info.Compiled++;\n', ''),
    ('the cost is counted unoptimized', A, '(_deltinScript.Settings.OptimizeOutput ? action.Optimized() : action).ElementCount()', 'action.ElementCount()'),
    ('the cost of all is 0', A, 'public int Elements => Game.Sum(info => info.Elements);', 'public int Elements => 0;'),

    # The text.
    ("a written message isn't a sentence", A, 'text.AddWritten(reached ? written : Tests.Sentence(written) + " ");', 'text.AddWritten(reached ? written : written + " ");'),
    ("a written message isn't trimmed", A, '? (literal.Value ?? "").Trim() : null;', '? (literal.Value ?? "") : null;'),
    ('a message of spaces is a value', A, 'else if (written is null && message is not Element { Function.Name: "Null" })', 'else if ((written is null || written.Length == 0) && message is not Element { Function.Name: "Null" })'),
    ('no message is a value', A, 'else if (written is null && message is not Element { Function.Name: "Null" })', 'else if (written is null)'),
    ('a worked-out message has no period', A, '            if (!reached) text.Add(". ");\n', ''),
    ('assert(false) tells its condition', A, '        if (!reached)\n            text.Add(info?.Condition ?? "the condition");', '        text.Add(info?.Condition ?? "the condition");'),
    ('assert(false) alone says nothing', A, '            text.Add($"reached assert({info!.Condition})");\n', '            { }\n'),
    ('assert(true) is reached', A, 'public bool Reached => Condition is "false";', 'public bool Reached => Condition is "false" or "true";'),
    ("the sides aren't parted", A, 'text.Add(i == 0 ? " (" : ", ");', 'text.Add(" (");'),
    ('the file name is not told', A, 'text.Add($" at {(file.Length == 0 ? "" : file + " ")}line', 'text.Add($" at line'),
    ("the line is the condition's", A, '{(info.CallRange ?? info.Range).Start.Line + 1}', '{info.Range.Start.Line + 1}'),

    # Text as the workshop takes it.
    ('a custom string holds 64 characters', A, 'public const int StringLength = 128;', 'public const int StringLength = 64;'),
    ('a custom string holds 200 characters', A, 'public const int StringLength = 128;', 'public const int StringLength = 200;'),
    ('a value counts as 1 character', A, '(text?.Length ?? 3)', '(text?.Length ?? 1)'),
    ('a string is cut at 127', A, '(text?.Length ?? 3) > AssertsComponent.StringLength', '(text?.Length ?? 3) >= AssertsComponent.StringLength'),
    ('a string holds 1 value', A, '(value is not null && values.Count == 3)', '(value is not null && values.Count == 1)'),
    ('values go on to the next string', A, '            current.Clear();\n            values.Clear();\n', '            current.Clear();\n'),
    ('an escape is split', A, "if (text[i] == '\\\\' && i + 1 < text.Length)", 'if (false)'),
    ("quotes aren't escaped", A, '''character switch { '"' => "\\\\\\"", ''', '''character switch { '"' => "\\"", '''),
    ("backslashes aren't escaped", A, """'\\\\' => "\\\\\\\\", '{' => "(", '}' => ")", _ => character.ToString()""", """'\\\\' => "\\\\", '{' => "(", '}' => ")", _ => character.ToString()"""),
    ('braces in a condition are kept', A, """'{' => "(", '}' => ")", _ => character.ToString()""", """_ => character.ToString()"""),
    ('braces in a written message are kept', A, """text[i] switch { '{' => "(", '}' => ")", _ => text[i].ToString() }""", 'text[i].ToString()'),

    # Hovers and VS Code.
    ("a test's hover tells of builds", A, '        if (info.Test is not null)\n            return label;\n', ''),
    ('the hover tells no cost', A, '(info.Compiled == 0 ? "." : $": {info.Elements}', '(true ? "." : $": {info.Elements}'),
    ('the hover never says how many times', A, '(info.Compiled > 1 ? $", compiled {info.Compiled} times." : ".")', '"."'),
    ('no hovers', A, '                info.Script.AddHover(info.CallRange, Label(info));\n', '                { }\n'),
    ('Finish is not called', TR, '            if (IsComponent<AssertsComponent>(out var asserts))\n                asserts.Finish();\n', ''),
    ('a checked assert is faded', A, 'LeftOutRanges() => Checked ? [] :', 'LeftOutRanges() =>'),
    ('no assert is faded', LS, '''        if (script.IsComponent<AssertsComponent>(out var asserts))
            foreach (var (file, range) in asserts.LeftOutRanges())
                diagnostics.FromUri(file.Uri).AddDiagnostic(new Diagnostic(AssertsComponent.LeftOutHint, range, Diagnostic.Hint) { unnecessary = true });
''', ''),
    ("the call's range isn't kept", II, '                        assertInfo.CallRange = invokeInfo.Context.Range;\n', '                        { }\n'),
    ('assert gets the plain hover', II, '                if (AssertsComponent.Is(parseInfo.TranslateInfo, callingMethod))\n', '                if (false)\n'),

    # Release builds: nothing compiled, nothing counted.
    ("a left-out assert's uses count", II, '            if (leftOut) translateInfo.AnalyzingLeftOut++;\n', ''),
    ('after a left-out assert, nothing counts', II, '                if (leftOut) translateInfo.AnalyzingLeftOut--;\n', ''),
    ("a left-out assert's values are compiled", II, '            if (AssertsComponent.LeftOut(actionSet.DeltinScript, Function))\n                return null;\n', ''),
    ("CountsUses doesn't ask", TR, 'public bool CountsUses => TestBuild || (!AnalyzingTests && AnalyzingLeftOut == 0);', 'public bool CountsUses => TestBuild || !AnalyzingTests;'),

    # Tests and the game's asserts.
    ("a project's own assert is a test's", T, '        scope.AddNativeVariable(parseInfo.TranslateInfo.GetComponent<AssertsComponent>().Group);\n', ''),
    ("a game's assert ends its rule in a test", T, '        if (info?.Test is not null)\n            actionSet.AddAction(Element.Part("Abort"));', '        actionSet.AddAction(Element.Part("Abort"));'),
    ("a game's assert ends its rule, a test's doesn't", T, '        if (info?.Test is not null)\n            actionSet.AddAction(Element.Part("Abort"));', '        if (info?.Test is null)\n            actionSet.AddAction(Element.Part("Abort"));'),
    ("a failure's values aren't read", T, 'bool kept = failure.CountOf() >= 4;', 'bool kept = false;'),
    ('a copied ParseInfo is in no test', PI, '            Test = other.Test;\n', ''),

    # The emulator reads the text as the workshop does.
    ('escapes are not read', EV, 'var str = Unescape(stringElement.Value);', 'var str = stringElement.Value;'),
    ('a backslash stays escaped', EV, "(text[i + 1] == '\"' || text[i + 1] == '\\\\')", "text[i + 1] == '\"'"),

    # Tests and the game's asserts, added after the first run.
    ('a later failure replaces the first', T, [
        ('        actionSet.AddAction(Element.If(Element.Compare(Element.CountOf(_failed.Get()), Operator.Equal, Element.Num(0))));\n', ''),
        ('        actionSet.AddAction(_failed.SetVariable(Element.CreateArray([Element.Num(number), message, .. kept])));\n        actionSet.AddAction(Element.End());\n',
         '        actionSet.AddAction(_failed.SetVariable(Element.CreateArray([Element.Num(number), message, .. kept])));\n')]),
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
