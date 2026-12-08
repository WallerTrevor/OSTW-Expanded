using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>Sequences: actions that run over time once started (sequence X() { ... }, X.Start(), X.Stop(),
/// X.IsRunning()). Each behavior runs in every order the workshop might start subroutines in.</summary>
[TestClass]
public class SequencesTest
{
    /// <summary>Runs a test in each of the emulator's choices of workshop timing, saying which one failed.</summary>
    static void InEveryTiming(CompileResult compiled, string[] players, Action<TickEmulationResult> test)
    {
        compiled.AssertOk();
        foreach (var options in EmulateOptions.All())
            try
            {
                test(compiled.Emulate(options, players));
            }
            catch (AssertFailedException failure)
            {
                throw new AssertFailedException($"{failure.Message} (with {options})", failure);
            }
    }

    static void InEveryTiming(CompileResult compiled, Action<TickEmulationResult> test) => InEveryTiming(compiled, [], test);

    /// <summary>Three steps, a second apart. 'running' follows Steps.IsRunning(), every tick.</summary>
    const string Steps = """
    globalvar Number go;
    globalvar Number step;
    globalvar Number runs;
    globalvar Boolean running;

    sequence Steps()
    {
        runs += 1;
        step = 1;
        Wait(1);
        step = 2;
        Wait(1);
        step = 3;
    }

    rule: "Watch"
    {
        running = Steps.IsRunning();
        MinWait();
        Loop();
    }

    """;

    /// <summary>Damage every half second, for each player.</summary>
    const string Burn = """
    globalvar Number go;
    playervar Number health;

    playervar sequence Burn(Number damage, Number ticks = 3)
    {
        for (define tick = 0; tick < ticks; tick++)
        {
            health -= damage;
            Wait(0.5);
        }
    }

    """;

    [TestMethod("Sequences: a sequence runs over time, once started")]
    public void RunsOverTime()
    {
        InEveryTiming(Compile(Steps + """
        globalvar Boolean runningAfterStart;
        rule: "Go" if (go == 1)
        {
            Steps.Start();
            runningAfterStart = Steps.IsRunning();
        }
        """), emulation => emulation
            .Tick(3).AssertVariable("step", 0).AssertVariable("running", false)
            .SetVariable("go", 1).Tick().AssertVariable("runningAfterStart", true)
            .RunFor(0.5).AssertVariable("step", 1).AssertVariable("running", true).AssertSubroutineRunning("Steps", true)
            .RunFor(1).AssertVariable("step", 2)
            .RunFor(1).AssertVariable("step", 3)
            .Tick(3).AssertVariable("running", false).AssertSubroutineRunning("Steps", false).AssertVariable("runs", 1)
            .AssertVariable("StepsState", 0));
    }

    [TestMethod("Sequences: Stop ends it")]
    public void StopEndsIt()
    {
        InEveryTiming(Compile(Steps + """
        globalvar Number stop;
        globalvar Boolean runningAfterStop;
        rule: "Go" if (go == 1) { Steps.Start(); }
        rule: "Stop" if (stop == 1)
        {
            Steps.Stop();
            runningAfterStop = Steps.IsRunning();
        }
        """), emulation => emulation
            .SetVariable("go", 1).RunFor(0.5).AssertVariable("step", 1)
            .SetVariable("stop", 1).Tick().AssertVariable("runningAfterStop", false)
            .Tick(3).AssertVariable("running", false).AssertSubroutineRunning("Steps", false)
            .RunFor(3).AssertVariable("step", 1).AssertVariable("runs", 1).AssertVariable("StepsState", 0));
    }

    [TestMethod("Sequences: Start while it runs starts it over")]
    public void StartAgainRestarts()
    {
        InEveryTiming(Compile(Steps + """
        rule: "Go" if (go == 1) { Steps.Start(); }
        """), emulation => emulation
            .SetVariable("go", 1).RunFor(1.2).AssertVariable("step", 2)
            .SetVariable("go", 0).Tick().SetVariable("go", 1).Tick(3)
            .AssertVariable("runs", 2).AssertVariable("step", 1)
            .RunFor(1.5).AssertVariable("step", 2)
            .RunFor(1).AssertVariable("step", 3).AssertVariable("running", false));
    }

    [TestMethod("Sequences: Stop then Start in one go starts it over; Start then Stop stops it")]
    public void StopAndStartTogether()
    {
        InEveryTiming(Compile(Steps + """
        rule: "Go" if (go == 1) { Steps.Start(); }
        rule: "Over" if (go == 2) { Steps.Stop(); Steps.Start(); }
        rule: "Cancel" if (go == 3) { Steps.Start(); Steps.Stop(); }
        """), emulation => emulation
            .SetVariable("go", 1).RunFor(1.2).AssertVariable("step", 2)
            .SetVariable("go", 2).Tick(3).AssertVariable("runs", 2).AssertVariable("step", 1).AssertVariable("running", true)
            .SetVariable("go", 3).Tick(3).AssertVariable("running", false).AssertSubroutineRunning("Steps", false)
            .RunFor(3).AssertVariable("runs", 2).AssertVariable("step", 1));
    }

    [TestMethod("Sequences: each player runs their own, with their own values")]
    public void EachPlayerTheirOwn()
    {
        InEveryTiming(Compile(Burn + """
        rule: "Host" if (go == 1) { Burn.Start(HostPlayer(), 5); }
        rule: "Everyone" if (go == 2) { Burn.Start(AllPlayers(), 2, 2); }
        rule: "Each" Event.OngoingPlayer if (go == 3) { Burn.Start(EventPlayer(), 1, 1); }
        """), [TestUtils.HostName, "b"], emulation => emulation
            .SetVariable("go", 1).RunFor(2)
            .AssertPlayerVariable(TestUtils.HostName, "health", -15).AssertPlayerVariable("b", "health", 0)
            .SetVariable("go", 2).RunFor(2)
            .AssertPlayerVariable(TestUtils.HostName, "health", -19).AssertPlayerVariable("b", "health", -4)
            .SetVariable("go", 3).RunFor(1)
            .AssertPlayerVariable(TestUtils.HostName, "health", -20).AssertPlayerVariable("b", "health", -5));
    }

    [TestMethod("Sequences: stopping it for one player leaves the others running")]
    public void StopOnePlayer()
    {
        InEveryTiming(Compile(Burn + """
        globalvar Number stop;
        rule: "Everyone" if (go == 1) { Burn.Start(AllPlayers(), 1, 10); }
        rule: "Stop host" if (stop == 1) { Burn.Stop(HostPlayer()); }
        """), [TestUtils.HostName, "b"], emulation => emulation
            .SetVariable("go", 1).RunFor(1.25)
            .AssertPlayerVariable(TestUtils.HostName, "health", -3).AssertPlayerVariable("b", "health", -3)
            .SetVariable("stop", 1).RunFor(2)
            .AssertPlayerVariable(TestUtils.HostName, "health", -3).AssertPlayerVariable("b", "health", -7)
            .AssertSubroutineRunning("Burn", false, TestUtils.HostName).AssertSubroutineRunning("Burn", true, "b"));
    }

    [TestMethod("Sequences: a random player gets both the values and the start")]
    public void RandomTargetKept()
    {
        var compiled = Compile(Burn + """
        rule: "Someone" if (go == 1) { Burn.Start(RandomValueInArray(AllPlayers()), 7); }
        """);
        // The player is picked once, then used for the values and the start.
        compiled.AssertText("Global._extendedGlobalCollection[0] = Random Value In Array(All Players(All Teams));")
            .AssertText("Global._extendedGlobalCollection[0].damage = 7;")
            .AssertText("Global._extendedGlobalCollection[0].BurnState = 5;");
        string[] players = ["p1", "p2", "p3", "p4", "p5", "p6"];
        InEveryTiming(compiled, players, emulation =>
        {
            emulation.SetVariable("go", 1).RunFor(2);
            var healths = players.Select(player => emulation.Emulation.GetPlayerVariableValue(player, "health")!.AsNumber()).ToArray();
            Assert.AreEqual(1, healths.Count(health => health == -21), "One player should have burned: " + string.Join(", ", healths));
            Assert.AreEqual(5, healths.Count(health => health == 0), "The others should not have: " + string.Join(", ", healths));
        });
    }

    [TestMethod("Sequences: two sequences with the same parameter names keep their own values")]
    public void OwnParameters()
    {
        InEveryTiming(Compile("""
        globalvar Number first;
        globalvar Number second;
        sequence A(Number amount) { Wait(1); first = amount; }
        sequence B(Number amount) { Wait(1); second = amount; }
        rule: "Go" { A.Start(3); B.Start(4); }
        """), emulation => emulation
            .RunFor(1.5).AssertVariable("first", 3).AssertVariable("second", 4));
    }

    [TestMethod("Sequences: a sequence can start itself again")]
    public void StartsItself()
    {
        InEveryTiming(Compile("""
        globalvar Number pulses;
        sequence Pulse()
        {
            pulses += 1;
            Wait(1);
            if (pulses < 3) Pulse.Start();
        }
        rule: "Go" { Pulse.Start(); }
        """), emulation => emulation
            .RunFor(1.5).AssertVariable("pulses", 2)
            .RunFor(5).AssertVariable("pulses", 3).AssertSubroutineRunning("Pulse", false).AssertVariable("PulseState", 0));
    }

    [TestMethod("Sequences: one sequence can start another")]
    public void StartsAnother()
    {
        InEveryTiming(Compile(Burn + """
        sequence Round()
        {
            Wait(1);
            Burn.Start(AllPlayers(), 1, 1);
        }
        rule: "Go" { Round.Start(); }
        """), [TestUtils.HostName, "b"], emulation => emulation
            .RunFor(0.8).AssertPlayerVariable("b", "health", 0)
            .RunFor(1).AssertPlayerVariable(TestUtils.HostName, "health", -1).AssertPlayerVariable("b", "health", -1));
    }

    [TestMethod("Sequences: return ends it")]
    public void ReturnEndsIt()
    {
        InEveryTiming(Compile("""
        globalvar Number reached;
        globalvar Boolean running;
        sequence Early(Number limit)
        {
            reached = 1;
            Wait(0.5);
            if (limit > 0) return;
            reached = 2;
        }
        rule: "Go" { Early.Start(1); }
        rule: "Watch" { running = Early.IsRunning(); MinWait(); Loop(); }
        """), emulation => emulation
            .RunFor(0.25).AssertVariable("reached", 1).AssertVariable("running", true)
            .RunFor(1).AssertVariable("reached", 1).AssertVariable("running", false).AssertVariable("EarlyState", 0));
    }

    [TestMethod("Sequences: the rule that starts it keeps waiting after its wait gives up")]
    public void LongWait()
    {
        // The rule that takes Start and Stop waits at most 9999 seconds at a time: then it waits again, without
        // restarting a sequence that still runs, or upsetting one that doesn't.
        var compiled = Compile(Steps + """
        globalvar Number beats;
        globalvar Boolean heartRunning;
        sequence Heart()
        {
            beats = 0;
            while (true)
            {
                beats += 1;
                Wait(100);
            }
        }
        rule: "Beat" { Heart.Start(); }
        rule: "Watch heart" { heartRunning = Heart.IsRunning(); MinWait(); Loop(); }
        rule: "Go" if (go == 1) { Steps.Start(); }
        """);
        compiled.AssertText("Loop If(Global.HeartState < 4);");
        compiled.Emulate()
            .RunFor(10001).AssertVariable("beats", 101).AssertVariable("heartRunning", true).AssertVariable("HeartState", 1)
            .AssertVariable("StepsState", 0)
            .SetVariable("go", 1).RunFor(0.5).AssertVariable("step", 1).AssertVariable("running", true);
    }

    [TestMethod("Sequences: a sequence nothing starts compiles to nothing")]
    public void NeverStarted()
    {
        var compiled = Compile("""
        globalvar Boolean running;
        sequence Unused() { Wait(1); }
        rule: "Check" { running = Unused.IsRunning(); Unused.Stop(); }
        """).AssertOk();
        Assert.IsFalse(compiled.Code.Contains("Unused"), "Nothing of Unused should be compiled:\n" + compiled.Code);
        compiled.EmulateTick().AssertVariable("running", false);
    }

    [TestMethod("Sequences: what the workshop gets")]
    public void WorkshopOutput()
    {
        Compile(Burn + """
        rule: "Go" Event.OngoingPlayer { Burn.Start(EventPlayer(), 5); }
        rule: "Check" Event.OngoingPlayer if (Burn.IsRunning(EventPlayer())) { Burn.Stop(EventPlayer()); }
        """).AssertOk()
            .AssertText("rule(\"Sequence: Burn\")")
            .AssertText("rule(\"Sequence: Burn (start and stop)\")")
            .AssertText("Wait Until(Event Player.BurnState >= 4, 9999);")
            .AssertText("Start Rule(Burn, Restart Rule);")
            .AssertText("Event Player.damage = 5;")
            .AssertText("Event Player.ticks = 3;")
            .AssertText("Event Player.BurnState = 5;")
            .AssertText("Event Player.BurnState % 2 == 1;")
            .AssertText("Event Player.BurnState = 4;");
    }

    [TestMethod("Sequences: 'sequence' is still a name elsewhere")]
    public void SequenceAsAName()
    {
        // A type named sequence, for a variable at the top of a file.
        Compile("""
        class sequence { public Number value = 2; }
        globalvar sequence holder;
        globalvar Number total;
        rule: "Type" { holder = new sequence(); total = holder.value; }
        """).AssertOk().EmulateTick().AssertVariable("total", 2);
        // A variable named sequence.
        Compile("""
        globalvar Number total;
        rule: "Variable" { define sequence = 3; total = sequence; }
        """).AssertOk().EmulateTick().AssertVariable("total", 3);
    }

    [TestMethod("Sequences: completion lists its members, and rename finds every use")]
    public void EditorSupport()
    {
        const string code = """
        playervar sequence Burn(Number damage) { }
        rule: "Go" Event.OngoingPlayer
        {
            Burn.Start(EventPlayer(), 1);
            Burn.Stop(EventPlayer());
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int startLine = Array.FindIndex(lines, line => line.Contains("Burn.Start"));

        // After "Burn.": its members.
        var position = new DocPos(startLine, lines[startLine].IndexOf("Start") + 1);
        var labels = file.GetCompletionRanges().Where(range => range.Range.IsInside(position)).OrderBy(range => range.Range)
            .First().GetCompletion(position, true).Select(item => item.Label).ToArray();
        CollectionAssert.IsSubsetOf(new[] { "Start", "Stop", "IsRunning" }, labels, string.Join(", ", labels));

        // From its name: the declaration and both uses.
        var key = file.Elements.KeyFromPosition(new DocPos(0, lines[0].IndexOf("Burn") + 1)).key;
        Assert.IsNotNull(key);
        var linked = script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link => link.Location.range.Start.Line).ToArray();
        CollectionAssert.AreEquivalent(new[] { 0, startLine, startLine + 1 }, linked);
    }

    [TestMethod("Sequences: mistakes")]
    public void Mistakes()
    {
        Compile("""
        playervar sequence Refs(ref Number damage, in Number extra) { }
        playervar sequence UsesAttacker() { SmallMessage(Attacker(), "no"); }
        sequence UsesEventPlayer() { SmallMessage(EventPlayer(), "no"); }
        sequence Twice() { }
        sequence Twice() { }
        globalvar Number Taken;
        sequence Taken() { }
        class Holder { sequence Inside() { } }
        playervar sequence Burn(Number damage) { }
        rule: "Condition" Event.OngoingPlayer if (Burn.Start(EventPlayer(), 1)) { }
        rule: "Missing" { Burn.Start(); }
        """)
        .AssertSearchError("'ref' attribute not valid here.")
        .AssertSearchError("'in' attribute not valid here.")
        .AssertSearchError("A restricted value of type 'Attacker' cannot be called in this rule.")
        .AssertSearchError("A restricted value of type 'Event Player' cannot be called in this rule.")
        .AssertSearchError("The definition 'Twice' already exists in the current scope")
        .AssertSearchError("The definition 'Taken' already exists in the current scope")
        .AssertSearchError("Sequences go at the top of a file, outside classes and structs")
        .AssertSearchError("The function 'Start' cannot be used in a condition because it generates actions.")
        .AssertSearchError("The player parameter is missing in the method 'Start'.");
    }
}
