using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse.SaveCodes;
using DeltinScript = Deltin.Deltinteger.Parse.DeltinScript;
using Diagnostic = Deltin.Deltinteger.LanguageServer.Diagnostic;
using Diagnostics = Deltin.Deltinteger.Parse.Diagnostics;

namespace Deltinteger.Tests;

/// <summary>
/// Save codes (Parse/SaveCodes): <c>playervar savecode Progress { level(1, 50); quests[24]; }</c> keeps variables
/// between games in a code of the characters 23456789CFGHJMPQRVWX. Code(player) makes it, Load(player, code) checks it
/// and sets the variables, and AskForCode(player) opens a keypad the player aims at. The workshop's codes are checked
/// against SaveCodeLayout's, which the editor and these tests use.
/// </summary>
[TestClass]
public class SaveCodesTest
{
    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    static void AssertError(string code, string message)
    {
        var messages = Messages(Compile(code));
        Assert.IsTrue(messages.Any(found => found.Contains(message)), $"No error '{message}' among: {string.Join(" | ", messages)}");
    }

    const string Alphabet = SaveCodeLayout.Alphabet;

    /// <summary>A game keeping six kinds of values, with rules a test starts by setting go: 1 makes a code, 2 loads
    /// 'given', 3 opens the keypad.</summary>
    const string Game = """
    enum Weapon { Sword, Bow, Staff }
    playervar Number level = 1;
    playervar Number gold;
    playervar Boolean beatBoss;
    playervar Weapon weapon;
    playervar Boolean[] quests;
    playervar Number[] upgrades;

    playervar savecode Progress
    {
        level(1, 50);
        gold(0, 999999);
        beatBoss;
        weapon;
        quests[24];
        upgrades[10](0, 5);
    }

    globalvar Number go;
    playervar String made;
    playervar String given;
    playervar Boolean loaded;
    playervar Boolean asking;
    rule: "Make" Event.OngoingPlayer if (go == 1) { made = Progress.Code(EventPlayer()); }
    rule: "Load" Event.OngoingPlayer if (go == 2) { loaded = Progress.Load(EventPlayer(), given); }
    rule: "Ask" Event.OngoingPlayer if (go == 3) { Progress.AskForCode(EventPlayer()); }
    rule: "Asking" Event.OngoingPlayer { asking = Progress.IsAsking(EventPlayer()); MinWait(); Loop(); }

    """;

    /// <summary>The Game's layout and salt, worked out here as the compiler should.</summary>
    static readonly SaveCodeLayout GameLayout = new([50, 1000000, 2, 3, .. Enumerable.Repeat(2.0, 24), .. Enumerable.Repeat(6.0, 10)]);
    static readonly int GameSalt = SaveCodeLayout.Salt("Progress");

    static readonly bool[] Quests = [true, false, false, true, true, false, false, false, true, false, false, false, false, false, false, false, false, false, false, false, false, false, true, true];
    static readonly double[] Upgrades = [5, 0, 3, 1, 0, 0, 2, 4, 5, 1];

    /// <summary>A veteran's values, as the code keeps them: each from 0 below its span.</summary>
    static double[] VeteranValues() => [36, 123456, 1, 2, .. Quests.Select(quest => quest ? 1.0 : 0), .. Upgrades];

    static TickEmulationResult WithVeteran(TickEmulationResult game, string player = TestUtils.HostName) => game
        .SetPlayerVariable(player, "level", 37)
        .SetPlayerVariable(player, "gold", 123456)
        .SetPlayerVariable(player, "beatBoss", true)
        .SetPlayerVariable(player, "weapon", 2)
        .SetPlayerVariable(player, "quests", Quests.Select(quest => (EmulateValue)quest).ToArray())
        .SetPlayerVariable(player, "upgrades", Upgrades.Select(upgrade => (EmulateValue)upgrade).ToArray());

    static TickEmulationResult Cleared(TickEmulationResult game, string player = TestUtils.HostName) => game
        .SetPlayerVariable(player, "level", 1)
        .SetPlayerVariable(player, "gold", 0)
        .SetPlayerVariable(player, "beatBoss", false)
        .SetPlayerVariable(player, "weapon", 0)
        .SetPlayerVariable(player, "quests", Array.Empty<EmulateValue>())
        .SetPlayerVariable(player, "upgrades", Array.Empty<EmulateValue>());

    static TickEmulationResult AssertVeteran(TickEmulationResult game, string player = TestUtils.HostName) => game
        .AssertPlayerVariable(player, "level", 37)
        .AssertPlayerVariable(player, "gold", 123456)
        .AssertPlayerVariable(player, "beatBoss", true)
        .AssertPlayerVariable(player, "weapon", 2)
        .AssertPlayerVariable(player, "quests", Quests.Select(quest => (EmulateValue)quest).ToArray())
        .AssertPlayerVariable(player, "upgrades", Upgrades.Select(upgrade => (EmulateValue)upgrade).ToArray());

    static string Text(TickEmulationResult game, string variable, string player = TestUtils.HostName)
        => game.Emulation.GetPlayerVariableValue(player, variable)!.AsText();

    // ~ The layout ~

    [TestMethod("Save codes: values go into chunks while their spans' product stays within 2^23, each chunk the digits it needs")]
    public void Chunks()
    {
        // level | gold, beatBoss, weapon (6,000,000) | 23 quests (2^23) | 1 quest and 8 upgrades | 2 upgrades.
        CollectionAssert.AreEqual(new[] { 2, 6, 6, 6, 2 }, GameLayout.Chunks.Select(chunk => chunk.Digits).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 3, 23, 9, 2 }, GameLayout.Chunks.Select(chunk => chunk.Count).ToArray());
        Assert.AreEqual(24, GameLayout.MostLength);
        Assert.AreEqual(29, SaveCodeLayout.WithDashes(24));
        // A value of any span up to 2^24 goes in a chunk of its own.
        var wide = new SaveCodeLayout([2, 16777216, 2]);
        CollectionAssert.AreEqual(new[] { 1, 1, 1 }, wide.Chunks.Select(chunk => chunk.Count).ToArray());
        CollectionAssert.AreEqual(new[] { 1, 6, 1 }, wide.Chunks.Select(chunk => chunk.Digits).ToArray());
        Assert.AreEqual(0, SaveCodeLayout.DigitsFor(1));
        Assert.AreEqual(1, SaveCodeLayout.DigitsFor(20));
        Assert.AreEqual(2, SaveCodeLayout.DigitsFor(21));
    }

    [TestMethod("Save codes: the salt of a name never changes (codes players have depend on it)")]
    public void SaltIsFixed()
    {
        Assert.AreEqual(12, SaveCodeLayout.Salt("Progress"));
        Assert.AreEqual(SaveCodeLayout.Salt("World"), SaveCodeLayout.Salt("World"));
        Assert.AreNotEqual(SaveCodeLayout.Salt("Progress"), SaveCodeLayout.Salt("World"));
    }

    [TestMethod("Save codes: a code holds its values, a new player's has 2 characters, and the dashes and other characters are skipped")]
    public void RoundTrip()
    {
        var values = VeteranValues();
        string code = GameLayout.Encode(GameSalt, values);
        CollectionAssert.AreEqual(values, GameLayout.Decode(GameSalt, code));
        CollectionAssert.AreEqual(values, GameLayout.Decode(GameSalt, " " + code.Replace("-", " - ") + "\n"));
        Assert.IsTrue(code.Replace("-", "").All(character => Alphabet.Contains(character)));

        string newPlayer = GameLayout.Encode(GameSalt, new double[GameLayout.Spans.Count]);
        Assert.AreEqual(2, newPlayer.Length);
        CollectionAssert.AreEqual(new double[GameLayout.Spans.Count], GameLayout.Decode(GameSalt, newPlayer));

        // Only the first values set: the digits of 0 after them are left out.
        string early = GameLayout.Encode(GameSalt, [4, 250, .. new double[GameLayout.Spans.Count - 2]]);
        Assert.IsTrue(early.Replace("-", "").Length <= 2 + 2 + 2, early);

        // Another save code's salt: wrong.
        Assert.IsNull(GameLayout.Decode(SaveCodeLayout.Salt("World"), code));
        // A character more is wrong, unless it is a 2 (a digit of 0, as a left-out one reads): then up to the longest
        // code's length, it is the same code.
        Assert.IsNull(GameLayout.Decode(GameSalt, code + "3"));
        string padded = code.Replace("-", "").PadRight(GameLayout.MostLength, '2');
        CollectionAssert.AreEqual(values, GameLayout.Decode(GameSalt, padded));
        Assert.IsNull(GameLayout.Decode(GameSalt, padded + "2"));
        Assert.IsNull(GameLayout.Decode(GameSalt, code[..1]));
    }

    [TestMethod("Save codes: one wrong character, or two side by side swapped, always makes a code wrong")]
    public void CheckCatchesMistakes()
    {
        var random = new Random(31);
        for (int round = 0; round < 40; round++)
        {
            var values = GameLayout.Spans.Select(span => (double)random.Next((int)Math.Min(span, int.MaxValue))).ToArray();
            string code = GameLayout.Encode(GameSalt, values).Replace("-", "");
            for (int at = 0; at < code.Length; at++)
            {
                foreach (char other in Alphabet)
                    if (other != code[at])
                        Assert.IsNull(GameLayout.Decode(GameSalt, code[..at] + other + code[(at + 1)..]), $"{code}: {other} at {at}");
                if (at + 1 < code.Length && code[at] != code[at + 1])
                    Assert.IsNull(GameLayout.Decode(GameSalt, code[..at] + code[at + 1] + code[at] + code[(at + 2)..]), $"{code}: swap at {at}");
            }
        }
    }

    [TestMethod("Save codes: a variable added at the end keeps older codes working, with its value 0")]
    public void AddingAtTheEnd()
    {
        var values = VeteranValues();
        string code = GameLayout.Encode(GameSalt, values);
        var grown = new SaveCodeLayout([.. GameLayout.Spans, 2, 100, 7]);
        CollectionAssert.AreEqual(values.Concat([0.0, 0, 0]).ToArray(), grown.Decode(GameSalt, code));
    }

    // ~ The workshop ~

    [TestMethod("Save codes: the workshop makes the code the compiler works out, and loads it back")]
    public void MakeAndLoad()
    {
        var game = WithVeteran(Compile(Game).AssertOk().AssertNoWarnings().Emulate(null, TestUtils.HostName).Tick());
        game = game.SetVariable("go", 1).Tick();
        string made = Text(game, "made");
        Assert.AreEqual(GameLayout.Encode(GameSalt, VeteranValues()), made);
        // The code is kept for the player.
        game.AssertPlayerVariable(TestUtils.HostName, "ProgressCode", made);

        game = Cleared(game).SetPlayerVariable(TestUtils.HostName, "given", made).SetVariable("go", 2).Tick();
        AssertVeteran(game).AssertPlayerVariable(TestUtils.HostName, "loaded", true);
    }

    /// <summary>Loads a code into the host's variables (the Game's "Load" rule).</summary>
    static TickEmulationResult LoadGiven(TickEmulationResult game, string code) => game
        .SetVariable("go", 0).Tick()
        .SetPlayerVariable(TestUtils.HostName, "given", code).SetVariable("go", 2).Tick();

    static TickEmulationResult AssertCleared(TickEmulationResult game) => game
        .AssertPlayerVariable(TestUtils.HostName, "loaded", false)
        .AssertPlayerVariable(TestUtils.HostName, "level", 1)
        .AssertPlayerVariable(TestUtils.HostName, "gold", 0)
        .AssertPlayerVariable(TestUtils.HostName, "beatBoss", false);

    [TestMethod("Save codes: a wrong code loads nothing, even just after a code is made; dashes, spaces and other characters are skipped")]
    public void WrongCodes()
    {
        string code = GameLayout.Encode(GameSalt, VeteranValues());
        string wrong = (code[0] == '2' ? "3" : "2") + code[1..];
        // The veteran's code is made first: the values it worked out mustn't be loaded for a wrong code.
        var game = Cleared(WithVeteran(Compile(Game).Emulate(null, TestUtils.HostName).Tick()).SetVariable("go", 1).Tick());
        game = AssertCleared(LoadGiven(game, wrong));

        // A character alone: its digit is the check of no values (the salt), but a code has two of a check.
        Assert.IsTrue(GameSalt < 20);
        game = AssertCleared(LoadGiven(game, Alphabet[GameSalt].ToString()));
        // Longer than the longest code, though the characters added read as 0.
        string padded = code.Replace("-", "").PadRight(GameLayout.MostLength, '2');
        game = AssertCleared(LoadGiven(game, padded + "2"));
        game = AssertVeteran(LoadGiven(game, padded)).AssertPlayerVariable(TestUtils.HostName, "loaded", true);

        game = LoadGiven(Cleared(game), " " + code.Replace("-", " . ") + " ");
        AssertVeteran(game).AssertPlayerVariable(TestUtils.HostName, "loaded", true);
    }

    [TestMethod("Save codes: a number or an enum outside its range is kept as the nearest end, and a fraction is rounded")]
    public void OutOfRange()
    {
        var game = Compile(Game).Emulate(null, TestUtils.HostName, "guest").Tick()
            .SetPlayerVariable(TestUtils.HostName, "level", 99)
            .SetPlayerVariable(TestUtils.HostName, "gold", -40)
            .SetPlayerVariable(TestUtils.HostName, "weapon", 7)
            .SetPlayerVariable("guest", "weapon", -3)
            .SetPlayerVariable(TestUtils.HostName, "upgrades", new EmulateValue[] { 2.6, 9, -1 })
            .SetVariable("go", 1).Tick();
        string made = Text(game, "made");
        var values = GameLayout.Decode(GameSalt, made)!;
        Assert.AreEqual(49, values[0]);
        Assert.AreEqual(0, values[1]);
        Assert.AreEqual(2, values[3], "Staff, the last weapon");
        CollectionAssert.AreEqual(new double[] { 3, 5, 0, 0, 0, 0, 0, 0, 0, 0 }, values[^10..]);
        Assert.AreEqual(GameLayout.Encode(GameSalt, new double[GameLayout.Spans.Count]), Text(game, "made", "guest"), "Sword, the first weapon");
    }

    [TestMethod("Save codes: two players' codes are their own")]
    public void TwoPlayers()
    {
        var game = WithVeteran(Compile(Game).Emulate(null, TestUtils.HostName, "guest").Tick())
            .SetVariable("go", 1).Tick();
        string host = Text(game, "made"), guest = Text(game, "made", "guest");
        Assert.AreEqual(GameLayout.Encode(GameSalt, VeteranValues()), host);
        Assert.AreEqual(GameLayout.Encode(GameSalt, new double[GameLayout.Spans.Count]), guest);
        Assert.AreEqual(2, guest.Length);
    }

    [TestMethod("Save codes: the game's save code keeps globalvars; Code() and Load(code) take no player")]
    public void GameSaveCode()
    {
        var result = Compile("""
        globalvar Number wave;
        globalvar Boolean[] doors;
        savecode World { wave(0, 200); doors[5]; }
        globalvar String made;
        globalvar String given;
        globalvar Boolean loaded;
        globalvar Number go;
        rule: "Make" if (go == 1) { made = World.Code(); }
        rule: "Load" if (go == 2) { loaded = World.Load(given); }
        """).AssertOk().AssertNoWarnings();
        var layout = new SaveCodeLayout([201, 2, 2, 2, 2, 2]);
        int salt = SaveCodeLayout.Salt("World");
        var game = result.Emulate()
            .SetVariable("wave", 120).SetVariable("doors", new EmulateValue[] { false, true, false, false, true })
            .SetVariable("go", 1).Tick();
        string made = game.Emulation.GetGlobalVariableValue("made").AsText();
        Assert.AreEqual(layout.Encode(salt, [120, 0, 1, 0, 0, 1]), made);
        game.SetVariable("wave", 0).SetVariable("doors", Array.Empty<EmulateValue>()).SetVariable("given", made).SetVariable("go", 2).Tick()
            .AssertVariable("loaded", true)
            .AssertVariable("wave", 120)
            .AssertVariable("doors", new EmulateValue[] { false, true, false, false, true });
    }

    [TestMethod("Save codes: a code can start with an array, and an array's values can start above 0; two players' codes in one tick are their own")]
    public void ArraysFirst()
    {
        var result = Compile("""
        playervar Number[] marks;
        playervar Boolean done;
        playervar savecode Marks { marks[3](1, 9); done; }
        globalvar Number go;
        playervar String made;
        playervar Boolean loaded;
        rule: "Make" Event.OngoingPlayer if (go == 1) { made = Marks.Code(EventPlayer()); }
        rule: "Load" Event.OngoingPlayer if (go == 2) { loaded = Marks.Load(EventPlayer(), made); }
        """).AssertOk().AssertNoWarnings();
        var layout = new SaveCodeLayout([9, 9, 9, 2]);
        int salt = SaveCodeLayout.Salt("Marks");
        var game = result.Emulate(null, TestUtils.HostName, "guest").Tick()
            .SetPlayerVariable(TestUtils.HostName, "marks", new EmulateValue[] { 4, 9, 1 })
            .SetPlayerVariable("guest", "marks", new EmulateValue[] { 2, 2, 7 })
            .SetPlayerVariable("guest", "done", true)
            .SetVariable("go", 1).Tick();
        Assert.AreEqual(layout.Encode(salt, [3, 8, 0, 0]), Text(game, "made"));
        Assert.AreEqual(layout.Encode(salt, [1, 1, 6, 1]), Text(game, "made", "guest"));
        game.SetPlayerVariable(TestUtils.HostName, "marks", Array.Empty<EmulateValue>())
            .SetPlayerVariable("guest", "marks", Array.Empty<EmulateValue>())
            .SetPlayerVariable("guest", "done", false)
            .SetVariable("go", 2).Tick()
            .AssertPlayerVariable(TestUtils.HostName, "loaded", true)
            .AssertPlayerVariable(TestUtils.HostName, "marks", new EmulateValue[] { 4, 9, 1 })
            .AssertPlayerVariable("guest", "marks", new EmulateValue[] { 2, 2, 7 })
            .AssertPlayerVariable("guest", "done", true);
    }

    [TestMethod("Save codes: an enum's members keep their numbers; a packed Number keeps its own range")]
    public void EnumsAndPacked()
    {
        var result = Compile("""
        enum Rank { Bronze = 5, Silver = 7, Gold = 9 }
        playervar Rank rank;
        @Packed(10, 13) playervar Number tier = 10;
        playervar savecode Progress { rank; tier; }
        globalvar Number go;
        playervar String made;
        playervar Boolean loaded;
        rule: "Make" Event.OngoingPlayer if (go == 1) { made = Progress.Code(EventPlayer()); }
        rule: "Load" Event.OngoingPlayer if (go == 2) { loaded = Progress.Load(EventPlayer(), made); }
        """).AssertOk().AssertNoWarnings();
        var layout = new SaveCodeLayout([5, 4]);
        var game = result.Emulate(null, TestUtils.HostName)
            .SetPlayerVariable(TestUtils.HostName, "rank", 7).Tick()
            .SetVariable("go", 1).Tick();
        // Tier starts at 10 (packed: 0 in its bits) and Silver is 2 above Bronze.
        Assert.AreEqual(layout.Encode(SaveCodeLayout.Salt("Progress"), [2, 0]), Text(game, "made"));
        game.SetPlayerVariable(TestUtils.HostName, "rank", 5).SetVariable("go", 2).Tick()
            .AssertPlayerVariable(TestUtils.HostName, "loaded", true)
            .AssertPlayerVariable(TestUtils.HostName, "rank", 7);
    }

    // ~ The keypad ~

    /// <summary>Aims at a key and presses Interact, then lets it go. Keys are row * 5 + column; the keypad opened with
    /// the player facing <paramref name="facing"/>. The aim is <paramref name="off"/> degrees off the key's middle, to
    /// the left and down.</summary>
    static TickEmulationResult Press(TickEmulationResult game, int key, double facing = 0, string player = TestUtils.HostName, double off = 0)
    {
        int row = key / 5, column = key % 5;
        return game.SetFacing(player, facing + (2 - column) * 8 + off, (row - 2) * 8 + off)
            .HoldButton(player, "Interact").Tick()
            .HoldButton(player, "Interact", false).Tick();
    }

    static TickEmulationResult Type(TickEmulationResult game, string code, double facing = 0)
    {
        foreach (char character in code)
            if (Alphabet.IndexOf(character) is int key and >= 0)
                game = Press(game, key, facing);
        return game;
    }

    const int Back = 21, Done = 23;

    [TestMethod("Save codes: the keypad's 22 keys and HUD text are made once; a player types a code, and DONE loads it and closes it")]
    public void Keypad()
    {
        string code = GameLayout.Encode(GameSalt, VeteranValues());
        var game = Compile(Game).AssertOk().Emulate(null, TestUtils.HostName).Tick()
            .AssertEntities(22, "In-World Text").AssertEntities(1, "HUD Text")
            .SetVariable("go", 3).Tick().Tick()
            .AssertPlayerVariable(TestUtils.HostName, "asking", true)
            .AssertVariable("saveCodeAskers", new EmulateValue[] { new EmulateValue.Player(TestUtils.HostName) })
            // Asked for again while it is open: still one keypad.
            .SetVariable("go", 0).Tick().SetVariable("go", 3).Tick().Tick()
            .AssertVariable("saveCodeAskers", new EmulateValue[] { new EmulateValue.Player(TestUtils.HostName) });
        game = Type(game, code);
        Assert.AreEqual(code.Replace("-", ""), Text(game, "saveCodeTyped"));
        game = Press(game, Done);
        // The game's "Asking" rule runs before the keypad's: it sees IsAsking false a tick later.
        AssertVeteran(game).Tick()
            .AssertSearchLog("Save code loaded")
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 0)
            .AssertPlayerVariable(TestUtils.HostName, "asking", false)
            .AssertVariable("saveCodeAskers", Array.Empty<EmulateValue>());
    }

    [TestMethod("Save codes: BACK takes the last character away; a wrong code says so and the keypad stays; DONE with nothing closes it")]
    public void KeypadKeys()
    {
        var game = Compile(Game).Emulate(null, TestUtils.HostName).Tick().SetVariable("go", 3).Tick().Tick();
        game = Press(Press(Press(game, 0), 19), Back);
        Assert.AreEqual("2", Text(game, "saveCodeTyped"));
        game = Press(Press(game, 0), Done)
            .AssertSearchLog("That code is wrong")
            .AssertPlayerVariable(TestUtils.HostName, "asking", true);
        game = Press(Press(Press(game, Back), Back), Back);
        Assert.AreEqual("", Text(game, "saveCodeTyped"));
        Press(game, Done).Tick().AssertPlayerVariable(TestUtils.HostName, "asking", false);
    }

    [TestMethod("Save codes: keys are found from the way the player faced when it opened, across the wrap from 180 to -180")]
    public void KeypadFacing()
    {
        var game = Compile(Game).Emulate(null, TestUtils.HostName).Tick()
            .SetFacing(TestUtils.HostName, 175, 0)
            .SetVariable("go", 3).Tick().Tick();
        // Column 0 is 16 degrees to the left of 175: 191, which the game gives as -169.
        game = game.SetFacing(TestUtils.HostName, -169, -16).HoldButton(TestUtils.HostName, "Interact").Tick().HoldButton(TestUtils.HostName, "Interact", false).Tick();
        // Far past the edge: the nearest key, the last of row 3.
        game = game.SetFacing(TestUtils.HostName, 100, 9).HoldButton(TestUtils.HostName, "Interact").Tick().HoldButton(TestUtils.HostName, "Interact", false).Tick();
        // A few degrees off a key's middle, either way: still that key.
        game = Press(Press(game, 3, 175, off: 3), 16, 175, off: -3);
        Assert.AreEqual("2X5R", Text(game, "saveCodeTyped"));
    }

    [TestMethod("Save codes: the press that opens the keypad doesn't type: it works once Interact is let go")]
    public void KeypadWaitsForRelease()
    {
        var game = Compile(Game).Emulate(null, TestUtils.HostName).Tick()
            .HoldButton(TestUtils.HostName, "Interact")
            .SetVariable("go", 3).Tick().Tick().Tick()
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", -1)
            .AssertPlayerVariable(TestUtils.HostName, "asking", true);
        Assert.AreEqual("", Text(game, "saveCodeTyped"));
        game = game.HoldButton(TestUtils.HostName, "Interact", false).Tick()
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 1);
        // Another button types nothing.
        game = game.HoldButton(TestUtils.HostName, "Jump").Tick().HoldButton(TestUtils.HostName, "Jump", false).Tick();
        Assert.AreEqual("", Text(game, "saveCodeTyped"));
        Assert.AreEqual("C", Text(Press(game, 8), "saveCodeTyped"));
    }

    [TestMethod("Save codes: with two save codes asked for, DONE loads the one whose keypad is open")]
    public void TwoKeypads()
    {
        var result = Compile("""
        playervar Number level = 1;
        playervar Number volume;
        playervar savecode Progress { level(1, 50); }
        playervar savecode Settings { volume(0, 10); }
        globalvar Number go;
        rule: "Ask progress" Event.OngoingPlayer if (go == 3) { Progress.AskForCode(EventPlayer()); }
        rule: "Ask settings" Event.OngoingPlayer if (go == 4) { Settings.AskForCode(EventPlayer()); }
        """).AssertOk().AssertNoWarnings();
        string settings = new SaveCodeLayout([11]).Encode(SaveCodeLayout.Salt("Settings"), [7]);
        string progress = new SaveCodeLayout([50]).Encode(SaveCodeLayout.Salt("Progress"), [36]);
        var game = result.Emulate(null, TestUtils.HostName).Tick().SetVariable("go", 4).Tick().Tick()
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 2);
        game = Press(Type(game, settings), Done).Tick()
            .AssertSearchLog("Save code loaded")
            .AssertPlayerVariable(TestUtils.HostName, "volume", 7)
            .AssertPlayerVariable(TestUtils.HostName, "level", 1)
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 0);

        // Settings's code on Progress's keypad is wrong: the keypad stays. (It opens the way the player faces.)
        game = game.SetFacing(TestUtils.HostName, 0, 0).SetVariable("go", 3).Tick().Tick()
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 1);
        game = Press(Type(game, settings), Done)
            .AssertSearchLog("That code is wrong")
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 1);
        for (int i = 0; i < settings.Replace("-", "").Length; i++)
            game = Press(game, Back);
        Press(Type(game, progress), Done).Tick()
            .AssertPlayerVariable(TestUtils.HostName, "level", 37)
            .AssertPlayerVariable(TestUtils.HostName, "volume", 7)
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 0);
    }

    [TestMethod("Save codes: the game's save code has a keypad too: the player asked types the game's code")]
    public void GameKeypad()
    {
        var result = Compile("""
        globalvar Number wave;
        savecode World { wave(0, 200); }
        globalvar Number go;
        rule: "Ask" if (go == 3) { World.AskForCode(HostPlayer()); }
        """).AssertOk().AssertNoWarnings();
        string code = new SaveCodeLayout([201]).Encode(SaveCodeLayout.Salt("World"), [120]);
        var game = result.Emulate(null, TestUtils.HostName).Tick().SetVariable("go", 3).Tick().Tick();
        Press(Type(game, code), Done).AssertSearchLog("Save code loaded").AssertVariable("wave", 120);
    }

    [TestMethod("Save codes: DONE takes the keypad away at once, and IsAsking stays true until Interact is let go, so the game's Interact rules don't get that press")]
    public void KeypadClosesOnRelease()
    {
        string source = Game + """
        playervar Number interacts;
        rule: "Interact" Event.OngoingPlayer
        if (IsButtonHeld(EventPlayer(), Button.Interact))
        if (!Progress.IsAsking(EventPlayer()))
        {
            interacts += 1;
        }
        """;
        // Aims at DONE and holds Interact: with nothing typed, DONE closes the keypad.
        TickEmulationResult HoldDone(TickEmulationResult game) => game
            .SetFacing(TestUtils.HostName, (2 - Done % 5) * 8, (Done / 5 - 2) * 8)
            .HoldButton(TestUtils.HostName, "Interact").Tick().Tick().Tick();

        var game = HoldDone(Compile(source).AssertOk().Emulate(null, TestUtils.HostName).Tick().SetVariable("go", 3).Tick().Tick())
            .AssertVariable("saveCodeAskers", Array.Empty<EmulateValue>())
            .AssertPlayerVariable(TestUtils.HostName, "asking", true)
            .AssertPlayerVariable(TestUtils.HostName, "interacts", 0);
        game = game.HoldButton(TestUtils.HostName, "Interact", false).Tick().Tick()
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 0)
            .AssertPlayerVariable(TestUtils.HostName, "asking", false)
            .AssertPlayerVariable(TestUtils.HostName, "interacts", 0);
        // The next press is the game's.
        game.HoldButton(TestUtils.HostName, "Interact").Tick().AssertPlayerVariable(TestUtils.HostName, "interacts", 1);

        // Asked for again before Interact is let go: that keypad stays, and works once it is let go.
        game = HoldDone(Compile(source).Emulate(null, TestUtils.HostName).Tick().SetVariable("go", 3).Tick().Tick())
            .SetVariable("go", 0).Tick().SetVariable("go", 3).Tick()
            .AssertVariable("saveCodeAskers", new EmulateValue[] { new EmulateValue.Player(TestUtils.HostName) });
        game.HoldButton(TestUtils.HostName, "Interact", false).Tick().Tick()
            .AssertPlayerVariable(TestUtils.HostName, "saveCodeAsking", 1)
            .AssertPlayerVariable(TestUtils.HostName, "asking", true)
            .AssertVariable("saveCodeAskers", new EmulateValue[] { new EmulateValue.Player(TestUtils.HostName) })
            .AssertPlayerVariable(TestUtils.HostName, "interacts", 0);
    }

    // ~ What is compiled ~

    [TestMethod("Save codes: nothing is compiled until it is used, and only what is used")]
    public void OnlyWhatIsUsed()
    {
        const string declared = """
        playervar Number level;
        playervar savecode Progress { level(0, 99); }
        playervar String made;

        """;
        Compile(declared + """rule: "Nothing" { }""").AssertOk().AssertNoText("saveCode").AssertNoText("Subroutine");
        Compile(declared + """rule: "Make" Event.OngoingPlayer { made = Progress.Code(EventPlayer()); }""").AssertOk()
            .AssertText("Save codes: make").AssertText("Save code: Progress (code)")
            .AssertNoText("Save codes: check").AssertNoText("keypad").AssertNoText("saveCodeAsking");
        // IsAsking without AskForCode is false.
        Compile(declared + """playervar Boolean open; rule: "Open" Event.OngoingPlayer { open = Progress.IsAsking(EventPlayer()); }""").AssertOk()
            .AssertText("Event Player.open = False;").AssertNoText("saveCodeAsking");
    }

    [TestMethod("Save codes: the spec lists each span with how many values in a row have it")]
    public void SpecShape()
    {
        Compile(Game).AssertOk()
            .AssertText("Global.saveCodeSpec = Array(12, 24, 50, 1, 1000000, 1, 2, 1, 3, 1, 2, 24, 6, 10);")
            .AssertText("Global.saveCodePlayer.quests = Mapped Array(Array Slice(Global.saveCodeValues, 4, 24), Current Array Element == 1);")
            .AssertText("Global.saveCodePlayer.level = Global.saveCodeValues[0] + 1;")
            .AssertText("Global.saveCodePlayer.beatBoss = Global.saveCodeValues[2] == 1;");
    }

    /// <summary>Compiles a project as the editor does, with its tests run (TestsTest).</summary>
    static (DeltinScript Script, Diagnostics Diagnostics) Build(string text)
    {
        TestUtils.Setup();
        var diagnostics = new Diagnostics();
        var script = new DeltinScript(new(diagnostics, text)
        {
            // RemoveDeadCode off: the game's 'open' is only read by this test's checks of the workshop code.
            SourcedSettings = new(null, new() { CompileMiscellaneousComments = false, CStyleWorkshopOutput = true, OptimizeOutput = true, RemoveDeadCode = false })
        });
        return (script, diagnostics);
    }

    [TestMethod("Save codes: tests can make, load and ask for codes; what only tests use leaves the game's workshop code as it is")]
    public void InTests()
    {
        const string project = """
        playervar Number level;
        playervar savecode Progress { level(1, 50); }
        playervar Boolean open;
        rule: "Open" Event.OngoingPlayer { open = Progress.IsAsking(EventPlayer()); }

        """;
        var (without, _) = Build(project);
        var (with, diagnostics) = Build(project + """
        test "Codes keep the level" for 1 player {
            HostPlayer().level = 37;
            define code = Progress.Code(HostPlayer());
            HostPlayer().level = 1;
            assert(Progress.Load(HostPlayer(), code));
            assert(HostPlayer().level == 37);
            Progress.AskForCode(HostPlayer());
            assert(Progress.IsAsking(HostPlayer()));
        }
        """);
        var problems = diagnostics.Enumerate().Where(diagnostic => diagnostic.severity <= Diagnostic.Warning).Select(diagnostic => diagnostic.message).ToArray();
        Assert.AreEqual(0, problems.Length, string.Join(" | ", problems));
        Assert.IsTrue(with.IsComponent<Deltin.Deltinteger.Parse.TestsComponent>(out var tests));
        var result = tests.All.Single().Result!;
        Assert.AreEqual(Deltin.Deltinteger.Parse.TestStatus.Passed, result.Status, result.Message);
        Assert.AreEqual(without.WorkshopCode, with.WorkshopCode);
        Assert.IsTrue(with.WorkshopCode.Contains("Event Player.open = False;"), "Nothing in the game asks for a code");
    }

    /// <summary>The lines that name what is declared at <paramref name="name"/> on the first line with
    /// <paramref name="lineText"/>: a rename changes each (SymbolLinkTest).</summary>
    static List<string> Uses(string code, string lineText, string name)
    {
        TestUtils.Setup();
        var script = new DeltinScript(new(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n').Select(line => line.TrimEnd('\r')).ToArray();
        int lineIndex = Array.FindIndex(lines, line => line.Contains(lineText));
        var key = file.Elements.KeyFromPosition(new DocPos(lineIndex, lines[lineIndex].IndexOf(name) + 1)).key;
        Assert.IsNotNull(key, $"Nothing is declared at {name}.");
        return script.GetComponent<Deltin.Deltinteger.Parse.SymbolLinkComponent>().CallsFromDeclaration(key)
            .Select(link => lines[link.Location.range.Start.Line].Trim()).ToList();
    }

    [TestMethod("Save codes: a kept variable's uses include its entry, and the save code's name links to its uses: a rename changes both")]
    public void Links()
    {
        CollectionAssert.Contains(Uses(Game, "playervar Number gold;", "gold"), "gold(0, 999999);");
        CollectionAssert.Contains(Uses(Game, "playervar savecode Progress", "Progress"),
            """rule: "Make" Event.OngoingPlayer if (go == 1) { made = Progress.Code(EventPlayer()); }""");
    }

    [TestMethod("Save codes: a player picked at random is picked once")]
    public void RandomPlayer()
    {
        Compile("""
        playervar Number level;
        playervar savecode Progress { level(0, 99); }
        globalvar String made;
        rule: "Make" { made = Progress.Code(RandomValueInArray(AllPlayers())); Progress.AskForCode(RandomValueInArray(AllPlayers())); }
        """).AssertOk()
            .AssertText("Global.saveCodePlayer = Random Value In Array(All Players(All Teams));\n        Call Subroutine(ProgressMakeCode);\n        Global.made = Global.saveCodePlayer.ProgressCode;")
            .AssertText("Global.saveCodePlayer = Random Value In Array(All Players(All Teams));\n        Modify Global Variable(saveCodeAskers, Remove From Array By Value, Global.saveCodePlayer);");
    }

    // ~ Errors ~

    [TestMethod("Save codes: errors name what is wrong with an entry")]
    public void Errors()
    {
        const string variables = """
        playervar Number level;
        playervar Boolean flag;
        playervar Number[] list;
        playervar Vector spot;
        globalvar Number wave;
        globalvar Number top;
        enum Odd { A = 0.5, B }
        playervar Odd odd;
        enum Weapon { Sword, Bow }
        playervar Weapon weapon;
        enum Far { Low = -10000000, High = 10000000 }
        playervar Far far;
        enum Huge { Only = 20000001 }
        playervar Huge huge;
        enum Nothing { }
        playervar Nothing none;
        teamvar Number score;
        @Compressed globalvar Number[] spots = [1, 2];
        readonly globalvar Number start = 3;
        Number Top: 5;

        """;
        AssertError(variables + "playervar savecode P { missing; }", "There is no playervar named missing");
        AssertError(variables + "playervar savecode P { wave(0, 9); }", "wave is a globalvar");
        AssertError(variables + "savecode P { level(0, 9); }", "level is a playervar");
        AssertError(variables + "playervar savecode P { list; }", "list is an array: give how many");
        AssertError(variables + "playervar savecode P { level[4](0, 9); }", "not an array");
        AssertError(variables + "playervar savecode P { level; }", "Give level's lowest and highest values");
        AssertError(variables + "playervar savecode P { flag(0, 1); }", "true or false: give no lowest and highest values");
        AssertError(variables + "playervar savecode P { spot; }", "spot holds a Vector");
        AssertError(variables + "playervar savecode P { level(0, 9); level(0, 9); }", "level is kept already");
        AssertError(variables + "playervar savecode P { level(5, 5); }", "must be above the lowest");
        AssertError(variables + "playervar savecode P { level(0, 2.5); }", "has a fraction");
        AssertError(variables + "playervar savecode P { level(0, 20000000); }", "16,777,216");
        AssertError(variables + "playervar savecode P { list[0](0, 9); }", "from 1 to 1000");
        AssertError(variables + "playervar savecode P { odd; }", "when its members are whole numbers");
        AssertError(variables + "playervar savecode P { }", "A save code keeps variables");
        AssertError(variables + "playervar savecode P { list[200](0, 999999); }", "a workshop string holds 100");
        AssertError(variables + "playervar savecode P { level(0, 9); } playervar Number P;", "already exists");
        AssertError(variables + "playervar Number P; playervar savecode P { level(0, 9); }", "already exists");
        AssertError(variables + "class P { } playervar savecode P { level(0, 9); }", "already exists");
        AssertError(variables + "playervar savecode P { level(0, 9); } playervar savecode P { level(0, 9); }", "already exists");
        AssertError(variables + "savecode P { score(0, 9); }", "score is a team variable");
        AssertError(variables + "savecode P { spots[2](0, 9); }", "spots is compressed");
        AssertError(variables + "savecode P { start(0, 9); }", "start can't be set");
        AssertError(variables + "savecode P { Top(0, 9); }", "There is no globalvar named Top: a save code keeps variables declared with globalvar");
        AssertError(variables + "playervar savecode P { weapon(0, 1); }", "weapon holds Weapon's members: give no lowest and highest values");
        AssertError(variables + "playervar savecode P { far; }", "A code keeps Far when");
        AssertError(variables + "playervar savecode P { huge; }", "A code keeps Huge when");
        AssertError(variables + "playervar savecode P { none; }", "Nothing has no members");
        AssertError(variables + "playervar savecode P { list[2.5](0, 9); }", "from 1 to 1000");
        AssertError(variables + "playervar savecode P { list[1001](0, 1); }", "from 1 to 1000");
        AssertError(variables + "playervar savecode P { list[top](0, 9); }", "from 1 to 1000");
        AssertError(variables + "playervar savecode P { level(0, top); }", "level's lowest and highest values are numbers written out");
        AssertError(variables + "playervar savecode P { level(0.5, 9); }", "0.5 has a fraction");
        const string exactly = "A workshop number holds whole numbers exactly up to 16,777,216";
        AssertError(variables + "playervar savecode P { level(-10000000, 10000000); }", exactly);
        AssertError(variables + "playervar savecode P { level(-16777217, -16777210); }", exactly);
        AssertError(variables + "playervar savecode P { level(16777210, 16777217); }", exactly);
        AssertError(variables + "class Holder { playervar savecode P { level(0, 9); } }", "Save codes go at the top of a file");
        AssertError(variables + """playervar savecode P { level(0, 9); } rule: "R" Event.OngoingPlayer if (P.Code(EventPlayer()) == "") { }""", "cannot be used in a condition");
    }

    [TestMethod("Save codes: savecode is still a name everywhere else")]
    public void OldNamesStillWork()
    {
        Compile("""
        globalvar Number savecode;
        rule: "Go" { savecode = savecode + 1; }
        """).AssertOk().AssertText("Global.savecode = Global.savecode + 1;");

        // A type named savecode: variables of it, and its properties, with get or set (or who can set it) first.
        const string type = """
            class savecode { public Number size; }
            globalvar savecode held;
            playervar savecode mine;

            """;
        Compile(type + """
        savecode Current { get: held; }
        rule: "Go" { held = new savecode(); held.size = Current.size + 1; }
        """).AssertOk();
        Compile(type + """
        savecode Current { set { held = value; } get: held; }
        rule: "Go" { Current = new savecode(); }
        """).AssertOk();
        foreach (string access in new[] { "public", "protected", "private" })
            Compile(type + $$"""
            savecode Current { {{access}} set { held = value; } get: held; }
            rule: "Go" { Current = new savecode(); }
            """).AssertOk();
        Compile(type + """
        class Box { savecode inner; savecode Inner { get: inner; } }
        rule: "Go" Event.OngoingPlayer { mine = new savecode(); }
        """).AssertOk();
        // A vanilla variable's name after it: a variable, which needs globalvar.
        Compile(type + """
        savecode other {"Other"};
        """).AssertSearchError("Expected the globalvar, playervar or teamvar attribute");
    }

    [TestMethod("Save codes: a code of over 40 characters is a warning, and of over 100 an error")]
    public void LongCodes()
    {
        // n values from 0 to 19 make codes of up to n + 2 characters, until 5 values share a chunk (chunks of 5 are 5
        // digits): 38 values, 40 characters; 39, 41; 98, 100; 99, 101.
        string[] Of(int count) => Messages(Compile($"playervar Number[] list;\nplayervar savecode P {{ list[{count}](0, 19); }}"));
        Assert.AreEqual("", string.Join(" | ", Of(38)));
        StringAssert.Contains(Of(39).Single(), "P's codes can be up to 41 characters: long to type on the keypad");
        StringAssert.Contains(Of(98).Single(), "P's codes can be up to 100 characters: long to type on the keypad");
        StringAssert.Contains(Of(99).Single(), "P's codes would be up to 101 characters: a workshop string holds 100");
    }

    [TestMethod("Save codes: globalvar may be written for the game's, and # comments go before entries")]
    public void Declarations()
    {
        const string code = """
        globalvar Number wave;
        globalvar String made;
        # The world.
        globalvar savecode World
        {
            # The wave the game is on.
            wave(0, 200);
        }
        rule: "Make" { made = World.Code(); }
        """;
        var game = Compile(code).AssertOk().AssertNoWarnings().Emulate().SetVariable("wave", 7).Tick();
        Assert.AreEqual(new SaveCodeLayout([201]).Encode(SaveCodeLayout.Salt("World"), [7]), game.Emulation.GetGlobalVariableValue("made").AsText());
        // The comment before it describes it (its hover, and the editor's page).
        var world = Build(code).Script.GetComponent<SaveCodesComponent>().SaveCodes.Single();
        Assert.IsFalse(world.IsPlayer);
        StringAssert.Contains(world.MetaComment?.Description, "The world.");
    }

    [TestMethod("Save codes: a save code in a namespace is named with it, or with using, and keeps the namespace's variables")]
    public void InANamespace()
    {
        const string declared = """
        namespace Game
        {
            playervar Number level;
            playervar savecode Progress { level(1, 50); }
        }
        globalvar Number go;
        playervar String made;
        playervar Boolean loaded;

        """;
        var game = Compile(declared + """
        rule: "Make" Event.OngoingPlayer if (go == 1) { made = Game.Progress.Code(EventPlayer()); }
        rule: "Load" Event.OngoingPlayer if (go == 2) { loaded = Game.Progress.Load(EventPlayer(), made); }
        """).AssertOk().AssertNoWarnings().Emulate(null, TestUtils.HostName).Tick()
            .SetPlayerVariable(TestUtils.HostName, "level", 37).SetVariable("go", 1).Tick();
        Assert.AreEqual(new SaveCodeLayout([50]).Encode(SaveCodeLayout.Salt("Progress"), [36]), Text(game, "made"));
        game.SetPlayerVariable(TestUtils.HostName, "level", 1).SetVariable("go", 2).Tick()
            .AssertPlayerVariable(TestUtils.HostName, "loaded", true)
            .AssertPlayerVariable(TestUtils.HostName, "level", 37);

        Compile("using Game;\n" + declared + """
        rule: "Make" Event.OngoingPlayer { made = Progress.Code(EventPlayer()); }
        """).AssertOk();
        Compile(declared + """
        rule: "Make" Event.OngoingPlayer { made = Progress.Code(EventPlayer()); }
        """).AssertSearchError("No variable or type by the name of 'Progress'");

        // A player's variables are theirs wherever they are declared (as EventPlayer().level is): a save code in another
        // namespace keeps them. A globalvar is named in its namespace's, as everywhere.
        Compile("""
        namespace Stats { playervar Number level; }
        namespace Saving { playervar savecode Progress { level(1, 50); } }
        """).AssertOk();
        AssertError("""
        namespace Stats { globalvar Number wave; }
        namespace Saving { savecode World { wave(0, 9); } }
        """, "There is no globalvar named wave");
    }

    [TestMethod("Save codes: the README's example compiles without warnings")]
    public void ReadmeExample()
    {
        Compile("""
        enum Weapon { Sword, Bow, Staff }
        playervar Number level = 1;
        playervar Number gold;
        playervar Boolean beatBoss;
        playervar Weapon weapon;
        playervar Boolean[] quests;

        # What each player keeps between games.
        playervar savecode Progress
        {
            level(1, 50);
            gold(0, 999999);
            beatBoss;
            weapon;
            quests[24];
        }

        rule: "Ask for a code" Event.OngoingPlayer
        {
            Progress.AskForCode(EventPlayer());
        }

        rule: "Show the code" Event.OngoingPlayer
        {
            CreateHudText(EventPlayer(), Header: Progress.Code(EventPlayer()), Location: Location.Right);
        }

        rule: "Interact, but not while typing" Event.OngoingPlayer
        if (IsButtonHeld(EventPlayer(), Button.Interact))
        if (!Progress.IsAsking(EventPlayer()))
        {
            gold += 10;
            # A new code: the HUD text shows it.
            Progress.Code(EventPlayer());
        }
        """).AssertOk().AssertNoWarnings();
    }
}
