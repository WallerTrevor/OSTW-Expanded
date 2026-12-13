"""Mutation check for extension methods (#11): breaks one line of the compiler at a time, builds the tests, runs
ExtensionMethodsTest and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_extensions.py [number...]"""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')

MUTATIONS = [
    ('this is not read in a parameter list', 'Compiler/Parse/Parser.cs',
     'else if (parameter && ParseOptional(TokenType.This, out token)) tokens.This = token;',
     'else if (false && parameter && ParseOptional(TokenType.This, out token)) tokens.This = token;'),
    ('a parameter list can\'t start with this', 'Compiler/Parse/Parser.cs',
     'Is(TokenType.In) || Is(TokenType.This) || Is(TokenType.At)', 'Is(TokenType.In) || Is(TokenType.At)'),
    ('the first parameter is never this', 'Parse/Parameters/ParameterProvider.cs',
     'This = context[i].Attributes?.This is not null && ExtensionMethods.CheckThis(parseInfo, context[i], i, thisRefused)',
     'This = false'),
    ('a function is never an extension method', 'Parse/Functions/User/DefinedMethod.cs',
     'IsExtension = ParameterProviders.Length > 0 && ParameterProviders[0].Attributes.This;', 'IsExtension = false;'),
    ('this can go on any parameter', 'Parse/ExtensionMethods.cs',
     'if (index != 0)\n        {\n            parseInfo.Error(NotFirst', 'if (false)\n        {\n            parseInfo.Error(NotFirst'),
    ('this can go in a class, constructor, event...', 'Parse/ExtensionMethods.cs',
     'if (refused is not null)\n        {', 'if (false)\n        {'),
    ('this can go with ref', 'Parse/ExtensionMethods.cs',
     'if (parameter.Attributes.Ref is not null)\n        {', 'if (false)\n        {'),
    ('this can have a default', 'Parse/ExtensionMethods.cs',
     'if (parameter.InitialValue is not null)\n            parseInfo.Error(', 'if (false)\n            parseInfo.Error('),
    ('the type\'s own method does not win', 'Parse/ExtensionMethods.cs',
     'if (receiverScope.GetAllVariables(name, true).Any())\n            return null;', 'if (false)\n            return null;'),
    ('a function\'s name before the dot is a value', 'Parse/ExtensionMethods.cs',
     'if (receiver is null or CallMethodGroup || receiver.Type() is not CodeType receiverType)',
     'if (receiver is null || receiver.Type() is not CodeType receiverType)'),
    ('a value of the wrong type is not refused', 'Parse/ExtensionMethods.cs',
     'var fitting = methods.Where(method => Fits(FirstType(deltinScript, method), receiverType)).ToArray();',
     'var fitting = methods.ToArray();'),
    ('an array of a type argument fits nothing', 'Parse/ExtensionMethods.cs',
     'return valueType is ArrayType valueArray && Fits(parameterArray.ArrayOfType, valueArray.ArrayOfType);', 'return false;'),
    ('the value is not given first', 'Parse/ExtensionMethods.cs',
     'var values = new List<ParameterValue> { new(null, new ReceiverSyntax(new ExtensionReceiver(receiver), receiverPart.GetRange())) };',
     'var values = new List<ParameterValue>();'),
    ('the wrong count counts the value before the dot', 'Parse/ExtensionMethods.cs',
     'BadParameterCount = $"No overload of {name} takes {call.Parameters.Count} values after the one it is called on"',
     'BadParameterCount = "No overloads for the method \'" + name + "\' has {0} parameters."'),
    ('the value before the dot is worked out again', 'Parse/ExtensionMethods.cs',
     'public IWorkshopTree Parse(ActionSet actionSet) => actionSet.CurrentObject;', 'public IWorkshopTree Parse(ActionSet actionSet) => Receiver.Parse(actionSet);'),
    ('no warning for a method the type has', 'Parse/ExtensionMethods.cs',
     'if (members is null || !members.GetAllVariables(method.Name, true).Any())\n                return;', 'if (true)\n                return;'),
    ('a first parameter that takes null still warns', 'Parse/NullSafety.cs',
     'if (index + 1 < parts.Length && parts[index + 1] is CallMethodAction { Extension.TakesNull: true })',
     'if (false && index + 1 < parts.Length && parts[index + 1] is CallMethodAction { Extension.TakesNull: true })'),
    ('every first parameter takes null', 'Parse/ExtensionMethods.cs',
     'public bool TakesNull => Result?.Function is DefinedMethodInstance method && method.ParameterVars[0].Provider is Var { Nullable: true };',
     'public bool TakesNull => true;'),
    ('the part before the dot is not accepted', 'Parse/ExpressionTree.cs',
     '                tcParseInfo.Parent?.RetrievedExtensionReceiver();\n', '                { }\n'),
    ('calls after a dot never look for extension methods', 'Parse/Functions/Semantics/CallMethod.cs',
     'if (receiver is not null && ExtensionMethods.TryCall(', 'if (false && ExtensionMethods.TryCall('),
    ('completion never offers extension methods', 'Parse/ExtensionMethods.cs',
     'if (!all.Any || value is null or CodeType or CallMethodGroup)\n            return completion;',
     'if (true)\n            return completion;'),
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
            test = run(['dotnet', 'test', '--no-build', '--filter', 'FullyQualifiedName~ExtensionMethodsTest'], TESTS)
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
