using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;
using Diagnostic = Deltin.Deltinteger.LanguageServer.Diagnostic;
using TestResult = Deltin.Deltinteger.Parse.TestResult;
using TestWords = Deltin.Deltinteger.Parse.Tests;

namespace Deltinteger.Tests;

/// <summary>Tests (Parse/Tests.cs): <c>test "name" [for N players] { ... assert(...); }</c> blocks run in the fork's
/// emulator when the project compiles. A failed assert is an error on it with the values it had, and tests are never part
/// of the workshop code.</summary>
[TestClass]
public class TestsTest
{
    /// <summary>Compiles a project as the editor does, with its tests run.</summary>
    static (DeltinScript Script, Diagnostics Diagnostics) Build(string text, bool optimize = true, bool analyzeOnly = false)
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
                // These projects have rules the emulator can't run that set values nothing reads: leaving dead
                // code out would leave those rules out. DeadCodeTest checks tests with it on.
                RemoveDeadCode = false
            }),
            AnalyzeOnly = analyzeOnly
        });
        return (script, diagnostics);
    }

    static TestResult[] Results(DeltinScript script) =>
        script.IsComponent<TestsComponent>(out var tests) ? tests.All.Select(test => test.Result!).ToArray() : [];

    static TestResult Only(DeltinScript script)
    {
        var results = Results(script);
        Assert.AreEqual(1, results.Length, "One test");
        Assert.IsNotNull(results[0], "The test has a result");
        return results[0];
    }

    static string[] Messages(Diagnostics diagnostics, int severity) =>
        diagnostics.Enumerate().Where(diagnostic => diagnostic.severity == severity).Select(diagnostic => diagnostic.message).ToArray();

    static void AssertNoProblems(Diagnostics diagnostics)
    {
        var problems = diagnostics.Enumerate().Where(diagnostic => diagnostic.severity <= Diagnostic.Warning).Select(diagnostic => diagnostic.message).ToArray();
        Assert.AreEqual(0, problems.Length, "Unexpected problems: " + string.Join(" | ", problems));
    }

    const string Doubler = """
        Number Double(Number value): value * 2;

        """;

    // ~ Passing and failing ~

    [TestMethod("Tests: a test whose asserts hold passes, with no problems")]
    public void Passes()
    {
        var (script, diagnostics) = Build(Doubler + """
            test "Double works" {
                define value = Double(4);
                assert(value == 8);
                assert(value > 0, "It's positive");
            }
            """);
        AssertNoProblems(diagnostics);
        var result = Only(script);
        Assert.AreEqual(TestStatus.Passed, result.Status);
        Assert.AreEqual(1, result.Ticks, "It ends in its first tick");
    }

    [TestMethod("Tests: a failed assert is an error on its condition, with the value of the side that isn't written out")]
    public void FailsWithValues()
    {
        var (script, diagnostics) = Build(Doubler + """
            test "Double works" {
                define value = Double(3);
                assert(value == 8);
            }
            """);
        var errors = Messages(diagnostics, Diagnostic.Error);
        Assert.AreEqual(1, errors.Length, string.Join(" | ", errors));
        Assert.AreEqual("Test \"Double works\" failed: value == 8 is false (value is 6)", errors[0]);
        var error = diagnostics.Enumerate().Single(diagnostic => diagnostic.severity == Diagnostic.Error);
        Assert.AreEqual(3, error.range.Start.Line, "On the assert's line");
        Assert.AreEqual(11, error.range.Start.Character, "On its condition");
        Assert.AreEqual(TestStatus.Failed, Only(script).Status);
        Assert.IsNotNull(script.WorkshopCode, "The workshop code is still made");
    }

    [TestMethod("Tests: a message comes first, and both sides' values are told when neither is written out")]
    public void FailsWithMessage()
    {
        var (_, diagnostics) = Build(Doubler + """
            test "Sums" {
                define first = Double(1);
                define second = 3;
                assert(first + 1 == second - 1, "Both are the same");
            }
            """);
        Assert.AreEqual("Test \"Sums\" failed: Both are the same. first + 1 == second - 1 is false (first + 1 is 3, second - 1 is 2)",
            Messages(diagnostics, Diagnostic.Error).Single());
    }

    [TestMethod("Tests: a condition written over lines is told on one line, with either line ending")]
    public void OverLines()
    {
        const string code = """
            globalvar Number first = 3;
            globalvar Number second = 4;
            test "Sums" {
                assert(first + 1
                    == second
                        - 2);
            }
            """;
        foreach (string text in new[] { code.Replace("\r\n", "\n"), code.Replace("\r\n", "\n").Replace("\n", "\r\n") })
        {
            var (_, diagnostics) = Build(text);
            Assert.AreEqual("Test \"Sums\" failed: first + 1 == second - 2 is false (first + 1 is 4, second - 2 is 2)",
                Messages(diagnostics, Diagnostic.Error).Single());
        }
    }

    [TestMethod("Tests: each comparison tells its sides' values, leaving out the sides written out: numbers, -1, (9) and text")]
    public void EveryComparison()
    {
        var (_, diagnostics) = Build("""
            globalvar Number value = 5;
            globalvar String color = "Blue";
            test "Not equal" { assert(value != 5); }
            test "Less" { assert(value < 2); }
            test "At most" { assert(value <= -1); }
            test "More" { assert(2 > value); }
            test "At least" { assert(value >= (9)); }
            test "Color" { assert(color == "Red", "Is it red?"); }
            test "Same" { assert(value == value + 1); }
            """);
        CollectionAssert.AreEqual(new[] {
            "Test \"Not equal\" failed: value != 5 is false (value is 5)",
            "Test \"Less\" failed: value < 2 is false (value is 5)",
            "Test \"At most\" failed: value <= -1 is false (value is 5)",
            "Test \"More\" failed: 2 > value is false (value is 5)",
            "Test \"At least\" failed: value >= (9) is false (value is 5)",
            "Test \"Color\" failed: Is it red? color == \"Red\" is false (color is \"Blue\")",
            "Test \"Same\" failed: value == value + 1 is false (value is 5, value + 1 is 6)"
        }, Messages(diagnostics, Diagnostic.Error));
    }

    [TestMethod("Tests: a player is told by name")]
    public void DescribesPlayers()
    {
        var (_, diagnostics) = Build("""
            test "Who" for 2 players { assert(HostPlayer() == AllPlayers()[1]); }
            """);
        Assert.AreEqual("Test \"Who\" failed: HostPlayer() == AllPlayers()[1] is false (HostPlayer() is Player 1, AllPlayers()[1] is Player 2)",
            Messages(diagnostics, Diagnostic.Error).Single());
    }

    [TestMethod("Tests: a comparison that isn't one workshop Compare, like a record's ==, tells no values, not those an assert before it kept")]
    public void RecordCompare()
    {
        var (_, diagnostics) = Build("""
            record Point(Number X, Number Y);
            globalvar Number count = 1;
            test "Points" {
                assert(count == 1);
                assert(new Point(1, 2) == new Point(count, 3));
            }
            """);
        Assert.AreEqual("Test \"Points\" failed: new Point(1, 2) == new Point(count, 3) is false", Messages(diagnostics, Diagnostic.Error).Single());
    }

    [TestMethod("Tests: an assert that isn't a comparison tells it is false")]
    public void FailsPlain()
    {
        var (_, diagnostics) = Build("""
            globalvar Number[] items = [1, 2, 3];
            test "Has four" {
                assert(items.Contains(4));
            }
            """);
        Assert.AreEqual("Test \"Has four\" failed: items.Contains(4) is false", Messages(diagnostics, Diagnostic.Error).Single());
    }

    [TestMethod("Tests: numbers are told in full, so 0.1 + 0.2 shows why it isn't 0.3")]
    public void FullNumbers()
    {
        var (_, diagnostics) = Build("""
            globalvar Number tenth = 0.1;
            test "Adds" {
                assert(tenth + 0.2 == 0.3);
            }
            """);
        Assert.AreEqual("Test \"Adds\" failed: tenth + 0.2 == 0.3 is false (tenth + 0.2 is 0.30000000000000004)", Messages(diagnostics, Diagnostic.Error).Single());
    }

    [TestMethod("Tests: the first failed assert ends the test, and a later one that fails is the one told, on its line")]
    public void FirstFailureEnds()
    {
        var (_, diagnostics) = Build("""
            test "Two" {
                assert(1 + 1 == 3, "first");
                assert(2 + 2 == 5, "second");
            }
            test "Second" {
                assert(1 == 1, "first");
                assert(2 + 2 == 5, "second");
            }
            """);
        CollectionAssert.AreEqual(new[] {
            "Test \"Two\" failed: first. 1 + 1 == 3 is false (1 + 1 is 2)",
            "Test \"Second\" failed: second. 2 + 2 == 5 is false (2 + 2 is 4)"
        }, Messages(diagnostics, Diagnostic.Error));
        var second = diagnostics.Enumerate().Where(diagnostic => diagnostic.severity == Diagnostic.Error).ElementAt(1);
        Assert.AreEqual(6, second.range.Start.Line, "On the second assert of the second test");
    }

    // ~ Never in the workshop code ~

    const string Everything = """
        globalvar Number counted;
        globalvar Number total;
        globalvar Number reds;
        globalvar Number watched;
        globalvar Number[] values = [1, 2, 3];

        sequence Count()
        {
            for (define step = 0; step < 3; step++)
            {
                counted += 1;
                Wait(0.1);
            }
        }

        machine Light
        {
            state Red { reds += 1; Wait(1); GoTo(Green); }
            state Green { Wait(1); GoTo(Red); }
        }

        workqueue Reward(Number amount) 1 per tick { total += amount; }

        class Turret
        {
            public Number hp = 100;
            public void Hit(Number damage) { hp -= damage; }
        }

        class Holder<T>
        {
            public T held;
        }

        Number Hold<T>(T value)
        {
            Holder<T> holder = new Holder<T>();
            holder.held = value;
            return 1;
        }

        void Reset() "Reset everything"
        {
            counted = 0;
            total = 0;
        }

        Number Sum(Number[] numbers): numbers.Map((number, index) => number * 2).Length;

        rule: "Start"
        {
            counted = 1;
        }

        rule: "Watch"
        {
            if (Count.IsRunning()) watched += 1;
            if (Light.IsRunning()) watched += 2;
        }

        """;

    const string UsesEverything = """
        test "Uses everything"
        {
            Count.Start();
            Light.Start();
            Reward.Add(5);
            define turret = new Turret();
            turret.Hit(10);
            assert(turret.hp == 90);
            Reset();
            WaitUntil(!Count.IsRunning(), 5);
            Wait(0.5);
            assert(total == 5);
            assert(reds == 1);
            assert(Sum(values) == 3);
            assert(Hold(5) == 1);
            (Number, Number) => Number join = (left, right) => left + right;
            assert(join(2, 3) == 5);
        }
        """;

    [TestMethod("Tests: the workshop code is the same with and without them, though only they start a sequence and a machine the project asks about, add work, make an object, call a subroutine, give a generic function a type and write a lambda type")]
    public void NeverInOutput()
    {
        foreach (bool optimize in new[] { true, false })
        {
            var (without, withoutDiagnostics) = Build(Everything, optimize);
            AssertNoProblems(withoutDiagnostics);
            var (with, withDiagnostics) = Build(Everything + UsesEverything, optimize);
            AssertNoProblems(withDiagnostics);
            Assert.AreEqual(TestStatus.Passed, Only(with).Status, Only(with).Message);
            Assert.AreEqual(without.WorkshopCode, with.WorkshopCode, "The same workshop code");
            Assert.AreEqual(without.ElementCount, with.ElementCount);
            Assert.IsFalse(with.WorkshopCode.Contains("Test"), "No test's rule or variable");
        }
    }

    [TestMethod("Tests: a sequence the game starts too is compiled once, as without the tests")]
    public void UsedByGameToo()
    {
        const string project = """
            globalvar Number counted;
            sequence Count() { counted += 1; Wait(0.5); counted += 1; }
            rule: "Go" { Count.Start(); }

            """;
        var (without, _) = Build(project);
        var (with, diagnostics) = Build(project + """
            test "Counts twice" { Count.Start(); Wait(1); assert(counted == 2); }
            """);
        AssertNoProblems(diagnostics);
        Assert.AreEqual(without.WorkshopCode, with.WorkshopCode);
    }

    // ~ Running over time ~

    [TestMethod("Tests: a test waits as long as it says, with the project's rules running beside it")]
    public void Waits()
    {
        var (script, diagnostics) = Build("""
            globalvar Number ticks;
            rule: "Count ticks" { ticks += 1; MinWait(); Loop(); }
            test "A second" {
                define before = ticks;
                Wait(1);
                assert(ticks - before == 63, "a second is 62.5 ticks, rounded up");
            }
            """);
        AssertNoProblems(diagnostics);
        var result = Only(script);
        Assert.AreEqual(TestStatus.Passed, result.Status, result.Message);
        Assert.AreEqual(64, result.Ticks);
    }

    [TestMethod("Tests: a test that never finishes is an error after 300 seconds of game time")]
    public void NeverFinishes()
    {
        var (script, diagnostics) = Build("""
            globalvar Boolean ready;
            test "Waits forever" { WaitUntil(ready, 9999); }
            """);
        Assert.AreEqual("Test \"Waits forever\" didn't finish: it was still running after 300 seconds of game time, which is as long as a test can run",
            Messages(diagnostics, Diagnostic.Error).Single());
        Assert.AreEqual(TestStatus.DidNotFinish, Only(script).Status);
    }

    [TestMethod("Tests: a game that runs more than 2,000,000 actions in all ends the test")]
    public void TooBusy()
    {
        var (script, diagnostics) = Build("""
            globalvar Number counted;
            rule: "Busy" { while (true) { for (define step = 0; step < 100; step++) { counted += 1; } MinWait(); } }
            test "Waits on" { WaitUntil(false, 9999); }
            """);
        Assert.AreEqual("Test \"Waits on\" didn't finish: its game ran more than 2,000,000 actions, which is as many as a test can",
            Messages(diagnostics, Diagnostic.Error).Single());
        var result = Only(script);
        Assert.AreEqual(TestStatus.DidNotFinish, result.Status);
        Assert.IsTrue(result.Seconds < TestWords.MaxSeconds, "Before 300 seconds");
    }

    [TestMethod("Tests: a loop in a test that never waits fails it")]
    public void LoopNeverWaits()
    {
        var (script, diagnostics) = Build("""
            globalvar Number counted;
            test "Spins" { while (true) { counted += 1; } }
            """);
        var error = Messages(diagnostics, Diagnostic.Error).Single();
        StringAssert.StartsWith(error, "Test \"Spins\" failed: it ran more than 1,000,000 actions in one tick (a loop that never waits)");
        Assert.AreEqual(TestStatus.Failed, Only(script).Status);
    }

    [TestMethod("Tests: return ends a test, which passes")]
    public void ReturnEnds()
    {
        var (script, diagnostics) = Build("""
            test "Stops early" {
                assert(true);
                return;
                assert(false);
            }
            """);
        AssertNoProblems(diagnostics);
        Assert.AreEqual(TestStatus.Passed, Only(script).Status);
    }

    [TestMethod("Tests: a failed check ends the test there: what comes after it doesn't run")]
    public void FailedCheckEnds()
    {
        var (script, _) = Build("""
            test "Stops" {
                assert(false, "Stop here");
                LogToInspector("After");
            }
            """);
        var result = Only(script);
        Assert.AreEqual(TestStatus.Failed, result.Status);
        Assert.AreEqual(0, result.Log.Count, "Nothing after the check ran: " + string.Join(" | ", result.Log));
        Assert.IsTrue(script.IsComponent<TestsComponent>(out var tests));
        Assert.AreEqual("false", tests.All.Single().Asserts.Single().Condition, "The test lists its assert");
    }

    [TestMethod("Tests: each test runs in a game of its own")]
    public void Isolated()
    {
        var (script, diagnostics) = Build("""
            globalvar Number score = 1;
            test "Sets it" { score = 5; assert(score == 5); }
            test "Sees the start" { assert(score == 1); }
            """);
        AssertNoProblems(diagnostics);
        Assert.IsTrue(Results(script).All(result => result.Status == TestStatus.Passed));
    }

    // ~ Players ~

    [TestMethod("Tests: rules for each player run only in a test with players, the first of them the host")]
    public void Players()
    {
        const string project = """
            globalvar Number joined;
            playervar Number lives = 3;
            rule: "Joined" Event.OngoingPlayer { joined += 1; }

            """;
        var (script, diagnostics) = Build(project + """
            test "Nobody" { MinWait(); assert(joined == 0); }
            test "Two" for 2 players {
                MinWait();
                assert(joined == 2);
                assert(CountOf(AllPlayers()) == 2);
                assert(NumberOfPlayers(Team.All) == 2);
                assert(HostPlayer() == AllPlayers()[0]);
                assert(AllPlayers()[1].lives == 3);
            }
            """);
        AssertNoProblems(diagnostics);
        var results = Results(script);
        Assert.AreEqual(TestStatus.Passed, results[0].Status, results[0].Message);
        Assert.AreEqual(TestStatus.Passed, results[1].Status, results[1].Message);
    }

    [TestMethod("Tests: a test has 1 to 12 players")]
    public void PlayerCounts()
    {
        foreach (var count in new[] { "0", "13" })
        {
            var (_, diagnostics) = Build($$"""test "Crowd" for {{count}} players { }""");
            Assert.AreEqual(TestWords.BadPlayers(count), Messages(diagnostics, Diagnostic.Error).Single());
        }
        var (_, one) = Build("""test "Alone" for 1 player { assert(CountOf(AllPlayers()) == 1); }""");
        AssertNoProblems(one);
        foreach (var written in new[] { "for", "for 2", "for players" })
        {
            var (_, diagnostics) = Build($$"""test "Crowd" {{written}} { }""");
            Assert.AreEqual("Write 'for 2 players', or nothing for a test with no players", Messages(diagnostics, Diagnostic.Error).First(), written);
        }
    }

    [TestMethod("Tests: a test is a rule for the game, where Event Player can't be used")]
    public void ForTheGame()
    {
        var (_, diagnostics) = Build("""test "Who" { assert(EventPlayer() == null); }""");
        Assert.IsTrue(diagnostics.ContainsErrors(), "Event Player is a player rule's");
    }

    // ~ What the emulator can't do ~

    [TestMethod("Tests: a test whose own actions use what the emulator can't work out is a warning, not an error")]
    public void CouldNotRun()
    {
        var (script, diagnostics) = Build("""
            test "Where" for 1 player { assert(PositionOf(HostPlayer()) != null); }
            """);
        Assert.AreEqual(0, Messages(diagnostics, Diagnostic.Error).Length);
        Assert.AreEqual("Test \"Where\" couldn't run in the emulator: the emulator can't work out Position Of", Messages(diagnostics, Diagnostic.Warning).Single());
        Assert.AreEqual(TestStatus.CouldNotRun, Only(script).Status);
        Assert.AreEqual(0, Only(script).Stopped.Count, "Its own stop is its message, not a note");
    }

    [TestMethod("Tests: actions that act only on the game world are left out and told in the test's notes")]
    public void LeftOut()
    {
        var (script, diagnostics) = Build("""
            globalvar Boolean ready;
            rule: "Setup" {
                SetMatchTime(30);
                DisableInspectorRecording();
                ready = true;
            }
            test "Ready" { assert(ready); }
            """);
        AssertNoProblems(diagnostics);
        var result = Only(script);
        Assert.AreEqual(TestStatus.Passed, result.Status, result.Message);
        CollectionAssert.AreEqual(new[] { "Set Match Time" }, result.LeftOut.ToArray());
    }

    [TestMethod("Tests: an action that changes values the emulator can't run, like a chase, isn't left out: the test can't run")]
    public void MustRun()
    {
        var (script, diagnostics) = Build("""
            globalvar Number spot;
            test "Chases" { ChaseVariableAtRate(spot, 10, 1, RateChaseReevaluation.None); Wait(1); assert(spot >= 1); }
            """);
        Assert.AreEqual("Test \"Chases\" couldn't run in the emulator: the emulator can't run Chase Global Variable At Rate", Messages(diagnostics, Diagnostic.Warning).Single());
        Assert.AreEqual(TestStatus.CouldNotRun, Only(script).Status);
    }

    [TestMethod("Tests: destroying all effects destroys them, and stopping all of a player's damage over time stops none when there is none")]
    public void DestroysAll()
    {
        var (script, diagnostics) = Build("""
            test "Clears" for 1 player {
                CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
                define effect = LastCreatedEntity();
                assert(EntityExists(effect));
                DestroyAllEffects();
                assert(!EntityExists(effect));
                StopAllDamageOverTime(HostPlayer());
            }
            """);
        AssertNoProblems(diagnostics);
        var result = Only(script);
        Assert.AreEqual(TestStatus.Passed, result.Status, result.Message);
        Assert.AreEqual(0, result.LeftOut.Count, string.Join(", ", result.LeftOut));
    }

    [TestMethod("Tests: a project rule the emulator can't run stops on its own, told in the notes, and the test goes on")]
    public void ProjectRuleStops()
    {
        var (script, diagnostics) = Build("""
            globalvar Vector spot;
            globalvar Number counted;
            playervar Vector at;
            rule: "Track" { spot = PositionOf(HostPlayer()); }
            rule: "Spin" { while (true) { counted += 1; } }
            rule: "Each" Event.OngoingPlayer { at = PositionOf(EventPlayer()); }
            rule: "Loaded" if (ServerLoad() > 50) { counted = 0; }
            void Follow() "Follow the host" { spot = PositionOf(HostPlayer()); }
            rule: "Start following" { async Follow(); }
            test "Fine" for 1 player { MinWait(); assert(true); }
            """);
        AssertNoProblems(diagnostics);
        var result = Only(script);
        Assert.AreEqual(TestStatus.Passed, result.Status, result.Message);
        CollectionAssert.AreEquivalent(new[] {
            "Rule \"Track\" stopped in the emulator: the emulator can't work out Position Of.",
            "Rule \"Spin\" stopped in the emulator: it ran more than 1,000,000 actions in one tick (a loop that never waits), or started more than 200 subroutines in one another.",
            "Rule \"Each\" for Player 1 stopped in the emulator: the emulator can't work out Position Of.",
            "Rule \"Loaded\" stopped in the emulator: the emulator can't work out Server Load (in its conditions).",
            "The subroutine Follow stopped in the emulator: the emulator can't work out Position Of."
        }, result.Stopped.ToArray());
    }

    [TestMethod("Tests: a failure in a subroutine a test calls says which")]
    public void InSubroutine()
    {
        var (_, diagnostics) = Build("""
            globalvar Vector spot;
            void Track() "Track the host" { spot = PositionOf(HostPlayer()); }
            test "Tracks" for 1 player { Track(); }
            """);
        Assert.AreEqual("Test \"Tracks\" couldn't run in the emulator: the emulator can't work out Position Of (in the subroutine Track)",
            Messages(diagnostics, Diagnostic.Warning).Single());
    }

    // ~ Not run ~

    [TestMethod("Tests: with errors in the project, tests don't run, and say why")]
    public void NotRunWithErrors()
    {
        var (script, diagnostics) = Build("""
            globalvar Number counted = missing;
            test "Counts" { assert(counted == 0); }
            """);
        Assert.AreEqual(1, Messages(diagnostics, Diagnostic.Error).Length, "Only the project's error");
        var result = Only(script);
        Assert.AreEqual(TestStatus.NotRun, result.Status);
        Assert.AreEqual("the project has errors, and tests run once it has none", result.Message);
    }

    [TestMethod("Tests: a compile that only analyzes doesn't run them")]
    public void NotRunAnalyzing()
    {
        var (script, _) = Build("""test "Never" { assert(false); }""", analyzeOnly: true);
        Assert.AreEqual(TestStatus.NotRun, Only(script).Status);
        Assert.AreEqual("the compile only analyzed the code", Only(script).Message);
    }

    // ~ Writing them ~

    [TestMethod("Tests: assert outside a test is the game's own check (Asserts.cs), not an error")]
    public void AssertInGame()
    {
        var (_, diagnostics) = Build("""rule: "Check" { assert(true); }""");
        AssertNoProblems(diagnostics);
    }

    [TestMethod("Tests: two tests can't have the same name, and a test needs one")]
    public void Names()
    {
        var (_, diagnostics) = Build("""
            test "Same" { }
            test "Same" { }
            test "" { }
            """);
        CollectionAssert.AreEquivalent(new[] { TestWords.Taken("Same"), TestWords.NoName }, Messages(diagnostics, Diagnostic.Error));
    }

    [TestMethod("Tests: test is still a name anywhere else")]
    public void TestStaysAName()
    {
        var (script, diagnostics) = Build("""
            globalvar Number test = 2;
            Number tested(Number test): test + 1;
            rule: "Use" { test = tested(test); }
            test "Named test" {
                # The project's rule ran first, in the same tick.
                assert(test == 3);
                assert(tested(test) == 4);
            }
            """);
        AssertNoProblems(diagnostics);
        Assert.AreEqual(TestStatus.Passed, Only(script).Status);
    }

    [TestMethod("Tests: a test in a namespace sees its names")]
    public void InNamespace()
    {
        var (script, diagnostics) = Build("""
            namespace Shapes
            {
                Number Area(Number side): side * side;
                test "Squares" { assert(Area(3) == 9); }
            }
            """);
        AssertNoProblems(diagnostics);
        Assert.AreEqual(TestStatus.Passed, Only(script).Status);
    }

    // ~ The emulator's values ~

    [TestMethod("Tests: vector math, text, arrays, heroes and colors work out as the workshop says, in the emulator (values the compiler can't fold) and folded")]
    public void EmulatorValues()
    {
        var (script, diagnostics) = Build("""
            globalvar Vector from = Vector(1, 2, 3);
            globalvar Vector to = Vector(4, 6, 3);
            globalvar Number zero = 0;
            globalvar String words = "red,green,blue";
            globalvar Number[] numbers = [3, 1, 2];
            globalvar Hero chosen = Hero.Ana;
            globalvar Color shade = Color.Red;
            test "Values" {
                assert(from + to == Vector(5, 8, 6));
                assert(to - from == Vector(3, 4, 0));
                assert(from * 2 == Vector(2, 4, 6));
                assert(2 * from == Vector(2, 4, 6));
                assert(to / 2 == Vector(2, 3, 1.5));
                assert(DistanceBetween(from, to) == 5);
                assert(Normalize(VectorTowards(from, to)) == Vector(0.6, 0.8, 0));
                assert(DirectionTowards(from, to) == Vector(0.6, 0.8, 0));
                assert(DotProduct(from, to) == 25);
                assert(CrossProduct(Left() + from * zero, Up()) == Vector(0, 0, 1));
                assert(CrossProduct(Left(), Up()) == Vector(0, 0, 1));
                assert(MagnitudeOf(Vector(0, 3, 4 + zero)) == 5);
                assert(MagnitudeOf(Vector(0, 3, 4)) == 5);
                assert(5 / zero == 0, "Division by zero results in zero");
                assert(5 % zero == 0, "Any number modulo zero will result in zero");
                assert(5 / 0 == 0, "Division by zero folded results in zero");
                assert(5 % 0 == 0, "Modulo zero folded results in zero");
                assert(1 % (zero + 1) == 0, "1 % 1 is 0: 1 % x isn't always 1");
                assert(AngleDifference(10 + zero, 350) == -20);
                assert(AngleDifference(350 + zero, 10) == 20);
                assert(AngleDifference(10, 350) == -20);
                assert(AngleDifference(350, 10) == 20);
                assert(SquareRoot(16 + zero) == 4);
                assert(SquareRoot(16) == 4);
                assert(StringContains(words, "green"));
                assert(StringReplace(words, ",", " ") == "red green blue");
                assert(StringSplit(words, ",")[2] == "blue");
                assert(RemoveFromArray(numbers, 1) == [3, 2]);
                assert(CountOf(RandomizedArray(numbers)) == 3);
                assert(chosen == Hero.Ana);
                assert(chosen != Hero.Mercy);
                assert(shade == Color.Red);
                assert(shade != Color.Blue);
            }
            """);
        AssertNoProblems(diagnostics);
        var result = Only(script);
        Assert.AreEqual(TestStatus.Passed, result.Status, result.Message);
    }

    [TestMethod("Tests: Remove From Array of a value the array has twice isn't worked out: whether the workshop removes every copy isn't known")]
    public void RemoveTwice()
    {
        var (script, diagnostics) = Build("""
            globalvar Number[] numbers = [1, 2, 1];
            test "Removes" { assert(CountOf(RemoveFromArray(numbers, 1)) == 1); }
            """);
        StringAssert.Contains(Messages(diagnostics, Diagnostic.Warning).Single(), "whether the workshop removes every copy isn't known");
        Assert.AreEqual(TestStatus.CouldNotRun, Only(script).Status);
    }

    // ~ The editor and VS Code ~

    [TestMethod("Tests: the hover of a test's name tells how it went and its notes, and the code lens above it how it went")]
    public void Hover()
    {
        static (string Label, string Lens) Shown(string code)
        {
            var (script, _) = Build(code);
            var test = script.GetComponent<TestsComponent>().All.Single();
            var lens = script.Importer.ScriptFiles.SelectMany(file => file.GetCodeLensRanges()).OfType<TestCodeLens>().Single();
            return (test.Label().ToString(false), lens.GetCommand().Title);
        }
        var (label, lens) = Shown("""
            globalvar Vector spot;
            rule: "Setup" { SetMatchTime(30); }
            rule: "Track" { spot = PositionOf(HostPlayer()); }
            test "Quick" for 2 players { assert(true); }
            """);
        StringAssert.Contains(label, "test \"Quick\" for 2 players");
        StringAssert.Contains(label, "Passed in 0.02 seconds of game time (1 tick).");
        StringAssert.Contains(label, "Rule \"Track\" stopped in the emulator: the emulator can't work out Position Of.");
        StringAssert.Contains(label, "Left out in the emulator, which has no game world: Set Match Time.");
        Assert.AreEqual("Passed: 0.02 seconds of game time (1 tick)", lens);

        (_, lens) = Shown("""test "Long" { Wait(20); }""");
        Assert.AreEqual("Passed: 20.02 seconds of game time (1,251 ticks)", lens);

        (label, lens) = Shown("""globalvar Number value = 6; test "Fails" { assert(value == 8); }""");
        StringAssert.Contains(label, "Test \"Fails\" failed: value == 8 is false (value is 6). After 0.02 seconds of game time (1 tick).");
        Assert.AreEqual("Failed", lens);

        (label, lens) = Shown("""globalvar Number value = missing; test "Waits" { assert(value == 8); }""");
        StringAssert.Contains(label, "Not run: the project has errors, and tests run once it has none.");
        Assert.AreEqual("Not run: the project has errors, and tests run once it has none", lens);
    }
}
