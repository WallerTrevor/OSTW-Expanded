"""Mutation check for destructuring (#33): breaks one line of the compiler at a time, builds the tests, runs
DestructuringTest (with DestructorsTest and RecordsTest, for the owned fields' warning and 'with') and reports whether the
tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_destructuring.py [number...]   (--check: only say whether each line is there once)

Left out as they change nothing a program can see: the early return in KeepIfRead when nothing was set yet (the rest
finds nothing to keep then, too); a filtered or sorted struct array given back as it was when nothing in it is kept (its
whole form has the same values); the "anything" answer in Writes for a variable with no place in the workshop (every
variable that can be set has one: only a value that can't be set, or a struct, which is looked into, lacks one); the
check that a new variable of a foreach takes no null check (its value is never written in a tuple value, and
NullSafety.OnDefineValue does nothing without one); the "fewer than 2 values" check of the type the value is expected to
be (parentheses to take apart hold at least two, and 'define (x)' knows no type); the guard on the keys in Collect and
AddForeachValues (only code with errors, which isn't translated, has fewer); the '_' check's look at what comes after it
(only a variable named _ would differ); the type a target that isn't a variable gives the value it expects (only code
with an error, "Expected a variable.", reads otherwise); NullSafety.OnDefineValue's return for a new variable with no
value written (without it, the null checks find nothing in that value, and the flow knows the variable no better than
before); and the end of the file inside parentheses in a lookahead (it ends the loop: an endless one, not a wrong
program, would be the mutation). The editor's export (UiSyntax) and wording are checked by the
browser test, test_destructuring.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~DestructuringTest|FullyQualifiedName~DestructorsTest|FullyQualifiedName~RecordsTest'

P = 'Compiler/Parse/Parser.cs'
D = 'Parse/Destructuring.cs'
L = 'Parse/Loops.cs'
X = 'Parse/Translate.cs'
R = 'Parse/Records/Records.cs'

MUTATIONS = [
    # Reading the code (Parser.cs).
    ('a statement is never taken apart', P,
     'if (IsDestructuring())', 'if (false)'),
    ("'define (' is not seen", P,
     'bool define = Is(TokenType.Define) && Is(TokenType.Parentheses_Open, 1);', 'bool define = false;'),
    ('parentheses followed by anything are taken apart', P,
     'return define || Lookahead(() => SkipTupleParentheses() && Kind.IsAssignmentOperator());', 'return define || Lookahead(() => SkipTupleParentheses());'),
    ('a comma deeper in counts', P,
     'else if (Is(TokenType.Comma) && depth == 1) comma = true;', 'else if (Is(TokenType.Comma)) comma = true;'),
    ('any parentheses in parentheses are taken apart', P,
     'if (Is(TokenType.Parentheses_Open) && Lookahead(() => SkipTupleParentheses() && (Is(TokenType.Comma) || Is(TokenType.Parentheses_Close))))',
     'if (Is(TokenType.Parentheses_Open))'),
    ('parentheses in parentheses need no comma', P,
     'Lookahead(() => SkipTupleParentheses() && (Is(TokenType.Comma) || Is(TokenType.Parentheses_Close)))',
     'Lookahead(() => { SkipTupleParentheses(); return Is(TokenType.Comma) || Is(TokenType.Parentheses_Close); })'),
    ("a name after 'define (' is read as a value", P,
     'if (namesOnly)', 'if (false)'),
    ('a type and a name are read as a value', P,
     'if (Lookahead(() => ParseType().LookaheadValid && Is(TokenType.Identifier) && (Is(TokenType.Comma, 1) || Is(TokenType.Parentheses_Close, 1))))',
     'if (false)'),
    ('_ is read as a variable', P,
     'if (IsWord("_") && (Is(TokenType.Comma, 1) || Is(TokenType.Parentheses_Close, 1)))', 'if (false)'),
    ('only = is read after the parentheses', P,
     'var assignment = Kind.IsAssignmentOperator() ? Consume() : ParseExpected(TokenType.Equal);', 'var assignment = ParseExpected(TokenType.Equal);'),
    ("a foreach doesn't see 'define ('", P,
     'if ((Is(TokenType.Define) && Is(TokenType.Parentheses_Open, 1)) ||', 'if (false ||'),
    ("a foreach doesn't see parentheses to take apart", P,
     '(Is(TokenType.Parentheses_Open) && Lookahead(() => SkipTupleParentheses() && Is(TokenType.In))))', 'false)'),
    ('a foreach takes any parentheses apart', P,
     'Lookahead(() => SkipTupleParentheses() && Is(TokenType.In))', 'Lookahead(() => SkipTupleParentheses())'),

    # The statement (Destructuring.cs).
    ('the value expects no type', D,
     '_value = parseInfo.SetExpectType(_pattern.ExpectedType(parseInfo)).GetExpression(scope, syntax.Value);', '_value = parseInfo.GetExpression(scope, syntax.Value);'),
    ('any operator takes a tuple apart', D,
     'if (syntax.AssignmentToken is not null && syntax.AssignmentToken.TokenType != TokenType.Equal)', 'if (false)'),
    ('a variable that does not exist is taken apart as Any', D,
     'var valueType = MissingVariable.Is(_value) ? parseInfo.TranslateInfo.Types.Unknown() : _value.Type();', 'var valueType = _value.Type();'),
    ("a variable's parts are read after the value", D,
     '_pattern.ParseElements(actionSet, elements);\n        var value = _value.Parse(actionSet);', 'var value = _value.Parse(actionSet);\n        _pattern.ParseElements(actionSet, elements);'),
    ('nothing is kept', D,
     'values[i] = KeepIfRead(actionSet, leaves[i].Value, written, anything);', 'values[i] = leaves[i].Value;'),
    ("a property's set changes nothing", D,
     'anything |= leaves[i].Target.Writes(elements, values[i], written);', 'leaves[i].Target.Writes(elements, values[i], written);'),
    ('the variables are set right to left', D,
     'for (int i = 0; i < leaves.Count; i++)\n            leaves[i].Target.Set(actionSet, elements, values[i]);',
     'for (int i = leaves.Count - 1; i >= 0; i--)\n            leaves[i].Target.Set(actionSet, elements, values[i]);'),
    ('a filtered struct array is kept part by part', D,
     '            case IndexedStructArray indexed:\n                var whole = indexed.Whole();\n                var keptWhole = KeepIfRead(actionSet, whole, written, anything);\n                return ReferenceEquals(keptWhole, whole) ? value : keptWhole;\n',
     ''),
    ('a struct value is not looked into', D,
     'case IStructValue structValue:', 'case IStructValue structValue when false:'),
    ('a struct value keeps what it read', D,
     'return changed ? new LinkedStructValue(values) : value;', 'return value;'),
    ('what was set before is not looked for', D,
     'case Element element when anything ? !IsConstant(element) : written.Any(position => StructAssignerValue.Reads(element, position, null)):',
     'case Element element when anything && !IsConstant(element):'),
    ("after a property's set, only what was set is looked for", D,
     'case Element element when anything ? !IsConstant(element) : written.Any(position => StructAssignerValue.Reads(element, position, null)):',
     'case Element element when written.Any(position => StructAssignerValue.Reads(element, position, null)):'),
    ('numbers are not constants', D,
     'NumberElement or StringElement => true,', 'NumberElement or StringElement => false,'),
    ('vectors are not constants', D,
     'Element { Function.Name: "True" or "False" or "Null" or "Vector" or', 'Element { Function.Name: "True" or "False" or "Null" or "Vectorx" or'),
    ("a constant's values are not looked at", D,
     'element => element.ParameterValues?.All(parameter => parameter is null || IsConstant(parameter)) ?? true,', 'element => true,'),
    ('a value set to itself writes it', D,
     'if (value is Element && StructAssignerValue.SetsItself(gettable, value, elements[this].Target, null))', 'if (false)'),
    ("a struct's values are not written", D,
     'if (gettable is StructAssignerValue structValue)', 'if (gettable is StructAssignerValue structValue && false)'),
    ('a property writes nothing', D,
     '        if (_property is not null)\n            return true;', '        if (_property is not null)\n            return false;'),
    ('a skipped value is worked out', D,
     '    public override void Collect(IWorkshopTree value, List<(Target, IWorkshopTree)> leaves) { }\n', ''),
    ('a typed skip is not checked', D,
     'if (_type is not null && type is not null && !CodeTypeHelpers.DoesTypeImplement(_type, type))', 'if (false)'),
    ("a skip's type is not read", D,
     'if (syntax.Type is not null && syntax.IsSkip && syntax.Type is not ITypeContextHandler { Infer: true })', 'if (false)'),
    ("the type written doesn't win", D,
     'var variableType = _written ?? type ?? parseInfo.TranslateInfo.Types.Any();', 'var variableType = type ?? _written ?? parseInfo.TranslateInfo.Types.Any();'),
    ("a new variable doesn't take the value's type", D,
     'var variableType = _written ?? type ?? parseInfo.TranslateInfo.Types.Any();', 'var variableType = _written ?? parseInfo.TranslateInfo.Types.Any();'),
    ("a foreach's new variables can be set", D,
     'Variable = _inForeach\n', 'Variable = false\n'),
    ('a new typed variable is not checked', D,
     'if (_written is not null && type is not null && !CodeTypeHelpers.DoesTypeImplement(_written, type))', 'if (false)'),
    ('no null checks for a new variable', D,
     'NullSafety.OnDefineValue(parseInfo, Variable, literal, valueRange);', '{ }'),
    ('a new variable starts empty', D,
     '.GetValue(new GettableAssignerValueInfo(actionSet) { InitialValueOverride = value });', '.GetValue(new GettableAssignerValueInfo(actionSet));'),
    ("a recursive method's new variables are not pushed", D,
     'actionSet.RecursiveVariableTracker.Add(gettable);', '{ }'),
    ("a foreach's names read nothing", D,
     'public override void AddForeachValues(ActionSet actionSet, IWorkshopTree value) => actionSet.IndexAssigner.Add(Variable!, value);',
     'public override void AddForeachValues(ActionSet actionSet, IWorkshopTree value) { }'),
    ('a variable that exists is not checked', D,
     'if (type is not null && _type.Operations.GetOperation(AssignmentOperator.Equal, type) is null',
     'if (false && _type.Operations.GetOperation(AssignmentOperator.Equal, type) is null'),
    ('only a type with = goes into a variable', D,
     '&& !(_type.Operations.DefaultAssignment && CodeTypeHelpers.IsCompatibleWithAny(_type) && CodeTypeHelpers.IsCompatibleWithAny(type)))', '&& !(false))'),
    ('no null checks for a variable that exists', D,
     'NullSafety.OnAssign(parseInfo, _resolve, value, true, literal is not null ? valueRange : _range);', '{ }'),
    ('an owned field is not checked', D,
     'if (_resolve.SetVariable?.Calling is VariableInstance { Var.Owned: true } owned)',
     'if (_resolve.SetVariable?.Calling is VariableInstance { Var.Owned: true } owned && false)'),
    ("the tuple value's parts are not given to the checks", D,
     'fits && literalValues?.Length == _items.Length ? literalValues[i] : null,', 'null,'),
    ("a property's set doesn't run", D,
     '_property.Translate(actionSet, null);', '{ }'),
    ('a property is set as a variable', D,
     '_property = Properties.PropertyAssignment.Create(parseInfo, _resolve, AssignmentOperator.Equal, _propertyValue, _range, _range);', '_property = null;'),
    ('no @Inspect log', D,
     'TagRules.LogAssignment(actionSet, _resolve, variable);', '{ }'),
    ("a value that can't be set is still checked", D,
     '        if (!_resolve.DoesResolveToVariable)\n            return;\n', ''),
    ("a property's parts are read as a variable's", D,
     '        if (_property is null)\n            elements[this] = _resolve.ParseElements(actionSet);', '        elements[this] = _resolve.ParseElements(actionSet);'),
    ('a variable that exists expects no type', D,
     'public override CodeType? KnownType(ParseInfo parseInfo) => _resolve.DoesResolveToVariable ? _type : null;',
     'public override CodeType? KnownType(ParseInfo parseInfo) => null;'),
    ('tuples are not taken apart', D,
     'TupleType tuple => [.. tuple.Generics.Select((generic, index) => (TupleType.Key(index), generic))],', 'TupleType tuple => null,'),
    ('any struct is taken apart', D,
     'DefinedStructInstance { Provider.IsRecord: true } record =>', 'DefinedStructInstance record =>'),
    ('records are not taken apart', D,
     'record => [.. record.Variables.Select(variable => (variable.Name, variable.CodeType.GetCodeType(deltinScript)))],', 'record => null,'),
    ("a record's values are taken in another order", D,
     '[.. record.Variables.Select(variable =>', '[.. record.Variables.Reverse().Select(variable =>'),
    ("a value that's neither is not reported", D,
     'parseInfo.Script.Diagnostics.Error($"Only a tuple or a record can be taken apart: {type.GetName()} is neither", valueRange);', '{ }'),
    ('an unknown value is reported', D,
     '            if (type is not null && !CodeTypeHelpers.IsUnknown(type))\n                parseInfo.Script.Diagnostics.Error($"Only a tuple',
     '            if (type is not null)\n                parseInfo.Script.Diagnostics.Error($"Only a tuple'),
    ('the number of values is not checked', D,
     'else if (parts.Length != _items.Length)', 'else if (false)'),
    ('the variables are made only when the value fits', D,
     'for (int i = 0; i < _items.Length; i++)\n        {\n            bool fits', 'for (int i = 0; i < _keys.Length; i++)\n        {\n            bool fits'),
    ('type errors name no value', D,
     '_items[i].Position = i;', '{ }'),
    ('the values are counted from 0 in errors', D,
     'TupleType.Ordinal(Position + 1)', 'TupleType.Ordinal(Position)'),
    ("'an' is never written", D,
     '"aeiouAEIOU".Contains(name.FirstOrDefault()) ? "an " + name : "a " + name;', '"a " + name;'),
    ('new variables in parentheses in parentheses are not found', D,
     'Pattern pattern => pattern.NewTargets(),', 'Pattern pattern => Enumerable.Empty<NewTarget>(),'),
    ("the loop's index is always called item", D,
     'public string IndexName => _pattern.NewTargets().FirstOrDefault()?.Variable?.Name ?? "item";', 'public string IndexName => "item";'),
    ('any value can be looped over', D,
     'parseInfo.Script.Diagnostics.Error($"Only an array\'s values can be taken apart: {arrayType.GetName()} isn\'t one", syntax.Expression.Range);', '{ }'),
    ('a foreach over a variable that does not exist is reported', D,
     'else if (arrayType is not null && !CodeTypeHelpers.IsUnknown(arrayType) && !MissingVariable.Is(array))', 'else if (arrayType is not null && !CodeTypeHelpers.IsUnknown(arrayType))'),
    ('a foreach asks for no types', D,
     '        if (inForeach)\n        {', '        if (false)\n        {'),
    ("a new variable's ? is lost", D,
     'if (syntax.Type is ParseType { Nullable: not null } nullableType)', 'if (syntax.Type is ParseType { Nullable: not null } nullableType && false)'),

    # Loops (Loops.cs).
    ("a for loop's other starts are dropped", L,
     'Initializer = parseInfo.GetStatement(varScope, forContext.Initializer);', '{ }'),
    ("a foreach's values are not given to its names", L,
     'pattern.AddValues(actionSet, foreachBuilder.IndexValue);', '{ }'),

    # Owned fields (Translate.cs).
    ('owned fields are never checked', X,
     'ownedFields.WarnUnset();', '{ }'),
    ('owned fields are checked before the rules are read', X,
     'CollectRules();\n            // Owned fields no create action sets, in the types or the rules (Destructors.cs).\n            if (IsComponent(out OwnedFields ownedFields))\n                ownedFields.WarnUnset();',
     'if (IsComponent(out OwnedFields ownedFields))\n                ownedFields.WarnUnset();\n            CollectRules();'),

    # 'with' (Records.cs).
    ("a variable that does not exist is copied with 'with' as Any", R,
     'if (type is not null && !CodeTypeHelpers.IsUnknown(type) && !MissingVariable.Is(source))', 'if (type is not null && !CodeTypeHelpers.IsUnknown(type))'),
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
