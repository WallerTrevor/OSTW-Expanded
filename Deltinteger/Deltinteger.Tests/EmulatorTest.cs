using Deltin.Deltinteger.Emulator;

namespace Deltinteger.Tests;

/// <summary>The emulator over many ticks: waits, loops, rules for each player, conditions and Start Rule.</summary>
[TestClass]
public class EmulatorTest
{
    [TestMethod("Emulator: Wait lasts its time")]
    public void WaitLastsItsTime()
    {
        Compile("""
        globalvar Number step;
        rule: "Steps" {
            step = 1;
            Wait(1);
            step = 2;
        }
        """).Emulate()
            .Tick().AssertVariable("step", 1)
            .RunFor(0.9).AssertVariable("step", 1)
            .RunFor(0.2).AssertVariable("step", 2);
    }

    [TestMethod("Emulator: Wait Until waits for its condition, or its timeout")]
    public void WaitUntil()
    {
        Compile("""
        globalvar Number go;
        globalvar Number step;
        rule: "Steps" {
            WaitUntil(go == 1, 9999);
            step = 1;
            WaitUntil(go == 2, 1);
            step = 2;
        }
        """).Emulate()
            .RunFor(1).AssertVariable("step", 0)
            .SetVariable("go", 1).Tick(2).AssertVariable("step", 1)
            .RunFor(1.1).AssertVariable("step", 2);
    }

    [TestMethod("Emulator: Loop runs the actions again")]
    public void Loop()
    {
        Compile("""
        globalvar Number count;
        rule: "Count" {
            count += 1;
            Wait(1);
            LoopIf(count < 3);
        }
        """).Emulate()
            .RunFor(10).AssertVariable("count", 3);
    }

    [TestMethod("Emulator: a branch that doesn't run passes over the blocks inside it")]
    public void SkippedBranchWithBlocks()
    {
        // A false If moves on to its Else If, Else or End: not to one belonging to a loop or If inside it.
        Compile("""
        globalvar Number first;
        globalvar Number second;
        globalvar Number third;
        rule: "Branches" {
            if (first == 1)
            {
                while (true) { second = 9; Wait(1); }
            }
            else if (first == 0)
            {
                first = 2;
            }
            if (second == 1)
            {
                if (third == 0) { third = 9; } else { third = 8; }
                for (define i = 0; i < 2; i++) { third = 7; }
            }
            else
            {
                second = 3;
            }
            third += 1;
        }
        """).AssertOk().Emulate().Tick()
            .AssertVariable("first", 2).AssertVariable("second", 3).AssertVariable("third", 1);
    }

    [TestMethod("Emulator: a loop that never waits is caught")]
    public void LoopWithoutWait()
    {
        var emulation = Compile("""
        globalvar Number count;
        rule: "Forever" {
            count += 1;
            Loop();
        }
        """).Emulate();
        Assert.AreEqual(RuleTickResult.TooManyActions, emulation.Emulation.TickOne());
    }

    [TestMethod("Emulator: an Each Player rule runs for each player, with Event Player")]
    public void EachPlayer()
    {
        Compile("""
        playervar Number joined;
        globalvar Number count;
        rule: "Join" Event.OngoingPlayer {
            joined = 1;
            count += 1;
        }
        """).Emulate(players: ["a", "b"])
            .Tick()
            .AssertPlayerVariable("a", "joined", 1).AssertPlayerVariable("b", "joined", 1).AssertVariable("count", 2)
            .AddPlayer("c").Tick()
            .AssertPlayerVariable("c", "joined", 1).AssertVariable("count", 3);
    }

    [TestMethod("Emulator: a rule starts when its conditions become true")]
    public void ConditionsBecomeTrue()
    {
        Compile("""
        globalvar Number on;
        globalvar Number starts;
        rule: "On" if (on == 1) {
            starts += 1;
        }
        """).Emulate()
            .Tick().AssertVariable("starts", 0)
            .SetVariable("on", 1).Tick(3).AssertVariable("starts", 1)
            .SetVariable("on", 0).Tick()
            .SetVariable("on", 1).Tick().AssertVariable("starts", 2);
    }

    [TestMethod("Emulator: setting a player variable for an array of players sets each")]
    public void ArrayTarget()
    {
        Compile("""
        playervar Number score;
        rule: "Everyone" {
            AllPlayers().score = 5;
            AllPlayers().score += 2;
        }
        """).Emulate(players: ["a", "b"])
            .Tick()
            .AssertPlayerVariable("a", "score", 7).AssertPlayerVariable("b", "score", 7);
    }

    [TestMethod("Emulator: Start Rule runs a subroutine on its own, for the Event Player")]
    public void StartRule()
    {
        var compiled = Compile("""
        playervar Number progress;
        globalvar Number go;
        globalvar Number again;

        void Slow() "Slow" {
            progress = 1;
            Wait(1);
            progress = 2;
        }

        rule: "Go" Event.OngoingPlayer if (go == 1) {
            async Slow();
        }

        rule: "Again" Event.OngoingPlayer if (again == 1) {
            async! Slow();
        }
        """);
        foreach (var options in EmulateOptions.All())
        {
            var message = $" ({options})";
            // Started, it runs alongside the rule that started it.
            var emulation = compiled.Emulate(options, "a", "b")
                .SetVariable("go", 1).Tick(3)
                .AssertPlayerVariable("a", "progress", 1).AssertPlayerVariable("b", "progress", 1)
                .AssertSubroutineRunning("Slow", true, "a");

            // Restarted: progress goes back to 1 and takes another second. 'async!' (Do Nothing) leaves it running.
            emulation.RunFor(0.5).SetVariable("go", 0).Tick().SetVariable("go", 1).Tick(3)
                .SetVariable("again", 1).Tick()
                .RunFor(0.7).AssertPlayerVariable("a", "progress", 1)
                .RunFor(0.5).AssertPlayerVariable("a", "progress", 2)
                .AssertSubroutineRunning("Slow", false, "a");
        }
    }
}
