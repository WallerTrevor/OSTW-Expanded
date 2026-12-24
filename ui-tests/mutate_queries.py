"""Mutation check for entity queries (#32: Parse/Types/Classes/EntityQueries.cs): breaks one place of the compiler at a
time, builds the tests, runs EntityQueriesTest and reports whether the tests caught it. The files are put back after
each, and at the end.
Usage: python3 mutate_queries.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- The hovers and completions (VS Code): QueryValue's GetLabel, GetCompletion and Documentation, and the documentation
  text of All, Count, Where and its condition.
- QueryValue's GetAssigner: IVariableInstance needs one, and nothing calls it, as UseDefaultVariableAssigner is false.
- The editor's parts (UiCompile's queries, UiSyntax's lambda bodies, the cards, rows, help and picker) are left to the
  browser test, test_queries.py, as are the words of the inner-lambda error: the unit test compares with Message itself.
- ".Distinct()" in IdsOf: a class that isn't generic has one relation, and generic classes have no queries.
- "inner <= 0" in CheckOuterValue: with the innermost array lambda first, the loop over the ones outside it runs 0 times.
- ReferenceEquals(parameter, variable.Provider) against matching by name: in the outer lambda its name is its parameter.
- "CanBeIndexed = false" (survives): nothing reads a variable instance's CanBeIndexed, only VariableResolveOptions'. Kept
  as WorkSpread's work queues have it.
- The check in EntityQueriesComponent.Add that a place is kept once (survives): nothing was found that calls a query's
  Call twice at one place (lambdas are parsed once, macros where they are declared, a rule template's rules from one
  parse: ForTheEditor checks the template's use is kept once). Kept as a guard: a place kept twice would only make the
  editor's "Uses (n)" count it twice.

The first run (70 mutations) left 15. Two are the ones above; the others got tests: a generic class's QueryNames and
message, the costs of a class never made, the hovers, Where of an interface nobody implements, a foreach over another
array, a foreach in a recursive method (with a subroutine name: the emulator runs recursion without one wrong), Sort and
All on arrays, an outer lambda that isn't an array function's, and the references the generations check skips (made
from the index, or from an inner array over an outer value) and keeps (made with each array function outside lambdas).
"""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~EntityQueriesTest'

Q = 'Parse/Types/Classes/EntityQueries.cs'
D = 'Parse/Types/Classes/User/DefinedClass.cs'
I = 'Parse/Interfaces/Interfaces.cs'
A = 'Parse/Types/Global/Array/ArrayType.cs'
G = 'Parse/Types/Global/Array/GenericSortFunction.cs'
L = 'Parse/Lambda/Portable.cs'
ACT = 'Parse/Lambda/Action.cs'
AL = 'Parse/Lambda/ArrayLambdas.cs'
PI = 'Parse/ParseInfo.cs'
V = 'Parse/Workshop/ValidateReference.cs'
PB = 'Parse/PatternBuilders.cs'

TAKEN = 'scope.HasVariableNamed(name) || scope.MethodsNamed(name).Length > 0'
ALL_NONE = '        if (ids.Length == 0)\n            return Element.EmptyArray();\n        var classData = actionSet.DeltinScript.GetComponent<ClassData>();\n'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Making them.
    ('All is not made', Q, 'if (!Taken(staticScope, AllName))', 'if (false)'),
    ('Count is not made', Q, 'if (!Taken(staticScope, CountName))', 'if (false)'),
    ('Where is not made', Q, 'if (!Taken(staticScope, WhereName))', 'if (false)'),
    ('All is made though the name is taken', Q, 'if (!Taken(staticScope, AllName))', 'if (true)'),
    ('Count is made though the name is taken', Q, 'if (!Taken(staticScope, CountName))', 'if (true)'),
    ('Where is made though the name is taken', Q, 'if (!Taken(staticScope, WhereName))', 'if (true)'),
    ("a method doesn't take a name", Q, TAKEN, 'scope.HasVariableNamed(name)'),
    ("a variable doesn't take a name", Q, TAKEN, 'scope.MethodsNamed(name).Length > 0'),
    ("Where's condition is not an array function's lambda", Q, 'PortableLambdaType.CreateArrayElementType(supplier.Boolean(), type)',
     'PortableLambdaType.CreateConstantType(supplier.Boolean(), type)'),
    ("Where's uses are not kept", Q, '                    parseInfo.TranslateInfo.GetComponent<EntityQueriesComponent>().Add(type, WhereName, parseInfo.Script, range);\n', ''),
    ('a generic class has queries', D, '            if (Generics.Length == 0)\n                EntityQueries.AddTo', '            if (true)\n                EntityQueries.AddTo'),
    ('classes have no queries', D, '            if (Generics.Length == 0)\n                EntityQueries.AddTo(StaticScope, this, _parseInfo.TranslateInfo.Types);\n', ''),
    ('interfaces have no queries', I, '        EntityQueries.AddTo(_staticScope, this, supplier);\n', ''),

    # For the editor.
    ("QueryNames: a class's own Where is a query", Q, 'scope.MethodsNamed(name).Any(method => method is QueryWhere)', 'scope.MethodsNamed(name).Any()'),
    ("QueryNames: a class's own All or Count is a query", Q, 'scope.GetAllVariables(name, false).Any(variable => variable is QueryValue)', 'scope.GetAllVariables(name, false).Any()'),
    ('ClassesOf: an abstract class is one', Q, '.Where(initializer => !initializer.IsAbstract && initializer.WorkingInstance', '.Where(initializer => initializer.WorkingInstance'),
    ('ClassesOf: every class is one', Q, 'initializer.WorkingInstance is CodeType instance && instance.Implements(type))', 'initializer.WorkingInstance is CodeType instance)'),
    ("Costs: Where's is All's", Q, 'return (all, count, all + 1);', 'return (all, count, all);'),
    ('Costs: none are given', Q, 'return (all, count, all + 1);', 'return null;'),
    ('Costs: none made costs nothing', Q, '            return (1, 1, 1);\n', '            return (0, 0, 0);\n'),
    ("All's and Count's uses are not kept", Q, '        parseInfo.TranslateInfo.GetComponent<EntityQueriesComponent>().Add(_type, Name, parseInfo.Script, callRange);\n', ''),
    ("All and Count aren't called as variables", Q, '        IVariableInstance.Call(this, parseInfo, callRange);\n', ''),
    ('Uses: classes are told apart by instance', Q, '? classType.Provider == otherClass.Provider', '? classType == otherClass'),
    ('Uses: a place is kept twice', Q, 'if (!_uses.Any(use => use.Script == script && use.Range.Start.Equals(range.Start)))', 'if (true)'),

    # Which objects.
    ("IdsOf: an abstract class's ID is one", Q, ' && relation.Instance.Provider is not DefinedClassInitializer { IsAbstract: true })', ')'),
    ('IdsOf: classes that extend it are left out', Q, '.Where(relation => relation.Instance.Implements(type) && ',
     '.Where(relation => relation.Instance.Implements(type) && relation.Instance.Name == type.Name && '),
    ('IsOneOf: one ID is an Array Contains', Q, 'IWorkshopTree classId) => ids.Length == 1', 'IWorkshopTree classId) => ids.Length == 0'),
    ('IsOneOf: the first ID is left out', Q, 'Element.CreateArray(ids.Select(', 'Element.CreateArray(ids.Skip(1).Select('),
    ('Slots: the class index is not read', Q, 'IsOneOf(ids, Element.ValueInArray(classIndexes, Element.ArrayElement()))', 'IsOneOf(ids, Element.ArrayElement())'),
    ("Slots: Where's condition is Or", Q, 'test = Element.And(test, condition(Element.ArrayElement()));', 'test = Element.Or(test, condition(Element.ArrayElement()));'),
    ("Slots: Where's condition is left out", Q, '        if (condition is not null)\n            test = Element.And', '        if (false)\n            test = Element.And'),
    ('Slots: class IDs, not slots', Q, 'return Element.Filter(Element.Map(classIndexes, Element.ArrayIndex()), test);', 'return Element.Filter(classIndexes, test);'),
    ('References: no generations', Q, 'static Element References(ClassData classData, Element slots) => classData.UseClassGenerations',
     'static Element References(ClassData classData, Element slots) => false'),
    ("References: the generation isn't read", Q, 'Element.ValueInArray(classData.ClassGenerations.Get(), Element.ArrayElement()), Element.Num(0))', 'Element.Num(0), Element.Num(0))'),
    ('All: none made is not the empty array', Q, ALL_NONE + '        return List(References(',
     '        var classData = actionSet.DeltinScript.GetComponent<ClassData>();\n        return List(References('),
    ('Count: none made is not 0', Q, '        if (ids.Length == 0)\n            return Element.Num(0);\n', ''),
    ('Count counts every slot', Q, 'return Element.CountOf(Element.Filter(classData.ClassIndexes.Get(), IsOneOf(ids, Element.ArrayElement())));',
     'return Element.CountOf(classData.ClassIndexes.Get());'),
    ('Where: none made is not the empty array', Q, ALL_NONE + '        Element Test', '        var classData = actionSet.DeltinScript.GetComponent<ClassData>();\n        Element Test'),
    ('Where: with generations the slots are filtered', Q, 'return List(classData.UseClassGenerations\n            ? Element.Filter', 'return List(false\n            ? Element.Filter'),
    ("Where: with generations the condition isn't checked", Q, 'Element.Filter(References(classData, Slots(classData, ids, null)), Test(Element.ArrayElement()))',
     'References(classData, Slots(classData, ids, null))'),
    ('All and Count can be set', Q, 'CanBeSet = false', 'CanBeSet = true'),
    ('All and Count can be indexed', Q, 'CanBeIndexed = false', 'CanBeIndexed = true'),

    # foreach works the list out once.
    ("All's list isn't marked for foreach", Q, 'return List(References(classData, Slots(classData, ids, null)));', 'return References(classData, Slots(classData, ids, null));'),
    ("Where's list isn't marked for foreach", Q, 'return List(classData.UseClassGenerations', 'return (classData.UseClassGenerations'),
    ("Keep: the list isn't kept", Q, '        actionSet.AddAction(kept.SetVariable((Element)list));\n        return kept.Get();', '        return list;'),
    ('IsList: every array is a list', Q, 'public static bool IsList(IWorkshopTree value) => _lists.TryGetValue(value, out _);', 'public static bool IsList(IWorkshopTree value) => true;'),
    ("foreach doesn't keep a query's list", PB, '            else if (EntityQueries.IsList(array) && !recursive)\n                array = EntityQueries.Keep(actionSet, array);\n', ''),
    ('a recursive foreach keeps it', PB, 'else if (EntityQueries.IsList(array) && !recursive)', 'else if (EntityQueries.IsList(array))'),

    # Arrays' Where, Sort, Any and All.
    ('arrays have no Where', A, 'aliases: ["Filter", "Where"]', 'aliases: ["Filter"]'),
    ('arrays have no Filter', A, 'aliases: ["Filter", "Where"]', 'aliases: ["Where"]'),
    ('arrays have no Sort', A, 'aliases: ["Sort"]', 'aliases: []'),
    ('arrays have no Any', A, 'aliases: ["Any"]', 'aliases: []'),
    ('arrays have no All', A, 'aliases: ["All"]', 'aliases: []'),
    ('the aliases are not added', G, '            foreach (var alias in aliases)\n                AddWithName(addToScope, supplier, alias);\n', ''),

    # A lambda's value read in an inner array function's lambda.
    ("an array function's value => lambda isn't for array elements", G, 'PortableLambdaType.CreateArrayElementType(funcType, arrayType.ArrayOfType))',
     'PortableLambdaType.CreateConstantType(funcType, arrayType.ArrayOfType))'),
    ("an array function's (value, index) => lambda isn't for array elements", G, 'PortableLambdaType.CreateArrayElementType(funcType, arrayType.ArrayOfType, supplier.Number()))',
     'PortableLambdaType.CreateConstantType(funcType, arrayType.ArrayOfType, supplier.Number()))'),
    ("a lambda type made for a generic's loses ForArrayElements", L, '                parameterTypesKnown: ParameterTypesKnown))\n            { ForArrayElements = ForArrayElements };',
     '                parameterTypesKnown: ParameterTypesKnown));'),
    ("CreateArrayElementType isn't for array elements", L, ')) { ForArrayElements = true };', '));'),
    ("a lambda doesn't take ForArrayElements from its type", ACT, 'ForArrayElements = expectingType?.ForArrayElements ?? false;', 'ForArrayElements = false;'),
    ("an outer lambda's value isn't checked", PI, '            Lambda.ArrayLambdas.CheckOuterValue(_parseInfo, Variable, _name, CallRange);\n', ''),
    ('the inner lambda is the outermost', AL, 'Array.FindLastIndex(trackers, tracker => tracker is LambdaAction { ForArrayElements: true })',
     'Array.FindIndex(trackers, tracker => tracker is LambdaAction { ForArrayElements: true })'),
    ("the inner lambda's own values are checked", AL, 'for (int i = 0; i < inner; i++)', 'for (int i = 0; i <= inner; i++)'),
    ("an outer lambda that isn't an array function's counts", AL, 'trackers[i] is LambdaAction { ForArrayElements: true, Parameters: not null } outer',
     'trackers[i] is LambdaAction { Parameters: not null } outer'),
    ('an index is said to be the value', AL, 'Message(name, isIndex: parameter == 1)', 'Message(name, isIndex: false)'),

    # Checking references in an array function's lambda (with class generations).
    ("a lambda's reference is checked before the statement", V, '        if (UsesArrayElement(validatePointer))\n            return;\n', ''),
    ("Current Array Index isn't an array function's", V, 'element.Function.Name is "Current Array Element" or "Current Array Index"', 'element.Function.Name is "Current Array Element"'),
    ("an array function's own Current Array Element counts", V, '(ArrayFunctions.Contains(element.Function.Name) ? element.ParameterValues.Take(1) : element.ParameterValues)', 'element.ParameterValues'),
    ("an array function's array isn't looked in", V, 'element.ParameterValues.Take(1) : element.ParameterValues', 'element.ParameterValues.Take(0) : element.ParameterValues'),
    ('Sorted Array is not an array function', V, '"Mapped Array", "Sorted Array", ', '"Mapped Array", '),
    ('Is True For All is not an array function', V, ', "Is True For Any", "Is True For All"]', ', "Is True For Any"]'),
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
                print(f'{number:3} {MUTATIONS[number - 1][0]}: the place is there {counts} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    for number in chosen:
        label = MUTATIONS[number - 1][0]
        path, original, text, counts = mutated(number)
        if text is None:
            print(f'{number:3} {label}: the place is not there once ({counts})', flush=True)
            survived.append(number)
            continue
        try:
            path.write_bytes(text.encode())
            build = run(['dotnet', 'build'], TESTS)
            if build.returncode != 0:
                print(f'{number:3} {label}: KILLED (does not build)', flush=True)
                continue
            test = run(['timeout', '600', 'dotnet', 'test', '--no-build', '--filter', FILTER], TESTS)
            failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith('Failed ')]
            if test.returncode != 0:
                print(f'{number:3} {label}: KILLED by {len(failed)}: {"; ".join(failed)[:300]}', flush=True)
            else:
                print(f'{number:3} {label}: SURVIVED', flush=True)
                survived.append(number)
        finally:
            path.write_bytes(original)
    print('survived:', survived or 'none', flush=True)
    run(['dotnet', 'build'], TESTS)


if __name__ == '__main__':
    main()
