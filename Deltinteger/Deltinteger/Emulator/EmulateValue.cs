#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Deltin.Deltinteger.Assets;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Debugger.Protocol;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Model;
using Deltin.Deltinteger.Parse;

namespace Deltin.Deltinteger.Emulator;

public abstract record EmulateValue
{
    public static readonly EmulateValue Default = 0;
    static readonly Vector ZeroVector = new(0, 0, 0);

    public abstract double AsNumber();
    public abstract bool AsBoolean();
    Vector AsVector() => this as Vector ?? ZeroVector;
    Vertex AsVertex()
    {
        var vector = AsVector();
        return new(vector.X, vector.Y, vector.Z);
    }
    static EmulateValue FromVertex(Vertex vertex) => new Vector(vertex.X, vertex.Y, vertex.Z);
    /// <summary>The value as a test's failure message shows it (Parse/Tests.cs): numbers in full (0.1 + 0.2 is
    /// 0.30000000000000004), text in quotes, a player by name.</summary>
    public virtual string Describe() => ToString();
    static string Full(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    public virtual int CountOf() => 0;
    public virtual EmulateValue FirstOf() => 0;
    public virtual EmulateValue LastOf() => 0;
    public virtual EmulateValue[] Spread() => [this];

    public EmulateValue ValueInArray(double index)
    {
        var items = Spread();
        return index >= 0 && index < items.Length ? items[Math.Max((int)index, 0)] : Default;
    }
    public EmulateValue IndexOf(EmulateValue value)
    {
        var array = Spread();
        for (int i = 0; i < array.Length; i++)
            if (array[i] == value)
                return i;
        return -1;
    }
    public EmulateValue Append(EmulateValue value) => From([.. Spread(), .. value.Spread()]);
    public EmulateValue RemoveByValue(EmulateValue value)
    {
        var array = Spread().ToList();
        array.Remove(value);
        return From(array);
    }
    /// <summary>A value as text: a string's own, any other's as the Workshop shows it.</summary>
    public string AsText() => this is String text ? text.Value : ToString();
    /// <summary>A string's text, or null for any other value.</summary>
    public string? Text => this is String text ? text.Value : null;

    /// <summary>Char In String: the character at the index, or an empty string past either end.</summary>
    public static EmulateValue CharInString(string text, double index) =>
        index >= 0 && index < text.Length ? text[(int)index].ToString() : "";

    /// <summary>Index Of String Char: where the character first is, compared character by character (no culture's
    /// rules, which skip combining marks), or -1.</summary>
    public static EmulateValue IndexOfStringChar(string text, string character) =>
        character.Length == 0 ? -1 : text.IndexOf(character, StringComparison.Ordinal);

    /// <summary>String Slice: count characters from start, cut to the characters the text has.</summary>
    public static EmulateValue StringSlice(string text, double start, double count)
    {
        int from = (int)Math.Clamp(start, 0, text.Length);
        int take = (int)Math.Clamp(count, 0, text.Length - from);
        return text.Substring(from, take);
    }

    /// <summary>Array Slice: count values from start, cut to the values the array has.</summary>
    public static EmulateValue ArraySlice(EmulateValue array, double start, double count)
    {
        var items = array.Spread();
        int from = (int)Math.Clamp(start, 0, items.Length);
        int take = (int)Math.Clamp(count, 0, items.Length - from);
        return From(items.Skip(from).Take(take));
    }
    public EmulateValue RemoveAtIndex(double index)
    {
        var array = Spread().ToList();

        if (index >= 0 && index < array.Count)
            array.RemoveAt((int)index);

        return From(array);
    }
    public EmulateValue SetAtIndex(double index, EmulateValue value)
    {
        var array = Spread().ToList();

        // Todo: what does the workshop do when doing "A[-1] = ..."?
        index = Math.Max(index, 0);

        while (array.Count <= index)
            array.Add(Default);

        array[(int)index] = value;

        return From(array);
    }
    public EmulateValue Modify(Operation operation, EmulateValue operand) => operation switch
    {
        Operation.Add => this + operand,
        Operation.Subtract => this - operand,
        Operation.Multiply => this * operand,
        Operation.Divide => this / operand,
        Operation.Modulo => this % operand,
        Operation.RaiseToPower => Pow(this, operand),
        Operation.Min => Min(this, operand),
        Operation.Max => Max(this, operand),
        Operation.AppendToArray => Append(operand),
        Operation.RemoveFromArrayByValue => RemoveByValue(operand),
        Operation.RemoveFromArrayByIndex => RemoveAtIndex(operand.AsNumber()),
        _ => throw new NotImplementedException(),
    };
    public EmulateValue ModifyAtIndex(double index, Operation operation, EmulateValue operand) =>
        SetAtIndex(index, ValueInArray(index).Modify(operation, operand));

    sealed record Number(double Value) : EmulateValue
    {
        public override double AsNumber() => Value;
        public override bool AsBoolean() => Value != 0;
        public override string ToString() => Value.ToString();
        public override string Describe() => Full(Value);
    }
    sealed record Boolean(bool Value) : EmulateValue
    {
        public override double AsNumber() => Value ? 1 : 0;
        public override bool AsBoolean() => Value;
        public override string ToString() => Value ? "True" : "False";
    }
    sealed record Array(EmulateValue[] Values) : EmulateValue
    {
        public override double AsNumber() => 0;
        public override bool AsBoolean() => Values.Length > 0;
        public override int CountOf() => Values.Length;
        public override EmulateValue FirstOf() => Values.Length == 0 ? Default : Values[0];
        public override EmulateValue LastOf() => Values.Length == 0 ? Default : Values[^1];
        public override EmulateValue[] Spread() => Values;
        public override string ToString() => $"[{string.Join<EmulateValue>(", ", Values)}]";
        public override string Describe() => $"[{string.Join(", ", Values.Select(value => value.Describe()))}]";
    }
    sealed record String(string Value) : EmulateValue
    {
        public override bool AsBoolean() => Value.Length > 0;
        public override double AsNumber() => 0;
        public override string ToString() => Value;
        public override string Describe() => "\"" + Value + "\"";
    }
    sealed record Vector(double X, double Y, double Z) : EmulateValue
    {
        public override bool AsBoolean() => X + Y + Z != 0;
        public override double AsNumber() => 0;
        public override string ToString() => $"Vector({X}, {Y}, {Z})";
        public override string Describe() => $"Vector({Full(X)}, {Full(Y)}, {Full(Z)})";
    }
    sealed record CustomColor(double R, double G, double B, double A) : EmulateValue
    {
        public override bool AsBoolean() => false;
        public override double AsNumber() => 0;
        public override string ToString() => $"Custom Color({R}, {G}, {B}, {A})";
    }
    public sealed record Player(string Name) : EmulateValue
    {
        public override bool AsBoolean() => true;
        public override double AsNumber() => 0;
        public override string ToString() => $"Player('{Name}')";
        public override string Describe() => Name;
    }
    sealed record GroupValue(string Type, string Value) : EmulateValue
    {
        public override bool AsBoolean() => true; // Untested in game.
        public override double AsNumber() => 0;
        public override string ToString() => $"{Type}({Value})";
        public override string Describe() => Value;
    }

    public static implicit operator EmulateValue(double value) => new Number(value);
    public static implicit operator EmulateValue(int value) => new Number(value);
    public static implicit operator EmulateValue(bool value) => new Boolean(value);
    public static implicit operator EmulateValue(string value) => new String(value);
    public static implicit operator EmulateValue(EmulateValue[] values) => new Array(values);

    public static implicit operator double(EmulateValue emulateValue) => emulateValue.AsNumber();
    public static implicit operator bool(EmulateValue emulateValue) => emulateValue.AsBoolean();

    public static EmulateValue From(double value) => value;
    public static EmulateValue From(int value) => value;
    public static EmulateValue From(bool value) => value;
    public static EmulateValue From(string value) => value;
    public static EmulateValue From(EmulateValue[] values) => values;
    public static EmulateValue From(IEnumerable<EmulateValue> values) => values.ToArray();
    public static EmulateValue From(double X, double Y, double Z) => new Vector(X, Y, Z);
    public static EmulateValue From(double R, double G, double B, double A) => new CustomColor(R, G, B, A);
    /// <summary>A team, by its workshop name: Team.All's enum member is "All", but the workshop (and Team Of) says All Teams.</summary>
    public static EmulateValue Team(string value) => new GroupValue("Team", value == "All" ? "All Teams" : value);

    public static EmulateValue operator +(EmulateValue left, EmulateValue right) => Add(left, right);
    public static EmulateValue operator -(EmulateValue left, EmulateValue right) => Subtract(left, right);
    public static EmulateValue operator *(EmulateValue left, EmulateValue right) => Multiply(left, right);
    public static EmulateValue operator /(EmulateValue left, EmulateValue right) => Divide(left, right);
    public static EmulateValue operator %(EmulateValue left, EmulateValue right) => Modulo(left, right);

    // Vectors add, subtract, multiply and divide a component at a time, and a vector multiplied or divided by a number
    // is scaled, as the compiler works them out for constants (Optimize.cs). The workshop says "Division by zero results
    // in zero" and "Any number modulo zero will result in zero".
    public static EmulateValue Add(EmulateValue left, EmulateValue right) => NumOp(left, right, (a, b) => a + b) ?? VectorOp(left, right, (a, b) => a + b, false) ?? Default;
    public static EmulateValue Subtract(EmulateValue left, EmulateValue right) => NumOp(left, right, (a, b) => a - b) ?? VectorOp(left, right, (a, b) => a - b, false) ?? Default;
    public static EmulateValue Multiply(EmulateValue left, EmulateValue right) => NumOp(left, right, (a, b) => a * b) ?? VectorOp(left, right, (a, b) => a * b, true) ?? Default;
    public static EmulateValue Divide(EmulateValue left, EmulateValue right) => NumOp(left, right, Ratio) ?? VectorOp(left, right, Ratio, true, numberFirst: false) ?? Default;
    public static EmulateValue Modulo(EmulateValue left, EmulateValue right) => NumOp(left, right, (a, b) => b == 0 ? 0 : a % b) ?? Default;
    static double Ratio(double a, double b) => b == 0 ? 0 : a / b;

    /// <summary>Arithmetic of two vectors, a component at a time; with <paramref name="scales"/>, of a vector and a number
    /// too (the number first only with <paramref name="numberFirst"/>: a number divided by a vector is not worked out).</summary>
    static EmulateValue? VectorOp(EmulateValue left, EmulateValue right, Func<double, double, double> op, bool scales, bool numberFirst = true)
    {
        if (left is Vector a && right is Vector b)
            return new Vector(op(a.X, b.X), op(a.Y, b.Y), op(a.Z, b.Z));
        if (!scales)
            return null;
        if (left is Vector vector && right is Number or Boolean)
            return new Vector(op(vector.X, right.AsNumber()), op(vector.Y, right.AsNumber()), op(vector.Z, right.AsNumber()));
        if (numberFirst && left is Number or Boolean && right is Vector scaled)
            return new Vector(op(left.AsNumber(), scaled.X), op(left.AsNumber(), scaled.Y), op(left.AsNumber(), scaled.Z));
        return null;
    }

    /// <summary>Angle Difference: from the first angle to the second, wrapped within 180 degrees either way. "The result
    /// is positive if the second angle is greater than the first angle, otherwise the result is zero or negative."</summary>
    public static double AngleDifference(double first, double second)
    {
        double difference = (second - first) % 360;
        if (difference > 180) difference -= 360;
        else if (difference <= -180) difference += 360;
        return difference;
    }

    /// <summary>Remove From Array: the array without the value, or without each value of an array. Whether the workshop
    /// removes every copy of a value or the first is not known, so a value the array has more than once isn't worked out.</summary>
    static Result<EmulateValue, string> RemoveFromArray(EmulateValue array, EmulateValue removed)
    {
        var values = array.Spread().ToList();
        foreach (var value in removed is Array ? removed.Spread() : [removed])
        {
            int copies = values.Count(item => AreEqual(item, value));
            if (copies > 1)
                return Result<EmulateValue, string>.Error("the emulator can't work out Remove From Array of a value the array has more than once: whether the workshop removes every copy isn't known");
            values.RemoveAll(item => AreEqual(item, value));
        }
        return From(values);
    }

    /// <summary>Randomized Array: the values in an order from the emulation's random numbers, the same every run.</summary>
    static EmulateValue Shuffled(EmulateValue array, EmulateState state)
    {
        var values = array.Spread().ToArray();
        if (state.Script is null)
            return From(values);
        for (int i = values.Length - 1; i > 0; i--)
        {
            int other = state.Script.Random.Next(i + 1);
            (values[i], values[other]) = (values[other], values[i]);
        }
        return From(values);
    }
    public static EmulateValue Pow(EmulateValue left, EmulateValue right) => NumOp(left, right, Math.Pow) ?? Default;
    public static EmulateValue Min(EmulateValue left, EmulateValue right) => NumOp(left, right, Math.Min) ?? Default;
    public static EmulateValue Max(EmulateValue left, EmulateValue right) => NumOp(left, right, Math.Max) ?? Default;

    /// <summary>Arithmetic of two numbers. The Workshop takes true and false as 1 and 0 here (a packed Boolean is set
    /// with (value - old) * 2^bit, Packing.cs).</summary>
    static EmulateValue? NumOp(EmulateValue left, EmulateValue right, Func<double, double, double> op)
    {
        if ((left, right) is (Number or Boolean, Number or Boolean))
            return op(left.AsNumber(), right.AsNumber());
        return default;
    }

    public static EmulateValue Compare(EmulateValue left, Operator op, EmulateValue right) => op switch
    {
        Operator.Equal => CompareEqual(left, right),
        Operator.NotEqual => !CompareEqual(left, right),
        Operator.LessThan => left.AsNumber() < right.AsNumber(),
        Operator.LessThanOrEqual => left.AsNumber() <= right.AsNumber(),
        Operator.GreaterThan => left.AsNumber() > right.AsNumber(),
        Operator.GreaterThanOrEqual => left.AsNumber() >= right.AsNumber(),
        _ => throw new NotImplementedException(),
    };

    /// <summary>== in the Workshop's Compare: as AreEqual, but a Boolean and a number compare as true and false, so
    /// 1 == True, as any number but 0 is (a packed Boolean reads as 1 or 0, Packing.cs).</summary>
    static bool CompareEqual(EmulateValue a, EmulateValue b) =>
        (a, b) is (Boolean, Number) or (Number, Boolean) ? a.AsBoolean() == b.AsBoolean() : AreEqual(a, b);

    public static bool AreEqual(EmulateValue a, EmulateValue b)
    {
        if (a is Array arrayA && b is Array arrayB && arrayA.Values.Length == arrayB.Values.Length)
        {
            for (int i = 0; i < arrayA.Values.Length; i++)
                if (!AreEqual(arrayA.Values[i], arrayB.Values[i]))
                    return false;
            return true;
        }
        // Record equality
        return a == b;
    }

    public static Result<EmulateValue, string> Evaluate(IWorkshopTree value, EmulateState state)
    {
        if (value is NumberElement number)
            return From(number.Value);
        else if (value is Element element)
        {
            var name = element.Function.Name;
            var p = element.ParameterValues;

            Result<EmulateValue, string> arithmetic(Func<EmulateValue, EmulateValue, EmulateValue> function)
            {
                return Evaluate(p[0], state).And(Evaluate(p[1], state)).MapValue(v => function(v.a, v.b));
            }

            Result<EmulateValue, string> eval(IWorkshopTree value) => Evaluate(value, state);

            Result<EmulateValue, string> one(Func<EmulateValue, EmulateValue> then) => eval(p[0]).MapValue(then);

            Result<EmulateValue, string> evalAll(Func<EmulateValue[], EmulateValue> then) => p.SelectResult(p => eval(p)).AndThen<EmulateValue>(values => then([.. values]));

            Result<string, string> evalEnumMember(int parameter) => p[parameter] is ElementEnumMember enumMember ?
                Result<string, string>.Ok(enumMember.Name) :
                Result<string, string>.Error("Expected workshop select value or constant");

            return (name, p.Length) switch
            {
                ("True", _) => From(true),
                ("False", _) => From(false),
                ("Add", 2) => arithmetic(Add),
                ("Subtract", 2) => arithmetic(Subtract),
                ("Multiply", 2) => arithmetic(Multiply),
                ("Divide", 2) => arithmetic(Divide),
                ("Modulo", 2) => arithmetic(Modulo),
                ("Raise To Power", 2) => arithmetic(Pow),
                ("Max", 2) => arithmetic(Max),
                ("Min", 2) => arithmetic(Min),
                ("Absolute Value", 1) => one(value => Math.Abs(value.AsNumber())),
                // Rounded as the compiler folds constants (Optimize.cs): Math.Round for To Nearest.
                ("Round To Integer", 2) => evalEnumMember(1).AndThen<EmulateValue>(rounding => one(value => rounding switch
                {
                    "Up" => Math.Ceiling(value.AsNumber()),
                    "Down" => Math.Floor(value.AsNumber()),
                    _ => Math.Round(value.AsNumber())
                })),
                ("Compare", 3) => Evaluate(p[0], state).And(EmulateHelper.ExtractOperator(p[1])).And(Evaluate(p[2], state)).MapValue(ab_c => Compare(ab_c.a.a, ab_c.a.b, ab_c.b)),
                ("And", 2) => arithmetic((a, b) => a.AsBoolean() && b.AsBoolean()),
                ("Or", 2) => arithmetic((a, b) => a.AsBoolean() || b.AsBoolean()),
                ("Not", 1) => one(value => !value.AsBoolean()),
                ("If-Then-Else", 3) => eval(p[0]).And(eval(p[1])).And(eval(p[2])).MapValue(ab_c => ab_c.a.a.AsBoolean() ? ab_c.a.b : ab_c.b),
                ("Count Of", 1) => Evaluate(p[0], state).MapValue(v => From(v.CountOf())),
                ("Array", _) => p.SelectResult(v => Evaluate(v, state)).MapValue(arrayValues => From(arrayValues.ToArray())),
                ("Empty Array", _) => From(values: []),
                ("First Of", 1) => Evaluate(p[0], state).MapValue(v => v.FirstOf()),
                ("Last Of", 1) => Evaluate(p[0], state).MapValue(v => v.LastOf()),
                ("Global Variable", 1) => EmulateHelper.ExtractVariableName(p[0]).MapValue(name => state.GetGlobalVariable(name).Value),
                ("Player Variable", 2) => eval(p[0]).And(EmulateHelper.ExtractVariableName(p[1])).MapValue((target_name) => state.GetPlayerVariable(target_name.a, target_name.b).Value),
                ("Value In Array", 2) => arithmetic((array, index) => array.ValueInArray(index)),
                ("Index Of Array Value", 2) => arithmetic((array, value) => array.IndexOf(value)),
                ("Append To Array", 2) => arithmetic((array, value) => array.Append(value)),
                ("Array Contains", 2) => arithmetic((array, value) => array.IndexOf(value).AsNumber() >= 0),
                ("Array Slice", 3) => evalAll(values => ArraySlice(values[0], values[1].AsNumber(), values[2].AsNumber())),
                ("Filtered Array", 2) => EvaluateFilter(p[0], p[1], state),
                ("Mapped Array", 2) => EvaluateMap(p[0], p[1], state),
                ("Sorted Array", 2) => EvaluateSorted(p[0], p[1], state),
                ("Is True For Any", 2) => EvaluateMap(p[0], p[1], state).MapValue(results => From(results.Spread().Any(result => result.AsBoolean()))),
                ("Is True For All", 2) => EvaluateMap(p[0], p[1], state).MapValue(results => From(results.Spread().All(result => result.AsBoolean()))),
                // The workshop calls it Current Array Element.
                ("Current Array Value" or "Current Array Element", _) => state.CurrentArrayValue ?? Default,
                ("Current Array Index", _) => state.CurrentArrayIndex ?? Default,
                ("String" or "Custom String", _) => EvaluateString(element, state),
                // Strings, read a character at a time (Compression.cs decompresses its text with these).
                ("String Length", 1) => one(value => value.AsText().Length),
                ("Char In String", 2) => arithmetic((text, index) => CharInString(text.AsText(), index.AsNumber())),
                ("Index Of String Char", 2) => arithmetic((text, character) => IndexOfStringChar(text.AsText(), character.AsText())),
                ("String Slice", 3) => evalAll(values => StringSlice(values[0].AsText(), values[1].AsNumber(), values[2].AsNumber())),
                ("Vector", 3) => eval(p[0]).And(eval(p[1])).And(eval(p[2])).MapValue(xy_z => From(xy_z.a.a, xy_z.a.b, xy_z.b)),
                ("X Component Of", 1) => eval(p[0]).MapValue(value => From(value.AsVector().X)),
                ("Y Component Of", 1) => eval(p[0]).MapValue(value => From(value.AsVector().Y)),
                ("Z Component Of", 1) => eval(p[0]).MapValue(value => From(value.AsVector().Z)),
                ("Custom Color", 4) => evalAll(values => From(values[0].AsNumber(), values[1].AsNumber(), values[2].AsNumber(), values[3].AsNumber())),
                ("Host Player", _) => state.PlayerList.GetHostValue() ?? Default,
                ("Event Player", _) => state.EventPlayer ?? Default,
                ("All Players", _) => From(state.PlayerList.Players.Select(player => (EmulateValue)player.Value)),
                ("Random Value In Array", 1) => one(array => RandomValueIn(array, state)),
                ("Random Integer", 2) => arithmetic((min, max) => state.Script is null ? min : state.Script.Random.Next((int)Math.Ceiling(min.AsNumber()), (int)Math.Floor(max.AsNumber()) + 1)),
                ("Random Real", 2) => arithmetic((min, max) => state.Script is null ? min : min.AsNumber() + state.Script.Random.NextDouble() * (max.AsNumber() - min.AsNumber())),
                ("Total Time Elapsed", _) => From(state.Script?.Seconds ?? 0),
                // Math and vectors: worked out as the compiler works them out for constants (Optimize.cs, Vertex).
                ("Square Root", 1) => one(value => Math.Sqrt(value.AsNumber())),
                ("Sine From Degrees", 1) => one(value => Math.Sin(value.AsNumber() * (Math.PI / 180))),
                ("Sine From Radians", 1) => one(value => Math.Sin(value.AsNumber())),
                ("Cosine From Degrees", 1) => one(value => Math.Cos(value.AsNumber() * (Math.PI / 180))),
                ("Cosine From Radians", 1) => one(value => Math.Cos(value.AsNumber())),
                ("Tangent From Degrees", 1) => one(value => Math.Tan(value.AsNumber() * (Math.PI / 180))),
                ("Tangent From Radians", 1) => one(value => Math.Tan(value.AsNumber())),
                ("Arcsine In Degrees", 1) => one(value => Math.Asin(value.AsNumber()) * (180 / Math.PI)),
                ("Arcsine In Radians", 1) => one(value => Math.Asin(value.AsNumber())),
                ("Arccosine In Degrees", 1) => one(value => Math.Acos(value.AsNumber()) * (180 / Math.PI)),
                ("Arccosine In Radians", 1) => one(value => Math.Acos(value.AsNumber())),
                ("Arctangent In Degrees", 2) => arithmetic((numerator, denominator) => Math.Atan2(numerator.AsNumber(), denominator.AsNumber()) * (180 / Math.PI)),
                ("Arctangent In Radians", 2) => arithmetic((numerator, denominator) => Math.Atan2(numerator.AsNumber(), denominator.AsNumber())),
                ("Angle Difference", 2) => arithmetic((first, second) => AngleDifference(first.AsNumber(), second.AsNumber())),
                ("Up", 0) => From(0, 1, 0),
                ("Down", 0) => From(0, -1, 0),
                ("Left", 0) => From(1, 0, 0),
                ("Right", 0) => From(-1, 0, 0),
                ("Forward", 0) => From(0, 0, 1),
                ("Backward", 0) => From(0, 0, -1),
                ("Distance Between", 2) => arithmetic((start, end) => start.AsVertex().DistanceTo(end.AsVertex())),
                ("Magnitude Of", 1) => one(value => value.AsVertex().Length),
                ("Normalize", 1) => one(value => FromVertex(value.AsVertex().Normalize().RemoveNaNs())),
                ("Vector Towards", 2) => arithmetic((start, end) => FromVertex(start.AsVertex().VectorTowards(end.AsVertex()))),
                ("Direction Towards", 2) => arithmetic((start, end) => FromVertex(start.AsVertex().DirectionTowards(end.AsVertex()).RemoveNaNs())),
                ("Dot Product", 2) => arithmetic((a, b) => a.AsVertex().DotProduct(b.AsVertex())),
                ("Cross Product", 2) => arithmetic((a, b) => FromVertex(a.AsVertex().CrossProduct(b.AsVertex()).RemoveNaNs())),
                ("Angle Between Vectors", 2) => arithmetic((a, b) =>
                {
                    double angle = Math.Acos(a.AsVertex().DotProduct(b.AsVertex()) / (a.AsVertex().Length * b.AsVertex().Length)) * (180 / Math.PI);
                    return double.IsNaN(angle) ? 0 : angle;
                }),
                // Text.
                ("String Contains", 2) => arithmetic((text, part) => text.AsText().Contains(part.AsText(), StringComparison.Ordinal)),
                ("String Replace", 3) => evalAll(values => values[1].AsText().Length == 0 ? values[0].AsText()
                    : values[0].AsText().Replace(values[1].AsText(), values[2].AsText(), StringComparison.Ordinal)),
                ("String Split", 2) => eval(p[0]).And(eval(p[1])).AndThen(text_separator => text_separator.b.AsText().Length == 0
                    ? Result<EmulateValue, string>.Error("the emulator can't work out String Split with an empty separator")
                    : Result<EmulateValue, string>.Ok(From(text_separator.a.AsText().Split(text_separator.b.AsText()).Select(part => (EmulateValue)part)))),
                // Arrays.
                ("Remove From Array", 2) => eval(p[0]).And(eval(p[1])).AndThen(array_removed => RemoveFromArray(array_removed.a, array_removed.b)),
                ("Randomized Array", 1) => one(array => Shuffled(array, state)),
                // Constants compared with others: a hero, a color.
                ("Hero", 1) => evalEnumMember(0).MapValue(hero => (EmulateValue)new GroupValue("Hero", hero)),
                ("Button", 1) => evalEnumMember(0).MapValue(button => (EmulateValue)new GroupValue("Button", button)),
                // A player's buttons and facing, as a test sets them (EmulateScript.HoldButton and SetFacing).
                ("Is Button Held", 2) => eval(p[0]).And(eval(p[1])).MapValue(player_button => From(
                    state.PlayerList.GetPlayerInformationFromValue(player_button.a) is { } held
                    && player_button.b is GroupValue { Type: "Button", Value: var button }
                    && held.HeldButtons.Contains(button))),
                ("Horizontal Facing Angle Of", 1) => one(player => state.PlayerList.GetPlayerInformationFromValue(player)?.HorizontalFacing ?? 0),
                ("Vertical Facing Angle Of", 1) => one(player => state.PlayerList.GetPlayerInformationFromValue(player)?.VerticalFacing ?? 0),
                ("Color", 1) => evalEnumMember(0).MapValue(color => (EmulateValue)new GroupValue("Color", color)),
                // Players have no team here: only all of them can be counted.
                ("Number Of Players", 1) => eval(p[0]).AndThen(team => team is GroupValue { Type: "Team", Value: "All Teams" }
                    ? Result<EmulateValue, string>.Ok(From(state.PlayerList.Players.Count()))
                    : Result<EmulateValue, string>.Error("the emulator can't work out Number Of Players of one team: its players have no team")),
                ("Null", _) => Default, // Do we need a dedicated null value? probably not
                // Entities (EmulateEntities): what a create action made, whether it is still there, and a dummy bot's
                // team and slot.
                (var lastValue, 0) when EmulateEntities.IsLastValue(lastValue) => From(state.Entities.Last(lastValue)),
                ("Entity Exists", 1) => one(value => state.PlayerList.GetPlayerInformationFromValue(value) is not null || state.Entities.Exists(value)),
                ("Team Of", 1) => Team("All Teams"),
                // The other team: Team 1 and Team 2 swap, All Teams stays.
                ("Opposite Team Of", 1) => one(value => value is GroupValue { Type: "Team", Value: var team }
                    ? Team(team switch { "Team 1" => "Team 2", "Team 2" => "Team 1", _ => team })
                    : value),
                ("Slot Of", 1) => one(value => value.AsNumber()),
                ("Team", 1) => evalEnumMember(0).MapValue(t => Team(t)),
                // A lobby setting is its default (the value at 2) until the host changes it.
                ("Workshop Setting Integer" or "Workshop Setting Real", 6) => eval(p[2]),
                ("Workshop Setting Toggle", 4) => eval(p[2]),
                ("Workshop Setting Combo", 5) => eval(p[2]),
                (_, _) => $"the emulator can't work out {name}"
            };
        }
        else if (value is DynamicSkip dynamicSkip)
        {
            return From(dynamicSkip.Value());
        }
        return $"the emulator can't work out a {value.GetType().Name}";
    }

    /// <summary>Random Value In Array: the same values every run, from the emulation's random numbers.</summary>
    static EmulateValue RandomValueIn(EmulateValue array, EmulateState state)
    {
        var values = array.Spread();
        if (array.CountOf() == 0)
            return Default;
        return values[state.Script?.Random.Next(values.Length) ?? 0];
    }

    /// <summary>A custom string's text as the workshop shows it: \" is a quote and \\ a backslash (Asserts.cs escapes them).</summary>
    static string Unescape(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('\\')) return text ?? "";
        var builder = new System.Text.StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\\' && i + 1 < text.Length && (text[i + 1] == '"' || text[i + 1] == '\\'))
                builder.Append(text[++i]);
            else
                builder.Append(text[i]);
        return builder.ToString();
    }

    static Result<EmulateValue, string> EvaluateString(Element element, EmulateState state)
    {
        if (element is not StringElement stringElement)
            return "Element is not a string";

        var str = Unescape(stringElement.Value);
        return stringElement.ParameterValues.SelectResult(p => Evaluate(p, state)).MapValue(formats =>
        {
            var f = formats.ToArray();
            for (int i = 0; i < f.Length; i++)
                str = str.Replace($"{{{i}}}", f[i].ToString());

            return From(str);
        });
    }

    static Result<EmulateValue, string> EvaluateFilter(IWorkshopTree array, IWorkshopTree condition, EmulateState state)
    {
        return EvaluateArrayOperation(
            state, array, condition,
            array =>
            {
                var newArray = new List<EmulateValue>();
                return (
                    (value, i) =>
                    {
                        if (value)
                            newArray.Add(array[i]);
                    },
                    () => From(newArray));
            });
    }

    /// <summary>Sorted Array: the values from the lowest rank to the highest; equal ranks keep their order.</summary>
    static Result<EmulateValue, string> EvaluateSorted(IWorkshopTree array, IWorkshopTree rank, EmulateState state)
    {
        return EvaluateArrayOperation(
            state, array, rank,
            array =>
            {
                var ranks = new double[array.Length];
                return (
                    (value, i) => ranks[i] = value.AsNumber(),
                    () => From(array.Select((value, i) => (value, i)).OrderBy(pair => ranks[pair.i]).ThenBy(pair => pair.i).Select(pair => pair.value).ToArray()));
            });
    }

    static Result<EmulateValue, string> EvaluateMap(IWorkshopTree array, IWorkshopTree condition, EmulateState state)
    {
        return EvaluateArrayOperation(
            state, array, condition,
            array =>
            {
                var newArray = new EmulateValue[array.Length];
                return (
                    (value, i) => newArray[i] = value,
                    () => From(newArray));
            }
        );
    }

    static Result<EmulateValue, string> EvaluateArrayOperation(
        EmulateState state,
        IWorkshopTree array,
        IWorkshopTree condition,
        Func<EmulateValue[],
            (Action<EmulateValue, int> onValue,
            Func<EmulateValue> getResult)> factory)
    {
        return Evaluate(array, state).AndThen<EmulateValue>(array =>
        {
            var spread = array.Spread();
            var (onValue, getResult) = factory(spread);

            for (int i = 0; i < spread.Length; i++)
            {
                var item = spread[i];

                // Evaluate condition using array information of current index.
                var evaluation = Evaluate(condition, state.WithArrayInformation(item, i));
                if (evaluation.Get(out var value, out var error))
                    onValue(value, i);
                else
                    return error;
            }

            return getResult();
        });
    }
}