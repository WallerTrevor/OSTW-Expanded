"""Mutation check for packed variables (#24: @Packed, Parse/Packing.cs): breaks one place of the compiler at a time,
builds the tests, runs PackedTest, RuleTest and TagsTest and reports whether the tests caught it. The files are put back
after each, and at the end.
Usage: python3 mutate_packed.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- A packed variable named packed itself (FreeName leaves packed variables out of the names taken: either name works).
- Apply's cases the language can't reach for a number (Append, Remove...) and Pop, Push and ChildFromClassReference.
The editor's parts (UiCompile's list of packed variables, the chip, the PACKED card, the Tags dialog and the rows' hovers)
are left to the browser test, test_packed.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~PackedTest|FullyQualifiedName~Tests.RuleTest|FullyQualifiedName~TagsTest'

K = 'Parse/Packing.cs'
G = 'Parse/Tags.cs'
T = 'Parse/Translate.cs'
V = 'Parse/Variables/Semantics/SetVariable.cs'
R = 'Parse/Variables/Semantics/Resolve/VariableResolve.cs'
B = 'Parse/Variables/Builders/VarBuilder.cs'
L = 'Parse/Variables/Builders/RuleLevelVariable.cs'
A = 'Parse/Variables/User/Var.cs'
I = 'Parse/Variables/User/VarInstance.cs'
E = 'Parse/Types/Enums/CreateEnum.cs'
O = 'Parse/Loops.cs'
M = 'Emulator/EmulateValue.cs'
C = 'Parse/Parameters/Overload Chooser/OverloadChooser.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # What a packed variable holds, and where.
    ('a span takes a bit fewer', K, '(1L << bits) - 1 < span)', '(1L << bits) - 1 < span - 1)'),
    ('it starts at 0 even outside its range', K, 'public double Start => Min <= 0 && 0 <= Max ? 0 : Min;', 'public double Start => 0;'),
    ('a fraction fits', K, 'value >= Min && value <= Max && value == Math.Floor(value);', 'value >= Min && value <= Max;'),
    ('the highest is read with a %', K, 'public bool Highest => Offset + Range.Bits == Storage.Used;', 'public bool Highest => false;'),
    ('one alone is changed as if others were beside it', K, 'public bool Alone => Offset == 0 && Highest;', 'public bool Alone => false;'),
    ('the lowest bits are divided by 1', K, 'if (Offset > 0)\n            value = Element.RoundToInt(', 'if (Offset >= 0)\n            value = Element.RoundToInt('),
    ('a read leaves out the lowest value', K, 'public Element Read(IWorkshopTree shared) => Plus(Stored(shared), Range.Min);',
     'public Element Read(IWorkshopTree shared) => Stored(shared);'),
    ('a negative lowest value is added', K, '_ => Element.Subtract(value, Element.Num(-number))', '_ => Element.Add(value, Element.Num(-number))'),
    ('= adds the value, not the change', K, '=> InPlace(Element.Subtract(FromLowest(value), Stored(shared)));', '=> InPlace(FromLowest(value));'),
    ('values are not counted from the lowest', K, 'public Element FromLowest(IWorkshopTree value) => Plus(AsNumber(value), -Range.Min);',
     'public Element FromLowest(IWorkshopTree value) => AsNumber(value);'),
    ('values are not put in their place', K,
     'public Element InPlace(IWorkshopTree value) => Offset == 0 ? AsNumber(value) : Element.Multiply(AsNumber(value), Element.Num(PlaceValue));',
     'public Element InPlace(IWorkshopTree value) => AsNumber(value);'),
    ('false written out is 1', K, '? Element.Num(boolean ? 1 : 0)', '? Element.Num(1)'),
    ('the read in words has no %', K, '        if (!Highest)\n            words += $" % {Math.Pow(2, Range.Bits)}";\n', ''),
    ("a read's cost counts the shared variable", K, 'Read(shared).ElementCount() - shared.ElementCount(),', 'Read(shared).ElementCount(),'),
    ("one alone costs a Modify's elements", K, '(Alone ? FromLowest(value) : Change(value, shared)).ElementCount()', 'Change(value, shared).ElementCount()'),

    # Working out what it holds (Resolve).
    ('persist can be packed', K, 'string? own = var.Persist ? "persist"', 'string? own = false ? "persist"'),
    ('one in the extended collection can be packed', K, ': var.InExtendedCollection ? "a place in the extended collection"',
     ': false ? "a place in the extended collection"'),
    ('one with a variable number can be packed', K, ': var.ID != -1 ? $"a workshop variable number', ': false ? $"a workshop variable number'),
    ('a Boolean takes a range', K,
     '            if (values.InOrder > 0)\n                parseInfo.Error("A Boolean is one bit: @Packed takes no range for it", values.RangeAt(0));\n            else\n                range = new PackedRange(0, 1, 1);\n',
     '            range = new PackedRange(0, 1, 1);\n'),
    ('an enum is not packed', K, '        else if (SwitchCoverage.EnumOf(type) is EnumType enumType)\n            range = EnumRange(parseInfo, values, tag, enumType);\n', ''),
    ('a starting value outside the range fits', K, 'if (type is NumberType && Unwrap(var.InitialValueExpression) is NumberAction start && !range.Holds(start.Value))',
     'if (false && Unwrap(var.InitialValueExpression) is NumberAction start && !range.Holds(start.Value))'),
    ('a lobby setting with fractions fits', K, 'if (setting is { Real: true })', 'if (setting is { Real: true } && false)'),
    ("a lobby setting's range isn't checked", K, '(low < range.Min || high > range.Max)', '(false)'),
    ('a Number needs no range', K, 'if (values.InOrder < 2)', 'if (values.InOrder < 0)'),
    ('a range with a fraction is fine', K, 'if (low.Value != Math.Floor(low.Value) || high.Value != Math.Floor(high.Value))', 'if (false)'),
    ('the highest may be the lowest', K, 'if (high.Value <= low.Value)', 'if (high.Value < low.Value)'),
    ('no 24-bit limit', K, 'if (low.Value < -Largest || high.Value > Largest || high.Value - low.Value > Largest)', 'if (false)'),
    ("the range's span isn't checked", K, 'high.Value > Largest || high.Value - low.Value > Largest)', 'high.Value > Largest)'),
    ("an enum's range is given", K, "    {\n        if (values.InOrder > 0)\n        {\n            parseInfo.Error($\"An enum's values are its members",
     "    {\n        if (false)\n        {\n            parseInfo.Error($\"An enum's values are its members"),
    ('an enum with text members is packed', K,
     'numbers.Any(number => number is not double value || value != Math.Floor(value) || Math.Abs(value) > Largest)', 'false'),
    ("an enum's span isn't checked", K, '\n            || numbers.Max()!.Value - numbers.Min()!.Value > Largest)', ')'),
    ('a range written as a value is fine', 'Parse/Tags.cs',
     '        _parseInfo.Error($"@{_tag.Kind}\'s {what} is a number written out, as in {example}", _inOrder[place].Range);\n', ''),

    # Assignments (OnAssign) and what needs a variable of its own.
    ('/= is fine', K, 'if (op == AssignmentOperator.DivideEqual)', 'if (false)'),
    ('= out of the range is fine', K, 'if (!range.Holds(number.Value))\n                    parseInfo.Error(', 'if (false)\n                    parseInfo.Error('),
    ('+= with a fraction is fine', K, 'else if (number.Value != Math.Floor(number.Value))', 'else if (false)'),
    ('+= past the range is fine', K, 'else if (Math.Abs(number.Value) > range.Max - range.Min)', 'else if (false)'),
    ("a check made after the layout is lost (a rule's)", K, '        if (packed._laidOut)\n            Check();\n', '        if (packed._laidOut)\n            { }\n'),
    ("a check made before the layout is lost (a method's)", K, '        else\n            packed._checks.Add(Check);\n', ''),
    ('the checks are never made', K, '        foreach (var check in _checks)\n            check();\n', ''),
    ('assignments to packed variables are not checked', V,
     '                PackedVariables.OnAssign(parseInfo, packed.Var, op, _value, assignmentContext.Value.Range, assignmentToken.Range);\n', '                { }\n'),
    ('chasing one or counting a for loop in one is fine', R,
     'if ((options.FullVariable || options.RefParameter) && SetVariable?.Calling is VariableInstance { Var.IsPacked: true } packed)',
     'if (false && SetVariable?.Calling is VariableInstance { Var.IsPacked: true } packed)'),
    ('one can be handed to a ref parameter', R, '(options.FullVariable || options.RefParameter) &&', 'options.FullVariable &&'),
    ('a ref parameter is not said to be one', C, 'ShouldBeSettable = true, RefParameter = true }', 'ShouldBeSettable = true }'),

    # The layout.
    ('a shared variable takes more than 24 bits', K, 'shared.Used + range.Bits <= BitsPerVariable)', 'shared.Used + range.Bits <= BitsPerVariable + 8)'),
    ('exactly 24 bits do not fit', K, 'shared.Used + range.Bits <= BitsPerVariable)', 'shared.Used + range.Bits < BitsPerVariable)'),
    ('globals and players share', K, 'shared => shared.IsGlobal == isGlobal && shared.Used', 'shared => shared.Used'),
    ('player variables are packed as globals', K, 'bool isGlobal = var.VariableType != VariableType.Player;', 'bool isGlobal = true;'),
    ("the shared variable takes a project variable's name", K, '        while (taken.Contains(name))\n            name = "_" + name;\n', ''),
    ('player names count for the global one', K, '.Where(var => !var.IsPacked && (var.VariableType == VariableType.Player) != isGlobal)',
     '.Where(var => !var.IsPacked)'),
    ('the hover is not added', K, '                tag.Script.AddHover(tag.Name, Hover(place, tag.Written));\n', '                { }\n'),
    ('the hover says nothing of who it shares with', K, 'string shared = others.Length == 0 ? "" : ', 'string shared = true ? "" : '),
    ("the hover doesn't say one alone saves nothing", K, 'if (others.Length == 0)\n            holds +=', 'if (false)\n            holds +='),

    # Starting values.
    ('starting values are not counted from the lowest', K, '(StartWrittenOut(packed) is double value ? value - packed.Range.Min : 0)',
     '(StartWrittenOut(packed) is double value ? value : 0)'),
    ('starting values are not put in their place', K, ': 0) * packed.PlaceValue);', ': 0));'),
    ('no starting Set', K, 'if (start != 0)\n                variable.Set(initialSet', 'if (false)\n                variable.Set(initialSet'),
    ('a starting value worked out is not added', K,
     '            storage.Variable.Modify(initialSet, Operation.Add, place.InPlace(place.FromLowest(var.InitialValue.GetDefaultValue(initialSet))), null, []);\n',
     '            { }\n'),
    ('with no starting value, 0 even outside the range', K, 'if (var.InitialValue is null)\n            return place.Range.Start;',
     'if (var.InitialValue is null)\n            return 0;'),
    ('true written out is not known', K, '            case BoolAction boolean:\n                return boolean.Value ? 1 : 0;\n', ''),
    ('an enum member written out is not known', K, 'return enumType.EnumMembers[index].Number;', 'return null;'),

    # Setting and changing.
    ('a value set to itself is set', K, 'if (place.Read(Shared.Get(target)).EqualTo(value))\n                return;', 'if (false)\n                return;'),
    ('one alone is Modified', K, 'if (place.Alone)\n            {', 'if (false)\n            {'),
    ('a player picked at random is not kept', K, '            target = Steady(actionSet, target);\n            Shared.Modify(actionSet, Operation.Add, place.Change(',
     '            Shared.Modify(actionSet, Operation.Add, place.Change('),
    ('-= adds', K, 'if (operation is Operation.Add or Operation.Subtract)', 'if (operation is Operation.Add)'),
    ('a random value inside another is not seen', K, ' || element.ParameterValues.Any(Random));', ');'),
    ('each kept player takes another place', K, '? _keptGlobal ??= actionSet.VarCollection.Assign(', '? _keptGlobal = actionSet.VarCollection.Assign('),
    ('*= multiplies the value by itself', K, 'Operation.Multiply => Element.Multiply(current, value),', 'Operation.Multiply => Element.Multiply(value, value),'),
    ('Max is Min', K, 'Operation.Max => Element.Max(current, value),', 'Operation.Max => Element.Min(current, value),'),

    # The tag.
    ('@Packed is not a tag', G, '                "Packed" => TagKind.Packed,\n', ''),
    ('did-you-mean leaves Packed out', G, 'new[] { "Setting", "Hud", "Inspect", "Packed" }', 'new[] { "Setting", "Hud", "Inspect" }'),
    ("@Packed's place message", G, 'TagKind.Packed => PackedVariables.Place,', 'TagKind.Packed => "@Packed is not allowed here",'),
    ('@Packed is not worked out', G, 'if (packed is not null)\n            PackedVariables.Resolve(', 'if (false)\n            PackedVariables.Resolve('),
    ("a lobby setting's range is not kept", G, 'Element.Num(order)))\n            { Low = low, High = high, Real = real };', 'Element.Num(order)));'),
    ('a packed Boolean on the screen shows 1', G, 'if (hud.Var.IsPacked && hud.Var.CodeType is BooleanType)', 'if (false)'),
    ("@ says nothing of @Packed", G, 'TagKind.Packed => PackedVariables.Documentation(),', 'TagKind.Packed => new MarkupBuilder(),'),
    ('a field or a local can be packed', B, 'RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed));',
     'RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect));'),
    ('a teamvar can be packed', L,
     "remove teamvar, or the ':' and its value\", _nameRange);\n                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed));",
     "remove teamvar, or the ':' and its value\", _nameRange);\n                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect));"),
    ('a property can be packed', L,
     'if (ComponentCollection.IsComponent<Properties.PropertyComponent>())\n                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed));',
     'if (ComponentCollection.IsComponent<Properties.PropertyComponent>())\n                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect));'),
    ('a macro can be packed', L, 'RejectAttributes(new TagIdentifier(TagKind.Hud, TagKind.Inspect, TagKind.Packed));',
     'RejectAttributes(new TagIdentifier(TagKind.Hud, TagKind.Inspect));'),
    ('a variable is never packed', A, 'IsPacked = Tags.Any(tag => tag.Kind == TagKind.Packed);', 'IsPacked = false;'),
    ("the declaration's hover has no note", A, '            if (IsPacked)\n                builder.NewSection().Add(PackedVariables.LabelNote);\n', ''),
    ("a use's hover has no note", I, 'if (Var.IsPacked && labelInfo.IncludeDocumentation)', 'if (false)'),

    # Wiring.
    ('packed variables are not placed', T, '                                if (var.IsPacked)\n                                    GetComponent<PackedVariables>().Declared(var);\n', ''),
    ('packed variables get variables of their own', T, 'if (variable.IsPacked && IsComponent<PackedVariables>(out var packed)',
     'if (false && IsComponent<PackedVariables>(out var packed)'),
    ("an enum member's number is 0", E, 'double? keyNumber = i;', 'double? keyNumber = 0;'),
    ("a number given is not the member's", E, 'keyNumber = (keyExpression as NumberAction)?.Value;', 'keyNumber = null;'),
    ('the number is lost when the enum is ready', E, 'em.Link,\n                                em.Number)', 'em.Link)'),

    # Found on the way: the emulator and an upstream for loop (its start and step).
    ('true is not a number in arithmetic', M, 'if ((left, right) is (Number or Boolean, Number or Boolean))', 'if ((left, right) is (Number, Number))'),
    ('== compares a number and a Boolean strictly', M, 'Operator.Equal => CompareEqual(left, right),', 'Operator.Equal => AreEqual(left, right),'),
    ('!= compares a number and a Boolean strictly', M, 'Operator.NotEqual => !CompareEqual(left, right),', 'Operator.NotEqual => !AreEqual(left, right),'),
    ('a for loop over a field starts at 0', O, 'gettable.Set(actionSet, start, target);', 'gettable.Set(actionSet, Element.Num(0), target);'),
    ('a for loop over a field goes by 1', O, 'gettable.Modify(actionSet, Operation.Add, step, target, new Element[0]);',
     'gettable.Modify(actionSet, Operation.Add, Element.Num(1), target, new Element[0]);'),
    ('a negative step written out stops below the stop', O, 'NumberElement => Element.Compare(value, Operator.GreaterThan, stop),',
     'NumberElement => Element.Compare(value, Operator.LessThan, stop),'),
    ('a step worked out as the game runs is taken as positive', O,
     '_ => Element.TernaryConditional(Element.Compare(step, Operator.LessThan, Element.Num(0)),\n                Element.Compare(value, Operator.GreaterThan, stop), Element.Compare(value, Operator.LessThan, stop))',
     '_ => Element.Compare(value, Operator.LessThan, stop)'),
    ("the emulator's For stops below the stop going down", 'Emulator/Emulate.cs',
     'bool CheckCondition() => step < 0 ? variable.Value.AsNumber() > end : variable.Value.AsNumber() < end;',
     'bool CheckCondition() => variable.Value.AsNumber() < end;'),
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
