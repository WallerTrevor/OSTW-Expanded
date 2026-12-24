"""Mutation check for builds (#21: #if lines and map builds): breaks one place of the compiler at a time, builds the
tests, runs BuildsTest and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_builds.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- KindAt's check that only spaces come before the '#': Process only looks at a line's first character that isn't a
  space, so it only matters to AnyIn, where a '#' after code makes a file go through Process for no directive at all
  (slower, same result).
- Document.Update's own check for #if lines before an incremental parse: the parser drops the increment itself for a
  file with #if lines (that one is mutation 27).
- FindMap's match on the workshop's name: every map's workshop name has the letters of its OSTW name (King's Row,
  Kings_Row), so the OSTW name alone finds them all.
- The importer's ParseFor of the files it preloads, and the one before an imported file is read, each alone: either
  parses the file for the build (mutation 33 takes both away).
- Apply's rule.Actions[i] = action: a fold changes an action's values where they are, and never the action itself.
The language server's parts (the project's symbols for open files, and its compile's call of LeftOutHints.Add) are left
to VS Code, and
the editor's (UiBuild, the parse and compile APIs, the Build box, rows and dialogs) to the browser test,
test_builds.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~BuildsTest'

D = 'Compiler/Parse/Directives.cs'
P = 'Compiler/Parse/Parser.cs'
V = 'Compiler/Parse/Version.cs'
DOC = 'Compiler/Document.cs'
IMP = 'Parse/Import/Importer.cs'
T = 'Parse/Translate.cs'
M = 'Parse/MapBuilds.cs'
I = 'Parse/IfAction.cs'
S = 'Parse/Settings.cs'
H = 'Language Server/Model/IScriptCompiler.cs'
DG = 'Parse/Script/Diagnostics.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Finding directives.
    ('no file has #if lines', D,
     '            if (KindAt(text, hash, out _) is not null)\n                return true;', '            if (false)\n                return true;'),
    ('#if2 and #if_x are directives', D,
     "        if (wordEnd < text.Length && (char.IsAsciiDigit(text[wordEnd]) || text[wordEnd] == '_'))\n            return null;", ''),
    ('#elif is a comment', D, '            "elif" => DirectiveKind.Elif,\n', ''),
    ('an #if in a /* */ comment counts', D,
     "if (first < contentEnd && text[first] == '#' && !(building && inBlockComment))", "if (first < contentEnd && text[first] == '#')"),

    # Which lines are built.
    ("an #if's part is built when its condition doesn't hold", D, 'building = building && holds;', 'building = building;'),
    ('an #if inside a part left out can be built', D, 'building = building && holds;', 'building = holds;'),
    ('an #elif after a part that was built is built too', D,
     'building = openIf.Live && !openIf.AnyTaken && !openIf.SawElse && holds;', 'building = openIf.Live && !openIf.SawElse && holds;'),
    ('an #else after a part that was built is built too', D, 'building = openIf.Live && !openIf.AnyTaken;', 'building = openIf.Live;'),
    ('an #else inside a part left out is built', D, 'building = openIf.Live && !openIf.AnyTaken;', 'building = !openIf.AnyTaken;'),
    ('#endif does not end the part', D, 'building = open.Pop().Live;', 'open.Pop();'),
    ('lines left out are not blanked', D, '            else if (!building)\n                Blank(lineStart, contentEnd);', '            else if (false)\n                Blank(lineStart, contentEnd);'),
    ('directive lines are not blanked', D, '                Blank(first, contentEnd);\n                inBlockComment = false;', '                inBlockComment = false;'),
    ('the left-out parts are not recorded', D,
     '                        leftOut.Add(new(new DocPos(leftOutFrom, 0), new DocPos(line - 1, lineEnds[line - 1])));', '                        { }'),
    ('a part left out to the end of the file is not recorded', D, 'if (!building && leftOutFrom <= line)', 'if (false)'),

    # Conditions.
    ('&& is ||', D, 'value = Not() & value;', 'value = Not() | value;'),
    ('|| is &&', D, 'value = And() | value;', 'value = And() & value;'),
    ('! is nothing', D, "bool Not() => Take(\"!\") ? !Not() : Primary();", "bool Not() => Take(\"!\") ? Not() : Primary();"),
    ('true is a symbol', D, '            if (name == "true") return true;\n', ''),
    ('false is a symbol', D, '            if (name == "false") return false;\n', ''),
    ('a // comment is part of the condition', D, 'int comment = text.IndexOf("//", from, to - from, System.StringComparison.Ordinal);', 'int comment = -1;'),
    ("the condition's symbols are not kept", D, '            if (!names.Contains(name)) names.Add(name);\n', ''),

    # Mistakes.
    ('an #if without #endif says nothing', D, 'errors.Add(IParserError.New(unclosed.Range, "This #if has no #endif"));', '{ }'),
    ('an #endif without #if says nothing', D, 'errors.Add(IParserError.New(range, "This #endif has no #if before it"));', '{ }'),
    ('a second #else says nothing', D, 'errors.Add(IParserError.New(range, "This #if already has an #else"));', '{ }'),
    ('no hint for an old # if comment', D, 'if (reader.TwoNames)', 'if (false)'),

    # The parser and documents.
    ('the parser reads no #if lines', P, 'if (Directives.AnyIn(content.Text))', 'if (false)'),
    ('a file with #if lines is lexed incrementally', P, '                increment = null;\n', ''),
    ("an #if line's mistakes are not reported", P, 'Errors.AddRange(_directives.Errors);', '{ }'),
    ('settings with the same symbols twice differ', V, '.Distinct().OrderBy(symbol => symbol, StringComparer.Ordinal).ToArray();', '.OrderBy(symbol => symbol, StringComparer.Ordinal).ToArray();'),
    ('all settings are equal', V, 'obj is ParserSettings other && Symbols.SequenceEqual(other.Symbols);', 'obj is ParserSettings other;'),
    ('a document is not parsed for another build', DOC, '            return;\n        Update(content.Text, parserSettings);', '            return;'),
    ('a document without #if lines is parsed again for another build', DOC,
     'if (parserSettings.Equals(ParserSettings) || ParseResult is { Directives: null })', 'if (parserSettings.Equals(ParserSettings))'),

    # The compile.
    ('the entry file is not parsed for the build', IMP, '            rootDocument.ParseFor(_deltinScript.ParserSettings);\n', ''),
    ('imported files are not parsed for the build', IMP, [
        ('                document.ParseFor(_deltinScript.ParserSettings);\n', ''),
        ('                        importedDocument?.ParseFor(_deltinScript.ParserSettings);\n', '')]),
    ("the build's symbols are not used", T,
     'ParserSettings = Compiler.Parse.ParserSettings.ForSymbols(Settings.Symbols);', 'ParserSettings = Compiler.Parse.ParserSettings.Default;'),
    ("the build's maps are not used", T, 'MapBuild = MapBuild.For(Settings.Maps, unknownMaps);', 'MapBuild = MapBuild.AllMaps;'),
    ('an unknown map says nothing', T, 'if (unknownMaps.Count > 0)', 'if (false)'),
    ("the rules are not worked out for the build's maps", T, '            WorkshopRules = MapBuild.Apply(WorkshopRules);\n', ''),
    ("ds.toml's symbols are not read", S, '[JsonPropertyName("symbols")]', '[JsonPropertyName("symbol_list")]'),

    # Map names.
    ('accents count in a map name', M, 'name.Normalize(NormalizationForm.FormD)', 'name'),
    ('case counts in a map name', M, 'builder.Append(char.ToLowerInvariant(character));', 'builder.Append(character);'),

    # Map tests.
    ('a map test is not decided', M, "bool? same = !_maps.Contains(map.Name) ? false : Maps.Count == 1 ? true : null;", 'bool? same = null;'),
    ('a map test with the map on the left is not decided', M,
     'var map = IsCurrentMap(parts[0]) ? MapConstant(parts[2]) : IsCurrentMap(parts[2]) ? MapConstant(parts[0]) : null;\n                    if (map is null)',
     'var map = IsCurrentMap(parts[0]) ? MapConstant(parts[2]) : null;\n                    if (map is null)'),
    ('!= is decided as ==', M, 'return same is bool known ? Boolean(known == (op == Operator.Equal)) : null;', 'return same is bool known ? Boolean(known) : null;'),
    ('Array Contains is not decided', M, 'return inList == 0 ? Boolean(false) : inList == Maps.Count ? Boolean(true) : null;', 'return null;'),
    ('Array Contains of some of the maps is true', M, 'inList == Maps.Count ? Boolean(true) : null;', 'inList > 0 ? Boolean(true) : null;'),
    ('Index Of Array Value is not decided', M, 'return indexes.Length == 1 ? Element.Num(indexes[0]) : null;', 'return null;'),

    # What a decided test decides.
    ('! of a decided test is not worked out', M, 'return Known(parts[0]) is bool value ? Boolean(!value) : null;', 'return null;'),
    ('&& with a false side is not false', M, '                    if (a == false || b == false) return Boolean(false);\n', ''),
    ('|| with a true side is not true', M, '                    if (a == true || b == true) return Boolean(true);\n', ''),
    ('If-Then-Else of a decided test is not worked out', M, 'return Known(parts[0]) is bool condition ? parts[condition ? 1 : 2] as Element : null;', 'return null;'),
    ('a comparison of numbers is not worked out', M, 'if (parts[0] is NumberElement a && parts[2] is NumberElement b)', 'if (false)'),
    ('a comparison of decided tests is not worked out', M,
     'if (op is Operator.Equal or Operator.NotEqual && Known(parts[0]) is bool x && Known(parts[2]) is bool y)', 'if (false && Known(parts[0]) is bool x && Known(parts[2]) is bool y)'),
    ('Value In Array at a known index is not worked out', M,
     'return array.ParameterValues[(int)index.Value] as Element;', 'return null;'),
    ('Value In Array past the end is worked out', M,
     'index.Value >= 0 && index.Value < array.ParameterValues.Length)', 'index.Value >= 0)'),

    # Several maps.
    ('several maps are not worked out together', M, ' ?? DecideForEachMap(element);', ';'),
    ('on each map, || is &&', M,
     'return a == true || b == true ? true : a == false && b == false ? false : null;', 'return a == true && b == true ? true : a == false || b == false ? false : null;'),
    ('on each map, && is ||', M,
     'return a == false || b == false ? false : a == true && b == true ? true : null;', 'return a == true || b == true ? true : a == false && b == false ? false : null;'),
    ('on each map, != is ==', M, 'return (other.Name == map.Name) == (op == Operator.Equal);', 'return other.Name == map.Name;'),
    ('on each map, ! is nothing', M, 'return !On(parts[0], map);', 'return On(parts[0], map);'),
    ('on each map, Array Contains is unknown', M,
     'return IsCurrentMap(parts[1]) && MapList(parts[0]) is List<ElementEnumMember> list ? list.Any(item => item.Name == map.Name) : null;', 'return null;'),

    # Rules.
    ('a rule for other maps is kept', M, '                    LeftOutRules.Add(rule.Name);\n                    continue;', '                    LeftOutRules.Add(rule.Name);'),
    ('a condition that holds stays', M, '                        if (never) break;\n                        continue;', '                        if (never) break;'),
    ('a disabled condition is decided', M, '                    if (condition.Disabled)\n                    {\n                        conditions.Add(condition);\n                        continue;\n                    }\n', ''),
    ('a condition written false drops the rule', M, 'if (changed && Known(folded) is bool holds)', 'if (Known(folded) is bool holds)'),
    ("the rules' actions are not worked out", M, '            if (rule.Actions is not null)\n                for', '            if (false)\n                for'),

    # If statements.
    ('an if is translated as in every build', I, '            if (!maps.ForAllMaps)\n            {\n                TranslateFor(actionSet, maps);', '            if (false)\n            {\n                TranslateFor(actionSet, maps);'),
    ('an if written true or false is decided', M, 'return changed ? Known(folded) : null;', 'return Known(folded);'),
    ('a part for other maps is compiled', I, '                    case false:\n                        return false;\n\n', ''),
    ('a part every map runs gets no Else', I, '                        if (opened)\n                            actionSet.AddAction(Element.Else().AddComment(comment));\n                        actionSet.CompileStatement(block);\n                        return true;',
     '                        actionSet.CompileStatement(block);\n                        return true;'),
    ('a part every map runs does not end the if', I, '                        actionSet.CompileStatement(block);\n                        return true;', '                        actionSet.CompileStatement(block);\n                        return false;'),
    ('the else is left out', I, 'if (!ended && ElseBlock != null)', 'if (false)'),
    ('no End', I, '            if (opened)\n            {\n                var end = Element.End();', '            if (false)\n            {\n                var end = Element.End();'),

    # The hints VS Code fades the left-out lines with.
    ('the left-out lines get no hint', H, 'diagnostics.FromUri(file.Uri).AddDiagnostic(new Diagnostic(Message, leftOut, Diagnostic.Hint) { unnecessary = true });', '{ }'),
    ('the hint is a warning', H, 'Diagnostic.Hint) { unnecessary = true }', 'Diagnostic.Warning) { unnecessary = true }'),
    ('the hint is not marked unnecessary', H, '{ unnecessary = true }', '{ unnecessary = false }'),
    ('the published hint has no Unnecessary tag', DG, 'Tags = _diagnostics[i].unnecessary ?', 'Tags = false ?'),
]


def run(command, cwd):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True, timeout=900)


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
