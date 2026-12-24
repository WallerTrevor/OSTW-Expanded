#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Overload;
using Deltin.Deltinteger.Parse.Types;
using Deltin.Deltinteger.Parse.Workshop;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse;

/// <summary>A kind of Vector (Position, Direction) or a unit of Number (Seconds, Meters, Degrees, Radians). Its values
/// are its Vector's or Number's, with its members and operators, and compile exactly as they would: a kind costs
/// nothing in the Workshop. What it adds is warnings, when a value of one kind is given where another goes (Kinds).</summary>
public class KindType : CodeType
{
    /// <summary>Vector or Number.</summary>
    public CodeType Base { get; }
    /// <summary>How a warning names a value of the kind: "a Position", "Seconds".</summary>
    public string Words { get; }

    public KindType(string name, CodeType baseType, string words, string description) : base(name)
    {
        Base = baseType;
        Words = words;
        Description = new MarkupBuilder().Add(description);
        TokenType = baseType is VectorType ? SemanticTokenType.Struct : SemanticTokenType.Type;
        Operations = new KindOperatorInfo(this);
    }

    public override Scope GetObjectScope() => Base.GetObjectScope();
    public override void AddObjectVariablesToAssigner(ToWorkshop toWorkshop, SourceIndexReference source, VarIndexAssigner assigner) =>
        Base.AddObjectVariablesToAssigner(toWorkshop, source, assigner);
    public override IGettableAssigner GetGettableAssigner(AssigningAttributes attributes) => Base.GetGettableAssigner(attributes);
    public override CompletionItem GetCompletion() => new CompletionItem() { Label = Name, Kind = CompletionItemKind.Struct };

    /// <summary>A kind's operators are its Vector's or Number's. What kind the result is, Kinds.Arithmetic works out.</summary>
    class KindOperatorInfo : TypeOperatorInfo
    {
        readonly KindType _kind;
        public KindOperatorInfo(KindType kind) : base(kind) => _kind = kind;
        public override ITypeOperation GetOperation(TypeOperator op, CodeType right) => _kind.Base.Operations.GetOperation(op, right);
        public override IUnaryTypeOperation GetOperation(UnaryTypeOperator op) => _kind.Base.Operations.GetOperation(op);
        public override IAssignmentOperation GetOperation(AssignmentOperator op, CodeType value) => _kind.Base.Operations.GetOperation(op, value);
    }
}

/// <summary>Position and Direction over Vector, Seconds, Meters, Degrees and Radians over Number (#27).
/// <para>A value has a kind when it is declared with one (Position spot), when a Workshop value gives one (Position Of
/// gives a Position, Total Time Elapsed Seconds), or when one is worked out from kinds (a Position plus a Direction is a
/// Position). A plain Vector or Number has no kind, and goes anywhere: only two different kinds warn. So code written
/// without kinds gets no warnings from them, and compiles as it did.</para>
/// <para>The warnings: a value of one kind given where another goes (a value, a variable's value, a value given back),
/// and adding or comparing two different units. Nothing about kinds is an error.</para></summary>
public static class Kinds
{
    public const string Position = "Position", Direction = "Direction", Seconds = "Seconds", Meters = "Meters", Degrees = "Degrees", Radians = "Radians";

    /// <summary>The kinds, made once for each compile.</summary>
    public static KindType[] Make(CodeType vector, CodeType number) => [
        new KindType(Position, vector, "a Position",
            "A place in the world: a Vector, as Position Of gives and Teleport takes. A Direction added to a Position gives a Position, and one Position taken from another gives the Direction between them. Compiles as a Vector."),
        new KindType(Direction, vector, "a Direction",
            "A way to go: a Vector, as Facing Direction Of and Direction Towards give and Apply Impulse takes. Times a number it is still a Direction (a distance or a speed that way); added to a Position it gives a Position. Compiles as a Vector."),
        new KindType(Seconds, number, "Seconds",
            "A time in seconds: a Number, as Total Time Elapsed gives and Wait takes. Compiles as a Number."),
        new KindType(Meters, number, "Meters",
            "A distance in meters: a Number, as Distance Between gives and Players Within Radius takes. Compiles as a Number."),
        new KindType(Degrees, number, "Degrees",
            "An angle in degrees: a Number, as Horizontal Facing Angle Of gives and Cosine From Degrees takes. Compiles as a Number."),
        new KindType(Radians, number, "Radians",
            "An angle in radians: a Number, as Arccosine In Radians gives and Cosine From Radians takes. Compiles as a Number."),
    ];

    // ~ Which types ~

    /// <summary>Vector, Position or Direction.</summary>
    public static bool IsVector(CodeType? type) => type is VectorType || type is KindType { Base: VectorType };
    /// <summary>Number or a unit of it.</summary>
    public static bool IsNumber(CodeType? type) => type is NumberType || type is KindType { Base: NumberType };
    /// <summary>The Vector or Number of a kind; another type as it is.</summary>
    public static CodeType BaseOf(CodeType type) => type is KindType kind ? kind.Base : type;

    /// <summary>The type without kinds: Vector for Position, Vector[] for Position[]. Null when a kind is in a type
    /// that can't be made again without it (List&lt;Position&gt;).</summary>
    public static CodeType? Plain(ITypeSupplier types, CodeType type) => type switch
    {
        KindType kind => kind.Base,
        ArrayType array => Plain(types, array.ArrayOfType) is CodeType inner ? (inner == array.ArrayOfType ? type : new ArrayType(types, inner)) : null,
        PipeType pipe when pipe.IncludedTypes.Any(HasKind) => pipe.IncludedTypes.Select(part => Plain(types, part)).ToArray() is var parts && parts.All(part => part is not null)
            ? new PipeType(parts.Select(part => part!).ToArray()) : null,
        _ => HasKind(type) ? null : type
    };

    static bool HasKind(CodeType type) => type is KindType || type.Generics.Any(HasKind) || (type is PipeType pipe && pipe.IncludedTypes.Any(HasKind));

    /// <summary>The same types but for kinds: List&lt;Position&gt; and List&lt;Vector&gt;. A lambda's parameter written
    /// as a Vector takes a Position this way (LambdaVariable.cs). (Generic code needs nothing: a Position goes where a
    /// Vector does, so Box&lt;Position&gt; uses Box&lt;Vector&gt;'s copy, GlobTypeArgs.cs.)</summary>
    public static bool SameButKinds(CodeType a, CodeType b)
    {
        if (a.Is(b))
            return true;
        if (IsVector(a) && IsVector(b) || IsNumber(a) && IsNumber(b))
            return true;
        if (a is ArrayType arrayA && b is ArrayType arrayB)
            return SameButKinds(arrayA.ArrayOfType, arrayB.ArrayOfType);
        return SameGeneric(a, b) && a.Generics.Zip(b.Generics).All(pair => SameButKinds(pair.First, pair.Second));
    }

    /// <summary>Two uses of one generic class, struct or type: List&lt;A&gt; and List&lt;B&gt;.</summary>
    static bool SameGeneric(CodeType a, CodeType b) => a.Generics.Length > 0 && a.Generics.Length == b.Generics.Length && (a, b) switch
    {
        // A tuple's values, by position (Tuples.cs).
        (Tuples.TupleType, Tuples.TupleType) => true,
        (Tuples.TupleType, _) or (_, Tuples.TupleType) => false,
        (ClassType classA, ClassType classB) => classA.Provider == classB.Provider,
        (DefinedStructInstance structA, DefinedStructInstance structB) => structA.Provider == structB.Provider,
        (TypeProvider.TypeInstance instanceA, TypeProvider.TypeInstance instanceB) => instanceA.Provider == instanceB.Provider,
        _ => false
    };

    // ~ The Workshop's kinds ~

    /// <summary>What kind each Workshop value gives back, by its name in the Workshop.</summary>
    static readonly Dictionary<string, string> valueKinds = Table(
        (Position, ["Eye Position", "Flag Position", "Nearest Walkable Position", "Objective Position", "Payload Position", "Position Of",
            "Ray Cast Hit Position", "Spawn Points"]),
        (Direction, ["Backward", "Down", "Forward", "Left", "Right", "Up", "Direction From Angles", "Direction Towards", "Facing Direction Of",
            "Ray Cast Hit Normal", "Throttle Of", "Velocity Of", "Vector Towards", "Cross Product", "Normalize", "Event Direction"]),
        (Seconds, ["Total Time Elapsed", "Match Time", "Ability Cooldown"]),
        (Meters, ["Distance Between", "Altitude Of"]),
        (Degrees, ["Angle Between Vectors", "Angle Difference", "Arccosine In Degrees", "Arcsine In Degrees", "Arctangent In Degrees",
            "Horizontal Angle From Direction", "Horizontal Angle Towards", "Horizontal Facing Angle Of",
            "Vertical Angle From Direction", "Vertical Angle Towards", "Vertical Facing Angle Of"]),
        (Radians, ["Arccosine In Radians", "Arcsine In Radians", "Arctangent In Radians"]));

    /// <summary>What kind each Workshop parameter takes, by "Function|Parameter" as the Workshop names them.</summary>
    static readonly Dictionary<string, string> parameterKinds = Table(
        (Seconds, ["Wait|Time", "Wait Until|Timeout", "Set Respawn Max Time|Time", "Set Match Time|Match Time", "Set Ability Cooldown|Cooldown",
            "Chase Global Variable Over Time|Duration", "Chase Player Variable Over Time|Duration", "Set Status|Duration",
            "Start Damage Over Time|Duration", "Start Heal Over Time|Duration", "Create Projectile|Lifetime", "Create Homing Projectile|Lifetime"]),
        (Meters, ["Players Within Radius|Radius", "Create Effect|Radius", "Play Effect|Radius",
            "Create Projectile|Explosion Radius", "Create Homing Projectile|Explosion Radius"]),
        (Degrees, ["Cosine From Degrees|Angle", "Sine From Degrees|Angle", "Tangent From Degrees|Angle", "Angle Difference|Angle",
            "Is In View Angle|View Angle", "Players In View Angle|View Angle", "Direction From Angles|Horizontal Angle", "Direction From Angles|Vertical Angle"]),
        (Radians, ["Cosine From Radians|Angle", "Sine From Radians|Angle", "Tangent From Radians|Angle"]));

    /// <summary>Vector parameters named for a place take a Position in every function, those named for a way a Direction.
    /// Distance Between's two take either: DistanceBetween(FacingDirectionOf(player), direction) is how near a player aims.</summary>
    static readonly string[] placeParameters = ["Position", "Center", "Location", "Start Position", "End Position", "Eye Position", "Look At Position",
        "Start Pos", "End Pos", "Start POS", "End POS"];
    static readonly string[] wayParameters = ["Direction", "Facing", "Relative Direction", "Offset"];

    static Dictionary<string, string> Table(params (string Kind, string[] Names)[] groups) =>
        groups.SelectMany(group => group.Names.Select(name => (name, group.Kind))).ToDictionary(pair => pair.name, pair => pair.Kind);

    /// <summary>The kind a Workshop value gives back, or null.</summary>
    public static string? OfValue(string function) => valueKinds.GetValueOrDefault(function);

    /// <summary>The kind a Workshop parameter takes, or null. <paramref name="type"/> is its type in Elements.json.</summary>
    public static string? OfParameter(string function, string parameter, string? type)
    {
        if (type is not null && type.Contains("vector"))
        {
            if (function == "Distance Between")
                return null;
            if (placeParameters.Contains(parameter))
                return Position;
            if (wayParameters.Contains(parameter))
                return Direction;
            return null;
        }
        return type == "number" ? parameterKinds.GetValueOrDefault(function + "|" + parameter) : null;
    }

    /// <summary>A Workshop parameter's or value's type, with its kind (Kinds.OfParameter, Kinds.OfValue).</summary>
    public static ICodeTypeSolver Solver(string type, string? kind) => kind is null ? new CodeTypeFromStringSolver(type) : new KindSolver(type, kind);

    class KindSolver : ICodeTypeSolver
    {
        readonly string _type;
        readonly string _kind;
        public KindSolver(string type, string kind) => (_type, _kind) = (type, kind);
        public CodeType GetCodeType(DeltinScript deltinScript)
        {
            ITypeSupplier types = deltinScript.Types;
            return WithKind(types, types.FromString(_type)!, types.Kind(_kind));
        }
    }

    /// <summary>The type with its Vector or Number made the kind: Player | Position for Player | Vector.</summary>
    public static CodeType WithKind(ITypeSupplier types, CodeType type, KindType kind) => type switch
    {
        VectorType or NumberType => type == kind.Base ? kind : type,
        ArrayType array => new ArrayType(types, WithKind(types, array.ArrayOfType, kind)),
        PipeType pipe => new PipeType(pipe.IncludedTypes.Select(included => WithKind(types, included, kind)).ToArray()),
        _ => type
    };

    // ~ Kinds worked out ~

    /// <summary>The kind of left op right, from theirs, or null when it has none (the operator's own type, a plain Vector
    /// or Number). A value without a kind could be any, so it makes one only where every kind it could be would agree:
    /// a Direction times any number.</summary>
    public static KindType? Arithmetic(ITypeSupplier types, TypeOperator op, CodeType? left, CodeType? right)
    {
        var leftKind = left as KindType;
        var rightKind = right as KindType;
        if (leftKind is null && rightKind is null)
            return null;

        if (IsVector(left) && IsVector(right))
        {
            string? kind = (op, leftKind?.Name, rightKind?.Name) switch
            {
                // A place and a way to go from it.
                (TypeOperator.Add, Position, Direction) or (TypeOperator.Add, Direction, Position) or (TypeOperator.Subtract, Position, Direction) => Position,
                // The way from one place to another, and two ways put together.
                (TypeOperator.Subtract, Position, Position) or (TypeOperator.Add or TypeOperator.Subtract, Direction, Direction) => Direction,
                // A Position plus a Position (half of it is the place between them), and the rest: no kind.
                _ => null
            };
            return kind is null ? null : types.Kind(kind);
        }

        // A Direction times or divided by a number is a Direction: a speed or a distance that way.
        if ((op is TypeOperator.Multiply or TypeOperator.Divide && leftKind?.Name == Direction && IsNumber(right))
            || (op is TypeOperator.Multiply && rightKind?.Name == Direction && IsNumber(left)))
            return types.Kind(Direction);

        // Two times, two distances: their sum or difference is one too. Times or divided by a number, a unit has none:
        // the number may have one of its own (a distance divided by a speed is a time).
        if (op is TypeOperator.Add or TypeOperator.Subtract && leftKind is not null && leftKind == rightKind && leftKind.Base is NumberType)
            return leftKind;
        return null;
    }

    /// <summary>The kind of -value: a Direction the other way, Seconds less. The other way from a place is no place.</summary>
    public static CodeType? Negated(CodeType? type) => type switch
    {
        KindType { Name: Position } kind => kind.Base,
        KindType kind => kind,
        VectorType => type,
        _ => null
    };

    /// <summary>One of two values, as cond ? a : b, a switch's arms or an array's values: a Position and a Position
    /// are a Position, a Position and anything else a Vector. Null when they aren't both Vectors or both Numbers.</summary>
    public static CodeType? Join(ITypeSupplier? types, CodeType? a, CodeType? b)
    {
        if (a is null || b is null)
            return null;
        if (a is ArrayType arrayA && b is ArrayType arrayB)
            return Join(types, arrayA.ArrayOfType, arrayB.ArrayOfType) is CodeType inner
                ? (inner == arrayA.ArrayOfType ? a : inner == arrayB.ArrayOfType ? b : types is null ? null : new ArrayType(types, inner))
                : null;
        if (!(IsVector(a) && IsVector(b)) && !(IsNumber(a) && IsNumber(b)))
            return null;
        return a == b ? a : BaseOf(a);
    }

    // ~ Warnings ~

    /// <summary>The kinds that differ when a value of type <paramref name="given"/> goes where
    /// <paramref name="expected"/> does: a Direction where a Position goes, a Direction[] where a Position[] does.</summary>
    public static (KindType Expected, KindType Given)? Mismatch(CodeType? expected, CodeType? given)
    {
        if (expected is null || given is null)
            return null;
        if (expected is KindType want && given is KindType have)
            return want != have && want.Base == have.Base ? (want, have) : null;
        if (expected is ArrayType arrayExpected && given is ArrayType arrayGiven)
            return Mismatch(arrayExpected.ArrayOfType, arrayGiven.ArrayOfType);
        // Player | Position: the part that is a Vector. None when a part takes the value as it is: Position | Direction
        // takes a Position, Player | Vector any Vector.
        if (expected is PipeType pipe && given is KindType givenKind)
            return pipe.IncludedTypes.Any(part => part == givenKind || part == givenKind.Base) ? null
                : pipe.IncludedTypes.Select(part => Mismatch(part, given)).FirstOrDefault(found => found is not null);
        // List<Position> and List<Direction>.
        if (SameGeneric(expected, given))
            return expected.Generics.Zip(given.Generics).Select(pair => Mismatch(pair.First, pair.Second)).FirstOrDefault(found => found is not null);
        return null;
    }

    /// <summary>How a warning names what goes and what is given, and how to get one from the other: "a Position" and
    /// "a Direction" with a hint (for Player | Position too); "a Position[]" and "a Direction[]", or two tuples, without.</summary>
    static (string Expected, string Given, string? Fix) Words(CodeType expected, CodeType given, KindType want, KindType have) =>
        expected is KindType or PipeType ? (want.Words, have.Words, Fix(want, have)) : ("a " + expected.GetName(), "a " + given.GetName(), null);

    /// <summary>How to get the kind that goes from the kind given, or null.</summary>
    static string? Fix(KindType expected, KindType given) => (expected.Name, given.Name) switch
    {
        (Direction, Position) => "to aim at a place, give DirectionTowards(from, place)",
        (Position, Direction) => "the place a distance that way is place + direction * distance",
        (Degrees, Radians) => "radians * 57.2958 are degrees",
        (Radians, Degrees) => "degrees * 0.0174533 are radians",
        _ => null
    };

    /// <summary>The hint, then the way that always works: "…, or write &lt;Vector&gt; before it".</summary>
    static string Ending(string? fix, string end) => fix is null ? end : fix + ", or " + end;

    /// <summary>"write &lt;Vector&gt; before it to give it as it is": the value without its kind goes anywhere. When its
    /// type can't be written without kinds (List&lt;Direction&gt;), <paramref name="fallback"/>.</summary>
    static string AsItIs(ITypeSupplier types, CodeType given, string fallback) =>
        Plain(types, given) is CodeType plain && plain != given ? $"write <{plain.GetName()}> before it to give it as it is" : fallback;

    /// <summary>The values given to a method, an action or a Workshop value (OverloadChooser.cs): each of the kind its
    /// parameter takes.</summary>
    public static void CheckArguments(ParseInfo parseInfo, OverloadMatch match)
    {
        var parameters = match.Option.Parameters;
        for (int i = 0; i < match.OrderedParameters.Length && i < parameters.Length; i++)
        {
            if (match.OrderedParameters[i]?.GivenExpression is not IExpression value || match.OrderedParameters[i].ExpressionRange is not DocRange range)
                continue;
            var expected = parameters[i].GetCodeType(parseInfo.TranslateInfo)?.GetRealType(match.TypeArgLinker);
            var given = value.Type();
            if (Mismatch(expected, given) is var (want, have))
            {
                string owner = match.Option.Value is INamed named ? named.Name + "'s " : "";
                var (takes, gets, fix) = Words(expected!, given, want, have);
                parseInfo.Warning($"{owner}{parameters[i].Name} takes {takes}, and this is {gets}: "
                    + Ending(fix, AsItIs(parseInfo.Types, given, "give it values of the kinds it takes")), range);
            }
        }
    }

    /// <summary>Whether an overload's values are each of the kind its parameter takes: of two otherwise alike, the
    /// one they are is chosen (Go(Position) and Go(Direction)).</summary>
    public static bool Fits(ParseInfo parseInfo, OverloadMatch match)
    {
        var parameters = match.Option.Parameters;
        for (int i = 0; i < match.OrderedParameters.Length && i < parameters.Length; i++)
            if (match.OrderedParameters[i]?.GivenExpression is IExpression value
                && Mismatch(parameters[i].GetCodeType(parseInfo.TranslateInfo)?.GetRealType(match.TypeArgLinker), value.Type()) is not null)
                return false;
        return true;
    }

    /// <summary>A variable's starting value, or a value set to it: of the kind the variable holds. For a value of an
    /// array (stops[…]), <paramref name="declared"/> is the array: "declare stops as Vector[]".</summary>
    public static void CheckVariable(ParseInfo parseInfo, string name, CodeType? variableType, CodeType? valueType, DocRange range,
        (string Name, CodeType Type)? declared = null)
    {
        if (Mismatch(variableType, valueType) is var (want, have))
        {
            var (declaredName, declaredType) = declared ?? (name, variableType!);
            var plain = Plain(parseInfo.Types, declaredType);
            var (holds, gets, fix) = Words(variableType!, valueType!, want, have);
            parseInfo.Warning($"{name} holds {holds}, and this is {gets}: " + Ending(fix, plain is not null && plain != declaredType
                ? $"declare {declaredName} as {plain.GetName()} to hold either" : "give it values of the kinds it holds"), range);
        }
    }

    /// <summary>+=, -=, *= and /=: what the variable holds after them is of its kind (a Direction += a Position makes a
    /// Position). <paramref name="declared"/> as for CheckVariable.</summary>
    public static void CheckModify(ParseInfo parseInfo, string name, CodeType? variableType, TypeOperator op, CodeType? valueType, DocRange range,
        (string Name, CodeType Type)? declared = null)
    {
        if (variableType is not KindType held || Arithmetic(parseInfo.Types, op, variableType, valueType) is not KindType made || made == held)
            return;
        var (declaredName, declaredType) = declared ?? (name, variableType);
        string plain = Plain(parseInfo.Types, declaredType)?.GetName() ?? held.Base.GetName();
        parseInfo.Warning($"{name} holds {held.Words}, and this makes it {made.Words}: declare {declaredName} as {plain} to hold either", range);
    }

    /// <summary>A value given back by a method or a macro: of the kind it gives back.</summary>
    public static void CheckReturn(ParseInfo parseInfo, CodeType? returnType, CodeType? valueType, DocRange range)
    {
        if (Mismatch(returnType, valueType) is var (want, have))
        {
            var (goesBack, gets, fix) = Words(returnType!, valueType!, want, have);
            parseInfo.Warning($"{Capital(goesBack)} is given back here, and this is {gets}: "
                + Ending(fix, AsItIs(parseInfo.Types, valueType!, "give back values of the kinds it gives back")), range);
        }
    }

    /// <summary>Two different units added, taken from each other or compared (OperatorAction): Seconds + Meters.</summary>
    public static void CheckMixing(ParseInfo parseInfo, TypeOperator op, CodeType? left, CodeType? right, DocRange range)
    {
        if (left is not KindType leftKind || right is not KindType rightKind || leftKind == rightKind || leftKind.Base is not NumberType || rightKind.Base is not NumberType)
            return;
        string? doing = op switch
        {
            TypeOperator.Add => $"This adds {rightKind.Words} to {leftKind.Words}",
            TypeOperator.Subtract => $"This takes {rightKind.Words} from {leftKind.Words}",
            TypeOperator.LessThan or TypeOperator.LessThanOrEqual or TypeOperator.GreaterThan or TypeOperator.GreaterThanOrEqual
                or TypeOperator.Equal or TypeOperator.NotEqual => $"This compares {leftKind.Words} with {rightKind.Words}",
            _ => null
        };
        if (doing is not null)
            parseInfo.Warning($"{doing}, which don't mix: " + Ending(Fix(leftKind, rightKind), "write <Number> before one to use it as it is"), range);
    }

    static string Capital(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}

/// <summary>The kind of an operator's value, when it differs from the operator's own type (Kinds.Arithmetic): the
/// same operation, compiled the same.</summary>
sealed class KindOperation : ITypeOperation
{
    readonly ITypeOperation _operation;
    public KindOperation(ITypeOperation operation, CodeType returnType) => (_operation, ReturnType) = (operation, returnType);
    public TypeOperator Operator => _operation.Operator;
    public CodeType Right => _operation.Right;
    public CodeType ReturnType { get; }
    public void Validate(ParseInfo parseInfo, DocRange range, IExpression left, IExpression right) => _operation.Validate(parseInfo, range, left, right);
    public IWorkshopTree Resolve(ActionSet actionSet, IExpression left, IExpression right) => _operation.Resolve(actionSet, left, right);
}
