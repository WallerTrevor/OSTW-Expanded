"""Mutation check for constraints on type parameters (#16, where T : Damageable): breaks one line of the compiler at a
time, builds the tests, runs GenericConstraintsTest (with InterfacesTest, as a T value is one of its interfaces) and
reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_constraints.py [number...]   (--check: only say whether each line is there once)

Left out as they change nothing a program can see: IsWhereClause without its ':' check (after a type's name and what
it extends, or a method's parameters, nothing else is 'where' and a name); the possessive of a missing owner ("its":
every type parameter is given its owner first); Mismatch skipping an unknown type (an unknown type implements anything,
so nothing would be said anyway); ObjectScope's early return for a class alone (the copy it skips holds the same
members); GetObjectScope waiting until the constraints are read (they are read before anything uses the type
parameter); and leaving out an interface's method that the class constraint, or another interface, already gives (the
call finds the first of two alike, the same method: only completion would list it twice). The editor's export (UiSyntax: constraints, closeR, and ParametersClose for it) and its card, dialog,
badge, picker group and hover are checked by the browser test, test_constraints.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~GenericConstraintsTest|FullyQualifiedName~InterfacesTest'

P = 'Compiler/Parse/Parser.cs'
G = 'Parse/GenericConstraints.cs'
A = 'Parse/Types/Generics/AnonymousType.cs'
H = 'Parse/Types/Semantics/TypeHelpers.cs'
F = 'Parse/Types/Semantics/TypeFromContext.cs'
O = 'Parse/Parameters/Overload Chooser/OverloadChooser.cs'
C = 'Parse/Types/Classes/User/DefinedClassProvider.cs'
S = 'Parse/Types/Structs/User/DefinedStructProvider.cs'
M = 'Parse/Functions/User/DefinedMethod.cs'
E = 'Parse/ExpressionTree.cs'
X = 'Parse/Expression.cs'
L = 'Parse/LabelInfo.cs'

MUTATIONS = [
    # Reading the code (Parser.cs).
    ("'where' is never read", P,
     'bool IsWhereClause() => IsWord("where") && Is(TokenType.Identifier, 1) && Is(TokenType.Colon, 2);', 'bool IsWhereClause() => false;'),
    ('a where clause has one type', P,
     'do types.Add(ParseType());\n                while (ParseOptional(TokenType.Comma));\n                clauses.Add(', 'types.Add(ParseType());\n                clauses.Add('),
    ('one where clause at most', P,
     'while (IsWhereClause())\n            {\n                var where = Consume();', 'if (IsWhereClause())\n            {\n                var where = Consume();'),
    ("a class's where clause is not read", P,
     '            var constraints = ParseWhereClauses();\n\n            // Start the class group.', '            var constraints = new List<WhereClause>();\n\n            // Start the class group.'),
    ("a class's where clause is not kept", P,
     'Sealed = @sealed,\n                Constraints = constraints', 'Sealed = @sealed'),
    ("a record's where clause is not read", P,
     'record.CloseParen = ParseExpected(TokenType.Parentheses_Close);\n            var constraints = ParseWhereClauses();',
     'record.CloseParen = ParseExpected(TokenType.Parentheses_Close);\n            var constraints = new List<WhereClause>();'),
    ("a method's where clause is not read", P,
     '                var closeParen = ParseExpected(TokenType.Parentheses_Close);\n\n                // Its type parameters\' constraints: where T : Damageable.\n                var constraints = ParseWhereClauses();',
     '                var closeParen = ParseExpected(TokenType.Parentheses_Close);\n\n                // Its type parameters\' constraints: where T : Damageable.\n                var constraints = new List<WhereClause>();'),

    # Where the clauses are read into the type parameters.
    ("a class's clauses are not read", C,
     'GenericConstraints.Resolve(_parseInfo, _operationalStaticScope, GenericTypes, _typeContext.Constraints, Name);', '{ }'),
    ("a struct's clauses are not read", S,
     'GenericConstraints.Resolve(_parseInfo, _staticScope, GenericTypes, _context.Constraints, Name);', '{ }'),
    ("a method's clauses are not read", M,
     'GenericConstraints.Resolve(parseInfo, _methodScope, GenericTypes, context.Constraints, Name);', '{ }'),

    # Reading a clause (GenericConstraints.cs).
    ('the owner is not known for messages', G,
     'typeParameter.ConstraintOwner = ownerName;', '{ }'),
    ("'where' is not a keyword", G,
     'parseInfo.Script.AddToken(clause.Where.Range, SemanticTokenType.Keyword);', '{ }'),
    ('no type parameters says which it has', G,
     '? $"{ownerName} has no type parameters, so it can\'t have a where clause"', '? $"{ownerName} has no type parameter called {name}: it has "'),
    ('two clauses for one type parameter are fine', G,
     'else if (!constrained.Add(typeParameter))', 'else if (false && !constrained.Add(typeParameter))'),
    ('any type can be a constraint', G,
     'if (type is not InterfaceType && type is not DefinedClass)', 'if (false)'),
    ('a constraint twice is fine', G,
     'else if (typeParameter.Constraints.Any(other => other.Is(type)))', 'else if (false)'),
    ('two classes are fine', G,
     'else if (type is DefinedClass && typeParameter.Constraints.OfType<DefinedClass>().FirstOrDefault() is { } other)', 'else if (false && typeParameter.Constraints.OfType<DefinedClass>().FirstOrDefault() is { } other)'),
    ('a constraint is not kept', G,
     '                else\n                    typeParameter.Constraints.Add(type);', '                else { }'),
    ('T in a where clause is not a use of T', G,
     'typeParameter?.Call(parseInfo, clause.TypeParameter.Range);', '{ }'),
    ('the clauses are never done', G,
     'typeParameter.SetConstraintsResolved();', '{ }'),

    # A type given for T (GenericConstraints.cs, TypeFromContext.cs, OverloadChooser.cs).
    ('a type given for T is not checked', G,
     '            if (Mismatch(typeParameter, type) is { } message)\n                parseInfo.Error(message, range);', '            { }'),
    ('a type given for T is checked before every clause is read', G,
     '        parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.PostMeta, () =>\n        {\n            if (Mismatch(typeParameter, type) is { } message)\n                parseInfo.Error(message, range);\n        });',
     '        {\n            if (Mismatch(typeParameter, type) is { } message)\n                parseInfo.Error(message, range);\n        }'),
    ('a class constraint is said as an interface', G,
     '? $"be {constraint.GetName()} or a class that extends it"', '? $"implement {constraint.GetName()}"'),
    ('another type parameter is said as any type', G,
     'if (type is AnonymousType other)\n            return', 'if (false && type is AnonymousType other)\n            return'),
    ("Healers's", G,
     'name.EndsWith(\'s\') ? name + "\'" : name + "\'s"', 'name + "\'s"'),
    ("a type reference's T is not checked", F,
     'GenericConstraints.CheckArgument(parseInfo, typeArg, type, errorRange);', '{ }'),
    ("a method call's T is not checked", O,
     'GenericConstraints.CheckArgument(_parseInfo, typeArg, inferred, _inferenceErrorRange);', '{ }'),

    # What a T value is and has.
    ('a T value is not one of its constraints', H,
     '|| GenericConstraints.Implements(baseType, otherType)))', '))'),
    ("T's variables can't be set through it", A,
     'if (Constraints.Count > 0)\n                AsReferenceResetSettability = true;', 'if (false)\n                AsReferenceResetSettability = true;'),
    ('T is never followed past a link', G,
     'for (int step = 0; step < 16 && type is AnonymousType; step++)', 'for (int step = 0; step < 0 && type is AnonymousType; step++)'),
    ("a.b takes one step through a type parameter, again", E,
     'var type = GenericConstraints.RealType(Tree[i].Type(), actionSet.ThisTypeLinker);', 'var type = Tree[i].Type().GetRealType(actionSet.ThisTypeLinker);'),
    ("a call is always the interface's switch", G,
     '            if (RealType(typeParameter, actionSet.ThisTypeLinker) is ClassType classType', '            if (false && RealType(typeParameter, actionSet.ThisTypeLinker) is ClassType classType'),

    # What the editor shows (hovers, labels, messages).
    ("T's hover doesn't say its constraints", A,
     '            // With constraints, its hover says them (GenericConstraints.cs).\n            if (Constraints.Count > 0)', '            // With constraints, its hover says them (GenericConstraints.cs).\n            if (false)'),
    ("a method's label has no where clause", L,
     'builder.Add(" where " + GenericConstraints.Describe(typeArg));', '{ }'),
    ("an unconstrained T's message doesn't say how it gets methods", G,
     '? playerVariables.Child($"player variables ({typeParameter.Name} has no methods: a type parameter gets them from a constraint, as in where {typeParameter.Name} : Damageable)")',
     '? playerVariables'),
    ("an array value's message doesn't say how T gets methods", X,
     '            this.parseInfo = parseInfo;\n        }\n\n        public Scope ReturningScope() => GenericConstraints.ObjectScopeOrPlayerVariables(Type(), parseInfo.TranslateInfo.PlayerVariableScope);',
     '            this.parseInfo = parseInfo;\n        }\n\n        public Scope ReturningScope() => Type()?.GetObjectScope() ?? parseInfo.TranslateInfo.PlayerVariableScope;'),
]


def run(command, cwd):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True, timeout=900)


def mutated(number):
    """The file's path, its bytes, and its text with the mutation made (None when the line is not there once)."""
    label, relative, old, new = MUTATIONS[number - 1]
    path = SRC / relative
    original = path.read_bytes()
    text = original.decode()
    # The files may be CRLF: match either.
    crlf = '\r\n' in text
    old_text, new_text = (old.replace('\n', '\r\n'), new.replace('\n', '\r\n')) if crlf else (old, new)
    count = text.count(old_text)
    return path, original, (text.replace(old_text, new_text) if count == 1 else None), count


def main():
    args = [arg for arg in sys.argv[1:] if arg != '--check']
    chosen = [int(arg) for arg in args] or range(1, len(MUTATIONS) + 1)
    if '--check' in sys.argv:
        for number in chosen:
            count = mutated(number)[3]
            if count != 1:
                print(f'{number:2} {MUTATIONS[number - 1][0]}: the line is there {count} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    for number in chosen:
        label = MUTATIONS[number - 1][0]
        path, original, text, count = mutated(number)
        if text is None:
            print(f'{number:2} {label}: the line is not there once ({count})', flush=True)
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
