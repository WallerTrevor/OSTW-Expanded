#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;

namespace Deltin.Deltinteger.Parse;

// Compressed arrays: @Compressed before a globalvar whose value is an array written out, of numbers or of Vectors of
// numbers, keeps the array in the workshop as text, and a rule made for it decompresses the text into the variable at
// the start of the game. Workshop makers compress big map data this way by hand (the zombies mode's
// local_compressor.py, the pathfinder's baked nodes): a value written out costs elements (2 for a number, 7 for a
// Vector), and a string a few however long it is. The costs here are the compiler's element counts (ElementCount),
// which count a string without formats as 2. The game is thought to count more (not measured yet), so a compressed
// array may cost a few elements more a string in game than its hover says.
//
//   @Compressed globalvar Vector[] spawns = [Vector(12.5, 0, -40.25), Vector(13, 0.5, -38), ...];
//   @Compressed(0.01) globalvar Number[] heights = [1.234, 5.678, ...];
//
// Each value is kept as a whole number: times the smallest number that makes every value of its axis whole (4 for
// quarters, 100 for hundredths), so each comes back as written; or, with a precision given, rounded to it
// (@Compressed(0.01): to hundredths), and the hover says the most a value moves. Each axis (a Number array has one, a
// Vector array x, y and z) is counted from its lowest value, in base 1024: one character for 1024 values or fewer,
// two for 1,048,576, three for whole numbers up to 16,777,215 apart (24 bits, which a workshop number holds exactly),
// and none when every value is the same. The characters are the 1024 of the zombies mode's alphabet.txt, proven in
// game. An item's characters follow each other, the most significant first, and a string holds 128 characters at most
// (the workshop's limit), with no item split between two.
//
// The rule "Decompress @Compressed arrays" (Ongoing - Global, after the Initial Global and Initial Player rules) sets
// the table of characters once (only the 128-character pieces the digits reach), then decompresses each compressed
// variable in the order they are declared, one string a tick, as the pathfinder bakes its nodes (decompressing it all
// at once would spike the server load): Mapped Array turns a string's items into values, each digit being
// Index Of String Char(table, Char In String(text, place)). A variable with one string is Set to them; with more, a
// For loop appends each string's. Decompressed() is true once every compressed variable is: rules that run at the
// start wait for it.
//
// The hover on @Compressed compares the elements: the array written out, against its text and decompress code, plus
// what every compressed variable shares (the rule, the table, the flag). A variable compression doesn't pay for is
// warned of, and so are compressed variables that together don't pay for what they share.

/// <summary>One axis of a compressed array (a Number array has one; a Vector array x, y and z): its values times Scale,
/// whole numbers from Lowest to Highest, kept counted from Lowest in Width characters each.</summary>
public sealed record CompressedAxis(string Name, long Scale, long Lowest, long Highest, int Width)
{
    /// <summary>The distance from its lowest whole number to its highest.</summary>
    public long Span => Highest - Lowest;

    /// <summary>Its value read from the text: its characters (from the item's first character and its start among
    /// them) as a whole number, the most significant first, plus its lowest, divided by its scale. With no characters,
    /// as every value is the same: that value.</summary>
    public Element Read(Func<Element> table, Func<Element> text, Func<Element> first, int start)
    {
        if (Width == 0)
            return Constant();
        Element? whole = null;
        for (int place = 0; place < Width; place++)
        {
            int at = start + place;
            var position = at == 0 ? first() : Element.Add(first(), Element.Num(at));
            var digit = Element.Part("Index Of String Char", table(), Element.Part("Char In String", text(), position));
            double worth = Math.Pow(CompressedVariables.Base, Width - 1 - place);
            var term = worth == 1 ? digit : Element.Multiply(digit, Element.Num(worth));
            whole = whole is null ? term : Element.Add(whole, term);
        }
        whole = Lowest switch
        {
            > 0 => Element.Add(whole!, Element.Num(Lowest)),
            < 0 => Element.Subtract(whole!, Element.Num(-Lowest)),
            _ => whole!
        };
        return Scale == 1 ? whole : Element.Divide(whole, Element.Num(Scale));
    }

    /// <summary>The value every item has: written out when it has 10 decimals or fewer (as workshop numbers are
    /// written), else divided out.</summary>
    Element Constant()
    {
        decimal value = (decimal)Lowest / Scale;
        return value == Math.Round(value, 10) ? Element.Num((double)value) : Element.Divide(Element.Num(Lowest), Element.Num(Scale));
    }

    /// <summary>How it is kept, in words: "x times 4, as whole numbers from -160 to 1200, in 2 characters".</summary>
    public string InWords(bool vectors)
    {
        string name = vectors ? Name + " " : "";
        if (Width == 0)
            return $"{name}all {(decimal)Lowest / Scale}, in no characters";
        string times = Scale == 1 ? "" : $"times {Scale}, ";
        return $"{name}{times}as whole numbers from {Lowest} to {Highest}, in {Width} character{(Width == 1 ? "" : "s")}";
    }
}

/// <summary>A compressed array: its values, how they are kept, and the text they are kept as.</summary>
public sealed class CompressedArray
{
    public required Var Var { get; init; }
    /// <summary>Vectors, or numbers.</summary>
    public required bool Vectors { get; init; }
    /// <summary>The values as written: a number, or a Vector's x, y and z, for each item.</summary>
    public required double[][] Values { get; init; }
    public required CompressedAxis[] Axes { get; init; }
    /// <summary>The precision given (@Compressed(0.25)), or null: each value as written.</summary>
    public decimal? Step { get; init; }
    /// <summary>The most a value moves, rounded to the precision (0 without one).</summary>
    public double MostMoved { get; init; }
    /// <summary>The text: strings of 128 characters at most, each holding whole items.</summary>
    public required string[] Strings { get; init; }
    /// <summary>The largest digit in the text: the table of characters reaches it.</summary>
    public required int LargestDigit { get; init; }

    public int Count => Values.Length;
    /// <summary>The characters an item takes.</summary>
    public int ItemLength => Axes.Sum(axis => axis.Width);
    /// <summary>The items a string holds: each but the last holds this many.</summary>
    public int PerString => CompressedVariables.StringLength / ItemLength;
    /// <summary>The slots of the range mapped into values it needs: a string's items.</summary>
    public int Slots => Strings.Length == 1 ? Count : PerString;
    /// <summary>"214 vectors", "1 number".</summary>
    public string Items => $"{Count} {(Vectors ? "vector" : "number")}{(Count == 1 ? "" : "s")}";
}

/// <summary>A globalvar whose array written out compressing would make smaller (CompressedVariables.Candidates): its
/// elements written out, compressed, and what the code every compressed variable shares would cost more.</summary>
public sealed record CompressionCandidate(Var Var, CompressedArray Array, int Written, int Own, int SharedMore)
{
    public int Saves => Written - Own - SharedMore;
}

/// <summary>The project's compressed variables: how each is kept, what it costs, and the rule that decompresses them.</summary>
public class CompressedVariables : IComponent
{
    /// <summary>The values a character holds.</summary>
    public const int Base = 1024;
    /// <summary>The characters a string holds at most: the workshop's limit.</summary>
    public const int StringLength = 128;
    /// <summary>A workshop number holds whole numbers exactly up to 16,777,215: 24 bits.</summary>
    public const long Largest = 16_777_215;

    public const string Place = "@Compressed goes on a globalvar whose value is an array written out: it keeps the array as text, decompressed at the start of the game";
    public const string LabelNote = "Compressed: kept as text in the workshop, and decompressed into the variable at the start of the game, one string a tick: rules that run at the start wait for Decompressed(). Hover @Compressed for its size and costs.";
    public const string RuleName = "Decompress @Compressed arrays";

    /// <summary>The alphabet's characters, as runs from one character to another.</summary>
    static readonly int[] AlphabetRuns =
    [
        0x21, 0x21, 0x23, 0x2F, 0x3A, 0x40, 0x5B, 0x5B, 0x5D, 0x60, 0x7C, 0x7C, 0x7E, 0xA9, 0xAB, 0xB1, 0xB4, 0xB4,
        0xB6, 0xB8, 0xBB, 0xBB, 0xBF, 0xBF, 0xD7, 0xD7, 0xF7, 0xF7, 0x2C2, 0x2C5, 0x2D2, 0x2DF, 0x2E5, 0x2EB,
        0x2ED, 0x2ED, 0x2EF, 0x36F, 0x375, 0x375, 0x378, 0x379, 0x37E, 0x37E, 0x380, 0x385, 0x387, 0x387, 0x38B, 0x38B,
        0x38D, 0x38D, 0x3A2, 0x3A2, 0x3F6, 0x3F6, 0x482, 0x489, 0x530, 0x530, 0x557, 0x558, 0x55A, 0x55F, 0x589, 0x5CF,
        0x5EB, 0x5EE, 0x5F3, 0x61F, 0x64B, 0x65F, 0x66A, 0x66D, 0x670, 0x670, 0x6D4, 0x6D4, 0x6D6, 0x6E4, 0x6E7, 0x6ED,
        0x6FD, 0x6FE, 0x700, 0x70F, 0x711, 0x711, 0x730, 0x74C, 0x7A6, 0x7B0, 0x7B2, 0x7BF, 0x7EB, 0x7F3, 0x7F6, 0x7F9,
        0x7FB, 0x7FF, 0x816, 0x819, 0x81B, 0x823, 0x825, 0x827, 0x829, 0x83F, 0x859, 0x85F, 0x86B, 0x89F, 0x8B5, 0x8B5,
        0x8C8, 0x903, 0x93A, 0x93C, 0x93E, 0x94F, 0x951, 0x957, 0x962, 0x965, 0x970, 0x970, 0x981, 0x984, 0x98D, 0x98E,
        0x991, 0x992, 0x9A9, 0x9A9, 0x9B1, 0x9B1, 0x9B3, 0x9B5, 0x9BA, 0x9BC, 0x9BE, 0x9CD, 0x9CF, 0x9DB, 0x9DE, 0x9DE,
        0x9E2, 0x9E5, 0x9F2, 0x9F3, 0x9FA, 0x9FB, 0x9FD, 0xA04, 0xA0B, 0xA0E, 0xA11, 0xA12, 0xA29, 0xA29, 0xA31, 0xA31,
        0xA34, 0xA34, 0xA37, 0xA37, 0xA3A, 0xA58, 0xA5D, 0xA5D, 0xA5F, 0xA65, 0xA70, 0xA71, 0xA75, 0xA84, 0xA8E, 0xA8E,
        0xA92, 0xA92, 0xAA9, 0xAA9, 0xAB1, 0xAB1, 0xAB4, 0xAB4, 0xABA, 0xABC, 0xABE, 0xACF, 0xAD1, 0xADF, 0xAE2, 0xAE5,
        0xAF0, 0xAF8, 0xAFA, 0xB04, 0xB0D, 0xB0E, 0xB11, 0xB12, 0xB29, 0xB29, 0xB31, 0xB31, 0xB34, 0xB34, 0xB3A, 0xB3C,
        0xB3E, 0xB5B, 0xB5E, 0xB5E, 0xB62, 0xB65, 0xB70, 0xB70, 0xB78, 0xB82, 0xB84, 0xB84, 0xB8B, 0xB8D, 0xB91, 0xB91,
        0xB96, 0xB98, 0xB9B, 0xB9B, 0xB9D, 0xB9D, 0xBA0, 0xBA2, 0xBA5, 0xBA7, 0xBAB, 0xBAD, 0xBBA, 0xBCF, 0xBD1, 0xBD6
    ];

    /// <summary>The 1024 characters, in order: a character's place is the digit it stands for. The zombies mode's
    /// alphabet.txt, proven in game; it has no letters, digits, quotes, backslashes or braces, so the text is written
    /// as it is.</summary>
    public static readonly string Alphabet = MakeAlphabet();

    static string MakeAlphabet()
    {
        var alphabet = new StringBuilder(Base);
        for (int run = 0; run < AlphabetRuns.Length; run += 2)
            for (int character = AlphabetRuns[run]; character <= AlphabetRuns[run + 1]; character++)
                alphabet.Append((char)character);
        return alphabet.ToString();
    }

    DeltinScript _deltinScript = null!;
    readonly Dictionary<Var, CompressedArray> _arrays = [];
    readonly Dictionary<Var, (ParseInfo ParseInfo, DocRange Name, DocRange Tag, string Written)> _tags = [];
    readonly Dictionary<Var, IndexReference> _targets = [];
    IndexReference? _flag;

    public void Init(DeltinScript deltinScript)
    {
        _deltinScript = deltinScript;
        deltinScript.StagedInitiation.On(InitiationStage.PostContent, Tally);
    }

    /// <summary>The compressed arrays, in the order their variables are declared.</summary>
    public IEnumerable<CompressedArray> Arrays => _deltinScript.RulesetVariables.Where(_arrays.ContainsKey).Select(var => _arrays[var]);

    /// <summary>How a variable is compressed, or null when it isn't (or an error says it can't be).</summary>
    public CompressedArray? ArrayOf(Var var) => _arrays.GetValueOrDefault(var);

    /// <summary>@Compressed's documentation, before its array is worked out.</summary>
    public static MarkupBuilder Documentation() => new MarkupBuilder().StartCodeLine().Add("@Compressed  |  @Compressed(precision)").EndCodeLine().NewSection()
        .Add("Keeps a globalvar's array written out, of numbers or of Vectors of numbers, as text in the workshop, which a rule decompresses "
            + "into the variable at the start of the game, one string a tick: a value written out costs elements (2 for a number, 7 for a Vector), "
            + "and a string a few however long it is. Each value comes back as written, or rounded to the precision given, as in @Compressed(0.01). "
            + "Rules that run at the start wait for Decompressed().");

    /// <summary>
    /// Works out how a @Compressed variable's array is kept. Its value must be an array written out, of numbers or of
    /// Vectors of numbers, on a globalvar; errors say why it can't be compressed.
    /// </summary>
    internal static void Resolve(ParseInfo parseInfo, Scope scope, Var var, TagComponent tag, string? otherTag, DocRange? valueRange)
    {
        var values = new TagValues(parseInfo, scope, tag, 1, [], "it takes a precision, as in @Compressed(0.01)");
        if (var.VariableType == VariableType.Player)
        {
            parseInfo.Error("@Compressed goes on a globalvar: the array is the same for every player, so a playervar would decompress it for each one", tag.Range);
            return;
        }
        if (var.Persist)
        {
            parseInfo.Error("A compressed variable is decompressed at the start of each game, so it can't persist", tag.Range);
            return;
        }
        if (otherTag is not null)
        {
            parseInfo.Error(otherTag == "Setting"
                ? "@Compressed keeps an array written out, and @Setting makes the value a lobby setting: use one of them"
                : $"@Compressed keeps an array as text, and @{otherTag} keeps a value in a few bits: use one of them", tag.Range);
            return;
        }

        decimal? step = null;
        if (values.InOrder > 0)
        {
            var given = values.NumberAt(0, "precision", "@Compressed(0.01)");
            if (given is null)
                return;
            step = Step(given.Value);
            if (step is null)
            {
                parseInfo.Error($"A precision is a number such as 0.5, 0.25, 0.1 or 0.01, which 1 is a whole number of (1 keeps whole numbers): {given.Value} isn't one", values.RangeAt(0));
                return;
            }
        }

        var errorRange = valueRange ?? tag.Range;
        if (var.InitialValueExpression is not CreateArrayAction array)
        {
            parseInfo.Error(var.InitialValueExpression is null
                ? "A compressed variable needs its array written out, as in = [Vector(1, 2, 3), Vector(4, 5, 6)] or = [10, 25, 40]: it is compressed as the code compiles"
                : "@Compressed keeps an array written out, as in = [Vector(1, 2, 3), Vector(4, 5, 6)] or = [10, 25, 40]: it is compressed as the code compiles", errorRange);
            return;
        }
        if (array.Values.Length == 0)
        {
            parseInfo.Warning("The array is empty, so there is nothing to compress", tag.Range);
            return;
        }

        // Its values: numbers, or Vectors of numbers, written out; all of one kind.
        var items = ReadItems(array, out bool vectors, out int problemAt, out string? itemProblem);
        if (items is null)
        {
            parseInfo.Error(itemProblem!, array.ValueRanges[problemAt]);
            return;
        }

        var compressed = Plan(var, items, vectors, step, out string? problem);
        if (compressed is null)
        {
            parseInfo.Error(problem!, tag.Range);
            return;
        }
        var component = parseInfo.TranslateInfo.GetComponent<CompressedVariables>();
        component._arrays[var] = compressed;
        string written = step is decimal given2 ? $"@Compressed({given2})" : "@Compressed";
        component._tags[var] = (parseInfo, tag.Syntax.Name.Range, tag.Range, written);
    }

    /// <summary>An array's values, each a number or a Vector's x, y and z, when they are numbers written out, or Vectors
    /// of them, all of one kind; else null, with the place of the value that isn't and why.</summary>
    static List<double[]>? ReadItems(CreateArrayAction array, out bool vectors, out int problemAt, out string? problem)
    {
        var items = new List<double[]>();
        vectors = false;
        problemAt = -1;
        problem = null;
        for (int i = 0; i < array.Values.Length; i++)
        {
            if (ItemOf(array.Values[i]) is not double[] item)
            {
                (problemAt, problem) = (i, "Each value of a compressed array is a number written out, or a Vector of numbers written out, as in Vector(1, 2.5, -3): it is compressed as the code compiles");
                return null;
            }
            if (i == 0)
                vectors = item.Length == 3;
            else if (vectors != (item.Length == 3))
            {
                (problemAt, problem) = (i, "A compressed array holds numbers or Vectors, not both");
                return null;
            }
            items.Add(item);
        }
        return items;
    }

    /// <summary>A value of the array: a number written out, or a Vector's x, y and z (a value left out is 0). Null for
    /// anything else.</summary>
    static double[]? ItemOf(IExpression value)
    {
        if (value is NumberAction number)
            return [number.Value];
        if (value is CallMethodAction { CallingMethod: { Name: "Vector" } method, Result: FunctionInvokeResult result }
            && method is not DefinedMethodInstance && result.Match?.OrderedParameters is { Length: 3 } parameters)
        {
            var components = new double[3];
            for (int i = 0; i < 3; i++)
            {
                switch (parameters[i].GivenExpression)
                {
                    case null:
                        break;
                    case NumberAction component:
                        components[i] = component.Value;
                        break;
                    default:
                        return null;
                }
            }
            return components;
        }
        return null;
    }

    /// <summary>The precision when 1 is a whole number of it (1, 0.5, 0.25, 0.1, 0.01...), or null.</summary>
    static decimal? Step(double given)
    {
        if (given <= 0 || given > 1)
            return null;
        decimal step = (decimal)given;
        decimal times = 1 / step;
        return times == decimal.Truncate(times) && times <= 10_000_000_000 ? step : null;
    }

    /// <summary>The smallest whole number that makes each value times it whole (4 for quarters, 100 for hundredths), or
    /// null when a value has more than 10 decimals (workshop numbers are written with 10 at most).</summary>
    static long? ExactScale(IEnumerable<decimal> values)
    {
        long scale = 1;
        foreach (var value in values)
        {
            decimal fraction = Math.Abs(value - decimal.Truncate(value));
            if (fraction == 0)
                continue;
            long power = 1;
            while (fraction * power != decimal.Truncate(fraction * power))
            {
                if (power == 10_000_000_000)
                    return null;
                power *= 10;
            }
            long denominator = power / Gcd((long)(fraction * power), power);
            scale = scale / Gcd(scale, denominator) * denominator;
        }
        return scale;
    }

    static long Gcd(long a, long b)
    {
        while (b != 0)
            (a, b) = (b, a % b);
        return a;
    }

    /// <summary>The characters a span of whole numbers needs: none for one value, then 1, 2 or 3.</summary>
    static int WidthFor(long span) => span == 0 ? 0 : span < Base ? 1 : span < Base * Base ? 2 : 3;

    /// <summary>
    /// How the values are kept, or null with the problem: each axis's scale (the precision's, or the smallest that keeps
    /// its values as written), lowest and characters, and the text. Every value times its scale must be a whole number
    /// a workshop number holds exactly, at most 16,777,215 from the others of its axis.
    /// </summary>
    public static CompressedArray? Plan(Var var, IReadOnlyList<double[]> items, bool vectors, decimal? step, out string? problem)
    {
        problem = null;
        int axisCount = vectors ? 3 : 1;
        string[] names = vectors ? ["x", "y", "z"] : ["value"];
        var axes = new CompressedAxis[axisCount];
        var scaled = new long[items.Count][];
        for (int i = 0; i < items.Count; i++)
            scaled[i] = new long[axisCount];
        double mostMoved = 0;

        for (int axis = 0; axis < axisCount; axis++)
        {
            decimal[] column;
            try
            {
                column = items.Select(item => (decimal)item[axis]).ToArray();
            }
            catch (OverflowException)
            {
                problem = "A value is too large to compress";
                return null;
            }
            string what = vectors ? $"the {names[axis]} values" : "the values";

            long scale;
            if (step is decimal given)
                scale = (long)(1 / given);
            else if (ExactScale(column) is long exact)
                scale = exact;
            else
            {
                problem = $"Kept as written, {what} need more than 10 decimals: give @Compressed a precision, as in @Compressed(0.001)";
                return null;
            }

            var wholes = column.Select(value => Math.Round(value * scale, MidpointRounding.AwayFromZero)).ToArray();
            decimal low = wholes.Min(), high = wholes.Max();
            if (Math.Abs(low) > Largest || Math.Abs(high) > Largest || high - low > Largest)
            {
                string times = scale == 1 ? "" : $" (each value times {scale})";
                problem = $"{(step is null ? "Kept as written" : $"Rounded to {step}")}, {what} are whole numbers from {low} to {high}{times}: "
                    + "a compressed array keeps whole numbers from -16,777,215 to 16,777,215, at most 16,777,215 apart (24 bits, which a workshop number holds exactly). "
                    + (step is null ? "Give @Compressed a precision, as in @Compressed(0.01)" : "Give a coarser precision");
                return null;
            }
            for (int i = 0; i < items.Count; i++)
            {
                scaled[i][axis] = (long)wholes[i];
                if (step is not null)
                    mostMoved = Math.Max(mostMoved, (double)Math.Abs(column[i] - wholes[i] / scale));
            }
            axes[axis] = new CompressedAxis(names[axis], scale, (long)low, (long)high, WidthFor((long)(high - low)));
        }

        // An item takes a character at least, so the strings can be counted into items.
        if (axes.All(axis => axis.Width == 0))
            axes[0] = axes[0] with { Width = 1 };

        // The text: each item's characters, the most significant first, in strings of whole items.
        int itemLength = axes.Sum(axis => axis.Width);
        int perString = StringLength / itemLength;
        var strings = new List<string>();
        var text = new StringBuilder();
        int largestDigit = 0;
        for (int i = 0; i < items.Count; i++)
        {
            if (i > 0 && i % perString == 0)
            {
                strings.Add(text.ToString());
                text.Clear();
            }
            for (int axis = 0; axis < axisCount; axis++)
            {
                long value = scaled[i][axis] - axes[axis].Lowest;
                for (int place = axes[axis].Width - 1; place >= 0; place--)
                {
                    int digit = (int)((value >> (10 * place)) & (Base - 1));
                    largestDigit = Math.Max(largestDigit, digit);
                    text.Append(Alphabet[digit]);
                }
            }
        }
        strings.Add(text.ToString());

        return new CompressedArray
        {
            Var = var,
            Vectors = vectors,
            Values = items.ToArray(),
            Axes = axes,
            Step = step,
            MostMoved = mostMoved,
            Strings = strings.ToArray(),
            LargestDigit = largestDigit
        };
    }

    // ---- The decompress code ----

    /// <summary>The variables the decompress rule uses: the table of characters, the string being decompressed, the
    /// For loop's counter, a range of slots that Mapped Array turns into values, and the flag Decompressed() reads.</summary>
    sealed record Helpers(IndexReference Table, IndexReference Text, IndexReference Index, IndexReference Range, IndexReference Flag);

    /// <summary>Stand-ins for the helpers and a variable, to count the elements before the variables have places.</summary>
    static Helpers StandIns() => new(StandIn("table"), StandIn("text"), StandIn("index"), StandIn("range"), StandIn("flag", true));

    static IndexReference StandIn(string name, bool extended = false) =>
        extended ? new IndexReference(null, new WorkshopVariable(true, 0, name), Element.Num(0)) : new IndexReference(null, new WorkshopVariable(true, 0, name));

    /// <summary>A value of the array, read from the text, for the item whose first character is at 'first'.</summary>
    static Element Item(CompressedArray array, Helpers helpers, Func<Element> first)
    {
        int start = 0;
        var parts = new List<Element>();
        foreach (var axis in array.Axes)
        {
            parts.Add(axis.Read(() => helpers.Table.Get(), () => helpers.Text.Get(), first, start));
            start += axis.Width;
        }
        return array.Vectors ? Element.Vector(parts[0], parts[1], parts[2]) : parts[0];
    }

    /// <summary>The values of the string in the text variable: Mapped Array over its items' slots. An item of one
    /// character is read at Current Array Index; longer ones at Current Array Element, mapped first to their first
    /// characters (Current Array Index * the item's length), which saves elements on each character read.</summary>
    static Element Mapped(CompressedArray array, Helpers helpers, Element count)
    {
        var slots = Element.Slice(helpers.Range.Get(), Element.Num(0), count);
        if (array.ItemLength == 1)
            return Element.Map(slots, Item(array, helpers, Element.ArrayIndex));
        var firsts = Element.Map(slots, Element.Multiply(Element.ArrayIndex(), Element.Num(array.ItemLength)));
        return Element.Map(firsts, Item(array, helpers, Element.ArrayElement));
    }

    /// <summary>A compressed variable's decompress actions: with one string, the text is set and the variable Set to
    /// its values; with more, the variable starts empty and a For loop appends each string's values. A tick's wait
    /// follows each string.</summary>
    static List<Element> Actions(CompressedArray array, IndexReference target, Helpers helpers)
    {
        var actions = new List<Element>();
        if (array.Strings.Length == 1)
        {
            actions.AddRange(helpers.Text.SetVariable(Element.CustomString(array.Strings[0])));
            actions.AddRange(target.SetVariable(Mapped(array, helpers, Element.Num(array.Count))));
            actions.Add(Element.Wait());
            return actions;
        }

        actions.AddRange(target.SetVariable(Element.EmptyArray()));
        actions.Add(Element.ForGlobalVariable(helpers.Index.WorkshopVariable, Element.Num(0), Element.Num(array.Strings.Length), Element.Num(1)));
        var strings = Element.CreateArray(array.Strings.Select(text => (IWorkshopTree)Element.CustomString(text)).ToArray());
        actions.AddRange(helpers.Text.SetVariable(Element.ValueInArray(strings, helpers.Index.Get())));
        // A string's items: its characters over an item's.
        Element length = Element.StringLength(helpers.Text.Get());
        var count = array.ItemLength == 1 ? length : Element.Divide(length, Element.Num(array.ItemLength));
        actions.AddRange(target.ModifyVariable(Operation.AppendToArray, Mapped(array, helpers, count)));
        actions.Add(Element.Wait());
        actions.Add(Element.End());
        return actions;
    }

    /// <summary>The 128-character pieces of the table the digits reach.</summary>
    static int Pieces(IEnumerable<CompressedArray> arrays) => arrays.Max(array => array.LargestDigit) / StringLength + 1;

    /// <summary>The actions every compressed variable shares, before them: the table of characters (only the pieces
    /// the digits reach, joined), and the range of slots, as long as the most items a string holds.</summary>
    static List<Element> Start(IEnumerable<CompressedArray> arrays, Helpers helpers)
    {
        var pieces = Enumerable.Range(0, Pieces(arrays)).Select(piece => (IWorkshopTree)Element.CustomString(Alphabet.Substring(piece * StringLength, StringLength))).ToArray();
        var actions = new List<Element>();
        actions.AddRange(helpers.Table.SetVariable((Element)StringElement.Join(pieces)));
        actions.AddRange(helpers.Range.SetVariable(Element.Num(0), null, Element.Num(arrays.Max(array => array.Slots) - 1)));
        return actions;
    }

    // ---- Costs ----

    /// <summary>The elements of the array written out: its Set in the Initial Global rule.</summary>
    static int WrittenCost(CompressedArray array, IndexReference target)
    {
        var values = array.Values.Select(item => array.Vectors
            ? (IWorkshopTree)Element.Vector(Element.Num(item[0]), Element.Num(item[1]), Element.Num(item[2]))
            : Element.Num(item[0])).ToArray();
        return target.SetVariable(Element.CreateArray(values)).Sum(action => action.ElementCount());
    }

    /// <summary>The elements of a variable's own decompress code, text included.</summary>
    static int OwnCost(CompressedArray array, IndexReference target) => Actions(array, target, StandIns()).Sum(action => action.ElementCount());

    /// <summary>The elements every compressed variable shares: the rule, the table, the range and the flag.</summary>
    static int SharedCost(IEnumerable<CompressedArray> arrays)
    {
        var helpers = StandIns();
        return 1 + Start(arrays, helpers).Sum(action => action.ElementCount()) + helpers.Flag.SetVariable(Element.True()).Sum(action => action.ElementCount());
    }

    static IndexReference TargetStandIn(Var var) => StandIn("target", var.InExtendedCollection);

    /// <summary>What a compressed variable costs: written out, compressed (its own code and text), and what it saves.</summary>
    public (int Written, int Own) Costs(CompressedArray array)
    {
        var target = TargetStandIn(array.Var);
        return (WrittenCost(array, target), OwnCost(array, target));
    }

    /// <summary>
    /// The globalvars whose arrays are written out (numbers, or Vectors of numbers) that compressing as written would make
    /// smaller: its text and decompress code, plus what the code every compressed variable shares would cost more, under
    /// the array written out. The editor offers @Compressed for these. A variable tagged @Setting or @Packed, or that
    /// persists, isn't one.
    /// </summary>
    public static List<CompressionCandidate> Candidates(DeltinScript script)
    {
        var compressed = script.IsComponent<CompressedVariables>(out var component) ? component._arrays.Values.ToList() : [];
        int sharedNow = compressed.Count == 0 ? 0 : SharedCost(compressed);
        var candidates = new List<CompressionCandidate>();
        foreach (var var in script.RulesetVariables)
        {
            if (var.VariableType != VariableType.Global || var.IsTeamVariable || var.Persist
                || var.Tags.Any(tag => tag.Kind is TagKind.Setting or TagKind.Packed or TagKind.Compressed)
                || var.InitialValueExpression is not CreateArrayAction { Values.Length: > 0 } array
                || ReadItems(array, out bool vectors, out _, out _) is not { } items
                || Plan(var, items, vectors, null, out _) is not { } plan)
                continue;
            var target = TargetStandIn(var);
            int written = WrittenCost(plan, target), own = OwnCost(plan, target);
            int sharedMore = SharedCost(compressed.Append(plan)) - sharedNow;
            if (written - own - sharedMore > 0)
                candidates.Add(new(var, plan, written, own, sharedMore));
        }
        return candidates;
    }

    /// <summary>What every compressed variable shares, or 0 when none is.</summary>
    public int Shared => _arrays.Count == 0 ? 0 : SharedCost(_arrays.Values);

    /// <summary>The ticks the decompress rule takes: one a string.</summary>
    public int Ticks => _arrays.Values.Sum(array => array.Strings.Length);

    /// <summary>
    /// Once every compressed variable is worked out: says on each @Compressed how it is kept and what it costs, and warns
    /// of a variable compression doesn't pay for, and of compressed variables that together don't pay for what they share.
    /// </summary>
    void Tally()
    {
        if (_arrays.Count == 0)
            return;
        int shared = Shared;
        var costs = _arrays.Values.ToDictionary(array => array.Var, Costs);
        int saved = costs.Values.Sum(cost => cost.Written - cost.Own);
        foreach (var array in _arrays.Values)
        {
            var (parseInfo, name, tag, written) = _tags[array.Var];
            var (writtenCost, own) = costs[array.Var];
            parseInfo.Script.AddHover(name, Hover(array, written, writtenCost, own, shared));
            if (own >= writtenCost)
                parseInfo.Warning($"Compressing {array.Var.Name} costs {own} elements, and writing it out {writtenCost}: it holds too few values to pay for its decompress code, so write it out (remove @Compressed)", tag);
            else if (saved <= shared)
                parseInfo.Warning($"The compressed variables save {saved} elements together, and the decompress code they share costs {shared}: compressing doesn't pay for so few values, so write them out (remove @Compressed)", tag);
        }
    }

    /// <summary>@Compressed's hover once its array is worked out: how it is kept, how long decompressing takes and what
    /// it costs against the array written out.</summary>
    MarkupBuilder Hover(CompressedArray array, string written, int writtenCost, int own, int shared)
    {
        int strings = array.Strings.Length;
        string kept = $"Kept as {strings} string{(strings == 1 ? "" : "s")} of text ({array.ItemLength} character{(array.ItemLength == 1 ? "" : "s")} an item, "
            + $"{Math.Min(array.PerString, array.Count)} items a string): {array.Items}, decompressed at the start of the game, one string a tick. "
            + $"Decompressed() is true once every compressed variable is, after {Ticks} tick{(Ticks == 1 ? "" : "s")}.";
        string values = array.Step is decimal step
            ? array.MostMoved == 0
                ? $"Rounded to {step}: every value is a multiple of it, so none moves."
                : $"Rounded to {step}: the most a value moves is {Math.Round(array.MostMoved, 10)}."
            : "Each value comes back as written.";
        string axes = string.Join("; ", array.Axes.Select(axis => axis.InWords(array.Vectors)));
        string cost = $"Written out: {writtenCost} elements. Compressed: {own} for this array (its text and decompress code), plus {shared} shared by every compressed variable (the rule, the table of characters and Decompressed()'s flag). "
            + (writtenCost > own ? $"It saves {writtenCost - own}, before what they share." : "It saves nothing.");
        return new MarkupBuilder().StartCodeLine().Add(written).EndCodeLine().NewSection()
            .Add(kept).NewSection()
            .Add($"{values} Kept {axes}.").NewSection()
            .Add(cost);
    }

    // ---- Translation ----

    /// <summary>Whether the variable is compressed: the decompress rule sets it, not the Initial Global rule.</summary>
    public bool Compresses(Var var) => _arrays.ContainsKey(var);

    /// <summary>A compressed variable has its place (Translate.ToWorkshop).</summary>
    public void Assigned(Var var, IGettable value) =>
        _targets[var] = value as IndexReference ?? throw new Exception($"The compressed variable {var.Name} has no workshop variable of its own");

    /// <summary>The decompress rule, made once the variables have their places; null when nothing is compressed.</summary>
    public Rule? Rule { get; private set; }

    /// <summary>Makes the decompress rule: the table and range, each compressed variable's actions in the order they
    /// are declared, then the flag Decompressed() reads. Its own variables come after the project's.</summary>
    public void ToWorkshop(DeltinScript deltinScript)
    {
        if (_arrays.Count == 0)
            return;
        var collection = deltinScript.VarCollection;
        var helpers = new Helpers(
            collection.Assign("DecompressTable", true, false),
            collection.Assign("DecompressText", true, false),
            collection.Assign("DecompressIndex", true, false),
            collection.Assign("DecompressRange", true, false),
            Flag());

        var rule = new TranslateRule(deltinScript, RuleName, RuleEvent.OngoingGlobal);
        var arrays = Arrays.ToArray();
        foreach (var action in Start(arrays, helpers))
            rule.ActionSet.AddAction(action);
        foreach (var array in arrays)
            foreach (var action in Actions(array, _targets[array.Var], helpers))
                rule.ActionSet.AddAction(action);
        foreach (var action in helpers.Flag.SetVariable(Element.True()))
            rule.ActionSet.AddAction(action);
        Rule = deltinScript.GetRule(rule.GetRule());

        // Variables that keep their values from the game before: the flag starts false again.
        if (deltinScript.WorkshopConverter.PersistentVariables is { Enabled: true } persistent)
            persistent.AddNonpersistent(helpers.Flag, Element.Num(0));
    }

    /// <summary>The flag the decompress rule sets at its end: a place in the extended collection.</summary>
    IndexReference Flag() => _flag ??= _deltinScript.VarCollection.Assign("Decompressed", true, true);

    /// <summary>Decompressed(): the flag, or true when nothing is compressed.</summary>
    public Element Ready() => _arrays.Count == 0 ? Element.True() : Flag().Get();
}
