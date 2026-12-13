"""Mutation check for namespaces (#12): breaks one line of the compiler at a time, builds the tests, runs NamespacesTest
and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_namespaces.py [number...]

Left out as they change nothing: adding a namespace's path next to a variable's or a type's (ExpressionTree.cs, "potentialPaths.Count
== 0"): the variable's comes first and is chosen, and a namespace's path is never ambiguous; and Scope.Conflicts, whose
only caller (Scope.AddVariable, for JSON imports) works on a namespace's storage, which has no namespaces around it."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')

MUTATIONS = [
    # Lookup through the layers (Scope.cs, SemanticsHelper.cs).
    ('a later namespace\'s variables are not hidden', 'Parse/Scope.cs',
     'bool hideVariables = current.NamespaceLayer && passedLayer && (variables.Count > 0 || functions.Count > 0);',
     'bool hideVariables = false;'),
    ('another namespace\'s names conflict (SemanticsHelper)', 'Parse/SemanticsHelper.cs',
     'if (scope.NamespaceLayer && passedLayer)\n                {', 'if (false)\n                {'),
    ('a view is not a namespace layer', 'Parse/Scope.cs',
     '{ Namespace = info, NamespaceLayer = true, IsUsing = isUsing }', '{ Namespace = info, NamespaceLayer = false, IsUsing = isUsing }'),
    ('views don\'t share their groups by name', 'Parse/Scope.cs',
     '            storage.GroupByName();\n', '\n'),
    # A file's chain (Namespaces.cs).
    ('the last using is the nearest', 'Parse/Namespaces.cs',
     'for (int i = usings.Count - 1; i >= 0; i--)', 'for (int i = 0; i < usings.Count; i++)'),
    ('the library sees the project\'s names', 'Parse/Namespaces.cs',
     'Scope around = root.IsLibrary ? _deltinScript.GlobalScope : LibraryView;', 'Scope around = root.IsLibrary ? _deltinScript.RulesetScope : LibraryView;'),
    ('a project doesn\'t see the library', 'Parse/Namespaces.cs',
     'Scope around = root.IsLibrary ? _deltinScript.GlobalScope : LibraryView;', 'Scope around = _deltinScript.GlobalScope;'),
    ('a using brings its namespace\'s namespaces', 'Parse/Namespaces.cs',
     'if (scope.Namespace is NamespaceInfo info && !scope.IsUsing && info.Children.TryGetValue(name, out var child))',
     'if (scope.Namespace is NamespaceInfo info && info.Children.TryGetValue(name, out var child))'),
    ('a dotted name\'s next part is looked for from the top', 'Parse/Namespaces.cs',
     ': current!.Children.GetValueOrDefault(part.Text);', ': FindFromRoot(root, part.Text);'),
    ('Library. in a using or a type never means the library', 'Parse/Namespaces.cs',
     'return name == LibraryRoot.Name && (UsesLibrary || root.IsLibrary) ? LibraryRoot : null;', 'return null;'),
    ('Library. in code never means the library', 'Parse/Namespaces.cs',
     'return name == LibraryRoot.Name && UsesLibrary ? LibraryRoot : null;', 'return null;'),
    # Making namespaces and usings (Namespaces.cs).
    ('a project namespace named Library is allowed', 'Parse/Namespaces.cs',
     'if (current == ProjectRoot && part.Text == LibraryRoot.Name)', 'if (false)'),
    ('a using written twice counts twice', 'Parse/Namespaces.cs',
     'if (found is null || !usings.Any(earlier => earlier.Item2 == found))', 'if (true)'),
    ('no warning for usings that share names', 'Parse/Namespaces.cs',
     'if (shared.Count == 0)\n                            continue;', 'if (true)\n                            continue;'),
    ('no warning for a namespace named like a type', 'Parse/Namespaces.cs',
     'if (kind is not null)\n                    script.Diagnostics.Warning(', 'if (false)\n                    script.Diagnostics.Warning('),
    ('a namespace used in code is not linked to it', 'Parse/Namespaces.cs',
     'script.Elements.AddDeclarationCall(info, new DeclarationCall(range, false));', '{ }'),
    ('the editor is told the library\'s items are in Library', 'Parse/Namespaces.cs',
     'info.FullName.Length > 0 && info != LibraryRoot', 'info.FullName.Length > 0'),
    ('the editor is not told of Library', 'Parse/Namespaces.cs',
     '        if (UsesLibrary)\n        {\n            found.Add(', '        if (false)\n        {\n            found.Add('),
    # The parser.
    ('namespace blocks are not read', 'Compiler/Parse/Parser.cs',
     'if (IsNamespace())\n                        ParseNamespace(context);', 'if (false)\n                        ParseNamespace(context);'),
    ('a block\'s items are not in it', 'Compiler/Parse/Parser.cs',
     '_namespace = block;', '_namespace = outer;'),
    ('items are not marked with their namespace', 'Compiler/Parse/Parser.cs',
     'context.RootItems[i] = context.RootItems[i] with { Namespace = namespaceSyntax };', '{ }'),
    ('a second \'namespace Name;\' is allowed', 'Compiler/Parse/Parser.cs',
     'if (outer is { FileScoped: true })', 'if (false)'),
    ('a type\'s namespace is not read', 'Compiler/Parse/Parser.cs',
     'while (identifier is not null && identifier.TokenType != TokenType.Define && Is(TokenType.Dot) && Is(TokenType.Identifier, 1))',
     'while (false)'),
    # Names in code and types.
    ('a namespace after a namespace is looked for around the code', 'Parse/ExpressionTree.cs',
     '? outer.Children.GetValueOrDefault(_name)', '? namespaces.Find(tcParseInfo.Scope, _name)'),
    ('a qualified type is looked for around the code', 'Parse/Types/Semantics/TypeFromContext.cs',
     'providers = info.Members.TypesFromName(typeContext.Identifier.GetText());', 'providers = scope.TypesFromName(typeContext.Identifier.GetText());'),
    ('a namespace\'s name alone gives the plain error', 'Parse/ParseInfo.cs',
     'if (TranslateInfo.Namespaces.Find(scope, name) is NamespaceInfo info)', 'if (false && TranslateInfo.Namespaces.Find(scope, name) is NamespaceInfo info)'),
    # Events, sequences and machines.
    ('a listener only looks at its own namespace', 'Parse/Events/Events.cs',
     'for (var scope = rootScope; scope is not null; scope = scope.Parent)\n            foreach (var method in scope.MethodsNamed(name))',
     'for (var scope = rootScope; scope is not null; scope = null)\n            foreach (var method in scope.MethodsNamed(name))'),
    ('events are kept by their names alone', 'Parse/Events/Events.cs',
     'if (!_events.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider))', 'if (!_events.TryAdd(provider.Name, provider))'),
    ('sequences are kept by their names alone', 'Parse/Sequences/Sequences.cs',
     '_sequences.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider);', '_sequences.TryAdd(provider.Name, provider);'),
    ('machines are kept by their names alone', 'Parse/Machines/Machines.cs',
     '_machines.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider);', '_machines.TryAdd(provider.Name, provider);'),
    ('a machine\'s name conflicts with another namespace\'s', 'Parse/Machines/Machines.cs',
     'if (!(scope.NamespaceLayer && passedLayer) && (scope.HasVariableNamed(provider.Name)', 'if ((scope.HasVariableNamed(provider.Name)'),
]


def run(command, cwd):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True, timeout=900)


def main():
    chosen = [int(arg) for arg in sys.argv[1:]] or range(1, len(MUTATIONS) + 1)
    survived = []
    for number in chosen:
        label, relative, old, new = MUTATIONS[number - 1]
        path = SRC / relative
        original = path.read_bytes()
        text = original.decode()
        # The files may be CRLF: match either.
        crlf = '\r\n' in text
        old_text, new_text = (old.replace('\n', '\r\n'), new.replace('\n', '\r\n')) if crlf else (old, new)
        if text.count(old_text) != 1:
            print(f'{number:2} {label}: the line is not there once ({text.count(old_text)})', flush=True)
            survived.append(number)
            continue
        try:
            path.write_bytes(text.replace(old_text, new_text).encode())
            build = run(['dotnet', 'build'], TESTS)
            if build.returncode != 0:
                print(f'{number:2} {label}: KILLED (does not build)', flush=True)
                continue
            test = run(['dotnet', 'test', '--no-build', '--filter', 'FullyQualifiedName~NamespacesTest'], TESTS)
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
