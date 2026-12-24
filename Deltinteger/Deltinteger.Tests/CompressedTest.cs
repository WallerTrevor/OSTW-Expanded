using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Compressed arrays (Parse/Compression.cs): @Compressed before a globalvar whose value is an array written out, of
/// numbers or of Vectors of numbers, keeps it as text in base 1024 (the zombies mode's alphabet), and the rule
/// "Decompress @Compressed arrays" decompresses it into the variable at the start of the game, one string of 128
/// characters at most a tick. Each value comes back as written, or rounded to a precision given (@Compressed(0.25)).
/// Decompressed() is true once every compressed variable is.
/// </summary>
[TestClass]
public class CompressedTest
{
    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    static void AssertError(string code, string message)
    {
        var messages = Messages(Compile(code));
        Assert.IsTrue(messages.Any(found => found.Contains(message)), $"No error '{message}' among: {string.Join(" | ", messages)}");
    }

    static string Text(params int[] digits) => new(digits.Select(digit => CompressedVariables.Alphabet[digit]).ToArray());

    /// <summary>A digit read from the text, at an item's first character (Current Array Element) plus a place.</summary>
    static string Digit(string at) => $"Index Of String Char(Global.DecompressTable, Char In String(Global.DecompressText, {at}))";

    /// <summary>Vectors written out, from numbers picked the same way each run: hundredths across a map.</summary>
    static string[] Points(int count, int seed)
    {
        var random = new Random(seed);
        return Enumerable.Range(0, count).Select(_ => $"Vector({random.Next(-30000, 30000) / 100.0}, {random.Next(-5000, 5000) / 100.0}, {random.Next(-30000, 30000) / 100.0})").ToArray();
    }

    static EmulateValue Vector(double x, double y, double z) => EmulateValue.From(x, y, z);

    /// <summary>The emulated value of a Vector written out: "Vector(1.5, -2, 3)".</summary>
    static EmulateValue VectorOf(string written)
    {
        var parts = written["Vector(".Length..^1].Split(", ").Select(part => double.Parse(part, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return Vector(parts[0], parts[1], parts[2]);
    }

    static CompileResult CompileOptimized(string code)
    {
        TestUtils.Setup();
        var diagnostics = new Diagnostics();
        var script = new DeltinScript(new TranslateSettings(diagnostics, code)
        {
            // RemoveDeadCode off: the values are only read by the tests' emulator checks.
            SourcedSettings = new(null, new() { CompileMiscellaneousComments = false, CStyleWorkshopOutput = true, OptimizeOutput = true, RemoveDeadCode = false })
        });
        return new CompileResult(script.WorkshopCode, diagnostics, script.WorkshopRules);
    }

    [TestMethod("Compressed: Vectors are kept as text, each axis times what keeps it whole, and come back as written")]
    public void Vectors()
    {
        var result = Compile("""
        @Compressed globalvar Vector[] spots = [Vector(1, -2.5, 3), Vector(0, 0, 40), Vector(12.25, 7, 0), Vector(-3.75, 0.5, 21)];
        globalvar Number count;
        rule: "Go" { count = CountOf(spots); }
        """).AssertOk().AssertNoText("Global.spots = Array(");
        // x times 4 counted from -15, y times 2 from -5, z whole numbers from 0: a character each.
        result.AssertText("rule(\"Decompress @Compressed arrays\")")
            .AssertText($"Global.DecompressText = Custom String(\"{Text(19, 0, 3, 15, 5, 40, 64, 19, 0, 0, 6, 21)}\");")
            .AssertText("Global.DecompressRange[3] = 0;")
            .AssertText("Global.spots = Mapped Array(Mapped Array(Array Slice(Global.DecompressRange, 0, 4), Current Array Index * 3), "
                + $"Vector(({Digit("Current Array Element")} - 15) / 4, ({Digit("Current Array Element + 1")} - 5) / 2, {Digit("Current Array Element + 2")}));")
            // The table: the first piece of 128 characters reaches every digit.
            .AssertText($"Global.DecompressTable = Custom String(\"{CompressedVariables.Alphabet[..128]}\");");
        result.EmulateTick()
            .AssertVariable("spots", [Vector(1, -2.5, 3), Vector(0, 0, 40), Vector(12.25, 7, 0), Vector(-3.75, 0.5, 21)]);

        // A value left out of a Vector is 0. Halves, fifths and quarters are kept times 20, which makes each whole.
        var more = Compile("""
        @Compressed globalvar Vector[] left = [Vector(1, 2), Vector(3, 4)];
        @Compressed globalvar Number[] parts = [0.5, 0.2, 0.25];
        rule: "Go" { }
        """).AssertOk().AssertText(" + 4) / 20");
        more.Emulate().Tick(2)
            .AssertVariable("left", [Vector(1, 2, 0), Vector(3, 4, 0)])
            .AssertVariable("parts", [0.5, 0.2, 0.25]);
    }

    [TestMethod("Compressed: a span under 1024 takes 1 character, under 1,048,576 two and up to 16,777,215 three, the most significant first")]
    public void Widths()
    {
        var result = Compile("""
        @Compressed globalvar Number[] small = [0, 1023, 512];
        @Compressed globalvar Number[] medium = [0, 1024, 1048575];
        @Compressed globalvar Number[] large = [-8388608, 8388607, 0];
        @Compressed globalvar Number[] two = [0, 1024];
        @Compressed globalvar Number[] three = [0, 1048576];
        rule: "Go" { }
        """).AssertOk();
        result.AssertText($"Global.small = Mapped Array(Array Slice(Global.DecompressRange, 0, 3), {Digit("Current Array Index")});")
            .AssertText($"Global.DecompressText = Custom String(\"{Text(0, 1023, 512)}\");")
            .AssertText($"{Digit("Current Array Element")} * 1024 + {Digit("Current Array Element + 1")}")
            .AssertText($"Custom String(\"{Text(0, 0, 1, 0, 1023, 1023)}\")")
            .AssertText($"{Digit("Current Array Element")} * 1048576 + {Digit("Current Array Element + 1")} * 1024 + {Digit("Current Array Element + 2")} - 8388608")
            // 16,777,215 is 15, 1023, 1023: the most significant character is under 16.
            .AssertText($"Custom String(\"{Text(0, 0, 0, 15, 1023, 1023, 8, 0, 0)}\")")
            // The digits reach 1023: all 8 pieces of the table, joined.
            .AssertText($"Custom String(\"{CompressedVariables.Alphabet[896..]}\")");
        // A span of 1024 takes 2 characters, and one of 1,048,576 three.
        result.AssertText($"Custom String(\"{Text(0, 0, 1, 0)}\")")
            .AssertText($"Custom String(\"{Text(0, 0, 0, 1, 0, 0)}\")");
        result.Emulate().Tick(6)
            .AssertVariable("small", [0, 1023, 512])
            .AssertVariable("medium", [0, 1024, 1048575])
            .AssertVariable("large", [-8388608, 8388607, 0])
            .AssertVariable("two", [0, 1024])
            .AssertVariable("three", [0, 1048576]);
    }

    [TestMethod("Compressed: strings hold 128 characters of whole items; a For loop appends each, one a tick; Decompressed() waits for all")]
    public void Strings()
    {
        var points = Points(50, 3);
        var numbers = Enumerable.Range(0, 300).Select(number => (number * 7 % 1000).ToString()).ToArray();
        var result = Compile($$"""
        @Compressed globalvar Number[] numbers = [{{string.Join(", ", numbers)}}];
        @Compressed globalvar Vector[] points = [{{string.Join(", ", points)}}];
        globalvar Number readyAt;
        globalvar Number countThen;
        rule: "Wait for them"
        {
            WaitUntil(Decompressed(), 99999);
            readyAt = TotalTimeElapsed();
            countThen = CountOf(points);
        }
        """).AssertOk().AssertNoWarnings();
        // 300 numbers of 1 character: 128 a string, so 3 strings. 50 Vectors of 6 characters: 21 a string, so 3 strings.
        result.AssertText("Global.numbers = Empty Array;")
            .AssertText("For Global Variable(DecompressIndex, 0, 3, 1);")
            .AssertText($"Modify Global Variable(numbers, Append To Array, Mapped Array(Array Slice(Global.DecompressRange, 0, String Length(Global.DecompressText)), {Digit("Current Array Index")}));")
            .AssertText("Modify Global Variable(points, Append To Array, Mapped Array(Mapped Array(Array Slice(Global.DecompressRange, 0, String Length(Global.DecompressText) / 6), Current Array Index * 6), Vector(")
            .AssertText("Global.DecompressText = Array(Custom String(\"")
            .AssertText(")[Global.DecompressIndex];")
            .AssertText("Global.DecompressRange[127] = 0;");

        var run = result.Emulate().Tick();
        Assert.AreEqual(128, run.Emulation.GetGlobalVariableValue("numbers").CountOf(), "One string a tick");
        run.Tick();
        Assert.AreEqual(256, run.Emulation.GetGlobalVariableValue("numbers").CountOf());
        run.Tick(3);
        Assert.AreEqual(300, run.Emulation.GetGlobalVariableValue("numbers").CountOf());
        Assert.AreEqual(42, run.Emulation.GetGlobalVariableValue("points").CountOf(), "Two strings of points after 5 ticks");
        run.Tick();
        Assert.AreEqual(50, run.Emulation.GetGlobalVariableValue("points").CountOf(), "The 6th string");
        Assert.AreEqual(0, run.Emulation.GetGlobalVariableValue("readyAt").AsNumber(), "Decompressed() is true after the last string's tick");
        run.Tick()
            .AssertVariable("numbers", numbers.Select(number => (EmulateValue)double.Parse(number)).ToArray())
            .AssertVariable("points", points.Select(VectorOf).ToArray())
            .AssertVariable("countThen", 50);
        Assert.IsTrue(run.Emulation.GetGlobalVariableValue("readyAt").AsNumber() > 0, "Decompressed after the 6 strings");
    }

    [TestMethod("Compressed: the text is cut between items, each string 128 characters at most")]
    public void Cuts()
    {
        // 7 characters an item: 18 items (126 characters) a string.
        var items = Enumerable.Range(0, 40).Select(item => new double[] { item * 30000, item * 100, -item * 30 }).ToArray();
        var array = CompressedVariables.Plan(null!, items, true, null, out string? problem);
        Assert.IsNull(problem);
        Assert.IsNotNull(array);
        CollectionAssert.AreEqual(new[] { 3, 2, 2 }, array.Axes.Select(axis => axis.Width).ToArray(), "x 0 to 1170000, y 0 to 3900, z -1170 to 0");
        Assert.AreEqual(7, array.ItemLength);
        Assert.AreEqual(18, array.PerString);
        CollectionAssert.AreEqual(new[] { 126, 126, 28 }, array.Strings.Select(text => text.Length).ToArray());
    }

    [TestMethod("Compressed: an axis whose values are all the same takes no characters; numbers all the same take one")]
    public void SameValues()
    {
        var result = Compile("""
        @Compressed globalvar Vector[] flat = [Vector(1, 0, 3), Vector(2, 0, 3.5), Vector(5, 0, 4)];
        @Compressed globalvar Number[] fives = [5, 5, 5];
        @Compressed globalvar Vector[] raised = [Vector(1, 2.5, 0), Vector(2, 2.5, 0)];
        rule: "Go" { }
        """).AssertOk();
        result.AssertText($"Vector({Digit("Current Array Element")} + 1, 0, ({Digit("Current Array Element + 1")} + 6) / 2)")
            .AssertText($"Global.fives = Mapped Array(Array Slice(Global.DecompressRange, 0, 3), {Digit("Current Array Index")} + 5);");
        // y is 2.5 for each: kept times 2 as 5, written out as 2.5.
        result.AssertText($"Global.raised = Mapped Array(Array Slice(Global.DecompressRange, 0, 2), Vector({Digit("Current Array Index")} + 1, 2.5, 0));");
        result.Emulate().Tick(3)
            .AssertVariable("flat", [Vector(1, 0, 3), Vector(2, 0, 3.5), Vector(5, 0, 4)])
            .AssertVariable("fives", [5, 5, 5])
            .AssertVariable("raised", [Vector(1, 2.5, 0), Vector(2, 2.5, 0)]);
        var raised = CompressedVariables.Plan(null!, [[1, 2.5, 0], [2, 2.5, 0]], true, null, out _)!;
        Assert.AreEqual("y all 2.5, in no characters", raised.Axes[1].InWords(true));
    }

    [TestMethod("Compressed: a precision rounds each value to it, and the hover says the most a value moves")]
    public void Precision()
    {
        var result = Compile("""
        @Compressed(0.25) globalvar Number[] rounded = [1.1, 2.6, -0.4, 3];
        @Compressed(1) globalvar Vector[] whole = [Vector(1.4, 2.5, -2.5), Vector(10, 0, 0)];
        rule: "Go" { }
        """).AssertOk();
        result.AssertText($"({Digit("Current Array Index")} - 2) / 4");
        result.Emulate().Tick(3)
            .AssertVariable("rounded", [1, 2.5, -0.5, 3])
            // Halves round away from 0.
            .AssertVariable("whole", [Vector(1, 3, -3), Vector(10, 0, 0)]);

        AssertError("@Compressed(0.3) globalvar Number[] values = [1, 2];", "A precision is a number such as 0.5, 0.25, 0.1 or 0.01, which 1 is a whole number of (1 keeps whole numbers): 0.3 isn't one");
        AssertError("@Compressed(2) globalvar Number[] values = [1, 2];", "2 isn't one");
        AssertError("@Compressed(0) globalvar Number[] values = [1, 2];", "0 isn't one");
        AssertError("@Compressed(-0.5) globalvar Number[] values = [1, 2];", "-0.5 isn't one");
        // Finer than 10 decimals: workshop numbers are written with 10 at most.
        AssertError("@Compressed(0.00000000001) globalvar Number[] values = [1, 2];", "isn't one");
        AssertError("@Compressed(\"fine\") globalvar Number[] values = [1, 2];", "@Compressed's precision is a number written out, as in @Compressed(0.01)");
        AssertError("@Compressed(0.5, 0.5) globalvar Number[] values = [1, 2];", "@Compressed takes 1 value in order: it takes a precision, as in @Compressed(0.01)");
    }

    [TestMethod("Compressed: what can't be compressed, and values too precise or too large for a workshop number")]
    public void Mistakes()
    {
        AssertError("@Compressed playervar Number[] values = [1, 2];", "@Compressed goes on a globalvar: the array is the same for every player");
        AssertError("@Compressed persist globalvar Number[] values = [1, 2];", "A compressed variable is decompressed at the start of each game, so it can't persist");
        AssertError("@Setting(\"Map\") @Compressed globalvar Number[] values = [1, 2];", "@Compressed keeps an array written out, and @Setting makes the value a lobby setting: use one of them");
        AssertError("@Packed(0, 3) @Compressed globalvar Number[] values = [1, 2];", "@Compressed keeps an array as text, and @Packed keeps a value in a few bits: use one of them");
        AssertError("@Compressed globalvar Number[] values;", "A compressed variable needs its array written out");
        AssertError("@Compressed globalvar Number[] values = EmptyArray();", "@Compressed keeps an array written out, as in = [Vector(1, 2, 3), Vector(4, 5, 6)] or = [10, 25, 40]");
        AssertError("@Compressed globalvar Number value = 5;", "@Compressed keeps an array written out");
        AssertError("globalvar Number other = 2; @Compressed globalvar Number[] values = [1, other];", "Each value of a compressed array is a number written out, or a Vector of numbers written out");
        AssertError("@Compressed globalvar Vector[] values = [Vector(1, 2, 3), Up()];", "Each value of a compressed array is a number written out");
        AssertError("globalvar Number other = 2; @Compressed globalvar Vector[] values = [Vector(1, other, 3)];", "Each value of a compressed array is a number written out");
        AssertError("@Compressed globalvar define values = [Vector(1, 2, 3), 4];", "A compressed array holds numbers or Vectors, not both");
        AssertError("@Compressed globalvar Number[] values = [1, 0.00000000001];", "Kept as written, the values need more than 10 decimals: give @Compressed a precision, as in @Compressed(0.001)");
        AssertError("@Compressed globalvar Number[] values = [0, 16777216];",
            "Kept as written, the values are whole numbers from 0 to 16777216: a compressed array keeps whole numbers from -16,777,215 to 16,777,215, at most 16,777,215 apart");
        AssertError("@Compressed globalvar Number[] values = [-9000000, 9000000];", "from -9000000 to 9000000");
        AssertError("@Compressed globalvar Number[] values = [20000000, 20000001];", "Kept as written, the values are whole numbers from 20000000 to 20000001");
        AssertError("@Compressed globalvar Vector[] values = [Vector(0, 0, 0), Vector(1, 9000000.5, 0)];",
            "Kept as written, the y values are whole numbers from 0 to 18000001 (each value times 2)");
        AssertError("@Compressed(0.000001) globalvar Number[] values = [0, 100];", "Rounded to 0.000001, the values are whole numbers from 0 to 100000000 (each value times 1000000)");
        // Where a tag can't go.
        AssertError("@Compressed Number[] values: [1, 2];", CompressedVariables.Place);
        AssertError("class Spawner { @Compressed Number[] values = [1, 2]; }", CompressedVariables.Place);
        AssertError("rule: \"Local\" { @Compressed Number[] local = [1, 2]; }", CompressedVariables.Place);
        AssertError("@Compressed teamvar Number[] values = [1, 2];", CompressedVariables.Place);
        AssertError("@Compressed @Compressed globalvar Number[] values = [1, 2];", "@Compressed is given twice");
        AssertError("@compressed globalvar Number[] values = [1, 2];", "There is no tag @compressed: did you mean @Compressed?");
        // The error points at the value that isn't written out.
        var result = Compile("globalvar Number other = 2;\n@Compressed globalvar Number[] values = [1, other, 3];");
        var error = result.Diagnostics.Enumerate().First(diagnostic => diagnostic.message.StartsWith("Each value"));
        Assert.AreEqual(1, error.range.Start.Line);
        Assert.AreEqual("@Compressed globalvar Number[] values = [1, ".Length, error.range.Start.Character);
        // A problem of the values together is on the tag, where a precision goes.
        var large = Compile("@Compressed globalvar Number[] values = [0, 16777216];").Diagnostics.Enumerate().First(diagnostic => diagnostic.message.StartsWith("Kept as written"));
        Assert.AreEqual(0, large.range.Start.Line);
        Assert.IsTrue(large.range.End.Character <= "@Compressed".Length, $"{large.range}");
    }

    [TestMethod("Compressed: an array too small to pay for its decompress code is warned of, and so is an empty one")]
    public void Warnings()
    {
        var small = Compile("@Compressed globalvar Number[] values = [1, 2, 3];").AssertOk();
        StringAssert.Contains(string.Join(" | ", Messages(small)), "Compressing values costs");
        StringAssert.Contains(string.Join(" | ", Messages(small)), "it holds too few values to pay for its decompress code, so write it out (remove @Compressed)");
        var empty = Compile("@Compressed globalvar Number[] values = [];").AssertOk();
        CollectionAssert.Contains(Messages(empty), "The array is empty, so there is nothing to compress");
        // An empty array is set as written.
        empty.AssertText("Global.values = Empty Array;").AssertNoText("Decompress");

        // Each saves a little (13), together less than the code they share: the whole table, as digits reach 980.
        var numbers = string.Join(", ", Enumerable.Range(0, 15).Select(number => number * 70));
        var together = Compile($"@Compressed globalvar Number[] first = [{numbers}];\n@Compressed globalvar Number[] second = [{numbers}];").AssertOk();
        var messages = Messages(together);
        Assert.AreEqual(2, messages.Count(message => message == "The compressed variables save 26 elements together, and the decompress code they share costs 31: "
            + "compressing doesn't pay for so few values, so write them out (remove @Compressed)"), string.Join(" | ", messages));
        Assert.IsFalse(messages.Any(message => message.StartsWith("Compressing")), string.Join(" | ", messages));

        // Enough values pay for it.
        Compile($"@Compressed globalvar Vector[] points = [{string.Join(", ", Points(30, 1))}];").AssertOk().AssertNoWarnings();
    }

    [TestMethod("Compressed: the rule comes after the initial rules, decompresses in declaration order, and its variables come after the project's")]
    public void Order()
    {
        var result = Compile("""
        globalvar Number start = 3;
        playervar Number score = 1;
        @Compressed globalvar Number[] later = [5, 6, 7];
        @Compressed globalvar Number[] first = [1, 2];
        globalvar Number after;
        rule: "Mine" { after = 1; }
        """).AssertOk();
        var code = result.Code;
        int initialGlobal = code.IndexOf("rule(\"Initial Global\")"), initialPlayer = code.IndexOf("rule(\"Initial Player\")");
        int decompress = code.IndexOf("rule(\"Decompress @Compressed arrays\")"), mine = code.IndexOf("rule(\"Mine\")");
        Assert.IsTrue(initialGlobal >= 0 && initialGlobal < initialPlayer && initialPlayer < decompress && decompress < mine, code);
        Assert.IsTrue(code.IndexOf("Global.later = Mapped") < code.IndexOf("Global.first = Mapped"), "Declaration order");
        StringAssert.Contains(code, "4: DecompressTable");
        StringAssert.Contains(code, "3: after");
        // The flag comes last, in the extended collection.
        StringAssert.Contains(code, "Global._extendedGlobalCollection[0] = True;");
    }

    [TestMethod("Compressed: Decompressed() is the flag the rule sets, or true when nothing is compressed")]
    public void Ready()
    {
        Compile("""
        globalvar Boolean ready;
        rule: "Go" { ready = Decompressed(); }
        """).AssertOk().AssertText("Global.ready = True;").AssertNoText("Decompress @Compressed arrays");

        var result = Compile($$"""
        @Compressed globalvar Vector[] points = [{{string.Join(", ", Points(30, 2))}}];
        globalvar Boolean seen;
        rule: "Ready" if (Decompressed()) { seen = true; }
        """).AssertOk();
        result.AssertText("Global._extendedGlobalCollection[0] == True;");
        // 30 Vectors of 6 characters: 2 strings, so 2 ticks.
        var run = result.Emulate().Tick(2);
        run.AssertVariable("seen", 0);
        run.Tick(2).AssertVariable("seen", true);
    }

    [TestMethod("Compressed: readonly, in the extended collection, and with optimized output")]
    public void Kinds()
    {
        var points = Points(40, 4);
        var result = Compile($$"""
        @Compressed readonly globalvar Vector[] points = [{{string.Join(", ", points)}}];
        @Compressed globalvar Number[] kept! = [10, 20, 30.5];
        rule: "Go" { }
        """).AssertOk();
        result.AssertText("Global._extendedGlobalCollection[0] = Mapped Array(")
            .AssertText("Global._extendedGlobalCollection[1] = True;");
        result.Emulate().Tick(4)
            .AssertVariable("points", points.Select(VectorOf).ToArray());
        // Written out, a variable in the extended collection is set at its index: an element more than one of its own.
        var extended = Analyzed("@Compressed globalvar Number[] kept! = [10, 20, 30.5];").GetComponent<CompressedVariables>();
        var plain = Analyzed("@Compressed globalvar Number[] kept = [10, 20, 30.5];").GetComponent<CompressedVariables>();
        Assert.AreEqual(plain.Costs(plain.Arrays.Single()).Written + 1, extended.Costs(extended.Arrays.Single()).Written);

        var optimized = CompileOptimized($$"""
        @Compressed globalvar Vector[] points = [{{string.Join(", ", points)}}];
        @Compressed(0.5) globalvar Number[] heights = [1, 2.5, 3.25, -7];
        rule: "Go" { }
        """);
        Assert.IsNull(optimized.Diagnostics.FindFirstError());
        optimized.Emulate().Tick(4)
            .AssertVariable("points", points.Select(VectorOf).ToArray())
            .AssertVariable("heights", [1, 2.5, 3.5, -7]);
    }

    [TestMethod("Compressed: @Compressed's hover says how the array is kept, how long it takes and what it costs against writing it out")]
    public void Hover()
    {
        string code = $$"""
        @Compressed globalvar Vector[] points = [{{string.Join(", ", Points(100, 7))}}];
        @Compressed(0.1) globalvar Number[] heights = [1.04, 2.5, 3.25];
        rule: "Go" { points = points; }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        // As the language server picks: the smallest range there.
        string HoverAt(int line, int character) => file.GetHoverRanges().Where(range => range.Range.IsInside(new DocPos(line, character)))
            .OrderBy(range => range.Range).First().Content.ToString(false);

        var points = HoverAt(0, 2);
        StringAssert.Contains(points, "Kept as 5 strings of text (6 characters an item, 21 items a string): 100 vectors, decompressed at the start of the game, one string a tick. Decompressed() is true once every compressed variable is, after 6 ticks.");
        StringAssert.Contains(points, "Each value comes back as written. Kept x times 100, as whole numbers from -29334 to 27554, in 2 characters; y times 100,");
        StringAssert.Contains(points, "Written out: 702 elements. Compressed: 128 for this array (its text and decompress code), plus ");
        StringAssert.Contains(points, "It saves 574, before what they share.");
        var heights = HoverAt(1, 2);
        StringAssert.Contains(heights, "@Compressed(0.1)");
        StringAssert.Contains(heights, "Kept as 1 string of text (1 character an item, 3 items a string): 3 numbers, decompressed at the start of the game");
        StringAssert.Contains(heights, "Rounded to 0.1: the most a value moves is 0.05. Kept times 10, as whole numbers from 10 to 33, in 1 character.");
        StringAssert.Contains(heights, "It saves nothing.");
        // The variable's own hover, where it is declared and used.
        StringAssert.Contains(HoverAt(0, lines[0].IndexOf("points") + 1), CompressedVariables.LabelNote);
        StringAssert.Contains(HoverAt(2, lines[2].IndexOf("points") + 1), CompressedVariables.LabelNote);
        // On the @, what the tag does.
        StringAssert.Contains(HoverAt(0, 0), "Keeps a globalvar's array written out, of numbers or of Vectors of numbers, as text in the workshop");
    }

    [TestMethod("Compressed: the variables that keep their values between games start the flag false again")]
    public void Persistent()
    {
        TestUtils.Setup();
        var diagnostics = new Diagnostics();
        var script = new DeltinScript(new TranslateSettings(diagnostics, $$"""
        @Compressed globalvar Vector[] points = [{{string.Join(", ", Points(30, 5))}}];
        rule: "Go" { }
        """) { SourcedSettings = new(null, new() { CompileMiscellaneousComments = false, CStyleWorkshopOutput = true, OptimizeOutput = false, ResetNonpersistent = true }) });
        Assert.IsNull(diagnostics.FindFirstError());
        var initial = script.WorkshopCode[script.WorkshopCode.IndexOf("rule(\"Initial Global\")")..script.WorkshopCode.IndexOf("rule(\"Decompress")];
        StringAssert.Contains(initial, "Global._extendedGlobalCollection[0] = 0;");
        Assert.IsFalse(initial.Contains("Global.points ="), "The array isn't written out in the Initial Global rule");
    }

    static DeltinScript Analyzed(string code)
    {
        TestUtils.Setup();
        return new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
    }

    [TestMethod("Compressed: the arrays written out that compressing would make smaller are offered, at what compressing them costs")]
    public void Candidates()
    {
        var waves = string.Join(", ", Enumerable.Range(0, 40).Select(number => 10 + number * 5));
        var fifteen = string.Join(", ", Enumerable.Range(0, 15).Select(number => number * 70));
        var candidates = CompressedVariables.Candidates(Analyzed($$"""
        globalvar Number other = 2;
        globalvar Number[] fifteen = [{{fifteen}}];
        globalvar Number[] waves = [{{waves}}];
        globalvar Number[] few = [1, 2, 3];
        globalvar Number[] worked = [other, {{waves}}];
        globalvar Number[] empty = [];
        playervar Number[] marks = [{{waves}}];
        teamvar Number[] sides = [{{waves}}];
        persist globalvar Number[] kept = [{{waves}}];
        """));
        // Saving less than the code compressing it would add (fifteen saves 13, the whole table costs 31), too few values,
        // a value worked out as the game runs, no values, a playervar, a teamvar and a persisted one aren't.
        CollectionAssert.AreEqual(new[] { "waves" }, candidates.Select(candidate => candidate.Var.Name).ToArray());
        var alone = candidates[0];

        // What compressing it costs is what it would cost compressed: the shared code all its own, as nothing else is.
        var compressed = Analyzed($"@Compressed globalvar Number[] waves = [{waves}];").GetComponent<CompressedVariables>();
        var (written, own) = compressed.Costs(compressed.Arrays.Single());
        Assert.AreEqual(82, written);
        Assert.AreEqual((written, own, compressed.Shared), (alone.Written, alone.Own, alone.SharedMore));
        Assert.AreEqual(written - own - compressed.Shared, alone.Saves);

        // Beside an array compressed already whose table reaches further, compressing it adds nothing to what they share.
        var points = string.Join(", ", Points(30, 6));
        var beside = CompressedVariables.Candidates(Analyzed($"@Compressed globalvar Vector[] points = [{points}];\nglobalvar Number[] waves = [{waves}];")).Single();
        Assert.AreEqual((0, written - own), (beside.SharedMore, beside.Saves));
        // A variable compressed, a lobby setting or a packed one isn't offered.
        Assert.AreEqual(0, CompressedVariables.Candidates(Analyzed($"@Compressed globalvar Vector[] points = [{points}];")).Count);
    }

    [TestMethod("Compressed: the alphabet is the zombies mode's 1024 characters, none of them quotes, backslashes, braces, letters or digits")]
    public void Alphabet()
    {
        var alphabet = CompressedVariables.Alphabet;
        Assert.AreEqual(1024, alphabet.Length);
        Assert.AreEqual(1024, alphabet.Distinct().Count());
        Assert.IsFalse(alphabet.Any(character => "\"\\{}".Contains(character) || char.IsAsciiLetterOrDigit(character) || char.IsSurrogate(character) || character == ' '));
        Assert.AreEqual('!', alphabet[0]);
        Assert.AreEqual('\u0BD6', alphabet[1023]);
    }

    [TestMethod("Emulator: String Length, Char In String, Index Of String Char and String Slice")]
    public void EmulatorStrings()
    {
        Assert.AreEqual("b", EmulateValue.CharInString("abc", 1).AsText());
        Assert.AreEqual("", EmulateValue.CharInString("abc", 3).AsText());
        Assert.AreEqual("", EmulateValue.CharInString("abc", -1).AsText());
        Assert.AreEqual(2, EmulateValue.IndexOfStringChar("abc", "c").AsNumber());
        Assert.AreEqual(-1, EmulateValue.IndexOfStringChar("abc", "d").AsNumber());
        Assert.AreEqual(-1, EmulateValue.IndexOfStringChar("abc", "").AsNumber());
        // A combining mark is a character of its own.
        Assert.AreEqual(1, EmulateValue.IndexOfStringChar("a\u0301b", "\u0301").AsNumber());
        Assert.AreEqual("bc", EmulateValue.StringSlice("abcd", 1, 2).AsText());
        Assert.AreEqual("cd", EmulateValue.StringSlice("abcd", 2, 9).AsText());
        Assert.AreEqual("", EmulateValue.StringSlice("abcd", 5, 2).AsText());
        UnitTestHelpers.Emulates("""
        globalvar Number length;
        globalvar Number found;
        globalvar String piece;
        rule: "Go"
        {
            length = StringLength("hello");
            found = IndexOfStringChar("hello", "l");
            piece = <"<0><1>", CharInString("hello", 1), StringSlice("hello", 3, 2)>;
        }
        """, ("length", 5), ("found", 2), ("piece", "elo"));
    }
}

static class UnitTestHelpers
{
    /// <summary>Compiles, runs a tick and checks the variables.</summary>
    public static void Emulates(string code, params (string Name, EmulateValue Value)[] expected)
    {
        var run = Compile(code).AssertOk().EmulateTick();
        foreach (var (name, value) in expected)
            run.AssertVariable(name, value);
    }
}
