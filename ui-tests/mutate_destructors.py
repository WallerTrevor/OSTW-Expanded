"""Mutation check for destructors and owned fields (#13): breaks one line of the compiler at a time, builds the tests,
runs DestructorsTest and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_destructors.py [number...]

Left out as they change nothing a program can see: the guard in DeleteCleanup.EmitChain against compiling a destructor
inside itself (a destructor that deletes its own class is a recursion error, so such a program never compiles); the
break DeleteCleanup.Emit adds after a case with no actions (every case adds at least one, even a destructor whose
block is empty adds its return marker, and then the switch builder adds the break itself); the '(' after
'destructor' in Parser.IsDestructor (without it, only a type named 'destructor' would read differently); and which
combinations of a generic class's type arguments a delete looks at (DeleteCleanup.Candidates): more of them only add
cases no object reaches."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')

D = 'Parse/Destructors.cs'

MUTATIONS = [
    # What an owned field can be set with (Destructors.OnOwnedValue).
    ('an owned field can be set with +=', D,
     'if (op != AssignmentOperator.Equal)', 'if (false)'),
    ('null is not allowed', D,
     'if (value is NullAction)\n            return;', 'if (false)\n            return;'),
    ('any value is allowed', D,
     'parseInfo.Script.Diagnostics.Error(OwnedValue(field.Name), range);', '{ }'),
    ('the kind is not learned', D,
     'field.OwnedKind = kind;', '{ }'),
    ('two kinds are allowed', D,
     'else if (field.OwnedKind != kind)', 'else if (false)'),
    ('a create action is not recognised', D,
     'KindOfAction.TryGetValue(element.WorkshopFunction.Name, out var kind) ? kind : null;', 'KindOfAction.TryGetValue("", out var kind) ? kind : null;'),
    ('a projectile effect is not an effect', D,
     '        ["Create Projectile Effect"] = Effect,\n', '\n'),
    # Where destructors go.
    ('a second destructor is allowed', D,
     'foreach (var extra in written.Skip(1))', 'foreach (var extra in written.Skip(99))'),
    ('a destructor can have modifiers', D,
     'if (first.Attributes?.AllAttributes.Count > 0)', 'if (false)'),
    ('a destructor can have parameters', D,
     'if (first.Parameters?.Count > 0)', 'if (false)'),
    ('a struct can have a destructor', D,
     'parseInfo.Script.Diagnostics.Error(InStruct(context.Record is not null), destructor.DestructorToken.Range);', '{ }'),
    # Recursion (Destructors.OnDelete).
    ('a delete calls no destructor', D,
     'parseInfo.CurrentCallInfo.Call(destructor.RecursiveHandler, range);', '{ }'),
    ('a class\'s subclasses are not counted', D,
     'candidate == declared || ClassModifiers.Extends(candidate, declared)', 'candidate == declared'),
    ('an interface\'s classes are not counted', D,
     'current.Interfaces.Any(implemented => implemented.Type.Provider.Includes(interfaceType.Provider))', 'false'),
    ('Any is no class', D,
     '        ClassType => false,\n        _ => true', '        ClassType => false,\n        _ => false'),
    ('the destructor\'s calls are not its own', D,
     'Block = new BlockAction(_parseInfo.SetCallInfo(CallInfo).SetThisType(Type), _scope, Context.Block);',
     'Block = new BlockAction(_parseInfo.SetThisType(Type), _scope, Context.Block);'),
    # Destroying.
    ('a dummy bot is destroyed without the check', D,
     'if (kind == DummyBot)', 'if (false)'),
    ('an empty destructor counts', D,
     'public bool IsEmpty => Context.Block?.Statements is null or { Count: 0 };', 'public bool IsEmpty => false;'),
    ('an empty destructor is kept in the chain', D,
     'if (destructor is { IsEmpty: true })\n                destructor = null;', 'if (false)\n                destructor = null;'),
    ('owned fields no create action sets are destroyed', D,
     'variable.Provider is Var { Owned: true, OwnedKind: not null }', 'variable.Provider is Var { Owned: true }'),
    ('classes without a cleanup are in the chain', D,
     'if (destructor is not null || owned.Length > 0)\n                chain.Add(', 'if (true)\n                chain.Add('),
    ('the destructor runs on no object', D,
     'link.Destructor.Call(actionSet.New(reference), link.Relation.Instance);', 'link.Destructor.Call(actionSet, link.Relation.Instance);'),
    ('owned fields are not destroyed', D,
     "Destructors.Destroy(actionSet, ((Var)field.Provider).OwnedKind!, (Element)gettable.GetVariable());", '{ }'),
    ('the base class\'s part is left out', D,
     '        foreach (var current in AndBases(relation))\n        {\n            var destructor',
     '        foreach (var current in AndBases(relation).Take(1))\n        {\n            var destructor'),
    ('the fields are not readable in the destructor', D,
     '_classType.AddObjectVariablesToAssigner(actionSet.ToWorkshop, new(actionSet.CurrentObject), actionSet.IndexAssigner);', '{ }'),
    ('a generic class\'s destructor has no type arguments', D,
     'actionSet.SetThisTypeLinker(TypeLinker).CompileStatement(_provider.Block);', 'actionSet.CompileStatement(_provider.Block);'),
    ('a subroutine name is ignored', D,
     'if (_provider.SubroutineName is null)\n            return null;', 'if (true)\n            return null;'),
    # Which classes, and how the object's class picks (DeleteCleanup).
    ('an abstract class is a candidate', D,
     '.Where(relation => relation.Instance.Provider is not DefinedClassInitializer { IsAbstract: true });', '.Where(relation => true);'),
    ('a class without a cleanup is forgotten', D,
     '                someWithout = true;\n', '\n'),
    ('one cleanup always checks the class', D,
     'new DeleteCleanup(groups, !someWithout && groups.Count == 1)', 'new DeleteCleanup(groups, false)'),
    ('one cleanup for some classes runs for all', D,
     'if (_forEveryClass)', 'if (_groups.Count == 1)'),
    ('the If checks the first class only', D,
     ': Element.Contains(Element.CreateArray(classIds.Select(id => (IWorkshopTree)Element.Num(id)).ToArray()), classOf)));',
     ': Element.Compare(classOf, Operator.Equal, Element.Num(classIds[0]))));'),
    ('classes with the same cleanup are not grouped', D,
     'var group = groups.FirstOrDefault(group => group.Key == key);', 'Group? group = null;'),
    # Keeping the object (DeleteCleanup.IsSteady, Keep).
    ('a delete with only owned fields keeps the object', D,
     'public bool IsSteady(IExpression value) => !RunsDestructors || value is ThisAction ||',
     'public bool IsSteady(IExpression value) => value is ThisAction ||'),
    ('this is kept', D,
     '!RunsDestructors || value is ThisAction ||', '!RunsDestructors ||'),
    ('a global is steady', D,
     'Var: { RequiresCapture: true, Ref: false, IsMacro: false }', 'Var: { Ref: false, IsMacro: false }'),
    ('the kept variable is not set', D,
     'actionSet.AddAction(kept.SetVariable(value));', '{ }'),
    ('the never-set warning is gone', D,
     'if (field.OwnedKind is null && field.DefinedAt is not null)', 'if (false)'),
    # Where owned goes (OwnedComponent, builders).
    ('a static field can be owned', D,
     'componentCollection.IsAttribute(AttributeType.Static) ? Destructors.StaticOwned', 'false ? Destructors.StaticOwned'),
    ('a const can be owned', D,
     'componentCollection.IsComponent<ConstComponent>() ? "A const holds no entity: remove owned"',
     'false ? "A const holds no entity: remove owned"'),
    ('a property can be owned', D,
     'componentCollection.IsComponent<Properties.PropertyComponent>() ? "A property', 'false ? "A property'),
    ('a macro can be owned', D,
     'componentCollection.IsComponent<MacroComponent>() ? "A macro', 'false ? "A macro'),
    ('owned does nothing', D,
     'public void Apply(VarInfo varInfo) => varInfo.Owned = true;', 'public void Apply(VarInfo varInfo) { }'),
    ('an array can be owned', 'Parse/Variables/Builders/ClassVariable.cs',
     'if (_varInfo.Owned && _varInfo.Type is ArrayType)', 'if (false)'),
    ('a struct\'s field can be owned', 'Parse/Variables/Builders/ClassVariable.cs',
     'protected override bool AllowsOwned => _scopeHandler is DefinedClassInitializer;', 'protected override bool AllowsOwned => true;'),
    ('a global can be owned', 'Parse/Variables/Builders/VarBuilder.cs',
     'if (!AllowsOwned)\n                RejectAttributes(new ComponentIdentifier<OwnedComponent>());', 'if (false)\n                RejectAttributes(new ComponentIdentifier<OwnedComponent>());'),
    # Setting owned fields.
    ('an assignment is not checked', 'Parse/Variables/Semantics/SetVariable.cs',
     'Destructors.OnOwnedValue(parseInfo, owned.Var, _value, op, assignmentContext.Value.Range);', '{ }'),
    ('++ is not checked', 'Parse/Variables/Semantics/SetVariable.cs',
     'Destructors.OnOwnedValue(parseInfo, owned.Var, null, AssignmentOperator.AddEqual, increment.Range ?? increment.VariableExpression.Range);', '{ }'),
    ('a starting value is not checked', 'Parse/Variables/User/Var.cs',
     'Destructors.OnOwnedValue(parseInfo, this, InitialValueExpression, AssignmentOperator.Equal, _initialValueContext.Range);', '{ }'),
    # delete (Statement.cs).
    ('a delete is not a call of the destructors', 'Parse/Statement.cs',
     'Destructors.OnDelete(parseInfo, _deleteValue.Type(), deleteContext.DeleteToken.Range);', '{ }'),
    ('the object is never kept', 'Parse/Statement.cs',
     'if (cleanup is not null && !cleanup.IsSteady(_deleteValue))', 'if (false)'),
    ('a second delete runs the cleanup again', 'Parse/Statement.cs',
     'if (cleanup is not null && !classData.UseClassGenerations)', 'if (false)'),
    ('the cleanup never runs', 'Parse/Statement.cs',
     'cleanup?.Emit(actionSet, delete);', '{ }'),
    # Reading (Parser.cs) and the class (DefinedClassProvider.cs).
    ('a class\'s destructor is not read', 'Compiler/Parse/Parser.cs',
     '                else if (IsDestructor())\n                    context.Destructors.Add(ParseDestructor());',
     '                else if (false)\n                    context.Destructors.Add(ParseDestructor());'),
    ('a \'#\' comment before a destructor is not read', 'Compiler/Parse/Parser.cs',
     'while (Is(TokenType.ActionComment)) Consume();\n            ParseAttributes();\n            return IsWord("destructor")',
     'ParseAttributes();\n            return IsWord("destructor")'),
    ('an interface\'s destructor is no error', 'Compiler/Parse/Parser.cs',
     'AddError(IParserError.New(Lexer.ScanTokenAt(Token + MetaCommentLength()).Range, "An interface has no destructor: the classes that implement it have theirs"));', '{ }'),
    ('owned is not read', 'Compiler/Parse/Parser.cs',
     'else if (IsModifierWord("owned")) tokens.Owned = token = Consume();', ''),
    ('a struct\'s destructor is not checked', 'Parse/Types/Structs/User/DefinedStructProvider.cs',
     'Destructors.RejectInStruct(_parseInfo, _context);', '{ }'),
    ('a class has no destructor', 'Parse/Types/Classes/User/DefinedClassProvider.cs',
     'Destructor = Destructors.GetDestructor(this, _parseInfo, _operationalObjectScope, _typeContext.Destructors);', '{ }'),
    # The upstream fix: a '#' comment before a constructor is its documentation (it was a parse error).
    ('a \'#\' comment before a constructor is not read', 'Compiler/Parse/Parser.cs',
     'while (Is(TokenType.ActionComment)) Consume();\n            ParseAttributes();\n            return Is(TokenType.Constructor);',
     'ParseAttributes();\n            return Is(TokenType.Constructor);'),
    ('a constructor\'s comment is not its documentation', 'Parse/Types/Constructors/User/DefinedConstructorInstance.cs',
     'Documentation = provider.Doc?.Description;', '{ }'),
    ('a constructor\'s comment doesn\'t document its parameters', 'Parse/Types/Constructors/User/DefinedConstructorProvider.cs',
     'SubroutineName != null, true, metaComment: Doc, thisRefused:', 'SubroutineName != null, true, thisRefused:'),
    ('an interface constructor\'s error is at its comment', 'Compiler/Parse/Parser.cs',
     'AddError(IParserError.New(Lexer.ScanTokenAt(Token + MetaCommentLength()).Range, "An interface has no constructor',
     'AddError(IParserError.New(CurrentOrLast.Range, "An interface has no constructor'),
    # The upstream fix: each class's fields after those of the classes it extends.
    ('the class it extends is placed later', 'Parse/Workshop/ClassWorkshopInitializer.cs',
     '_initializer.InitCombo(ExtendsCombo);', '{ }'),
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
            test = run(['dotnet', 'test', '--no-build', '--filter', 'FullyQualifiedName~DestructorsTest'], TESTS)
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
