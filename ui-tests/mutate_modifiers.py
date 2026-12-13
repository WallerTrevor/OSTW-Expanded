"""Mutation check for class modifiers (#10): breaks one line of the compiler at a time, builds the tests, runs
ClassModifiersTest and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_modifiers.py [number...]"""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')

MUTATIONS = [
    ('const is not marked const', 'Parse/ClassModifiers.cs',
     'public void Apply(VarInfo varInfo) => varInfo.IsConst = true;', 'public void Apply(VarInfo varInfo) { }'),
    ('readonly is not marked readonly', 'Parse/ClassModifiers.cs',
     'public void Apply(VarInfo varInfo) => varInfo.Readonly = true;', 'public void Apply(VarInfo varInfo) { }'),
    ('constructors can\'t set readonly', 'Parse/ClassModifiers.cs',
     'return parseInfo.TranslateInfo.Types.DefinedTypes.OfType<DefinedClassInitializer>().Any(type =>',
     'return false && parseInfo.TranslateInfo.Types.DefinedTypes.OfType<DefinedClassInitializer>().Any(type =>'),
    ('missing overrides go unreported', 'Parse/ClassModifiers.cs',
     'type.Script.Diagnostics.Error($"{type.Name} doesn\'t override', 'if (false) type.Script.Diagnostics.Error($"{type.Name} doesn\'t override'),
    ('a const value is not checked', 'Parse/Variables/User/Var.cs',
     'if (IsConst && ClassModifiers.ConstValueProblem(', 'if (false && ClassModifiers.ConstValueProblem('),
    ('an abstract method is not virtual', 'Parse/Functions/User/DefinedMethod.cs',
     'Virtual = attributes.IsVirtual || IsAbstract;', 'Virtual = attributes.IsVirtual;'),
    ('a sealed override can be overridden', 'Parse/Functions/User/DefinedMethod.cs',
     'parseInfo.Error($"{OverridingFunction.Provider.ContainingType?.Name}.{Name} is sealed', 'if (false) parseInfo.Error($"{OverridingFunction.Provider.ContainingType?.Name}.{Name} is sealed'),
    ('overrides with actions still run as a macro', 'Parse/Functions/User/DefinedMethod.cs',
     '.Overriders.All(overrider => overrider.Provider.Block is null);', '.Overriders.Any(overrider => overrider.Provider.Block is null);'),
    ('a macro abstract method keeps the base option', 'Parse/Functions/Builder/User/Macro.cs',
     'if (!macro.Provider.IsAbstract)\n                allOptions.Add', 'if (true)\n                allOptions.Add'),
    ('one override reads no fields', 'Parse/Functions/Builder/User/UserFunctionController.cs',
     'if (_function.Provider.IsAbstract && _allVirtualOptions.Count == 1', 'if (false && _allVirtualOptions.Count == 1'),
    ('an abstract method is a switch option', 'Parse/Functions/Builder/User/UserFunctionController.cs',
     'if (!function.Provider.IsAbstract)\n                _allVirtualOptions.Add', 'if (true)\n                _allVirtualOptions.Add'),
    ('a sealed class can be extended', 'Parse/Types/Classes/User/DefinedClassProvider.cs',
     '_parseInfo.Script.Diagnostics.Error($"{sealedClass.Name} is sealed', 'if (false) _parseInfo.Script.Diagnostics.Error($"{sealedClass.Name} is sealed'),
    ('an abstract class can be made', 'Parse/Types/Semantics/CreateObjectAction.cs',
     'if (CreatingObjectOf is ClassType { Provider: DefinedClassInitializer { IsAbstract: true } abstractClass })',
     'if (false && CreatingObjectOf is ClassType { Provider: DefinedClassInitializer { IsAbstract: true } abstractClass })'),
    ('a middle override is not dispatched', 'Parse/Types/Classes/User/DefinedClass.cs',
     '(provider.Virtual || provider.OverridingFunction is not null)', '(provider.Virtual)'),
    ('an interface collects abstract methods', 'Parse/Interfaces/Interfaces.cs',
     'if (implementation is null || containingType is null || implementation.Provider.IsAbstract)', 'if (implementation is null || containingType is null)'),
    ('abstract is not a word before a method', 'Compiler/Parse/Parser.cs',
     'else if (IsModifierWord("abstract")) tokens.Abstract', 'else if (false && IsModifierWord("abstract")) tokens.Abstract'),
    ('readonly is not checked on assignment', 'Parse/Variables/Semantics/Resolve/VariableResolve.cs',
     'else if (SetVariable.Calling is VariableInstance { Var.Readonly: true } readonlyVariable', 'else if (false && SetVariable.Calling is VariableInstance { Var.Readonly: true } readonlyVariable'),
    ('subclass constructors can\'t set readonly', 'Parse/ClassModifiers.cs',
     '(type == declaring || Extends(type, declaring))', '(type == declaring)'),
    ('any constructor can set readonly', 'Parse/ClassModifiers.cs',
     '(type == declaring || Extends(type, declaring)) && type.Constructors', 'true && type.Constructors'),
    ('no warning for an abstract class\'s constructor', 'Parse/Types/Classes/User/DefinedClassProvider.cs',
     'if (IsAbstract)\n                    foreach (var constructor in _typeContext.Constructors)', 'if (false)\n                    foreach (var constructor in _typeContext.Constructors)'),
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
            test = run(['dotnet', 'test', '--no-build', '--filter', 'FullyQualifiedName~ClassModifiersTest|FullyQualifiedName~InterfacesTest'], TESTS)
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
