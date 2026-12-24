"""Mutation check for compressed arrays (#25: @Compressed, Parse/Compression.cs): breaks one place of the compiler at a
time, builds the tests, runs CompressedTest and TagsTest and reports whether the tests caught it. The files are put back
after each, and at the end.
Usage: python3 mutate_compressed.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- Step's "given > 1": 1 is a whole number of no precision above 1, so the next check refuses them anyway.
- String Length reading a value's ToString() for AsText(): they are the same for every value.
- ItemOf's "method is not DefinedMethodInstance": a method of the project named Vector, which OSTW doesn't let a project
  declare beside the workshop's.
The editor's parts (UiCompile's list of compressed arrays and candidates, the chip, the COMPRESSED card, the Tags dialog,
the picker's entries and Decompressed()'s wording) are left to the browser test, test_compressed.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~CompressedTest|FullyQualifiedName~TagsTest'

P = 'Parse/Compression.cs'
G = 'Parse/Tags.cs'
T = 'Parse/Translate.cs'
L = 'Parse/Variables/Builders/RuleLevelVariable.cs'
B = 'Parse/Variables/Builders/VarBuilder.cs'
A = 'Parse/Variables/User/Var.cs'
I = 'Parse/Variables/User/VarInstance.cs'
M = 'Emulator/EmulateValue.cs'
D = 'Global Functions/Decompressed.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Reading an axis's value from the text.
    ('an axis with no characters is read from the text', P, '        if (Width == 0)\n            return Constant();', '        if (false)\n            return Constant();'),
    ("an item's first character is read one past it", P, 'var position = at == 0 ? first() : Element.Add(first(), Element.Num(at));',
     'var position = Element.Add(first(), Element.Num(at + 1));'),
    ('the digits are read least significant first', P, 'double worth = Math.Pow(CompressedVariables.Base, Width - 1 - place);',
     'double worth = Math.Pow(CompressedVariables.Base, place);'),
    ('the lowest is left out', P, '> 0 => Element.Add(whole!, Element.Num(Lowest)),', '> 0 => whole!,'),
    ('a negative lowest is added', P, '< 0 => Element.Subtract(whole!, Element.Num(-Lowest)),', '< 0 => Element.Add(whole!, Element.Num(-Lowest)),'),
    ('the scale multiplies', P, 'return Scale == 1 ? whole : Element.Divide(whole, Element.Num(Scale));',
     'return Scale == 1 ? whole : Element.Multiply(whole, Element.Num(Scale));'),
    ("an axis all the same leaves out its scale", P, 'decimal value = (decimal)Lowest / Scale;', 'decimal value = Lowest;'),
    ('an axis all the same is divided out', P,
     'return value == Math.Round(value, 10) ? Element.Num((double)value) : Element.Divide(Element.Num(Lowest), Element.Num(Scale));',
     'return Element.Divide(Element.Num(Lowest), Element.Num(Scale));'),
    ('the words leave out the scale', P, 'string times = Scale == 1 ? "" : $"times {Scale}, ";', 'string times = "";'),
    ('an axis all the same says its whole number', P, 'return $"{name}all {(decimal)Lowest / Scale}, in no characters";',
     'return $"{name}all {Lowest}, in no characters";'),
    ('a string holds one item fewer', P, 'public int PerString => CompressedVariables.StringLength / ItemLength;',
     'public int PerString => CompressedVariables.StringLength / ItemLength - 1;'),
    ("one string takes a whole string's slots", P, 'public int Slots => Strings.Length == 1 ? Count : PerString;', 'public int Slots => PerString;'),

    # Resolve: what can be compressed.
    ('a playervar can be compressed', P, 'if (var.VariableType == VariableType.Player)\n        {\n            parseInfo.Error("@Compressed goes on a globalvar',
     'if (false)\n        {\n            parseInfo.Error("@Compressed goes on a globalvar'),
    ('a persisted one can be compressed', P, 'if (var.Persist)\n        {\n            parseInfo.Error("A compressed variable is decompressed',
     'if (false)\n        {\n            parseInfo.Error("A compressed variable is decompressed'),
    ('with @Setting or @Packed it is fine', P, 'if (otherTag is not null)', 'if (false)'),
    ('a precision that is none is fine', P, 'if (step is null)\n            {\n                parseInfo.Error($"A precision is',
     'if (false)\n            {\n                parseInfo.Error($"A precision is'),
    ('no value and a value not an array say each other\'s words', P, 'parseInfo.Error(var.InitialValueExpression is null\n',
     'parseInfo.Error(var.InitialValueExpression is not null\n'),
    ('an empty array is compressed', P, 'if (array.Values.Length == 0)\n        {\n            parseInfo.Warning("The array is empty',
     'if (array.Values.Length < 0)\n        {\n            parseInfo.Warning("The array is empty'),
    ('a value not written out is pointed at by the tag', P, 'parseInfo.Error(itemProblem!, array.ValueRanges[problemAt]);', 'parseInfo.Error(itemProblem!, tag.Range);'),
    ('a problem of the values together is on the array', P, 'parseInfo.Error(problem!, tag.Range);', 'parseInfo.Error(problem!, errorRange);'),
    ('the hover leaves out the precision', P, 'string written = step is decimal given2 ? $"@Compressed({given2})" : "@Compressed";', 'string written = "@Compressed";'),

    # Its values.
    ('numbers and Vectors mix', P, 'else if (vectors != (item.Length == 3))', 'else if (false)'),
    ('the first value decides nothing', P, 'if (i == 0)\n                vectors = item.Length == 3;', 'if (i == 0)\n                vectors = false;'),
    ('a value left out of a Vector makes it no value', P, 'case null:\n                        break;', 'case null:\n                        return null;'),
    ('a value worked out is 0', P, 'default:\n                        return null;', 'default:\n                        break;'),
    ('a precision of 0 is taken', P, 'if (given <= 0 || given > 1)', 'if (given < 0 || given > 1)'),
    ('a precision 1 is no whole number of is fine', P, 'return times == decimal.Truncate(times) && times <= 10_000_000_000 ? step : null;',
     'return times <= 10_000_000_000 ? step : null;'),
    ('a precision finer than 10 decimals is fine', P, '&& times <= 10_000_000_000 ? step : null;', '&& times <= 1_000_000_000_000 ? step : null;'),
    ("a fraction's scale is its power of 10", P, 'long denominator = power / Gcd((long)(fraction * power), power);', 'long denominator = power;'),
    ("the axis's scale is the largest, not one each makes whole", P, 'scale = scale / Gcd(scale, denominator) * denominator;', 'scale = Math.Max(scale, denominator);'),
    ('more than 10 decimals are kept', P, 'if (power == 10_000_000_000)\n                    return null;', 'if (power == 1_000_000_000_000)\n                    return null;'),
    ('a span of 1024 takes one character', P, 'span < Base ? 1', 'span <= Base ? 1'),
    ('a span of 1,048,576 takes two characters', P, 'span < Base * Base ? 2', 'span <= Base * Base ? 2'),
    ("the span isn't checked", P, 'Math.Abs(high) > Largest || high - low > Largest)', 'Math.Abs(high) > Largest)'),
    ('a value beyond 24 bits is fine', P, 'if (Math.Abs(low) > Largest || Math.Abs(high) > Largest || high - low > Largest)', 'if (high - low > Largest)'),
    ('the most a value moves is 0', P, 'mostMoved = Math.Max(mostMoved, (double)Math.Abs(column[i] - wholes[i] / scale));', 'mostMoved = 0;'),
    ('halves round to even', P, 'Math.Round(value * scale, MidpointRounding.AwayFromZero)', 'Math.Round(value * scale, MidpointRounding.ToEven)'),
    ('numbers all the same take no characters', P, 'if (axes.All(axis => axis.Width == 0))\n            axes[0] = axes[0] with { Width = 1 };',
     'if (false)\n            axes[0] = axes[0] with { Width = 1 };'),
    ('a string holds an item more than fits', P, 'int perString = StringLength / itemLength;', 'int perString = StringLength / itemLength + 1;'),
    ('the text is least significant first', P, 'for (int place = axes[axis].Width - 1; place >= 0; place--)', 'for (int place = 0; place < axes[axis].Width; place++)'),
    ("values aren't counted from the lowest", P, 'long value = scaled[i][axis] - axes[axis].Lowest;', 'long value = scaled[i][axis];'),
    ('the largest digit is the last', P, 'largestDigit = Math.Max(largestDigit, digit);', 'largestDigit = digit;'),

    # The decompress code.
    ("an item of one character is read at its slot's value", P, 'return Element.Map(slots, Item(array, helpers, Element.ArrayIndex));',
     'return Element.Map(slots, Item(array, helpers, Element.ArrayElement));'),
    ("items aren't mapped to their first characters", P,
     'var firsts = Element.Map(slots, Element.Multiply(Element.ArrayIndex(), Element.Num(array.ItemLength)));',
     'var firsts = Element.Map(slots, Element.ArrayIndex());'),
    ("each axis is read at the item's first character", P, '            start += axis.Width;\n', ''),
    ('one string is looped too', P, 'if (array.Strings.Length == 1)\n        {\n            actions.AddRange(helpers.Text.SetVariable(',
     'if (array.Strings.Length == 0)\n        {\n            actions.AddRange(helpers.Text.SetVariable('),
    ('no wait after one string', P, '            actions.Add(Element.Wait());\n            return actions;\n        }\n', '            return actions;\n        }\n'),
    ('the loop runs a string fewer', P, 'Element.Num(array.Strings.Length), Element.Num(1))', 'Element.Num(array.Strings.Length - 1), Element.Num(1))'),
    ("a string's characters are its items", P, 'var count = array.ItemLength == 1 ? length : Element.Divide(length, Element.Num(array.ItemLength));',
     'var count = length;'),
    ("the variable doesn't start empty", P, '        actions.AddRange(target.SetVariable(Element.EmptyArray()));\n', ''),
    ("no wait after each string of the loop", P, '        actions.Add(Element.Wait());\n        actions.Add(Element.End());', '        actions.Add(Element.End());'),
    ('the table has a piece fewer', P, 'arrays.Max(array => array.LargestDigit) / StringLength + 1;', 'arrays.Max(array => array.LargestDigit) / StringLength;'),
    ('the range is a slot short', P, 'Element.Num(arrays.Max(array => array.Slots) - 1)', 'Element.Num(arrays.Max(array => array.Slots) - 2)'),
    ('the table is always the whole alphabet', P, 'Enumerable.Range(0, Pieces(arrays))', 'Enumerable.Range(0, 8)'),

    # Costs.
    ('written out leaves out the Set', P, 'return target.SetVariable(Element.CreateArray(values)).Sum(action => action.ElementCount());',
     'return Element.CreateArray(values).ElementCount();'),
    ('what they share leaves out the rule', P, 'return 1 + Start(arrays, helpers).Sum(action => action.ElementCount())',
     'return Start(arrays, helpers).Sum(action => action.ElementCount())'),
    ('what they share leaves out the flag', P, ' + helpers.Flag.SetVariable(Element.True()).Sum(action => action.ElementCount());', ';'),
    ('a persisted one is offered', P, '|| var.IsTeamVariable || var.Persist\n', '|| var.IsTeamVariable\n'),
    ('a teamvar is offered', P, '|| var.IsTeamVariable || var.Persist\n', '|| var.Persist\n'),
    ('a playervar is offered', P, 'if (var.VariableType != VariableType.Global || var.IsTeamVariable', 'if (var.IsTeamVariable'),
    ('a compressed one is offered again', P, 'tag.Kind is TagKind.Setting or TagKind.Packed or TagKind.Compressed)', 'tag.Kind is TagKind.Setting or TagKind.Packed)'),
    ('one that saves only before what they share is offered', P, 'if (written - own - sharedMore > 0)', 'if (written - own > 0)'),
    ('what they share more is not counted', P, 'int sharedMore = SharedCost(compressed.Append(plan)) - sharedNow;', 'int sharedMore = 0;'),

    # Warnings and the hover.
    ("one costing more than written out isn't warned", P, 'if (own >= writtenCost)\n                parseInfo.Warning(', 'if (false)\n                parseInfo.Warning('),
    ("those saving less than they share aren't warned", P, 'else if (saved <= shared)', 'else if (false)'),
    ("the hover's items a string go past the array's", P, '{Math.Min(array.PerString, array.Count)} items a string', '{array.PerString} items a string'),
    ('the ticks are one a variable', P, 'public int Ticks => _arrays.Values.Sum(array => array.Strings.Length);', 'public int Ticks => _arrays.Count;'),
    ('the hover says none moves when one does', P, '? array.MostMoved == 0', '? array.MostMoved >= 0'),

    # The rule and Decompressed().
    ("the flag isn't set", P, '        foreach (var action in helpers.Flag.SetVariable(Element.True()))\n            rule.ActionSet.AddAction(action);\n', ''),
    ("the flag isn't started false again", P, 'persistent.AddNonpersistent(helpers.Flag, Element.Num(0));', '_ = persistent;'),
    ('Decompressed() is the flag with nothing compressed', P, 'public Element Ready() => _arrays.Count == 0 ? Element.True() : Flag().Get();',
     'public Element Ready() => Flag().Get();'),
    ('the variables are decompressed last first', P, 'var arrays = Arrays.ToArray();', 'var arrays = Arrays.Reverse().ToArray();'),
    ('the flag is a variable of its own', P, '_flag ??= _deltinScript.VarCollection.Assign("Decompressed", true, true);',
     '_flag ??= _deltinScript.VarCollection.Assign("Decompressed", true, false);'),
    ('Decompressed() is always true', D, 'Action = (actionSet, methodCall) => actionSet.DeltinScript.GetComponent<CompressedVariables>().Ready()',
     'Action = (actionSet, methodCall) => Deltin.Deltinteger.Elements.Element.True()'),
    ('a compressed variable is set in Initial Global too', T, 'SetInitialValue = compressedArray ? SetInitialValue.DoNotSet : SetInitialValue.SetIfExists',
     'SetInitialValue = SetInitialValue.SetIfExists'),
    ('the decompress rule comes last', T, 'WorkshopRules.Insert(0, decompress);', 'WorkshopRules.Add(decompress);'),
    ('no decompress rule is made', T, '                compressedVariables.ToWorkshop(this);\n', ''),

    # The tag.
    ('@Compressed is no tag', G, '"Compressed" => TagKind.Compressed,', ''),
    ('with @Packed it is fine', G, 'tags.Any(tag => tag.Kind == TagKind.Setting) ? "Setting" : packed is not null ? "Packed" : null',
     'tags.Any(tag => tag.Kind == TagKind.Setting) ? "Setting" : null'),
    ('a misplaced @Compressed says the general words', G, 'TagKind.Compressed => CompressedVariables.Place,', ''),
    ('a macro takes @Compressed', L, 'RejectAttributes(new TagIdentifier(TagKind.Hud, TagKind.Inspect, TagKind.Packed, TagKind.Compressed));',
     'RejectAttributes(new TagIdentifier(TagKind.Hud, TagKind.Inspect, TagKind.Packed));'),
    ('a teamvar takes @Compressed', L, '_nameRange);\n                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed, TagKind.Compressed));',
     '_nameRange);\n                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed));'),
    ('a class field or a rule\'s variable takes @Compressed', B,
     'RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed, TagKind.Compressed));\n            ComponentCollection.FinishedObtainingComponents();',
     'RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed));\n            ComponentCollection.FinishedObtainingComponents();'),
    ("the declaration's hover says nothing of it", A, '            if (IsCompressed)\n                builder.NewSection().Add(CompressedVariables.LabelNote);\n', ''),
    ("a use's hover says nothing of it", I, '            if (Var.IsCompressed && labelInfo.IncludeDocumentation)\n                label.NewSection().Add(CompressedVariables.LabelNote);\n', ''),

    # The emulator's string functions.
    ('Char In String past the end is the last character', M, 'index >= 0 && index < text.Length ? text[(int)index].ToString() : "";',
     'index >= 0 && index < text.Length ? text[(int)index].ToString() : text.Length > 0 ? text[^1].ToString() : "";'),
    ('Index Of String Char of nothing is found at 0', M, 'character.Length == 0 ? -1 : text.IndexOf(character, StringComparison.Ordinal);',
     'text.IndexOf(character, StringComparison.Ordinal);'),
    ('Index Of String Char follows the culture', M, 'text.IndexOf(character, StringComparison.Ordinal)', 'text.IndexOf(character, StringComparison.CurrentCulture)'),
    ("String Slice isn't cut to the text", M, 'int take = (int)Math.Clamp(count, 0, text.Length - from);', 'int take = (int)count;'),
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
