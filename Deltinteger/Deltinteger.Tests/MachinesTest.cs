using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>State machines (machine X { state A { ... } exit { ... } ... }, X.Start(), X.GoTo(X.A), X.Stop(),
/// X.Current(), X.IsRunning()). Each behavior runs in every order the workshop might start subroutines in.</summary>
[TestClass]
public class MachinesTest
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

    /// <summary>A traffic light: red for 2 seconds, green for 2, yellow for 1, round again. 'light' is the color the
    /// states set (1 red, 2 green, 3 yellow), 'leftRed' counts Red's exit actions, and 'running' follows
    /// Light.IsRunning(), every tick.</summary>
    const string Traffic = """
    globalvar Number go;
    globalvar Number reds;
    globalvar Number greens;
    globalvar Number leftRed;
    globalvar Number light;
    globalvar Boolean running;

    machine Light
    {
        state Red
        {
            reds += 1;
            light = 1;
            Wait(2);
            GoTo(Green);
        }
        exit
        {
            leftRed += 1;
        }

        state Green
        {
            greens += 1;
            light = 2;
            Wait(2);
            GoTo(Yellow);
        }

        state Yellow
        {
            light = 3;
            Wait(1);
            GoTo(Red);
        }
    }

    rule: "Watch"
    {
        running = Light.IsRunning();
        MinWait();
        Loop();
    }

    rule: "Go" if (go == 1) { Light.Start(); }

    """;

    /// <summary>A mood for each player: Calm, or Angry, which costs 1 health every half second. Leaving Angry sets
    /// mode to 0 before the next state sets its own.</summary>
    const string Mood = """
    globalvar Number go;
    playervar Number health;
    playervar Number mode;
    playervar Number calms;

    playervar machine Mood
    {
        state Calm
        {
            calms += 1;
            mode = 1;
        }

        state Angry
        {
            mode = 2;
            while (true)
            {
                health -= 1;
                Wait(0.5);
            }
        }
        exit
        {
            mode = 0;
        }
    }

    rule: "Start everyone" Event.OngoingPlayer { Mood.Start(EventPlayer()); }

    """;

    [TestMethod("Machines: it runs one state at a time, and GoTo inside a state moves on")]
    public void RunsStatesInTurn()
    {
        InEveryTiming(Compile(Traffic + """
        globalvar Boolean runningAfterStart;
        rule: "Check" if (go == 1) { runningAfterStart = Light.IsRunning(); }
        """), emulation => emulation
            .Tick(3).AssertVariable("light", 0).AssertVariable("running", false).AssertSubroutineRunning("Light", false)
            .SetVariable("go", 1).Tick().AssertVariable("runningAfterStart", true)
            .RunFor(0.5).AssertVariable("light", 1).AssertVariable("reds", 1).AssertVariable("running", true)
            .AssertSubroutineRunning("Light", true)
            .RunFor(2).AssertVariable("light", 2).AssertVariable("greens", 1).AssertVariable("leftRed", 1)
            .RunFor(2).AssertVariable("light", 3)
            .RunFor(1).AssertVariable("light", 1).AssertVariable("reds", 2).AssertVariable("leftRed", 1)
            .AssertVariable("LightState", 1).AssertVariable("LightEntered", 1));
    }

    [TestMethod("Machines: GoTo from another rule stops the state, runs its exit actions and starts the new one")]
    public void GoToFromOutside()
    {
        InEveryTiming(Compile(Traffic + """
        rule: "Skip" if (go == 2) { Light.GoTo(Light.Yellow); }
        """), emulation => emulation
            .SetVariable("go", 1).RunFor(0.5).AssertVariable("light", 1)
            .SetVariable("go", 2).Tick(3).AssertVariable("light", 3).AssertVariable("leftRed", 1)
            // Red's wait was cut short: it never went on to Green. Yellow did go on to Red.
            .RunFor(1.2).AssertVariable("light", 1).AssertVariable("reds", 2).AssertVariable("greens", 0));
    }

    [TestMethod("Machines: GoTo the state it is in changes nothing")]
    public void GoToSameStateFromOutside()
    {
        InEveryTiming(Compile(Traffic + """
        rule: "Again" if (go == 2) { Light.GoTo(Light.Red); }
        """), emulation => emulation
            .SetVariable("go", 1).RunFor(1).AssertVariable("reds", 1)
            .SetVariable("go", 2).Tick(3).AssertVariable("reds", 1).AssertVariable("leftRed", 0)
            // Red kept its time: it still turns green 2 seconds after it started, not 2 after the GoTo.
            .RunFor(1.2).AssertVariable("light", 2).AssertVariable("greens", 1).AssertVariable("leftRed", 1));
    }

    [TestMethod("Machines: GoTo inside a state to that same state starts it over")]
    public void GoToSameStateInside()
    {
        InEveryTiming(Compile("""
        globalvar Number counts;
        globalvar Number exits;
        machine Counter
        {
            state Count
            {
                counts += 1;
                Wait(0.5);
                if (counts < 3) GoTo(Count);
            }
            exit { exits += 1; }
        }
        rule: "Go" { Counter.Start(); }
        """), emulation => emulation
            .RunFor(2).AssertVariable("counts", 3).AssertVariable("exits", 2)
            .AssertVariable("CounterState", 1).AssertSubroutineRunning("Counter", false));
    }

    [TestMethod("Machines: GoTo or Stop inside a state ends its actions there")]
    public void GoToEndsActions()
    {
        InEveryTiming(Compile("""
        globalvar Number after;
        globalvar Number arrived;
        machine Hop
        {
            state First
            {
                GoTo(Second);
                after += 1;
            }
            state Second
            {
                arrived = 1;
                Stop();
                after += 10;
            }
        }
        rule: "Go" { Hop.Start(); }
        """), emulation => emulation
            .RunFor(0.5).AssertVariable("arrived", 1).AssertVariable("after", 0).AssertVariable("HopState", 0)
            .AssertSubroutineRunning("Hop", false));
    }

    [TestMethod("Machines: GoTo starts it, in that state, if it isn't running")]
    public void GoToStarts()
    {
        InEveryTiming(Compile(Traffic + """
        rule: "Green" if (go == 2) { Light.GoTo(Light.Green); }
        """), emulation => emulation
            .SetVariable("go", 2).Tick(3).AssertVariable("light", 2).AssertVariable("greens", 1).AssertVariable("reds", 0)
            .AssertVariable("running", true).AssertVariable("leftRed", 0));
    }

    [TestMethod("Machines: Start starts over, from the first state")]
    public void StartStartsOver()
    {
        InEveryTiming(Compile(Traffic + """
        rule: "Again" if (go == 2) { Light.Start(); }
        """), emulation => emulation
            .SetVariable("go", 1).RunFor(2.5).AssertVariable("light", 2)
            .SetVariable("go", 2).Tick(3).AssertVariable("light", 1).AssertVariable("reds", 2).AssertVariable("leftRed", 1)
            // Started over while in Red: Red is left (its exit actions run) and starts again.
            .SetVariable("go", 0).Tick().SetVariable("go", 2).Tick(3).AssertVariable("reds", 3).AssertVariable("leftRed", 2)
            .RunFor(1.5).AssertVariable("light", 1)
            .RunFor(1).AssertVariable("light", 2));
    }

    [TestMethod("Machines: Stop stops it and runs the exit actions")]
    public void StopStops()
    {
        InEveryTiming(Compile(Traffic + """
        globalvar Number stop;
        globalvar Boolean runningAfterStop;
        rule: "Stop" if (stop == 1)
        {
            Light.Stop();
            runningAfterStop = Light.IsRunning();
        }
        """), emulation => emulation
            .SetVariable("go", 1).RunFor(0.5).AssertVariable("light", 1)
            .SetVariable("stop", 1).Tick().AssertVariable("runningAfterStop", false)
            .Tick(3).AssertVariable("running", false).AssertVariable("leftRed", 1).AssertSubroutineRunning("Light", false)
            .RunFor(5).AssertVariable("light", 1).AssertVariable("greens", 0).AssertVariable("reds", 1)
            // Stopping it again changes nothing: no exit actions.
            .SetVariable("stop", 0).Tick().SetVariable("stop", 1).Tick(3).AssertVariable("leftRed", 1)
            .AssertVariable("LightState", 0).AssertVariable("LightEntered", 0));
    }

    [TestMethod("Machines: Stop then Start in one go starts over; Start then Stop stops it")]
    public void StopAndStartTogether()
    {
        InEveryTiming(Compile(Traffic + """
        rule: "Over" if (go == 2) { Light.Stop(); Light.Start(); }
        rule: "Cancel" if (go == 3) { Light.Start(); Light.Stop(); }
        rule: "Over to Red" if (go == 4) { Light.Start(); Light.GoTo(Light.Red); }
        """), emulation => emulation
            .SetVariable("go", 1).RunFor(0.5)
            .SetVariable("go", 2).Tick(3).AssertVariable("reds", 2).AssertVariable("leftRed", 1).AssertVariable("running", true)
            .SetVariable("go", 3).Tick(3).AssertVariable("running", false).AssertVariable("leftRed", 2)
            .AssertSubroutineRunning("Light", false)
            .RunFor(3).AssertVariable("reds", 2).AssertVariable("greens", 0)
            // Start, then GoTo the state it starts in: it still starts over.
            .SetVariable("go", 1).Tick(3).AssertVariable("reds", 3)
            .SetVariable("go", 4).Tick(3).AssertVariable("reds", 4).AssertVariable("leftRed", 3));
    }

    [TestMethod("Machines: Current is the state it is in, and states can be kept in variables")]
    public void CurrentAndSavedStates()
    {
        InEveryTiming(Compile(Traffic + """
        globalvar Light now;
        globalvar Light saved;
        globalvar Boolean isGreen;
        rule: "Read" { now = Light.Current(); isGreen = Light.Current() == Light.Green; MinWait(); Loop(); }
        rule: "Save" if (go == 2) { saved = Light.Current(); Light.GoTo(Light.Yellow); }
        rule: "Restore" if (go == 3) { Light.GoTo(saved); }
        """), emulation => emulation
            .Tick(2).AssertVariable("now", 0).AssertVariable("isGreen", false)
            .SetVariable("go", 1).RunFor(0.5).AssertVariable("now", 1)
            .RunFor(2).AssertVariable("now", 2).AssertVariable("isGreen", true)
            .SetVariable("go", 2).Tick(3).AssertVariable("saved", 2).AssertVariable("now", 3).AssertVariable("light", 3)
            .SetVariable("go", 3).Tick(3).AssertVariable("now", 2).AssertVariable("light", 2).AssertVariable("greens", 2));
    }

    [TestMethod("Machines: each player has their own, in their own state")]
    public void EachPlayerTheirOwn()
    {
        InEveryTiming(Compile(Mood + """
        rule: "Anger host" if (go == 1) { Mood.GoTo(HostPlayer(), Mood.Angry); }
        rule: "Calm everyone" if (go == 2) { Mood.GoTo(AllPlayers(), Mood.Calm); }
        """), [TestUtils.HostName, "b"], emulation => emulation
            .Tick(3).AssertPlayerVariable(TestUtils.HostName, "mode", 1).AssertPlayerVariable("b", "mode", 1)
            .SetVariable("go", 1).RunFor(1.1)
            .AssertPlayerVariable(TestUtils.HostName, "mode", 2).AssertPlayerVariable(TestUtils.HostName, "health", -3)
            .AssertPlayerVariable("b", "mode", 1).AssertPlayerVariable("b", "health", 0)
            // The host leaves Angry (its exit actions run, then Calm's); b is in Calm already, so nothing changes.
            .SetVariable("go", 2).Tick(3)
            .AssertPlayerVariable(TestUtils.HostName, "mode", 1).AssertPlayerVariable(TestUtils.HostName, "calms", 2)
            .AssertPlayerVariable("b", "calms", 1)
            .RunFor(1).AssertPlayerVariable(TestUtils.HostName, "health", -3)
            .AssertSubroutineRunning("Mood", false, TestUtils.HostName));
    }

    [TestMethod("Machines: stopping it for one player leaves the others")]
    public void StopOnePlayer()
    {
        InEveryTiming(Compile(Mood + """
        globalvar Number stop;
        rule: "Anger everyone" if (go == 1) { Mood.GoTo(AllPlayers(), Mood.Angry); }
        rule: "Stop host" if (stop == 1) { Mood.Stop(HostPlayer()); }
        """), [TestUtils.HostName, "b"], emulation => emulation
            .SetVariable("go", 1).RunFor(1.25)
            .AssertPlayerVariable(TestUtils.HostName, "health", -3).AssertPlayerVariable("b", "health", -3)
            .SetVariable("stop", 1).RunFor(2)
            .AssertPlayerVariable(TestUtils.HostName, "health", -3).AssertPlayerVariable("b", "health", -7)
            .AssertPlayerVariable(TestUtils.HostName, "mode", 0).AssertPlayerVariable("b", "mode", 2)
            .AssertSubroutineRunning("Mood", false, TestUtils.HostName).AssertSubroutineRunning("Mood", true, "b"));
    }

    [TestMethod("Machines: a random player is picked once, for both variables")]
    public void RandomTargetKept()
    {
        var compiled = Compile(Mood + """
        rule: "Someone" if (go == 1) { Mood.GoTo(RandomValueInArray(AllPlayers()), Mood.Angry); }
        """);
        compiled.AssertText("Global._extendedGlobalCollection[0] = Random Value In Array(All Players(All Teams));")
            .AssertText("Global._extendedGlobalCollection[0].MoodState = 2;");
        string[] players = ["p1", "p2", "p3", "p4", "p5", "p6"];
        InEveryTiming(compiled, players, emulation =>
        {
            emulation.SetVariable("go", 1).RunFor(0.75);
            var modes = players.Select(player => emulation.Emulation.GetPlayerVariableValue(player, "mode")!.AsNumber()).ToArray();
            Assert.AreEqual(1, modes.Count(mode => mode == 2), "One player should be angry: " + string.Join(", ", modes));
            Assert.AreEqual(5, modes.Count(mode => mode == 1), "The others should be calm: " + string.Join(", ", modes));
        });
    }

    [TestMethod("Machines: exit actions run once, even when another change comes while they wait")]
    public void ExitWithWait()
    {
        InEveryTiming(Compile("""
        globalvar Number go;
        globalvar Number exits;
        globalvar Number exitsDone;
        globalvar Number arrived;
        machine Door
        {
            state Open { }
            exit
            {
                exits += 1;
                Wait(1);
                exitsDone += 1;
            }
            state Closed { arrived = 1; }
            state Locked { arrived = 2; }
        }
        rule: "Go" { Door.Start(); }
        rule: "Close" if (go == 1) { Door.GoTo(Door.Closed); }
        rule: "Lock" if (go == 2) { Door.GoTo(Door.Locked); }
        """), emulation => emulation
            .Tick(3).SetVariable("go", 1).Tick(3).AssertVariable("exits", 1).AssertVariable("arrived", 0)
            .RunFor(0.3).SetVariable("go", 2).Tick(3)
            // The second change cut the exit short; it didn't run again, and Closed was skipped.
            .AssertVariable("arrived", 2).AssertVariable("exits", 1)
            .RunFor(2).AssertVariable("exits", 1).AssertVariable("exitsDone", 0).AssertVariable("arrived", 2)
            .AssertVariable("DoorState", 3).AssertVariable("DoorEntered", 3));
    }

    [TestMethod("Machines: return ends a state's actions, and the machine stays in that state")]
    public void ReturnStays()
    {
        InEveryTiming(Compile("""
        globalvar Number reached;
        globalvar Boolean running;
        globalvar Boolean inFirst;
        machine Once
        {
            state First
            {
                reached = 1;
                Wait(0.5);
                if (reached == 1) return;
                reached = 2;
            }
            state Second { reached = 3; }
        }
        rule: "Go" { Once.Start(); }
        rule: "Watch" { running = Once.IsRunning(); inFirst = Once.Current() == Once.First; MinWait(); Loop(); }
        """), emulation => emulation
            .RunFor(1).AssertVariable("reached", 1).AssertVariable("running", true).AssertVariable("inFirst", true)
            .AssertSubroutineRunning("Once", false).AssertVariable("OnceState", 1));
    }

    [TestMethod("Machines: machines and sequences can change one another")]
    public void ChangeAnother()
    {
        InEveryTiming(Compile(Traffic + """
        globalvar Number pinged;
        machine Echo
        {
            state Quiet { }
            state Loud { pinged += 1; Light.GoTo(Light.Yellow); }
        }
        sequence Later() { Wait(1); Echo.GoTo(Echo.Loud); }
        rule: "Begin" { Light.Start(); Echo.Start(); Later.Start(); }
        """), emulation => emulation
            .RunFor(0.5).AssertVariable("light", 1).AssertVariable("pinged", 0)
            .RunFor(1).AssertVariable("pinged", 1).AssertVariable("light", 3).AssertVariable("leftRed", 1));
    }

    [TestMethod("Machines: the rule that changes the state keeps waiting after its wait gives up")]
    public void LongWait()
    {
        // The rule waits at most 9999 seconds at a time: then it waits again, without restarting a state that is
        // still running.
        var compiled = Compile("""
        globalvar Number go;
        globalvar Number beats;
        globalvar Number calm;
        machine Heart
        {
            state Beating
            {
                while (true)
                {
                    beats += 1;
                    Wait(100);
                }
            }
            state Resting { calm = 1; }
        }
        rule: "Beat" { Heart.Start(); }
        rule: "Rest" if (go == 1) { Heart.GoTo(Heart.Resting); }
        """);
        compiled.AssertText("Loop If(Global.HeartPending <= 0);");
        compiled.Emulate()
            .RunFor(10001).AssertVariable("beats", 101).AssertVariable("HeartState", 1).AssertVariable("HeartEntered", 1)
            .SetVariable("go", 1).RunFor(0.5).AssertVariable("calm", 1).AssertVariable("beats", 101);
    }

    [TestMethod("Machines: a machine nothing starts compiles to nothing")]
    public void NeverStarted()
    {
        var compiled = Compile("""
        globalvar Boolean running;
        globalvar Number now;
        machine Unused { state Waiting { Wait(1); } }
        rule: "Check" { running = Unused.IsRunning(); Unused.Stop(); now = Unused.Current() == Unused.Waiting ? 1 : 2; }
        """).AssertOk();
        Assert.IsFalse(compiled.Code.Contains("Unused"), "Nothing of Unused should be compiled:\n" + compiled.Code);
        compiled.EmulateTick().AssertVariable("running", false).AssertVariable("now", 2);
    }

    [TestMethod("Machines: what the workshop gets")]
    public void WorkshopOutput()
    {
        Compile(Mood + """
        rule: "Anger" Event.OngoingPlayer { Mood.GoTo(EventPlayer(), Mood.Angry); }
        rule: "Check" Event.OngoingPlayer if (Mood.IsRunning(EventPlayer())) { Mood.Stop(EventPlayer()); }
        """).AssertOk()
            .AssertText("rule(\"Machine: Mood\")")
            .AssertText("rule(\"Machine: Mood (state changes)\")")
            .AssertText("Wait Until(Event Player.MoodPending > 0, 9999);")
            .AssertText("Loop If(Event Player.MoodPending <= 0);")
            .AssertText("Event Player.MoodPending *= -1;")
            .AssertText("Skip If(Event Player.MoodPending == -1 && Event Player.MoodState == Event Player.MoodEntered, 1);")
            .AssertText("Start Rule(Mood, Restart Rule);")
            // The subroutine: leave Angry (its exit actions), then enter the state.
            .AssertText("If(Event Player.MoodEntered == 2);")
            .AssertText("Event Player.MoodEntered = Event Player.MoodState;")
            .AssertText("If(Event Player.MoodState == 1);")
            .AssertText("Else If(Event Player.MoodState == 2);")
            // Start, GoTo, Stop and IsRunning.
            .AssertText("Event Player.MoodState = 1;")
            .AssertText("Event Player.MoodPending = 2;")
            .AssertText("Event Player.MoodState = 2;")
            .AssertText("Modify Player Variable(Event Player, MoodPending, Max, 1);")
            .AssertText("Event Player.MoodState != 0;")
            .AssertText("Event Player.MoodState = 0;");
    }

    [TestMethod("Machines: 'machine', 'state' and 'exit' are still names elsewhere")]
    public void WordsAsNames()
    {
        // A type named machine, for a variable at the top of a file, and variables named state and exit.
        Compile("""
        class machine { public Number value = 2; }
        globalvar machine holder;
        globalvar Number state;
        globalvar Number exit;
        globalvar Number total;
        rule: "Names" { holder = new machine(); state = 3; exit = 4; total = holder.value + state + exit; }
        """).AssertOk().EmulateTick().AssertVariable("total", 9);
        // Locals named machine, state and exit, also inside a machine's state.
        Compile("""
        globalvar Number total;
        machine Inside { state Only { define state = 5; define exit = 6; total += state + exit; } }
        rule: "Locals" { define machine = 3; total = machine; Inside.Start(); }
        """).AssertOk().Emulate().Tick(3).AssertVariable("total", 14);
    }

    [TestMethod("Machines: completion lists its states and members, and rename finds every use")]
    public void EditorSupport()
    {
        const string code = """
        playervar machine Brain
        {
            state Idle { GoTo(Chase); }
            state Chase { }
        }
        rule: "Go" Event.OngoingPlayer
        {
            Brain.GoTo(EventPlayer(), Brain.Chase);
            Brain.Stop(EventPlayer());
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int goLine = Array.FindIndex(lines, line => line.Contains("Brain.GoTo"));
        string[] CompletionAt(int line, int character) => file.GetCompletionRanges()
            .Where(range => range.Range.IsInside(new DocPos(line, character))).OrderBy(range => range.Range)
            .First().GetCompletion(new DocPos(line, character), true).Select(item => item.Label).ToArray();

        // After "Brain.": its states and members.
        var labels = CompletionAt(goLine, lines[goLine].IndexOf("GoTo") + 1);
        CollectionAssert.IsSubsetOf(new[] { "Start", "GoTo", "Stop", "Current", "IsRunning", "Idle", "Chase" }, labels, string.Join(", ", labels));

        // Inside a state: the states, GoTo and Stop, without "Brain.".
        labels = CompletionAt(2, lines[2].IndexOf("Chase") + 1);
        CollectionAssert.IsSubsetOf(new[] { "GoTo", "Stop", "Idle", "Chase" }, labels, string.Join(", ", labels));

        int[] LinkedLines(int line, string name)
        {
            var key = file.Elements.KeyFromPosition(new DocPos(line, lines[line].IndexOf(name) + 1)).key;
            Assert.IsNotNull(key, name);
            return script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link => link.Location.range.Start.Line).ToArray();
        }

        // From the machine's name: the declaration and the three uses.
        CollectionAssert.AreEquivalent(new[] { 0, goLine, goLine, goLine + 1 }, LinkedLines(0, "Brain"));
        // From a state: the declaration, Chase inside the machine and Brain.Chase outside it.
        CollectionAssert.AreEquivalent(new[] { 3, 2, goLine }, LinkedLines(3, "Chase"));
    }

    [TestMethod("Machines: mistakes")]
    public void Mistakes()
    {
        Compile("""
        machine Empty { }
        machine Twice { state A { } state A { } }
        machine Members { state GoTo { } }
        globalvar Number Taken;
        machine Taken { state A { } }
        class Holder { machine Inside { state A { } } }
        playervar machine UsesAttacker { state A { SmallMessage(Attacker(), "no"); } }
        machine UsesEventPlayer { state A { SmallMessage(EventPlayer(), "no"); } }
        machine Leaving { state A { } exit { GoTo(B); } state B { } }
        machine Stray { exit { } state A { } }
        playervar machine Brain { state Idle { } state Chase { } }
        globalvar Brain kept = 1;
        rule: "Condition" Event.OngoingPlayer if (Brain.GoTo(EventPlayer(), Brain.Chase)) { }
        rule: "Missing" { Brain.Start(); }
        rule: "Number" Event.OngoingPlayer { Brain.GoTo(EventPlayer(), 2); }
        rule: "Other" Event.OngoingPlayer { Brain.GoTo(EventPlayer(), Leaving.A); }
        rule: "Set" { Brain.Idle = Brain.Chase; }
        """)
        .AssertSearchError("Empty needs a state")
        .AssertSearchError("Twice already has a state named A")
        .AssertSearchError("A state can't be named GoTo: Members.GoTo is one of the machine's own")
        .AssertSearchError("The definition 'Taken' already exists in the current scope")
        .AssertSearchError("Machines go at the top of a file, outside classes and structs")
        .AssertSearchError("A restricted value of type 'Attacker' cannot be called in this rule.")
        .AssertSearchError("A restricted value of type 'Event Player' cannot be called in this rule.")
        .AssertSearchError("Exit actions can't change the state: they run while Leaving leaves it")
        .AssertSearchError("An exit goes right after the state it belongs to")
        .AssertSearchError("The function 'GoTo' cannot be used in a condition because it generates actions.")
        .AssertSearchError("The player parameter is missing in the method 'Start'.")
        .AssertSearchError("Cannot convert type 'Number' to 'Brain'")
        .AssertSearchError("Cannot convert type 'Leaving' to 'Brain'")
        .AssertSearchError("The variable 'Idle' cannot be set")
        .AssertSearchError("Expected a value of type 'Brain'");
    }
}
