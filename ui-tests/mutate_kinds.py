"""Mutation check for kinds (#27: Position, Direction, Seconds, Meters, Degrees and Radians, Parse/Kinds.cs and its
hooks): breaks one place of the compiler at a time, builds the tests, runs KindsTest and the tests of what kinds touch
(switches, tuples, destructuring, packed variables, tags, operators, constraints, the bundled library), and reports
whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_kinds.py [number...]   (--check: only say whether each place is there once)

Left out as they change nothing a program can see:
- KindType's AddObjectVariablesToAssigner and GetGettableAssigner: a Vector's and a Number's are CodeType's own.
- Arithmetic's first "neither has a kind: none", Join's "a null: none" and HasKind's generics: the rules after them give
  the same.
- Mismatch's "want.Base == have.Base" and CheckVariable's "plain != the variable's type": a Position where Seconds go
  is an error before kinds, and a variable whose value has another kind always has a kind to take off.
- Join's "both Vectors or both Numbers": two values of other types are an error, an Any or their first's type as before.
- The kinds of action values (ElementList.cs): no action gives back a value with a kind.
- SameGeneric's TypeProvider.TypeInstance and the switch's types for UnionWith: only arrays and the library's own types
  use them.
- CheckArguments' GetRealType: a generic method's T is linked to the value given, so its kind is the value's.
- AsItIs's "plain != given": a value that warns always has a kind to take off, so its plain type is another.
Generic code needed no change: a generic class's copies are matched by CompatibleWith (GlobTypeArgs.cs), where a
Position goes as a Vector, so Box<Position> uses Box<Vector>'s (KindsTest.GenericsShareCode checks the output).
The editor's parts (UiCompile's kinds, the hover's += costs in Packing.cs, kinds.js, the type hovers, the picker's notes)
are left to the browser test, test_kinds.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = '|'.join(f'FullyQualifiedName~{name}' for name in ['KindsTest', 'SwitchesTest', 'TuplesTest', 'DestructuringTest', 'PackedTest', 'TagsTest',
                                                          'OperatorsTest', 'GenericConstraintsTest', 'BundledLibraryTest'])

K = 'Parse/Kinds.cs'
OP = 'Parse/OperatorAction.cs'
E = 'Parse/Expression.cs'
OC = 'Parse/Parameters/Overload Chooser/OverloadChooser.cs'
TH = 'Parse/Types/Semantics/TypeHelpers.cs'
SV = 'Parse/Variables/Semantics/SetVariable.cs'
V = 'Parse/Variables/User/Var.cs'
ST = 'Parse/Statement.cs'
DM = 'Parse/Functions/User/DefinedMethod.cs'
LV = 'Parse/Variables/Builders/LambdaVariable.cs'
SD = 'Parse/Types/Structs/StructDeclarationExpression.cs'
LP = 'Parse/Loops.cs'
DS = 'Parse/Destructuring.cs'
TG = 'Parse/Tags.cs'
PK = 'Parse/Packing.cs'
SC = 'Parse/Scope.cs'
SH = 'Parse/SemanticsHelper.cs'
ET = 'Parse/ExpressionTree.cs'
EL = 'Elements/ElementList.cs'
TY = 'Parse/ScriptTypes.cs'
PT = 'Parse/Types/Global/PlayerType.cs'
VC = 'Parse/Types/Global/Vector.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # The kinds as types.
    ("the kinds aren't types", TY, '            foreach (var kind in _kinds)\n                AddType(kind);\n', ''),
    ("a kind has none of its Vector's members", K, 'public override Scope GetObjectScope() => Base.GetObjectScope();',
     'public override Scope GetObjectScope() => base.GetObjectScope();'),
    ("a kind has none of its Vector's or Number's operators", K,
     'public override ITypeOperation GetOperation(TypeOperator op, CodeType right) => _kind.Base.Operations.GetOperation(op, right);',
     'public override ITypeOperation GetOperation(TypeOperator op, CodeType right) => null!;'),
    ("a kind can't be set with += or -=", K,
     'public override IAssignmentOperation GetOperation(AssignmentOperator op, CodeType value) => _kind.Base.Operations.GetOperation(op, value);',
     'public override IAssignmentOperation GetOperation(AssignmentOperator op, CodeType value) => null!;'),
    ("a Position isn't a Vector", K, 'public static bool IsVector(CodeType? type) => type is VectorType || type is KindType { Base: VectorType };',
     'public static bool IsVector(CodeType? type) => type is VectorType;'),
    ("Seconds aren't a Number", K, 'public static bool IsNumber(CodeType? type) => type is NumberType || type is KindType { Base: NumberType };',
     'public static bool IsNumber(CodeType? type) => type is NumberType;'),
    ("a kind's Vector is the kind", K, 'public static CodeType BaseOf(CodeType type) => type is KindType kind ? kind.Base : type;',
     'public static CodeType BaseOf(CodeType type) => type;'),
    ("a kind of Vector doesn't go where another does", TH, '                if (IsLikeVector(a) && IsLikeVector(b))\n                    return true;\n', ''),
    ("Seconds aren't like a Number", TH, 'SpreadPipeType(type).Any(type => Kinds.IsNumber(type) || type is BooleanType)',
     'SpreadPipeType(type).Any(type => type is NumberType || type is BooleanType)'),

    # Plain types, and generic code.
    ("a kind's plain type is the kind", K, '        KindType kind => kind.Base,\n        ArrayType array => Plain(', '        KindType kind => kind,\n        ArrayType array => Plain('),
    ("an array's plain type keeps its kind", K, '(inner == array.ArrayOfType ? type : new ArrayType(types, inner))', 'type'),
    ('kinds make new copies of generic code', K,
     '        if (IsVector(a) && IsVector(b) || IsNumber(a) && IsNumber(b))\n            return true;\n        if (a is ArrayType arrayA', '        if (a is ArrayType arrayA'),
    ("arrays of kinds aren't the same but for kinds", K, '            return SameButKinds(arrayA.ArrayOfType, arrayB.ArrayOfType);', '            return false;'),
    ("tuples aren't looked into", K, '        (Tuples.TupleType, Tuples.TupleType) => true,', '        (Tuples.TupleType, Tuples.TupleType) => false,'),
    ("a generic class's kinds aren't looked into", K, '(ClassType classA, ClassType classB) => classA.Provider == classB.Provider,',
     '(ClassType classA, ClassType classB) => false,'),
    ("a generic struct's kinds aren't looked into", K, '(DefinedStructInstance structA, DefinedStructInstance structB) => structA.Provider == structB.Provider,',
     '(DefinedStructInstance structA, DefinedStructInstance structB) => false,'),
    ("a lambda's Vector parameter is an error for a Position", LV, ' && !Kinds.SameButKinds(type, inferredType))', ')'),

    # The Workshop's kinds.
    ('Position Of gives no Position', K, '"Objective Position", "Payload Position", "Position Of",', '"Objective Position", "Payload Position",'),
    ('Spawn Points gives no Position[]', K, '"Ray Cast Hit Position", "Spawn Points"]),', '"Ray Cast Hit Position"]),'),
    ('Facing Direction Of gives no Direction', K, '"Direction Towards", "Facing Direction Of",', '"Direction Towards",'),
    ('Total Time Elapsed gives no Seconds', K, '(Seconds, ["Total Time Elapsed", "Match Time", "Ability Cooldown"]),', '(Seconds, ["Match Time", "Ability Cooldown"]),'),
    ('Distance Between gives no Meters', K, '(Meters, ["Distance Between", "Altitude Of"]),', '(Meters, ["Altitude Of"]),'),
    ('Horizontal Facing Angle Of gives no Degrees', K, '"Horizontal Angle Towards", "Horizontal Facing Angle Of",', '"Horizontal Angle Towards",'),
    ('Arccosine In Radians gives no Radians', K, '(Radians, ["Arccosine In Radians", "Arcsine In Radians", "Arctangent In Radians"]));',
     '(Radians, ["Arcsine In Radians", "Arctangent In Radians"]));'),
    ("Wait's Time takes no Seconds", K, '(Seconds, ["Wait|Time", ', '(Seconds, ['),
    ("Players Within Radius's Radius takes no Meters", K, '(Meters, ["Players Within Radius|Radius", ', '(Meters, ['),
    ("Cosine From Degrees's Angle takes no Degrees", K, '(Degrees, ["Cosine From Degrees|Angle", ', '(Degrees, ['),
    ("Cosine From Radians's Angle takes no Radians", K, '(Radians, ["Cosine From Radians|Angle", ', '(Radians, ['),
    ('a Position parameter takes no Position', K, 'placeParameters = ["Position", "Center",', 'placeParameters = ["Center",'),
    ('a Direction parameter takes no Direction', K, 'wayParameters = ["Direction", "Facing",', 'wayParameters = ["Facing",'),
    ("Distance Between's values take Positions", K, '            if (function == "Distance Between")\n                return null;\n', ''),
    ('a Player | Vector parameter takes no kind', K, 'if (type is not null && type.Contains("vector"))', 'if (type is not null && type == "vector")'),
    ('a Number parameter takes no unit', K, 'return type == "number" ? parameterKinds', 'return type == "Number" ? parameterKinds'),
    ("a value's kind isn't made", K, '        VectorType or NumberType => type == kind.Base ? kind : type,', '        VectorType or NumberType => type,'),
    ("an array's kind isn't made", K, '        ArrayType array => new ArrayType(types, WithKind(types, array.ArrayOfType, kind)),', '        ArrayType array => type,'),
    ("a Player | Vector's kind isn't made", K,
     '        PipeType pipe => new PipeType(pipe.IncludedTypes.Select(included => WithKind(types, included, kind)).ToArray()),', '        PipeType pipe => type,'),
    ("the Workshop's parameters take no kinds", EL,
     'Kinds.Solver(type, Kinds.OfParameter(function.Name, function.Parameters[i].Name, function.Parameters[i].Type))', 'Kinds.Solver(type, null)'),
    ("the Workshop's values give no kinds", EL, 'CodeType = Kinds.Solver(value.ReturnType, Kinds.OfValue(value.Name));', 'CodeType = Kinds.Solver(value.ReturnType, null);'),
    ('player.Teleport takes a plain Vector', PT, '_supplier.PipeType(_supplier.Player(), _supplier.Kind(Kinds.Position))', '_supplier.PipeType(_supplier.Player(), _supplier.Vector())'),
    ('player.DistanceTo gives no Meters', PT, '                ReturnType = _supplier.Kind(Kinds.Meters),', '                ReturnType = _supplier.Number(),'),
    ('player.Position() gives no Position', PT, 'AddFunc("Position", _supplier.Kind(Kinds.Position),', 'AddFunc("Position", _supplier.Vector(),'),
    ('player.FacingDirection() gives no Direction', PT, 'AddFunc("FacingDirection", _supplier.Kind(Kinds.Direction),', 'AddFunc("FacingDirection", _supplier.Vector(),'),
    ('vector.HorizontalAngle gives no Degrees', VC, 'CreateInternalVar("HorizontalAngle", "The horizontal angle of the vector.", _typeSupplier.Kind(Kinds.Degrees))',
     'CreateInternalVar("HorizontalAngle", "The horizontal angle of the vector.", _typeSupplier.Number())'),
    ('vector.DistanceTo gives no Meters', VC, '            ReturnType = _typeSupplier.Kind(Kinds.Meters),', '            ReturnType = _typeSupplier.Number(),'),
    ('vector.DirectionTowards gives no Direction', VC,
     '            ReturnType = _typeSupplier.Kind(Kinds.Direction),\n            Parameters = new CodeParameter[] { new CodeParameter("other", "The vector to get the direction towards."',
     '            ReturnType = _typeSupplier.Vector(),\n            Parameters = new CodeParameter[] { new CodeParameter("other", "The vector to get the direction towards."'),

    # Kinds worked out.
    ('arithmetic works out no kinds', OP, '                    Operation = new KindOperation(Operation, kind);', '                    { }'),
    ('a Position plus a Direction has no kind', K, '(TypeOperator.Add, Position, Direction) or (TypeOperator.Add, Direction, Position)', '(TypeOperator.Add, Direction, Position)'),
    ('a Direction plus a Position has no kind', K, '(TypeOperator.Add, Position, Direction) or (TypeOperator.Add, Direction, Position) or', '(TypeOperator.Add, Position, Direction) or'),
    ('a Position minus a Direction has no kind', K, ' or (TypeOperator.Subtract, Position, Direction) => Position,', ' => Position,'),
    ('a Position minus a Position is no Direction, and plus one is', K, '(TypeOperator.Subtract, Position, Position) or', '(TypeOperator.Add, Position, Position) or'),
    ('two Directions added have no kind', K, '(TypeOperator.Add or TypeOperator.Subtract, Direction, Direction)', '(TypeOperator.Subtract, Direction, Direction)'),
    ('a Direction divided by a number has no kind', K, 'op is TypeOperator.Multiply or TypeOperator.Divide && leftKind?.Name == Direction',
     'op is TypeOperator.Multiply && leftKind?.Name == Direction'),
    ('a number times a Direction has no kind', K, '            || (op is TypeOperator.Multiply && rightKind?.Name == Direction && IsNumber(left)))', '            || false)'),
    ('a Direction times a Vector is a Direction', K, 'leftKind?.Name == Direction && IsNumber(right))', 'leftKind?.Name == Direction)'),
    ('a unit plus a plain number keeps the unit', K, 'leftKind is not null && leftKind == rightKind && leftKind.Base is NumberType', 'leftKind is not null && leftKind.Base is NumberType'),
    ('Seconds minus Seconds have no kind', K, '            return leftKind;\n        return null;', '            return null;\n        return null;'),
    ('-direction is a Number (upstream)', E, 'Kinds.Negated(Value.Type()) ?? supplier.Number()', 'supplier.Number()'),
    ('-position is a Position', K, 'KindType { Name: Position } kind => kind.Base,', 'KindType { Name: Position } kind => kind,'),
    ('-direction is a Vector', K, '        KindType kind => kind,\n        VectorType => type,', '        KindType kind => kind.Base,\n        VectorType => type,'),
    ('-vector is a Number', K, '        VectorType => type,\n        _ => null', '        _ => null'),
    ("an array's type is its first value's", E, 'sourceType = Kinds.Join(parseInfo.Types, sourceType, Values[i].Type()) ?? sourceType;', 'sourceType = sourceType;'),
    ("cond ? position : direction isn't joined", E, '            if (Kinds.Join(parseInfo.Types, consequentType, alternativeType) is CodeType joined)\n                return joined;\n', ''),
    ("a switch's arms aren't joined", TH, '            if (Kinds.Join(types, a, b) is CodeType joined)\n                return joined;\n', ''),
    ("arrays of kinds aren't joined", K, '        if (a is ArrayType arrayA && b is ArrayType arrayB)\n            return Join(',
     '        if (false && a is ArrayType arrayA && b is ArrayType arrayB)\n            return Join('),
    ('a Position and a Direction are a Position', K, '        return a == b ? a : BaseOf(a);', '        return a;'),

    # Which kinds differ, and the warnings' words.
    ('the same kind warns', K, 'return want != have && want.Base == have.Base ? (want, have) : null;', 'return want.Base == have.Base ? (want, have) : null;'),
    ("arrays aren't looked into", K, '            return Mismatch(arrayExpected.ArrayOfType, arrayGiven.ArrayOfType);', '            return null;'),
    ("a Player | Position isn't looked into", K, 'if (expected is PipeType pipe && given is KindType givenKind)',
     'if (false && expected is PipeType pipe && given is KindType givenKind)'),
    ("a Position | Direction's part that takes the value is passed over", K, 'pipe.IncludedTypes.Any(part => part == givenKind || part == givenKind.Base) ? null',
     'false ? null'),
    ("generics aren't looked into", K, '        if (SameGeneric(expected, given))\n            return expected.Generics', '        if (false)\n            return expected.Generics'),
    ('a Player | Position is worded as one', K, 'expected is KindType or PipeType ? (want.Words', 'expected is KindType ? (want.Words'),
    ('no hint for a Position where a Direction goes', K, '(Direction, Position) => "to aim at a place, give DirectionTowards(from, place)",', '(Direction, Position) => null,'),
    ('no hint for a Direction where a Position goes', K, '(Position, Direction) => "the place a distance that way is place + direction * distance",', '(Position, Direction) => null,'),
    ('no hint for Radians where Degrees go', K, '(Degrees, Radians) => "radians * 57.2958 are degrees",', '(Degrees, Radians) => null,'),
    ('no hint for Degrees where Radians go', K, '(Radians, Degrees) => "degrees * 0.0174533 are radians",', '(Radians, Degrees) => null,'),
    ('the hint replaces the way that always works', K, 'fix is null ? end : fix + ", or " + end;', 'fix ?? end;'),
    ("the warning doesn't name the function", K, 'string owner = match.Option.Value is INamed named ? named.Name + "\'s " : "";', 'string owner = "";'),
    ("declare … as Vector isn't offered", K, '? $"declare {declaredName} as {plain.GetName()} to hold either" : "give it values of the kinds it holds"',
     '? "give it values of the kinds it holds" : "give it values of the kinds it holds"'),
    ("an array's value is declared as itself", SV, '                    ? (setting.Calling.Name, array) : null;', '                    ? null : null;'),
    ("an array's value isn't named stops[…]", SV, 'string name = setting.Calling.Name + (setting.Index.Length != 0 ? "[…]" : "");', 'string name = setting.Calling.Name;'),

    # Where values are checked.
    ("the values' kinds aren't checked", OC, '            Kinds.CheckArguments(_parseInfo, Match);\n', ''),
    ("an overload's kinds don't choose it", OC, '_matches.FirstOrDefault(match => !match.HasError && Kinds.Fits(_parseInfo, match))\n                ?? ', ''),
    ("a starting value isn't checked", V, '                    Kinds.CheckVariable(parseInfo, Name, CodeType, InitialValueExpression.Type(), _initialValueContext.Range);', '                    { }'),
    ("a value set isn't checked", SV, '                    Kinds.CheckVariable(parseInfo, name, variableType, valueType, assignmentContext.Value.Range, declared);', '                    { }'),
    ("+= of another unit isn't checked", SV, '                    Kinds.CheckMixing(parseInfo, kindOperator, variableType, valueType, assignmentToken.Range);\n', ''),
    ("+= that makes another kind isn't checked", SV,
     '                    Kinds.CheckModify(parseInfo, name, variableType, kindOperator, valueType, assignmentContext.Value.Range, declared);\n', ''),
    ('+= that keeps the kind warns', K, '|| Arithmetic(parseInfo.Types, op, variableType, valueType) is not KindType made || made == held)',
     '|| Arithmetic(parseInfo.Types, op, variableType, valueType) is not KindType made)'),
    ("a value given back isn't checked", ST, '                Kinds.CheckReturn(parseInfo, parseInfo.ReturnType, ReturningValue.Type(), returnContext.Expression.Range);\n', ''),
    ("a macro's value isn't checked", DM, '                    Kinds.CheckReturn(parseInfo, ReturnType, MacroValue.Type(), Context.MacroValue.Range);', '                    { }'),
    ("a lambda's parameter isn't checked", LV, '                        Kinds.CheckVariable(_parseInfo, _contextHandler.GetName() ?? "this", type, inferredType, _contextHandler.GetTypeRange());',
     '                        { }'),
    ("a struct value's field isn't checked", SD,
     '                        Kinds.CheckVariable(_parseInfo, newVariableIdentifier.Text, expectingType, newVariable.CodeType, _context.Values[i].Value?.Range ?? newVariableIdentifier.Range);',
     '                        { }'),
    ("foreach's variable isn't checked", LP, '            else if (foreachVar is not null && array.Type() is ArrayType valuesType)',
     '            else if (false && foreachVar is not null && array.Type() is ArrayType valuesType)'),
    ("a new variable taken apart into isn't checked", DS, '        else if (_written is not null)\n            Kinds.CheckVariable(', '        else if (false)\n            Kinds.CheckVariable('),
    ("a variable taken apart into isn't checked", DS, '        else\n            Kinds.CheckVariable(parseInfo, _resolve.SetVariable!.Calling.Name',
     '        else if (false)\n            Kinds.CheckVariable(parseInfo, _resolve.SetVariable!.Calling.Name'),

    # Units mixed.
    ("adding units isn't checked", OP, '                Kinds.CheckMixing(parseInfo, typeOperator, Left.Type(), Right.Type(), context.Operator.Token.Range);\n', ''),
    ('the same units are said not to mix', K, '|| leftKind == rightKind || leftKind.Base is not NumberType', '|| leftKind.Base is not NumberType'),
    ("a Position and a Direction are said not to mix", K, '|| leftKind.Base is not NumberType || rightKind.Base is not NumberType)', ')'),
    ("adding Meters to Seconds doesn't warn", K, 'TypeOperator.Add => $"This adds', 'TypeOperator.Modulo => $"This adds'),
    ("taking Meters from Seconds doesn't warn", K, 'TypeOperator.Subtract => $"This takes', 'TypeOperator.Modulo => $"This takes'),
    ("comparing units with > doesn't warn", K, 'or TypeOperator.GreaterThan or TypeOperator.GreaterThanOrEqual', 'or TypeOperator.GreaterThanOrEqual'),
    ('no hint for adding Radians to Degrees', K, 'Ending(Fix(leftKind, rightKind), "write <Number> before one', 'Ending(null, "write <Number> before one'),

    # Settings, packing, and a project's own names.
    ("Seconds can't be a lobby setting", TG, 'if (Kinds.IsNumber(type))', 'if (type is NumberType)'),
    ("Seconds can't be packed", PK, 'else if (Kinds.IsNumber(type))', 'else if (type is NumberType)'),
    ("a packed unit's starting value isn't checked", PK, 'if (Kinds.IsNumber(type) && Unwrap(var.InitialValueExpression)', 'if (type is NumberType && Unwrap(var.InitialValueExpression)'),
    ("a project's own Position clashes with the kind", SC, ' && !(kindsGiveWay && _types[i].BuiltInTypeMatches(typeof(KindType)))', ''),
    ("kinds don't give way to a project's names", SH, 'scope.HasTypeNamed(identifier.Name, kindsGiveWay: true)', 'scope.HasTypeNamed(identifier.Name)'),
    ('a member through a variable named like a type crashes (upstream)', ET, 'if (_potentialPaths[i].GetScope()?.ScopeContains(scopeable) != true)',
     'if (!_potentialPaths[i].GetScope().ScopeContains(scopeable))'),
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
