using System.Text.RegularExpressions;
using Deltin.Deltinteger.Parse;
using Diagnostic = Deltin.Deltinteger.LanguageServer.Diagnostic;
using LeftOutHints = Deltin.Deltinteger.LanguageServer.LeftOutHints;
using TestResult = Deltin.Deltinteger.Parse.TestResult;

namespace Deltinteger.Tests;

/// <summary>Asserts (Parse/Asserts.cs, backlog #30): <c>assert(condition, message)</c> in the game's own code. A build
/// with DEBUG (ds.toml's symbols) checks it where it is, telling the Inspector and every player what failed, and the game
/// goes on; a build without DEBUG leaves it out, condition and all, so its workshop code is the same as without it. Tests
/// check every assert: a false one in the game's code fails the test that runs it.</summary>
[TestClass]
public class AssertsTest
{
    /// <summary>Compiles a project as the editor does, as a debug build (with DEBUG) or a release build (without).</summary>
    static (DeltinScript Script, Diagnostics Diagnostics) Build(string text, bool debug, bool optimize = true)
    {
        TestUtils.Setup();
        var diagnostics = new Diagnostics();
        var script = new DeltinScript(new(diagnostics, text)
        {
            SourcedSettings = new(null, new()
            {
                CompileMiscellaneousComments = false,
                CStyleWorkshopOutput = true,
                OptimizeOutput = optimize,
                // These projects set values only the tests read (after, hp): leaving dead code out would leave
                // those sets out. DeadCodeTest checks asserts with it on.
                RemoveDeadCode = false,
                Symbols = debug ? ["DEBUG"] : null
            })
        });
        return (script, diagnostics);
    }

    static AssertsComponent Asserts(DeltinScript script)
    {
        Assert.IsTrue(script.IsComponent<AssertsComponent>(out var asserts), "It has asserts");
        return asserts;
    }

    /// <summary>The emulated game, from the build's workshop rules.</summary>
    static TickEmulationResult Emulate(DeltinScript script) =>
        new CompileResult(script.WorkshopCode, script.Diagnostics, script.WorkshopRules).Emulate();

    /// <summary>The hover on an assert's call.</summary>
    static string Hover(AssertInfo info) => info.Script.GetHoverRanges()
        .Where(hover => hover.Range.ToString() == info.CallRange!.ToString())
        .Select(hover => hover.Content.ToString(false)).Single();

    static TestResult Only(DeltinScript script)
    {
        Assert.IsTrue(script.IsComponent<TestsComponent>(out var tests), "It has tests");
        var result = tests.All.Single().Result;
        Assert.IsNotNull(result, "The test has a result");
        return result;
    }

    static string[] Messages(Diagnostics diagnostics, int severity) =>
        diagnostics.Enumerate().Where(diagnostic => diagnostic.severity == severity).Select(diagnostic => diagnostic.message).ToArray();

    static void AssertNoProblems(Diagnostics diagnostics)
    {
        var problems = diagnostics.Enumerate().Where(diagnostic => diagnostic.severity <= Diagnostic.Warning).Select(diagnostic => diagnostic.message).ToArray();
        Assert.AreEqual(0, problems.Length, "Unexpected problems: " + string.Join(" | ", problems));
    }

    /// <summary>The lines are in the code one after another, whatever their indents.</summary>
    static void HasLines(string code, params string[] lines)
    {
        var trimmed = code.Split('\n').Select(line => line.Trim()).ToArray();
        for (int start = 0; start + lines.Length <= trimmed.Length; start++)
            if (lines.Select((line, index) => trimmed[start + index] == line).All(same => same))
                return;
        Assert.Fail("The code doesn't have these lines together:\n" + string.Join("\n", lines) + "\n\nThe code:\n" + code);
    }

    /// <summary>The texts of a line's custom strings, as the workshop code writes them.</summary>
    static string[] CustomStrings(string line) =>
        Regex.Matches(line, "Custom String\\(\"((?:[^\"\\\\]|\\\\.)*)\"").Select(match => match.Groups[1].Value).ToArray();

    const string Damage = """
        globalvar Number hp = 5;
        globalvar Number after;
        rule: "Damage" { hp -= 10; assert(hp >= 0, "Health can't go below zero"); after = 1; MinWait(); }
        """;
    const string DamageAssert = """assert(hp >= 0, "Health can't go below zero"); """;
    const string DamageText = "Check failed: Health can't go below zero. hp >= 0 (hp is {0}) at line 3";

    // ~ Builds without DEBUG ~

    [TestMethod("Asserts: a build without DEBUG leaves them out, condition and all: its workshop code is the same as without them")]
    public void ReleaseLeavesOut()
    {
        foreach (bool optimize in new[] { true, false })
        {
            var (script, diagnostics) = Build(Damage, debug: false, optimize);
            AssertNoProblems(diagnostics);
            Assert.AreEqual(Build(Damage.Replace(DamageAssert, ""), debug: false, optimize).Script.WorkshopCode, script.WorkshopCode);
            var asserts = Asserts(script);
            Assert.IsFalse(asserts.Checked);
            Assert.AreEqual(0, asserts.Elements);
            Assert.AreEqual(0, asserts.All.Single().Compiled);
            // Only assert is left out: another of the compiler's own functions is compiled.
            StringAssert.Contains(script.WorkshopCode, "Wait(0.016, Ignore Condition);");
        }
    }

    [TestMethod("Asserts: what comes after a left-out assert counts: a sequence it starts and a generic function it calls are compiled")]
    public void ReleaseCountsWhatFollows()
    {
        const string project = """
            globalvar Number hp = 5;
            class Holder<T> { public T held; }
            Number Hold<T>(T value) { Holder<T> holder = new Holder<T>(); holder.held = value; return 1; }
            sequence Pulse() { hp += 1; }

            """;
        var (release, diagnostics) = Build(project + """rule: "Play" { assert(hp > 0); Pulse.Start(); hp += Hold(7); }""", debug: false);
        AssertNoProblems(diagnostics);
        Assert.AreEqual(Build(project + """rule: "Play" { Pulse.Start(); hp += Hold(7); }""", debug: false).Script.WorkshopCode, release.WorkshopCode);
        StringAssert.Contains(release.WorkshopCode, "Sequence: Pulse");
        StringAssert.Contains(release.WorkshopCode, "_classIndexes");
    }

    [TestMethod("Asserts: what only a left-out assert uses isn't compiled: a class, a generic function, a lambda, a variable")]
    public void ReleaseLeavesOutWhatOnlyAssertsUse()
    {
        const string project = """
            globalvar Number hp = 5;
            globalvar Number[] values = [1, 2];
            globalvar Number checks;
            class Turret { public Number health = 100; }
            class Holder<T> { public T held; }
            Number Hold<T>(T value) { Holder<T> holder = new Holder<T>(); holder.held = value; return 1; }
            Boolean Healthy(): hp >= 0;

            """;
        const string asserts = """
            rule: "Play"
            {
                hp -= 1;
                assert(new Turret().health == 100);
                assert(Hold(5) == 1);
                assert(values.IsTrueForAll(value => value > 0));
                assert(Healthy() && checks < 10, "Still healthy");
            }
            """;
        var (release, diagnostics) = Build(project + asserts, debug: false);
        AssertNoProblems(diagnostics);
        Assert.AreEqual(Build(project + """rule: "Play" { hp -= 1; }""", debug: false).Script.WorkshopCode, release.WorkshopCode);

        // A build with DEBUG compiles them.
        var (debug, _) = Build(project + asserts, debug: true);
        StringAssert.Contains(debug.WorkshopCode, "_classIndexes");
        StringAssert.Contains(debug.WorkshopCode, "Is True For All(Global.values, Current Array Element > 0)");
        StringAssert.Contains(debug.WorkshopCode, "Global.checks < 10");
    }

    [TestMethod("Asserts: a left-out assert is still checked for errors")]
    public void ReleaseStillChecksErrors()
    {
        var (_, diagnostics) = Build("""
            globalvar Number hp = 5;
            rule: "Errors" { assert(missing > 0); assert(hp > 0, 5); }
            """, debug: false);
        var errors = Messages(diagnostics, Diagnostic.Error);
        CollectionAssert.Contains(errors, "The variable missing does not exist in the current scope.");
        CollectionAssert.Contains(errors, "Cannot convert type 'Number' to 'String'");
    }

    [TestMethod("Asserts: a left-out assert's hover says so, and VS Code shows it faded; a checked one's hover tells its cost")]
    public void HoverAndFaded()
    {
        var (release, _) = Build(Damage, debug: false);
        var info = Asserts(release).All.Single();
        Assert.AreEqual("[2, 27] - [2, 72]", info.CallRange!.ToString(), "The call, assert(...) whole");
        StringAssert.Contains(Hover(info), "void assert(Boolean condition, [String message])");
        StringAssert.Contains(Hover(info), "Left out of this build: it doesn't have DEBUG.");
        var hints = new Diagnostics();
        LeftOutHints.Add(release, hints);
        var hint = hints.Enumerate().Single();
        Assert.AreEqual(AssertsComponent.LeftOutHint, hint.message);
        Assert.AreEqual(info.CallRange.ToString(), hint.range.ToString());

        var (debug, _) = Build(Damage, debug: true);
        StringAssert.Contains(Hover(Asserts(debug).All.Single()), "Checked in this build, which has DEBUG: 17 elements.");
        var debugHints = new Diagnostics();
        LeftOutHints.Add(debug, debugHints);
        Assert.AreEqual(0, debugHints.Enumerate().Count(), "Nothing is left out");
    }

    // ~ Builds with DEBUG ~

    [TestMethod("Asserts: a build with DEBUG checks one where it is: a false one tells the Inspector and every player, with its sides' values, and the game goes on")]
    public void DebugChecks()
    {
        var (script, diagnostics) = Build(Damage, debug: true);
        AssertNoProblems(diagnostics);
        HasLines(script.WorkshopCode,
            "Global.hp -= 10;",
            "If(Global.hp < 0);",
            $"Log To Inspector(Custom String(\"{DamageText}\", Global.hp));",
            $"Small Message(All Players(All Teams), Custom String(\"{DamageText}\", Global.hp));",
            "End;",
            "Global.after = 1;");
        Assert.IsTrue(Asserts(script).Checked);

        string told = DamageText.Replace("{0}", "-5");
        var emulation = Emulate(script).Tick().AssertVariable("after", 1);
        Assert.AreEqual(told + told, emulation.Log, "Logged to the Inspector and shown to every player");

        // What it costs is what it adds to the build.
        var (release, _) = Build(Damage, debug: false);
        Assert.AreEqual(17, Asserts(script).Elements);
        Assert.AreEqual(Asserts(script).Elements, script.ElementCount - release.ElementCount);
    }

    [TestMethod("Asserts: the message: a written one is a sentence of the text, a worked-out one a value, and one of spaces says nothing")]
    public void DebugMessages()
    {
        var (script, diagnostics) = Build("""
            globalvar Number hp = 5;
            globalvar String why = "Too low";
            rule: "Messages" {
                assert(hp >= 0, why);
                assert(hp >= 0, "Too low!");
                assert(hp >= 0, "  Too low ");
                assert(hp >= 0, "");
                assert(hp >= 0, "   ");
            }
            """, debug: true);
        AssertNoProblems(diagnostics);
        string code = script.WorkshopCode;
        StringAssert.Contains(code, """Log To Inspector(Custom String("Check failed: {0}. hp >= 0 (hp is {1}) at line 4", Global.why, Global.hp));""");
        StringAssert.Contains(code, """Log To Inspector(Custom String("Check failed: Too low! hp >= 0 (hp is {0}) at line 5", Global.hp));""");
        StringAssert.Contains(code, """Log To Inspector(Custom String("Check failed: Too low. hp >= 0 (hp is {0}) at line 6", Global.hp));""");
        StringAssert.Contains(code, """Log To Inspector(Custom String("Check failed: hp >= 0 (hp is {0}) at line 7", Global.hp));""");
        StringAssert.Contains(code, """Log To Inspector(Custom String("Check failed: hp >= 0 (hp is {0}) at line 8", Global.hp));""");
    }

    [TestMethod("Asserts: a comparison tells its sides' values: not one written out, nor a random one, which would be another value read again")]
    public void DebugSides()
    {
        var (script, diagnostics) = Build("""
            globalvar Number hp = 5;
            globalvar Number shield = 2;
            globalvar String name = "Turret";
            rule: "Sides" {
                assert(hp >= shield);
                assert(0 <= hp);
                assert(name == "Turret");
                assert(RandomInteger(1, 6) <= hp);
                assert(RandomInteger(1, 6) > 0);
                assert(hp >= RandomInteger(1, 6));
                assert(
                    hp > 100);
            }
            """, debug: true);
        AssertNoProblems(diagnostics);
        HasLines(script.WorkshopCode,
            "If(Global.hp < Global.shield);",
            """Log To Inspector(Custom String("Check failed: hp >= shield (hp is {0}, shield is {1}) at line 5", Global.hp, Global.shield));""");
        HasLines(script.WorkshopCode,
            "If(0 > Global.hp);",
            """Log To Inspector(Custom String("Check failed: 0 <= hp (hp is {0}) at line 6", Global.hp));""");
        HasLines(script.WorkshopCode,
            "If(Global.name != Custom String(\"Turret\"));",
            """Log To Inspector(Custom String("Check failed: name == \"Turret\" (name is {0}) at line 7", Global.name));""");
        HasLines(script.WorkshopCode,
            "If(Random Integer(1, 6) > Global.hp);",
            """Log To Inspector(Custom String("Check failed: RandomInteger(1, 6) <= hp (hp is {0}) at line 8", Global.hp));""");
        HasLines(script.WorkshopCode,
            "If(Random Integer(1, 6) <= 0);",
            """Log To Inspector(Custom String("Check failed: RandomInteger(1, 6) > 0 at line 9"));""");
        HasLines(script.WorkshopCode,
            "If(Global.hp < Random Integer(1, 6));",
            """Log To Inspector(Custom String("Check failed: hp >= RandomInteger(1, 6) (hp is {0}) at line 10", Global.hp));""");
        // The line of assert(, where the call starts.
        HasLines(script.WorkshopCode,
            "If(Global.hp <= 100);",
            """Log To Inspector(Custom String("Check failed: hp > 100 (hp is {0}) at line 11", Global.hp));""");
    }

    [TestMethod("Asserts: the text is as the workshop takes it: quotes and backslashes escaped, braces as parentheses, and it reads as written")]
    public void DebugEscapes()
    {
        var (script, diagnostics) = Build("""
            globalvar String name = "Turret";
            globalvar Number[] values = [1, -2];
            rule: "Text" {
                assert(name == "say \"hi\" \\ back", "Quotes \"here\" and \\ there");
                assert(values.IsTrueForAll(value => { return value > 0; }));
                assert(name != "Turret", "Keep {it} safe");
            }
            """, debug: true);
        AssertNoProblems(diagnostics);
        StringAssert.Contains(script.WorkshopCode, """Log To Inspector(Custom String("Check failed: Quotes \"here\" and \\ there. name == \"say \\\"hi\\\" \\\\ back\" (name is {0}) at line 4", Global.name));""");
        StringAssert.Contains(script.WorkshopCode, """Log To Inspector(Custom String("Check failed: values.IsTrueForAll(value => ( return value > 0; )) at line 5"));""");
        string log = Emulate(script).Tick().Log;
        StringAssert.Contains(log, """Check failed: Quotes "here" and \ there. name == "say \"hi\" \\ back" (name is Turret) at line 4""");
        StringAssert.Contains(log, "Check failed: values.IsTrueForAll(value => ( return value > 0; )) at line 5");
        StringAssert.Contains(script.WorkshopCode, """Log To Inspector(Custom String("Check failed: Keep (it) safe. name != \"Turret\" (name is {0}) at line 6", Global.name));""");
    }

    [TestMethod("Asserts: a long text is custom strings of 128 characters at most, joined, and reads whole")]
    public void DebugLongText()
    {
        const string message = "This message goes on for a long time, so that the text of the check is longer than one custom string can hold, which is one hundred and twenty-eight characters";
        var (script, diagnostics) = Build($$"""
            globalvar Number hp = 5;
            rule: "Long" { hp -= 10; assert(hp >= 0, "{{message}}"); }
            """, debug: true);
        AssertNoProblems(diagnostics);
        string told = $"Check failed: {message}. hp >= 0 (hp is -5) at line 2";
        Assert.AreEqual(told + told, Emulate(script).Tick().Log);
        var strings = CustomStrings(script.WorkshopCode.Split('\n').First(line => line.Contains("Log To Inspector")));
        Assert.AreEqual(3, strings.Length, "Two strings, joined by a third");
        Assert.AreEqual("{0}{1}", strings[0]);
        Assert.AreEqual(AssertsComponent.StringLength, strings[1].Length, "The first is as long as a custom string can be");
        Assert.IsTrue(strings.All(text => text.Length <= AssertsComponent.StringLength), string.Join(" | ", strings));
    }

    [TestMethod("Asserts: a value that would pass 128 characters goes in the next custom string: {0} is 3 characters")]
    public void DebugValueAtTheEnd()
    {
        // "Check failed: " and the message, then ". hp >= 0 (hp is ": 126 characters, with no room for {0}.
        string message = new('x', 95);
        var (script, diagnostics) = Build($$"""
            globalvar Number hp = 5;
            rule: "Long" { hp -= 10; assert(hp >= 0, "{{message}}"); }
            """, debug: true);
        AssertNoProblems(diagnostics);
        var strings = CustomStrings(script.WorkshopCode.Split('\n').First(line => line.Contains("Log To Inspector")));
        CollectionAssert.AreEqual(new[] { "{0}{1}", $"Check failed: {message}. hp >= 0 (hp is ", "{0}) at line 2" }, strings);
        string told = $"Check failed: {message}. hp >= 0 (hp is -5) at line 2";
        Assert.AreEqual(told + told, Emulate(script).Tick().Log);
    }

    [TestMethod("Asserts: a value stays in its custom string: the next one starts with none")]
    public void DebugValuesStayInTheirString()
    {
        var (script, diagnostics) = Build("""
            globalvar Number[] values = [1, 2];
            globalvar String why = "Values out of range";
            rule: "Values" { assert(values.IsTrueForAll(value => value > 0 && value < 1000000 && value != 123456789 && value != 987654321 && value != 555555555), why); }
            """, debug: true);
        AssertNoProblems(diagnostics);
        string line = script.WorkshopCode.Split('\n').First(line => line.Contains("Log To Inspector"));
        var strings = CustomStrings(line);
        Assert.AreEqual(3, strings.Length, line);
        StringAssert.StartsWith(strings[1], "Check failed: {0}. values.IsTrueForAll(", line);
        StringAssert.Contains(line, $"Custom String(\"{strings[1]}\", Global.why)");
        StringAssert.Contains(line, $"Custom String(\"{strings[2]}\")))", "The second string has no values");
    }

    [TestMethod("Asserts: an escape is never split between two custom strings")]
    public void DebugLongEscapes()
    {
        // One letter, then 70 quotes, each \" in the code: a string split at 128 characters would end in half of one.
        string quotes = string.Concat(Enumerable.Repeat("\\\"", 70));
        var (script, diagnostics) = Build($$"""
            globalvar Number hp = 5;
            rule: "Long" { hp -= 10; assert(hp >= 0, "x{{quotes}}"); }
            """, debug: true);
        AssertNoProblems(diagnostics);
        string told = $"Check failed: x{new string('"', 70)}. hp >= 0 (hp is -5) at line 2";
        Assert.AreEqual(told + told, Emulate(script).Tick().Log);
        var strings = CustomStrings(script.WorkshopCode.Split('\n').First(line => line.Contains("Log To Inspector")));
        Assert.AreEqual(127, strings[1].Length, "The first string stops before the escape that would pass 128");
        Assert.IsTrue(strings.All(text => text.Length <= AssertsComponent.StringLength), string.Join(" | ", strings));
    }

    [TestMethod("Asserts: a condition the compiler works out: one that always holds adds nothing, and assert(false) tells it each time it's reached")]
    public void DebugConstantConditions()
    {
        var (script, diagnostics) = Build("""
            globalvar Number hp = 5;
            rule: "Never" {
                if (hp > 100) { assert(false, "Never here"); }
                assert(false);
                assert(1 == 1);
                assert(true, "Fine");
            }
            """, debug: true);
        AssertNoProblems(diagnostics);
        HasLines(script.WorkshopCode,
            "If(Global.hp > 100);",
            """Log To Inspector(Custom String("Check failed: Never here at line 3"));""",
            """Small Message(All Players(All Teams), Custom String("Check failed: Never here at line 3"));""",
            "End;",
            """Log To Inspector(Custom String("Check failed: reached assert(false) at line 4"));""",
            """Small Message(All Players(All Teams), Custom String("Check failed: reached assert(false) at line 4"));""",
            "}");
        var asserts = Asserts(script).All;
        Assert.AreEqual(6, asserts[0].Elements);
        Assert.AreEqual(0, asserts[2].Elements, "1 == 1 always holds");
        Assert.AreEqual(0, asserts[3].Elements, "true always holds");

        // A build that doesn't optimize keeps each If.
        var (plain, _) = Build("""rule: "Never" { assert(false); assert(true); }""", debug: true, optimize: false);
        HasLines(plain.WorkshopCode,
            "If(!False);",
            """Log To Inspector(Custom String("Check failed: reached assert(false) at line 1"));""");
        HasLines(plain.WorkshopCode,
            "If(!True);",
            """Log To Inspector(Custom String("Check failed: true at line 1"));""");
    }

    [TestMethod("Asserts: what each costs: once for each call of the function it's in, told in its hover")]
    public void DebugCost()
    {
        const string heal = """
            globalvar Number hp = 5;
            void Heal(Number amount) { hp += amount; assert(hp <= 100, "Healed past full"); }
            void Unused() { assert(hp > 0); }
            rule: "Heals" { Heal(10); Heal(20); }
            """;
        var (script, diagnostics) = Build(heal, debug: true);
        AssertNoProblems(diagnostics);
        var info = Asserts(script).All[0];
        Assert.AreEqual(2, info.Compiled);
        Assert.AreEqual(34, info.Elements);
        Assert.AreEqual(34, Asserts(script).Elements);
        StringAssert.Contains(Hover(info), "Checked in this build, which has DEBUG: 34 elements, compiled 2 times.");
        var unused = Asserts(script).All[1];
        Assert.AreEqual(0, unused.Compiled);
        StringAssert.Contains(Hover(unused), "Checked in this build, which has DEBUG.");
        var (release, _) = Build(heal, debug: false);
        Assert.AreEqual(34, script.ElementCount - release.ElementCount);
    }

    [TestMethod("Asserts: in a class's method and a sequence, checked where they are")]
    public void DebugInMethodsAndSequences()
    {
        var (script, diagnostics) = Build("""
            globalvar Number counted;
            class Turret { public Number health = 100; public void Hit(Number damage) { health -= damage; assert(health >= 0); } }
            sequence Count() { counted += 1; Wait(0.1); assert(counted < 5, "Counted too far"); }
            rule: "Go" { define turret = new Turret(); turret.Hit(10); Count.Start(); }
            """, debug: true);
        AssertNoProblems(diagnostics);
        HasLines(script.WorkshopCode,
            "Global.counted += 1;",
            "Wait(0.1, Ignore Condition);",
            "If(Global.counted >= 5);",
            """Log To Inspector(Custom String("Check failed: Counted too far. counted < 5 (counted is {0}) at line 3", Global.counted));""");
        HasLines(script.WorkshopCode,
            "If(Global._objectVariable_0[Global.turret] < 0);",
            """Log To Inspector(Custom String("Check failed: health >= 0 (health is {0}) at line 2", Global._objectVariable_0[Global.turret]));""");
    }

    [TestMethod("Asserts: the text tells the file's name")]
    public void DebugFileName()
    {
        var folder = Directory.CreateTempSubdirectory("ostw-asserts-");
        try
        {
            string main = Path.Combine(folder.FullName, "main.ostw");
            File.WriteAllText(main, """
                globalvar Number hp = 5;
                rule: "Damage" { hp -= 10; assert(hp >= 0); }
                """);
            TestUtils.Setup();
            var settings = new TranslateSettings(new Uri(main))
            {
                SourcedSettings = new(null, new() { CompileMiscellaneousComments = false, CStyleWorkshopOutput = true, Symbols = [AssertsComponent.Symbol] })
            };
            var script = new DeltinScript(settings);
            StringAssert.Contains(script.WorkshopCode, """Log To Inspector(Custom String("Check failed: hp >= 0 (hp is {0}) at main.ostw line 2", Global.hp));""");
        }
        finally
        {
            folder.Delete(true);
        }
    }

    // ~ Tests ~

    [TestMethod("Asserts: tests check the game's: a false one fails the test that runs it, with its values, on the assert, and the game goes on to the end of the tick")]
    public void TestsCheckGameAsserts()
    {
        foreach (bool debug in new[] { false, true })
        {
            var (script, diagnostics) = Build("""
                globalvar Number hp = 5;
                rule: "Damage" { hp -= 10; assert(hp >= 0, "Health can't go below zero"); LogToInspector("Went on"); }
                test "Damages" { Wait(0.1); }
                """, debug);
            var error = diagnostics.Enumerate().Single(diagnostic => diagnostic.severity == Diagnostic.Error);
            Assert.AreEqual("""Test "Damages" failed: Health can't go below zero. hp >= 0 is false (hp is -5)""", error.message);
            Assert.AreEqual("[1, 34] - [1, 41]", error.range.ToString(), "On the game's assert");
            var result = Only(script);
            Assert.AreEqual(TestStatus.Failed, result.Status);
            Assert.IsNotNull(result.FailedAssert);
            Assert.IsNull(result.FailedAssert.Test, "The game's assert");
            CollectionAssert.Contains(result.Log.ToArray(), "Went on", "The game goes on");
            Assert.AreEqual(1, result.Ticks, "The test ends at the end of the tick");
            // Not in the build's own workshop code, which is the game's.
            Assert.AreEqual(debug, script.WorkshopCode.Contains("Check failed"));
        }
    }

    [TestMethod("Asserts: when two fail in a tick, the first is told")]
    public void FirstFailureTold()
    {
        var (script, _) = Build("""
            globalvar Number hp = 5;
            globalvar Number shield = 2;
            rule: "Damage" { assert(hp > 10); assert(shield > 10); }
            test "Damages" { assert(hp == 5); }
            """, debug: false);
        Assert.AreEqual("""Test "Damages" failed: hp > 10 is false (hp is 5)""", Only(script).Message);
        Assert.IsTrue(script.IsComponent<TestsComponent>(out var tests));
        Assert.AreEqual("hp == 5", tests.All.Single().Asserts.Single().Condition, "A test lists its own asserts, not the game's");
    }

    [TestMethod("Asserts: assert(false) in a test fails it with its message, or says it was reached")]
    public void TestReached()
    {
        var (withMessage, _) = Build("""test "Never" { assert(false, "Never here"); }""", debug: false);
        Assert.AreEqual("""Test "Never" failed: Never here""", Only(withMessage).Message);
        var (without, _) = Build("""test "Never" { assert(false); }""", debug: false);
        Assert.AreEqual("""Test "Never" failed: it reached assert(false)""", Only(without).Message);
    }

    [TestMethod("Asserts: a project's own assert is the one its game's code calls, in every build; a test's is always the built-in")]
    public void OwnAssert()
    {
        const string project = """
            globalvar Number hp = 5;
            globalvar Number told;
            void assert(Boolean condition, String message) { if (!condition) { told += 1; } }
            rule: "Own" { assert(hp > 10, "Low"); }
            test "Own" { assert(hp == 99); }
            """;
        foreach (bool debug in new[] { false, true })
        {
            var (script, _) = Build(project, debug);
            StringAssert.Contains(script.WorkshopCode, "Global.told += 1;");
            Assert.IsFalse(script.WorkshopCode.Contains("Check failed"));
            var asserts = Asserts(script);
            Assert.AreEqual("Own", asserts.All.Single().Test?.Name, "Only the test's is the built-in");
            Assert.AreEqual("""Test "Own" failed: hp == 99 is false (hp is 5)""", Only(script).Message);
            Assert.IsFalse(Hover(asserts.All.Single()).Contains("this build"), "A test's hover says nothing of builds");
            var hints = new Diagnostics();
            LeftOutHints.Add(script, hints);
            Assert.AreEqual(0, hints.Enumerate().Count(), "Nothing is left out");
        }
    }
}
