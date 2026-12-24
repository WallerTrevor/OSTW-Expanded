using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Packed variables (Parse/Packing.cs): @Packed before a globalvar or a playervar keeps its value in a few bits of a
/// workshop variable shared with other packed variables. A Boolean is 1 bit, one of the project's enums the bits its
/// members' numbers need, and a Number whole numbers from the lowest to the highest value given (@Packed(0, 15): 4 bits).
/// Reads are Round To Integer(packed / 2^bit, Down) % 2^bits; = adds the change in its place, in one action; += and -=
/// add the value in its place.
/// </summary>
[TestClass]
public class PackedTest
{
    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    static void AssertError(string code, string message)
    {
        var messages = Messages(Compile(code));
        Assert.IsTrue(messages.Any(found => found.Contains(message)), $"No error '{message}' among: {string.Join(" | ", messages)}");
    }

    const string Outputs = """
    globalvar Number outA;
    globalvar Number outB;
    globalvar Number outC;
    globalvar Number outD;

    """;

    [TestMethod("Packed: Booleans, numbers in a range and enums share one variable, placed in the order they are declared")]
    public void Globals()
    {
        var result = Compile(Outputs + """
        enum Weapon { Rifle, Shotgun, Launcher }
        @Packed globalvar Boolean doorOpen;
        @Packed globalvar Boolean bossAlive = true;
        @Packed(0, 15) globalvar Number level = 3;
        @Packed(-8, 7) globalvar Number tilt;
        @Packed globalvar Weapon weapon = Weapon.Shotgun;
        rule: "Pack"
        {
            doorOpen = true;
            level += 2;
            level++;
            tilt = -3;
            weapon = Weapon.Launcher;
            outA = level;
            outB = tilt;
            outC = doorOpen;
            if (bossAlive) outA += 100;
            level *= 2;
            outD = weapon;
        }
        """).AssertOk().AssertNoWarnings();
        // Bits: doorOpen 0, bossAlive 1, level 2-5, tilt 6-9 (kept as tilt + 8), weapon 10-11.
        result.AssertText("Global.packed = 1550;")
            .AssertText("Global.packed += 1 - Global.packed % 2;")
            .AssertText("Global.packed += 2 * 4;")
            .AssertText("Global.packed += 1 * 4;")
            .AssertText("Global.packed += (-3 + 8 - Round To Integer(Global.packed / 64, Down) % 16) * 64;")
            .AssertText("Global.outA = Round To Integer(Global.packed / 4, Down) % 16;")
            .AssertText("Global.outB = Round To Integer(Global.packed / 64, Down) % 16 - 8;")
            .AssertText("If(Round To Integer(Global.packed / 2, Down) % 2);")
            // The highest has no %.
            .AssertText("Global.outD = Round To Integer(Global.packed / 1024, Down);");
        Assert.AreEqual(1, result.Code.Split("\n").Count(line => line.Trim().EndsWith(": packed")), "One shared variable");
        // level 12, tilt -3, Launcher: 1 + 2 + 12 * 4 + 5 * 64 + 2 * 1024.
        result.EmulateTick()
            .AssertVariable("outA", 106)
            .AssertVariable("outB", -3)
            .AssertVariable("outC", 1)
            .AssertVariable("outD", 2)
            .AssertVariable("packed", 2419);
    }

    [TestMethod("Packed: player variables are each player's, set and read through a player too")]
    public void Players()
    {
        var result = Compile("""
        @Packed playervar Boolean hasKey;
        @Packed(0, 1000) playervar Number coins = 5;
        @Packed(1, 3) playervar Number lane;
        playervar Number seenCoins;
        playervar Number seenLane;
        globalvar Player other;
        rule: "Each" Event.OngoingPlayer
        {
            coins += 10;
            coins -= 1;
            hasKey = EventPlayer() == HostPlayer();
        }
        rule: "Host" Event.OngoingPlayer if (EventPlayer() == HostPlayer())
        {
            Wait(0.05);
            other = LastOf(AllPlayers());
            other.lane = 3;
            other.coins = other.coins * 2;
        }
        rule: "Later" Event.OngoingPlayer
        {
            Wait(0.1);
            seenCoins = coins;
            seenLane = lane;
        }
        """).AssertOk().AssertNoWarnings();
        // coins starts at 5 (bits 1-10): 10; lane starts at its lowest, 1, which is kept as 0.
        result.AssertText("Event Player.packed = 10;")
            .AssertText("Event Player.packed += 10 * 2;")
            .AssertText("Event Player.packed -= 1 * 2;")
            .AssertText("Global.other.packed += (3 - 1 - Round To Integer(Global.other.packed / 2048, Down)) * 2048;");
        result.Emulate(null, TestUtils.HostName, "guest").RunFor(0.5)
            .AssertPlayerVariable(TestUtils.HostName, "seenCoins", 14)
            .AssertPlayerVariable(TestUtils.HostName, "seenLane", 1)
            .AssertPlayerVariable("guest", "seenCoins", 28)
            .AssertPlayerVariable("guest", "seenLane", 3)
            // hasKey is the host's only: bit 0.
            .AssertPlayerVariable(TestUtils.HostName, "packed", 1 + 14 * 2)
            .AssertPlayerVariable("guest", "packed", 28 * 2 + 2 * 2048);
    }

    [TestMethod("Packed: each goes in the first shared variable of its kind with bits enough left; globals and players apart")]
    public void Places()
    {
        var result = Compile("""
        @Packed(0, 1000000) globalvar Number big;
        @Packed(0, 1000) globalvar Number middle;
        @Packed(0, 15) globalvar Number small;
        @Packed playervar Boolean flag;
        rule: "Set"
        {
            big = 5;
            middle = 6;
            small = 7;
        }
        """).AssertOk().AssertNoWarnings();
        // big takes bits 0-19; middle (10 bits) doesn't fit, so it starts packed2; small fits in packed's 20-23.
        result.AssertText("Global.packed += (7 - Round To Integer(Global.packed / 1048576, Down)) * 1048576;")
            .AssertText("Global.packed += 5 - Global.packed % 1048576;")
            // Alone in packed2: set as a variable of its own.
            .AssertText("Global.packed2 = 6;")
            .AssertText("player:");
        result.EmulateTick()
            .AssertVariable("packed", 5 + 7 * 1048576)
            .AssertVariable("packed2", 6);

        // The bits a range needs, when its span is a power of 2: 0 to 2 (3 members) needs 2, 0 to 16 needs 5 (16 is 10000).
        var counted = Compile("""
        enum Lane { Left, Middle, Right }
        @Packed globalvar Lane lane;
        @Packed(0, 16) globalvar Number sixteen;
        @Packed globalvar Boolean last;
        rule: "Set"
        {
            lane = Lane.Right;
            sixteen = 16;
            last = true;
        }
        """).AssertOk().AssertNoWarnings();
        // lane bits 0-1, sixteen 2-6, last 7.
        counted.AssertText("Global.packed += 2 - Global.packed % 4;")
            .AssertText("Global.packed += (16 - Round To Integer(Global.packed / 4, Down) % 32) * 4;")
            .AssertText("Global.packed += (1 - Round To Integer(Global.packed / 128, Down)) * 128;");
        counted.EmulateTick().AssertVariable("packed", 2 + 16 * 4 + 128);
    }

    [TestMethod("Packed: starting values written out are added up into one Set; others are added in their place")]
    public void StartingValues()
    {
        var result = Compile(Outputs + """
        enum Spaced { Low = -2, High = 9 }
        globalvar Number base = 4;
        @Packed(-8, 7) globalvar Number tilt;
        @Packed(5, 10) globalvar Number floor;
        @Packed globalvar Spaced spaced = Spaced.High;
        @Packed(0, 63) globalvar Number fromBase = base * 3;
        @Packed globalvar Boolean on = true;
        rule: "Read"
        {
            outA = tilt;
            outB = floor;
            outC = spaced;
            outD = fromBase + on;
        }
        """).AssertOk().AssertNoWarnings();
        // tilt (bits 0-3) starts at 0, kept as 8; floor (4-6) at its lowest, 5, kept as 0; spaced (7-10) at 9, kept as 11;
        // on is bit 17. fromBase (11-16) is worked out as the game runs.
        result.AssertText($"Global.packed = {8 + 11 * 128 + 131072};")
            .AssertText("Global.packed += Global.base * 3 * 2048;");
        result.EmulateTick()
            .AssertVariable("outA", 0)
            .AssertVariable("outB", 5)
            .AssertVariable("outC", 9)
            .AssertVariable("outD", 13);
    }

    [TestMethod("Packed: a Boolean reads as 1 or 0, which works in conditions, comparisons, ! and lobby toggles")]
    public void Booleans()
    {
        var result = Compile(Outputs + """
        @Packed globalvar Boolean first;
        @Packed globalvar Boolean second;
        @Packed globalvar Boolean third;
        @Packed globalvar Boolean fourth = true;
        globalvar Boolean real = true;
        rule: "Start"
        {
            second = true;
            third = !third;
            first = real;
            fourth = false;
        }
        rule: "When second" if (second)
        {
            outA = 1;
        }
        rule: "When first is false" if (!first)
        {
            outB = 1;
        }
        rule: "Compare"
        {
            outC = second == real ? 10 : 20;
            outD = first != second ? 10 : 20;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick().Tick()
            .AssertVariable("packed", 7)
            .AssertVariable("outA", 1)
            .AssertVariable("outB", 0)
            .AssertVariable("outC", 10)
            .AssertVariable("outD", 20);
    }

    [TestMethod("Packed: a player picked at random is kept first, as setting reads their bits again")]
    public void RandomPlayer()
    {
        var result = Compile("""
        @Packed playervar Boolean hasKey;
        @Packed(0, 7) playervar Number tier;
        rule: "Give"
        {
            RandomValueInArray(AllPlayers()).hasKey = true;
            RandomValueInArray(AllPlayers()).tier += 1;
            FirstOf(RandomizedArray(AllPlayers())).tier = 5;
        }
        """).AssertOk().AssertNoWarnings();
        result.AssertText("Global._extendedGlobalCollection[0] = Random Value In Array(All Players(All Teams));")
            .AssertText("Global._extendedGlobalCollection[0].packed += 1 - Global._extendedGlobalCollection[0].packed % 2;")
            // += reads the player once, so it isn't kept.
            .AssertText("Random Value In Array(All Players(All Teams)).packed += 1 * 2;")
            // Picked inside another value, kept in the same place: the change follows it with nothing between.
            .AssertText("Global._extendedGlobalCollection[0] = First Of(Randomized Array(All Players(All Teams)));")
            .AssertNoText("_extendedGlobalCollection[1]");
        Assert.AreEqual(2, result.Code.Split("\n").Count(line => line.Contains("Random Value In Array")), "Kept once for =, read once for +=");
    }

    [TestMethod("Packed: a lobby setting and a HUD text: the setting is added in its place, a Boolean shown as True or False")]
    public void WithOtherTags()
    {
        var result = Compile("""
        @Setting("Game", "Lives", min: 1, max: 9) @Packed(0, 15) globalvar Number lives = 3;
        @Hud("Door") @Packed globalvar Boolean doorOpen;
        @Setting("Game", "Hard") @Packed globalvar Boolean hard;
        @Inspect @Packed(0, 15) globalvar Number logged;
        rule: "Go"
        {
            doorOpen = true;
            logged = 4;
        }
        """).AssertOk().AssertNoWarnings();
        result.AssertText("Global.packed += Workshop Setting Integer(Custom String(\"Game\"), Custom String(\"Lives\"), 3, 1, 9, 0);")
            .AssertText("Global.packed += Workshop Setting Toggle(Custom String(\"Game\"), Custom String(\"Hard\"), False, 1) * 32;")
            .AssertText("Custom String(\"Door: {0}\", Round To Integer(Global.packed / 16, Down) % 2 == 1)")
            .AssertText("Log To Inspector(Custom String(\"logged = {0}\", Round To Integer(Global.packed / 64, Down)));");
    }

    [TestMethod("Packed: swapping two with a tuple, and *=, %= and ModifyVariable work out the new value first")]
    public void OtherAssignments()
    {
        Compile(Outputs + """
        @Packed(0, 15) globalvar Number left = 3;
        @Packed(0, 15) globalvar Number right = 9;
        @Packed(0, 255) globalvar Number product = 5;
        rule: "Go"
        {
            (left, right) = (right, left);
            product *= 7;
            product %= 16;
            ModifyVariable(product, Operation.Max, 12);
            left--;
            outA = left;
            outB = right;
            outC = product;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
            .AssertVariable("outA", 8)
            .AssertVariable("outB", 3)
            .AssertVariable("outC", 12);

        // Set to itself, it sets nothing, as a variable of its own.
        Compile("""
        @Packed(0, 15) globalvar Number left = 3;
        @Packed(0, 15) globalvar Number right = 9;
        rule: "Go" { left = left; }
        """).AssertOk().AssertNoWarnings().AssertNoText("Global.packed +=");

        // Swapped on a player: each value is that player's, with no workshop variable of its own to compare.
        Compile("""
        @Packed(0, 15) playervar Number up = 1;
        @Packed(0, 15) playervar Number down = 2;
        globalvar Player who;
        rule: "Swap" Event.OngoingPlayer
        {
            who = EventPlayer();
            (who.up, who.down) = (who.down, who.up);
        }
        """).AssertOk().AssertNoWarnings().Emulate(null, TestUtils.HostName).RunFor(0.1)
            .AssertPlayerVariable(TestUtils.HostName, "packed", 2 + 1 * 16);
    }

    [TestMethod("Packed: what can't be packed, with what needs a variable of its own")]
    public void TagMistakes()
    {
        AssertError("@Packed globalvar Number level;", "A packed Number needs its lowest and highest values, as in @Packed(0, 15)");
        AssertError("@Packed(5, 3) globalvar Number level;", "The highest value, 3, must be above the lowest, 5");
        AssertError("@Packed(3, 3) globalvar Number level;", "The highest value, 3, must be above the lowest, 3");
        AssertError("@Packed(0, 1.5) globalvar Number level;", "A packed Number holds whole numbers: 1.5 has a fraction");
        AssertError("@Packed(0, 99999999) globalvar Number level;", "A workshop variable holds whole numbers exactly up to 16,777,215 (24 bits)");
        AssertError("@Packed(-10000000, 10000000) globalvar Number level;", "A workshop variable holds whole numbers exactly up to 16,777,215 (24 bits)");
        AssertError("@Packed(0, n) globalvar Number level; globalvar Number n;", "@Packed's highest value is a number written out, as in @Packed(0, 15)");
        AssertError("@Packed(0, 3) globalvar Boolean flag;", "A Boolean is one bit: @Packed takes no range for it");
        AssertError("enum Lane { Left, Right } @Packed(0, 3) globalvar Lane lane;", "An enum's values are its members: @Packed takes no range for Lane");
        AssertError("enum Odd { A = 5, B = \"x\" } @Packed globalvar Odd odd;", "Odd can be packed when its members are whole numbers");
        AssertError("@Packed globalvar Vector place;", "@Packed packs a Boolean, a whole Number from a lowest to a highest value, as in @Packed(0, 15), or one of your enums: a Vector can't be packed");
        AssertError("@Packed globalvar Boolean[] flags;", "can't be packed");
        AssertError("@Packed persist globalvar Boolean kept;", "A packed variable shares a workshop variable with others, so it can't have persist");
        AssertError("@Packed globalvar Boolean slot 5;", "so it can't have a workshop variable number of its own (5)");
        AssertError("@Packed globalvar Boolean kept!;", "so it can't have a place in the extended collection");
        AssertError("enum Wide { Low = -10000000, High = 10000000 } @Packed globalvar Wide wide;", "at most 16,777,215 apart");
        AssertError("globalvar Number store; @Packed Number Health { get: store; set { store = value; } }", PackedVariables.Place);
        AssertError("@Packed Number twice: 5;", PackedVariables.Place);
        AssertError("@Packed teamvar Boolean teamFlag;", PackedVariables.Place);
        AssertError("class Box { @Packed Boolean open; }", PackedVariables.Place);
        AssertError("rule: \"Local\" { @Packed Boolean open = true; }", PackedVariables.Place);
        AssertError("@Packed @Packed globalvar Boolean twice;", "@Packed is given twice");
        AssertError("@packed globalvar Boolean lower;", "There is no tag @packed: did you mean @Packed?");
    }

    [TestMethod("Packed: numbers given that don't fit, /=, and what needs a variable of its own")]
    public void UseMistakes()
    {
        const string level = "@Packed(0, 15) globalvar Number level;\n";
        AssertError("@Packed(0, 15) globalvar Number level = 20;", "level holds whole numbers from 0 to 15 (@Packed): 20 doesn't fit");
        AssertError(level + "rule: \"Go\" { level = 16; }", "level holds whole numbers from 0 to 15 (@Packed): 16 doesn't fit, and would change the variables packed beside it");
        AssertError(level + "rule: \"Go\" { level = -1; }", "-1 doesn't fit");
        AssertError(level + "rule: \"Go\" { level = 2.5; }", "2.5 doesn't fit");
        AssertError(level + "rule: \"Go\" { level += 20; }", "level holds whole numbers from 0 to 15 (@Packed): adding 20 always goes past them");
        AssertError(level + "rule: \"Go\" { level -= 0.5; }", "level holds whole numbers (@Packed): 0.5 has a fraction");
        AssertError(level + "rule: \"Go\" { level /= 2; }", "level is packed, so it holds whole numbers, and /= can make a fraction: write level = RoundDown(level / …) instead");
        AssertError(level + "rule: \"Go\" { ChaseVariableAtRate(level, 10, 1, RateChaseReevaluation.DestinationAndRate); }", PackedVariables.NotOwn("level"));
        AssertError(level + "rule: \"Go\" { StopChasingVariable(level); }", PackedVariables.NotOwn("level"));
        AssertError(level + "rule: \"Go\" { for (level = 0; 5; 1) { } }", PackedVariables.NotOwn("level"));
        // A ref parameter uses what it is given as a variable of its own, in a body checked once for every call.
        AssertError(level + "void Chase(ref Number value) { ChaseVariableAtRate(value, 10, 1, RateChaseReevaluation.None); }\nrule: \"Go\" { Chase(level); }",
            PackedVariables.NotOwn("level"));
        AssertError("@Packed(0, 7) playervar Number tier;\nvoid Raise(ref Number value) { value += 1; }\nrule: \"Go\" { Raise(HostPlayer().tier); }",
            PackedVariables.NotOwn("tier"));
        // A method's body is read before the variables are placed (a rule's after): its numbers are checked once they are.
        AssertError(level + "void Go() { level = 16; }\nrule: \"Go\" { Go(); }", "level holds whole numbers from 0 to 15 (@Packed): 16 doesn't fit");
        AssertError(level + "void Go() { level += 0.5; }\nrule: \"Go\" { Go(); }", "level holds whole numbers (@Packed): 0.5 has a fraction");
        AssertError("@Setting(\"Game\", \"Lives\") @Packed(0, 15) globalvar Number lives = 3;",
            "The lobby setting goes from 0 to 100, and lives holds 0 to 15 (@Packed): give @Setting a min: and a max: inside them");
        AssertError("@Setting(\"Game\", \"Speed\", min: 0.5, max: 2.0) @Packed(0, 15) globalvar Number speed = 1.0;",
            "A packed Number holds whole numbers, and this lobby setting can have fractions");
        // Numbers that fit, and values worked out as the game runs, are fine.
        Compile(level + "globalvar Number n; rule: \"Go\" { level = 15; level += 15; level -= n; level = n / 2; }").AssertOk();
    }

    [TestMethod("Packed: a variable named packed keeps its name, before or after, and a packed variable alone is a variable of its own")]
    public void Names()
    {
        var result = Compile("""
        globalvar Number packed = 2;
        @Packed(0, 15) globalvar Number level = 4;
        rule: "Go"
        {
            level = 7;
            packed += level;
        }
        """).AssertOk().AssertNoWarnings();
        result.AssertText("Global._packed = 4;")
            .AssertText("Global._packed = 7;")
            .AssertText("Global.packed += Global._packed;");
        result.EmulateTick().AssertVariable("packed", 9);

        // Declared after the packed variables.
        result = Compile("""
        @Packed(0, 15) globalvar Number level = 4;
        @Packed globalvar Boolean open;
        globalvar Number packed = 2;
        rule: "Go"
        {
            packed += level;
            open = true;
        }
        """).AssertOk().AssertNoWarnings();
        result.AssertText("Global._packed = 4;")
            .AssertText("Global.packed = 2;")
            .AssertText("Global.packed += Global._packed % 16;");
        result.EmulateTick().AssertVariable("packed", 6).AssertVariable("_packed", 20);

        // Player variables named packed and _packed; a global packed variable is still packed.
        Compile("""
        playervar Number packed;
        playervar Number _packed;
        @Packed(0, 3) playervar Number tier = 1;
        @Packed globalvar Boolean open = true;
        """).AssertOk().AssertNoWarnings()
            .AssertText("Event Player.__packed = 1;")
            .AssertText("Global.packed = 1;");
    }

    [TestMethod("Packed: @Packed's hover says where its bits are, how it is read and what each use costs")]
    public void Hover()
    {
        string code = """
        @Packed globalvar Boolean doorOpen;
        @Packed(0, 15) globalvar Number level;
        @Packed(0, 7) playervar Number alone;
        rule: "Go" { level = 3; }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int Line(string text) => Array.FindIndex(lines, line => line.Contains(text));
        // As the language server picks: the smallest range there.
        string HoverAt(int line, int character) => file.GetHoverRanges().Where(range => range.Range.IsInside(new DocPos(line, character)))
            .OrderBy(range => range.Range).First().Content.ToString(false);

        int levelLine = Line("Number level");
        var level = HoverAt(levelLine, lines[levelLine].IndexOf("Packed") + 1);
        StringAssert.Contains(level, "@Packed(0, 15)");
        StringAssert.Contains(level, "Bits 1 to 4 of the global variable packed, which it shares with doorOpen.");
        StringAssert.Contains(level, "Read as Round To Integer(packed / 2, Down).");
        StringAssert.Contains(level, "reading it 5 more, = 10 more, += and -= none with a number written out (3 more with a value worked out as the game runs)");
        int doorLine = Line("Boolean doorOpen");
        var door = HoverAt(doorLine, lines[doorLine].IndexOf("Packed") + 1);
        StringAssert.Contains(door, "Bit 0 of the global variable packed, which it shares with level. It holds true or false, read as 1 or 0");
        StringAssert.Contains(door, "Read as packed % 2. Each use costs elements a variable of its own doesn't: reading it 3 more, = 5 more.");
        int aloneLine = Line("Number alone");
        var alone = HoverAt(aloneLine, lines[aloneLine].IndexOf("Packed") + 1);
        StringAssert.Contains(alone, "Nothing else is packed beside it yet, so packing it saves no variable.");
        StringAssert.Contains(alone, "Read as packed. Each use costs elements a variable of its own doesn't: reading it none, = none, += and -= none with a number written out (none with a value");
        // The variable's own hover, where it is declared and used.
        StringAssert.Contains(HoverAt(levelLine, lines[levelLine].IndexOf("level") + 1), PackedVariables.LabelNote);
        int useLine = Line("level = 3");
        StringAssert.Contains(HoverAt(useLine, lines[useLine].IndexOf("level") + 1), PackedVariables.LabelNote);
        // On the @, what the tag does.
        StringAssert.Contains(HoverAt(doorLine, lines[doorLine].IndexOf("@")), "Keeps the variable's value in a few bits of a workshop variable");
    }

    [TestMethod("Packed: += of a number written out is one number in the optimized output")]
    public void Optimized()
    {
        TestUtils.Setup();
        var diagnostics = new Diagnostics();
        var script = new DeltinScript(new TranslateSettings(diagnostics, """
        @Packed globalvar Boolean doorOpen;
        @Packed(-8, 7) globalvar Number tilt;
        rule: "Go"
        {
            tilt += 3;
            tilt = 2;
        }
        """) { SourcedSettings = new(null, new() { CompileMiscellaneousComments = false, CStyleWorkshopOutput = true, OptimizeOutput = true, RemoveDeadCode = false }) });
        Assert.IsNull(diagnostics.FindFirstError());
        StringAssert.Contains(script.WorkshopCode, "Global.packed += 6;");
        StringAssert.Contains(script.WorkshopCode, "Global.packed += (10 - Round To Integer(Global.packed / 2, Down)) * 2;");
    }

    [TestMethod("Emulator: true and false are 1 and 0 in arithmetic, and a number compares with a Boolean by its truth")]
    public void EmulatorTruth()
    {
        EmulateValue yes = true, no = false;
        Assert.IsTrue(EmulateValue.AreEqual(EmulateValue.Add(yes, yes), 2));
        Assert.IsTrue(EmulateValue.AreEqual(EmulateValue.Subtract(no, yes), -1));
        Assert.IsTrue(EmulateValue.AreEqual(EmulateValue.Multiply(yes, 8), 8));
        Assert.IsTrue(EmulateValue.Compare(1, Operator.Equal, yes).AsBoolean());
        Assert.IsTrue(EmulateValue.Compare(5, Operator.Equal, yes).AsBoolean());
        Assert.IsTrue(EmulateValue.Compare(0, Operator.Equal, no).AsBoolean());
        Assert.IsFalse(EmulateValue.Compare(0, Operator.Equal, yes).AsBoolean());
        Assert.IsTrue(EmulateValue.Compare(yes, Operator.NotEqual, 0).AsBoolean());
        Assert.IsFalse(EmulateValue.Compare(1, Operator.NotEqual, yes).AsBoolean());
        Assert.IsTrue(EmulateValue.Compare(0, Operator.NotEqual, yes).AsBoolean());
        // A test's own check stays strict: 1 is not true.
        Assert.IsFalse(EmulateValue.AreEqual(1, yes));
    }
}
