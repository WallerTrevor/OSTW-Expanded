"""Mutation check for tuples and multiple returns (#14): breaks one line of the compiler at a time, builds the tests,
runs TuplesTest and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_tuples.py [number...]   (--check: only say whether each line is there once)

Left out as they change nothing a program can see, or nothing the tests can pin down: TupleType.Ordinal's 11th, 12th
and 13th (no tuple has that many values to name in an error); the "#" that stands for a value with no name in
TupleProviders' cache key (a name can't be empty, so nothing else makes the same key); StructAssignerValue keeping the
indexes only for a struct of more than one value (one value is set once, so the copy would only add an action); the
order Sorted Array gives values of the same rank in the emulator (the workshop's order there is not known, so the
emulator keeps them as they were and no test depends on it); and the editor's export of a tuple value in UiSyntax
(the browser test, test_tuples.py, checks its wording). And three that change actions, not values: the lookahead after
'readonly (' taking anything (a call such as readonly(5); is read again as an expression, so only wrong code reads
differently); a remove-by-index keeping an index that reads only the last array (nothing reads it after that array
changes); and an inner struct's values being read first again when it is set (what they read was kept already, so
nothing more is found)."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')

T = 'Parse/Tuples.cs'
P = 'Compiler/Parse/Parser.cs'
H = 'Parse/Types/Semantics/TypeHelpers.cs'
A = 'Parse/Variables/GettableAssigners/StructAssigner.cs'
S = 'Parse/StructHelper.cs'
B = 'Parse/PatternBuilders.cs'
E = 'Parse/Expression.cs'
M = 'Emulator/EmulateValue.cs'

MUTATIONS = [
    # The tuple types (Tuples.cs).
    ('tuples with other names share one provider', T,
     'var key = string.Join(",", names.Select(name => name ?? "#"));', 'var key = names.Length.ToString();'),
    ('a value with no name is not called Item1', T,
     'VariableMaker.New(name ?? TupleType.Key(index), GenericTypes[index])', 'VariableMaker.New(name ?? "value" + index, GenericTypes[index])'),
    ('the values\' types are not the type arguments', T,
     'new InstanceAnonymousTypeLinker(provider.GenericTypes, types)', 'new InstanceAnonymousTypeLinker(provider.GenericTypes, provider.GenericTypes)'),
    ('no == for tuples', T,
     'Operations.AddTypeOperation(Records.RecordValues.Equality(this, provider.DeltinScript.Types.Boolean()));', '{ }'),
    ('errors call a tuple a struct', T,
     'ObjectScope.ErrorName = "tuple " + GetName();', '{ }'),
    ('the keys count from 0', T,
     'public static string Key(int index) => "Item" + (index + 1);', 'public static string Key(int index) => "Item" + index;'),
    ('a tuple type\'s name leaves out the names', T,
     '(Provider.WrittenNames[index] is string name ? " " + name : "")', '("")'),
    ('values are kept by name', T,
     'new StructSlot(Key(index), variable.GetAssigner)', 'new StructSlot(variable.Name, variable.GetAssigner)'),
    ('a key finds no value', T,
     'key.StartsWith("Item") && int.TryParse(key[4..], out int number) && number >= 1 && number <= Variables.Length ? Variables[number - 1] : null;', 'null;'),
    ('the values are read by name', T,
     'assigner.Add(Variables[i].Provider, structValue.GetGettable(Key(i)));', 'assigner.Add(Variables[i].Provider, structValue.GetGettable(Variables[i].Name));'),
    ('a void value is allowed', T,
     'if (element.Type.IsVoid)', 'if (false)'),
    ('a type\'s names are dropped', T,
     'names[i] = element.Name.Text;', '{ }'),
    ('a name is not colored', T,
     'parseInfo.Script.AddToken(element.Name.Range, SemanticTokenType.Property, TokenModifier.Declaration);', '{ }'),
    ('a name has no hover', T,
     'parseInfo.Script.AddHover(element.Name.Range, new MarkupBuilder().StartCodeLine().Add(types[i].GetName() + " " + names[i]).EndCodeLine());', '{ }'),
    ('a type\'s names are not checked', T,
     'CheckNames(parseInfo, names, context.Elements.Select(element => element.Name?.Range).ToArray());', '{ }'),
    ('a tuple type is never an array', T,
     'for (int i = 0; i < context.ArrayCount; i++)', 'for (int i = 0; i < 0; i++)'),
    ('only written names are compared', T,
     '(names[i] ?? Key(i)) == (names[before] ?? Key(before))', 'names[i] is not null && names[i] == names[before]'),
    ('a doubled position name with no range of its own is missed', T,
     '(ranges[i] ?? ranges[before]) is DocRange range', 'ranges[i] is DocRange range'),
    ('the position message is never given', T,
     'parseInfo.Script.Diagnostics.Error(names[i] is null', 'parseInfo.Script.Diagnostics.Error(false'),
    ('2nd is 2th', T,
     '2 => "nd"', '2 => "th"'),
    # Tuple values (TupleAction).
    ('the values are not given the types they go into', T,
     'if (expected is not null)\n                valueParseInfo = valueParseInfo.SetExpectType(expected.Generics[i]);',
     'if (false)\n                valueParseInfo = valueParseInfo.SetExpectType(expected.Generics[i]);'),
    ('a tuple of another length is expected', T,
     'if (expected?.Count != syntax.Values.Count)\n            expected = null;', 'if (false)\n            expected = null;'),
    ('no warning for an unused name', T,
     'if (expected?.Provider.WrittenNames[i] is string expectedName && expectedName != names[i])',
     'if (expected?.Provider.WrittenNames[i] is string expectedName && false)'),
    ('a name that matches warns too', T,
     'if (expected?.Provider.WrittenNames[i] is string expectedName && expectedName != names[i])',
     'if (expected?.Provider.WrittenNames[i] is string expectedName)'),
    ('a value\'s names are not checked', T,
     'TupleType.CheckNames(parseInfo, names, syntax.Values.Select(value => value.Name?.Range).ToArray());', '{ }'),
    ('the values go in the wrong places', T,
     'values.Add(TupleType.Key(i), _values[i].Parse(actionSet));', 'values.Add(TupleType.Key(_values.Length - 1 - i), _values[i].Parse(actionSet));'),
    ('a value\'s own names are dropped', T,
     '_type = parseInfo.TranslateInfo.GetComponent<TupleProviders>().Get(types, names);',
     '_type = parseInfo.TranslateInfo.GetComponent<TupleProviders>().Get(types, new string?[names.Length]);'),
    # Reading them (Parser.cs).
    ('a tuple type\'s names are not read', P,
     'ParseOptional(TokenType.Identifier, out Token name);\n            return EndNode(new TupleTypeElement(type, name));',
     'Token name = null;\n            return EndNode(new TupleTypeElement(type, name));'),
    ('two types in parentheses need no arrow to be a method type', P,
     'if (elements.Count == 0 || const_ || Is(TokenType.Arrow))', 'if (elements.Count == 0 || const_)'),
    ('a method type\'s parameters can have names', P,
     'AddError(IParserError.New(element.Name.Range, "A method type\'s parameters have no names"));', '{ }'),
    ('one type in parentheses is a tuple', P,
     'else if (elements.Count == 1 && !elements[0].Name)', 'else if (false)'),
    ('a tuple type of one value is allowed', P,
     'if (elements.Count == 1)\n                        AddError(IParserError.New(elements[0].Range, "A tuple has two values or more"));',
     'if (false)\n                        AddError(IParserError.New(elements[0].Range, "A tuple has two values or more"));'),
    ('a tuple type has no array brackets', P,
     'int arrayCount = ParseTypeArray();\n\n                    // Done.\n                    return EndNode(new TupleTypeContext(',
     'int arrayCount = 0;\n\n                    // Done.\n                    return EndNode(new TupleTypeContext('),
    ('one named value is a group', P,
     'if (firstName is not null || Is(TokenType.Comma))', 'if (Is(TokenType.Comma))'),
    ('a tuple value of one value is allowed', P,
     'if (values.Count == 1)\n                    AddError(IParserError.New(values[0].Range, "A tuple has two values or more"));',
     'if (false)\n                    AddError(IParserError.New(values[0].Range, "A tuple has two values or more"));'),
    ('a value\'s name is never read', P,
     'if (!Is(TokenType.Identifier) || !Is(TokenType.Colon, 1))\n                return null;', 'if (true)\n                return null;'),
    ('readonly before a type in parentheses is a name', P,
     'return ParseType().LookaheadValid && Is(TokenType.Identifier);', 'return false;'),
    ('readonly before a method type is a name', P,
     'return ParseType().LookaheadValid && Is(TokenType.Identifier);',
     'return ParseType() is TupleTypeContext { LookaheadValid: true } && Is(TokenType.Identifier);'),
    # What fits (TypeHelpers.cs).
    ('a tuple fits a struct', H,
     'if (a is Tuples.TupleType ^ b is Tuples.TupleType)\n                return false;', 'if (false)\n                return false;'),
    ('tuples of other lengths fit', H,
     'return aTuple.Count == bTuple.Count && aTuple.Generics', 'return aTuple.Generics'),
    ('tuples of other types fit', H,
     'return aTuple.Count == bTuple.Count && aTuple.Generics.Zip(bTuple.Generics).All(pair => Compare(pair.First, pair.Second, equalitySettings));',
     'return aTuple.Count == bTuple.Count;'),
    ('tuples fit as structs do, by name', H,
     'if (a is Tuples.TupleType aTuple && b is Tuples.TupleType bTuple)', 'if (a is Tuples.TupleType aTuple && b is Tuples.TupleType bTuple && false)'),
    # The upstream fixes: filtered and sorted struct arrays (StructAssigner.cs, StructHelper.cs, PatternBuilders.cs).
    ('a filtered struct array is set without keeping its indexes', A,
     'value is IndexedStructArray indexed && _children.Count > 1 ? indexed.KeepIndexes(actionSet) : value;', 'value;'),
    ('a stored filtered struct array keeps every element', A,
     'values.Add(name, value is IStructValue inner ? Whole(inner) : Element.Map(IndexedArray, Element.ValueInArray(value, Element.ArrayElement())));',
     'values.Add(name, value is IStructValue inner ? Whole(inner) : value);'),
    ('a struct in a stored filtered array keeps every element', A,
     'value is IStructValue inner ? Whole(inner) :', 'value is IStructValue inner ? inner :'),
    ('the kept indexes are never set', A,
     'actionSet.AddAction(kept.SetVariable(IndexedArray));', '{ }'),
    ('the indexes are not kept', A,
     'return new IndexedStructArray(StructArray, kept.Get(), _operationModifiesLength);', 'return this;'),
    ('indexing a filtered struct array picks from the whole array', S,
     'return new ValueInStructArray(indexed.StructArray, Element.ValueInArray(indexed.IndexedArray, index));',
     'return new ValueInStructArray(indexed.StructArray, index);'),
    ('a filtered struct array is stored as it is', S,
     'if (value is IndexedStructArray indexed) return indexed.Whole();', '{ }'),
    ('a tuple\'s value is found by name', S,
     'var matchingVariable = structInstance.VariableFromKey(top);', 'var matchingVariable = structInstance.Variables.FirstOrDefault(v => v.Name == top);'),
    ('foreach works out the indexes each time', B,
     'if (array is IndexedStructArray indexed && !recursive)', 'if (array is IndexedStructArray indexed && false)'),
    ('foreach counts the whole array', B,
     'Element.CountOf(array is IndexedStructArray picked ? picked.IndexedArray : StructHelper.ExtractArbritraryValue(array))',
     'Element.CountOf(StructHelper.ExtractArbritraryValue(array))'),
    # The upstream fixes: struct values chosen by a condition, and indexing a struct array that is not a variable.
    ('indexing a struct array that is not a variable', E,
     'result = StructHelper.ValueInArray(result, index.Parse(actionSet));', 'result = Element.ValueInArray(result, index.Parse(actionSet));'),
    ('a struct ternary\'s values are the first branch\'s', E,
     'public IWorkshopTree[] GetAllValues() => _consequent.GetAllValues().Zip(_alternative.GetAllValues(),\n                (consequent, alternative) => (IWorkshopTree)Element.TernaryConditional(_condition, consequent, alternative)).ToArray();',
     'public IWorkshopTree[] GetAllValues() => _consequent.GetAllValues();'),
    ('a struct ternary\'s length is the first branch\'s', E,
     'public IWorkshopTree GetArbritraryValue() => Element.TernaryConditional(_condition,\n                StructHelper.ExtractArbritraryValue(_consequent), StructHelper.ExtractArbritraryValue(_alternative));',
     'public IWorkshopTree GetArbritraryValue() => _consequent;'),
    ('a switch chooses a tuple as one value', 'Parse/SwitchExpressions.cs',
     'consequent is IStructValue consequentStruct && alternative is IStructValue alternativeStruct\n            ? new',
     'consequent is IStructValue consequentStruct && alternative is IStructValue alternativeStruct && false\n            ? new'),
    # Where tuples are not structs.
    ('a tuple can be copied with \'with\'', 'Parse/Records/Records.cs',
     'if (type is StructInstance structType and not Tuples.TupleType)', 'if (type is StructInstance structType)'),
    ('a struct value fits a tuple', 'Parse/Types/Structs/StructDeclarationExpression.cs',
     '_parseInfo.ExpectingType is StructInstance expectedStruct and not Tuples.TupleType ? expectedStruct : null;',
     '_parseInfo.ExpectingType is StructInstance expectedStruct ? expectedStruct : null;'),
    ('a tuple can be spread', 'Parse/Types/Structs/StructDeclarationExpression.cs',
     '_spreadValue.Type() is not StructInstance structInstance || structInstance is Tuples.TupleType',
     '_spreadValue.Type() is not StructInstance structInstance'),
    # The emulator.
    ('the emulator has no Sorted Array', M,
     '("Sorted Array", 2) => EvaluateSorted(p[0], p[1], state),', ''),
    ('Sorted Array sorts from the highest rank', M,
     '.OrderBy(pair => ranks[pair.i])', '.OrderByDescending(pair => ranks[pair.i])'),
    ('Is True For Any is all', M,
     'From(results.Spread().Any(result => result.AsBoolean()))', 'From(results.Spread().All(result => result.AsBoolean()))'),
    ('Is True For All is any', M,
     'From(results.Spread().All(result => result.AsBoolean()))', 'From(results.Spread().Any(result => result.AsBoolean()))'),
    ('Current Array Element is unknown', M,
     '("Current Array Value" or "Current Array Element", _)', '("Current Array Value", _)'),
    # The upstream fixes: a struct's values that read what is set before them (StructAssigner.cs).
    ('values that read what is set before them are not kept', A,
     'if (written.Any(position => Reads(leafValue, position, index)))', 'if (false)'),
    ('a value set to itself counts as changed', A,
     '!(setting && SetsItself(gettable, leafValue, target, index))', 'true'),
    ('a value appended to itself counts as unchanged', A,
     'StructHelper.ExtractStructValue(KeepIndexes(actionSet, value)), target, index, false);',
     'StructHelper.ExtractStructValue(KeepIndexes(actionSet, value)), target, index, true);'),
    ('a pushed value is not kept', A,
     'var structValue = ReadFirst(actionSet, StructHelper.ExtractStructValue(value), null, null, false);',
     'var structValue = StructHelper.ExtractStructValue(value);'),
    ('the index to remove is not kept', A,
     'value = Keep(actionSet, value);', '{ }'),
    ('another slot of the same array counts as a read', A,
     'when slot is not null && other.Value != slot.Value', 'when false'),
    ('a read of the variable is not seen', A,
     'WorkshopVariable read => read.EqualTo(variable),', 'WorkshopVariable read => false,'),
    ('a struct in the struct is not followed', A,
     'childValue is IndexedStructArray || !inner.CollectLeaves(innerValue, path + "." + child.Key, leaves)',
     'childValue is IndexedStructArray'),
    ('the kept value is not used', A,
     ': kept.TryGetValue(childPath, out var keptValue) ? keptValue : childValue);', ': childValue);'),
    # The upstream fixes: struct arrays from Map (StructInstance.cs, StructAssigner.cs).
    ('a Map after a Filter puts the structs in place of the indexes', 'Parse/Types/Structs/StructInstance.cs',
     'return structValue.Bridge(args => Element.Map(indexedStructArray.IndexedArray, args.Value));',
     '{ indexedStructArray.AppendModification(args => Element.Map(args.indexArray, value)); return indexedStructArray; }'),
    ('a bridge\'s arbitrary value is from before it', A,
     'public IWorkshopTree GetArbritraryValue() => _structValue.GetNames().FirstOrDefault() is string first ? GetValue(first) : _structValue;',
     'public IWorkshopTree GetArbritraryValue() => _structValue;'),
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
            test = run(['dotnet', 'test', '--no-build', '--filter', 'FullyQualifiedName~TuplesTest'], TESTS)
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
