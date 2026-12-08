using System.Text.RegularExpressions;
using Deltin.Deltinteger.Emulator;

namespace Deltinteger.Tests;

/// <summary>
/// The OSTW library's timers (Modules/OSTW library/time/timers.ostw): Cooldown, Timer and Stopwatch are structs of one
/// time each, compared with Total Time Elapsed. The emulator's ticks are 0.016 seconds, and Total Time Elapsed is 0 on
/// the first, so a Wait(1) started on the first tick ends on tick 63, at 1.008 seconds.
/// </summary>
[TestClass]
public class TimersTest
{
    const string Import = """import "!OSTW library/time/timers.ostw";""" + "\n";

    /// <summary>The names in the compiled code's variables block.</summary>
    static string[] VariableNames(string code)
    {
        var block = Regex.Match(code, @"variables\s*\{(.*?)\}", RegexOptions.Singleline).Groups[1].Value;
        return Regex.Matches(block, @"^\s*\d+:\s*(\w+)", RegexOptions.Multiline).Select(match => match.Groups[1].Value).ToArray();
    }

    [TestMethod("Timers: a cooldown")]
    public void CooldownOperations()
    {
        Compile(Import + """
        globalvar Cooldown dash;

        rule: "Cooldown" {
            define readyAtStart = dash.IsReady;
            define coolingAtStart = dash.IsCoolingDown;
            define remainingAtStart = dash.Remaining;
            dash.Start(2);
            define readyAfterStart = dash.IsReady;
            define coolingAfterStart = dash.IsCoolingDown;
            define remainingAfterStart = dash.Remaining;
            define chargeAfterStart = dash.Charge(2);
            define chargeWhenLonger = dash.Charge(1);
            Wait(1);
            define remainingAfterOne = dash.Remaining;
            define chargeAfterOne = dash.Charge(2);
            Wait(1.5);
            define readyAfterWait = dash.IsReady;
            define remainingWhenReady = dash.Remaining;
            define chargeWhenReady = dash.Charge(2);
            dash.Add(3);
            define remainingAfterAdd = dash.Remaining;
            dash.Add(-1);
            define remainingAfterTakeAway = dash.Remaining;
            dash.Add(-5);
            define readyAfterTakingAll = dash.IsReady;
            define remainingAfterTakingAll = dash.Remaining;
            dash.Start(5);
            dash.Reset();
            define readyAfterReset = dash.IsReady;
            define remainingAfterReset = dash.Remaining;
        }
        """).AssertOk().Emulate().RunFor(3)
        // Never started: ready.
        .AssertVariable("readyAtStart", true)
        .AssertVariable("coolingAtStart", false)
        .AssertVariableNear("remainingAtStart", 0)
        .AssertVariable("readyAfterStart", false)
        .AssertVariable("coolingAfterStart", true)
        .AssertVariableNear("remainingAfterStart", 2)
        .AssertVariableNear("chargeAfterStart", 0)
        // Charge for fewer seconds than it was started with doesn't go below 0.
        .AssertVariableNear("chargeWhenLonger", 0)
        // At 1.008 seconds.
        .AssertVariableNear("remainingAfterOne", 0.992)
        .AssertVariableNear("chargeAfterOne", 0.504)
        // At 2.512 seconds.
        .AssertVariable("readyAfterWait", true)
        .AssertVariableNear("remainingWhenReady", 0)
        .AssertVariableNear("chargeWhenReady", 1)
        // Adding to a ready cooldown starts it with that many seconds; a negative number takes them away.
        .AssertVariableNear("remainingAfterAdd", 3)
        .AssertVariableNear("remainingAfterTakeAway", 2)
        .AssertVariable("readyAfterTakingAll", true)
        .AssertVariableNear("remainingAfterTakingAll", 0)
        .AssertVariable("readyAfterReset", true)
        .AssertVariableNear("remainingAfterReset", 0);
    }

    [TestMethod("Timers: a rule with a cooldown as its condition runs each time it is ready")]
    public void CooldownCondition()
    {
        Compile(Import + """
        globalvar Cooldown dash;
        globalvar Number uses;

        rule: "Dash" if (dash.IsReady) {
            uses += 1;
            dash.Start(1);
        }
        """).AssertOk().Emulate()
        // At 0, 1.008, 2.016 and 3.024 seconds: each time a second after the last.
        .RunFor(3.5).AssertVariable("uses", 4);
    }

    [TestMethod("Timers: a timer counts down, stops, resumes and is given or taken time")]
    public void TimerOperations()
    {
        Compile(Import + """
        globalvar Timer round;

        rule: "Timer" {
            define runningAtStart = round.IsRunning;
            define stoppedAtStart = round.IsStopped;
            define endedAtStart = round.HasEnded;
            define leftAtStart = round.Remaining;
            round.Start(2);
            define runningAfterStart = round.IsRunning;
            define stoppedAfterStart = round.IsStopped;
            define leftAfterStart = round.Remaining;
            Wait(1);
            round.Stop();
            define runningAfterStop = round.IsRunning;
            define stoppedAfterStop = round.IsStopped;
            define endedAfterStop = round.HasEnded;
            define leftAfterStop = round.Remaining;
            Wait(1);
            define leftWhileStopped = round.Remaining;
            round.Stop();
            define stoppedAfterStoppingAgain = round.IsStopped;
            define leftAfterStoppingAgain = round.Remaining;
            round.Add(1);
            define leftAfterAdd = round.Remaining;
            round.Resume();
            define runningAfterResume = round.IsRunning;
            define leftAfterResume = round.Remaining;
            round.Resume();
            define runningAfterResumingAgain = round.IsRunning;
            define leftAfterResumingAgain = round.Remaining;
            round.Add(-0.5);
            define leftAfterTakeAway = round.Remaining;
            Wait(2);
            define endedAfterWait = round.HasEnded;
            define runningAfterEnd = round.IsRunning;
            define stoppedAfterEnd = round.IsStopped;
            define leftAfterEnd = round.Remaining;
            round.Add(5);
            round.Stop();
            round.Resume();
            define endedAfterChanges = round.HasEnded;
            define leftAfterChanges = round.Remaining;
            round.Reset();
            define endedAfterReset = round.HasEnded;
            define stoppedAfterReset = round.IsStopped;
            define leftAfterReset = round.Remaining;
            round.Start(3);
            round.Add(-10);
            define endedAfterTakingAll = round.HasEnded;
            define leftAfterTakingAll = round.Remaining;
            round.Start(3);
            round.Stop();
            round.Add(-10);
            define stoppedAfterTakingAll = round.IsStopped;
            define endedStoppedTakingAll = round.HasEnded;
            define leftStoppedTakingAll = round.Remaining;
            round.Start(4);
            round.Start(2);
            define leftAfterRestart = round.Remaining;
        }
        """).AssertOk().Emulate().RunFor(5)
        // Never started: stopped with no time left, and not ended.
        .AssertVariable("runningAtStart", false)
        .AssertVariable("stoppedAtStart", true)
        .AssertVariable("endedAtStart", false)
        .AssertVariableNear("leftAtStart", 0)
        .AssertVariable("runningAfterStart", true)
        .AssertVariable("stoppedAfterStart", false)
        .AssertVariableNear("leftAfterStart", 2)
        // Stopped at 1.008 seconds, it keeps the time it has left.
        .AssertVariable("runningAfterStop", false)
        .AssertVariable("stoppedAfterStop", true)
        .AssertVariable("endedAfterStop", false)
        .AssertVariableNear("leftAfterStop", 0.992)
        .AssertVariableNear("leftWhileStopped", 0.992)
        .AssertVariable("stoppedAfterStoppingAgain", true)
        .AssertVariableNear("leftAfterStoppingAgain", 0.992)
        .AssertVariableNear("leftAfterAdd", 1.992)
        // Resumed at 2.016 seconds.
        .AssertVariable("runningAfterResume", true)
        .AssertVariableNear("leftAfterResume", 1.992)
        .AssertVariable("runningAfterResumingAgain", true)
        .AssertVariableNear("leftAfterResumingAgain", 1.992)
        .AssertVariableNear("leftAfterTakeAway", 1.492)
        // It ended at 3.508 seconds; at 4.016 it still has.
        .AssertVariable("endedAfterWait", true)
        .AssertVariable("runningAfterEnd", false)
        .AssertVariable("stoppedAfterEnd", false)
        .AssertVariableNear("leftAfterEnd", 0)
        // Add, Stop and Resume don't change an ended timer.
        .AssertVariable("endedAfterChanges", true)
        .AssertVariableNear("leftAfterChanges", 0)
        .AssertVariable("endedAfterReset", false)
        .AssertVariable("stoppedAfterReset", true)
        .AssertVariableNear("leftAfterReset", 0)
        // Taking all its time ends a running timer, and leaves a stopped one stopped with none.
        .AssertVariable("endedAfterTakingAll", true)
        .AssertVariableNear("leftAfterTakingAll", 0)
        .AssertVariable("stoppedAfterTakingAll", true)
        .AssertVariable("endedStoppedTakingAll", false)
        .AssertVariableNear("leftStoppedTakingAll", 0)
        .AssertVariableNear("leftAfterRestart", 2);
    }

    [TestMethod("Timers: a rule with HasEnded as its condition runs each time the timer ends, not at the start")]
    public void TimerEndsRule()
    {
        Compile(Import + """
        globalvar Timer round;
        globalvar Number endings;
        globalvar Number go;

        rule: "Round over" if (round.HasEnded) {
            endings += 1;
        }

        rule: "Start" if (go == 1) {
            round.Start(1);
        }
        """).AssertOk().Emulate()
        .RunFor(1).AssertVariable("endings", 0)
        .SetVariable("go", 1).RunFor(0.5).AssertVariable("endings", 0)
        .RunFor(1).AssertVariable("endings", 1)
        // It stays ended, and the rule doesn't run again until the timer ends again.
        .RunFor(1).AssertVariable("endings", 1)
        .SetVariable("go", 0).Tick().SetVariable("go", 1).RunFor(0.5).AssertVariable("endings", 1)
        .RunFor(1).AssertVariable("endings", 2);
    }

    [TestMethod("Timers: a stopwatch")]
    public void StopwatchOperations()
    {
        Compile(Import + """
        globalvar Stopwatch race;

        rule: "Stopwatch" {
            define runningAtStart = race.IsRunning;
            define elapsedAtStart = race.Elapsed;
            // On the game's first tick, where Total Time Elapsed is 0.
            race.Start();
            race.Stop();
            define runningAfterFirstTickStop = race.IsRunning;
            define elapsedAfterFirstTickStop = race.Elapsed;
            race.Resume();
            define runningAfterFirstTickResume = race.IsRunning;
            race.Start();
            define runningAfterStart = race.IsRunning;
            Wait(1);
            define elapsedAfterOne = race.Elapsed;
            race.Stop();
            define runningAfterStop = race.IsRunning;
            define elapsedAfterStop = race.Elapsed;
            Wait(1);
            define elapsedWhileStopped = race.Elapsed;
            race.Stop();
            define elapsedAfterStoppingAgain = race.Elapsed;
            race.Resume();
            define runningAfterResume = race.IsRunning;
            define elapsedAfterResume = race.Elapsed;
            race.Resume();
            Wait(0.5);
            define elapsedLater = race.Elapsed;
            race.Start();
            define elapsedAfterRestart = race.Elapsed;
            race.Reset();
            define runningAfterReset = race.IsRunning;
            define elapsedAfterReset = race.Elapsed;
        }
        """).AssertOk().Emulate().RunFor(3)
        .AssertVariable("runningAtStart", false)
        .AssertVariableNear("elapsedAtStart", 0)
        .AssertVariable("runningAfterFirstTickStop", false)
        .AssertVariableNear("elapsedAfterFirstTickStop", 0)
        .AssertVariable("runningAfterFirstTickResume", true)
        // Started at 0 seconds (kept as a thousandth: 0 means stopped).
        .AssertVariable("runningAfterStart", true)
        .AssertVariableNear("elapsedAfterOne", 1.007)
        .AssertVariable("runningAfterStop", false)
        .AssertVariableNear("elapsedAfterStop", 1.007)
        .AssertVariableNear("elapsedWhileStopped", 1.007)
        .AssertVariableNear("elapsedAfterStoppingAgain", 1.007)
        // Resumed at 2.016 seconds and read at 2.528: half a second (32 ticks) more.
        .AssertVariable("runningAfterResume", true)
        .AssertVariableNear("elapsedAfterResume", 1.007)
        .AssertVariableNear("elapsedLater", 1.519)
        .AssertVariableNear("elapsedAfterRestart", 0)
        .AssertVariable("runningAfterReset", false)
        .AssertVariableNear("elapsedAfterReset", 0);
    }

    [TestMethod("Timers: a stopwatch started on the game's first tick counts from there")]
    public void StopwatchFromFirstTick()
    {
        Compile(Import + """
        globalvar Stopwatch race;
        globalvar Number elapsed;
        globalvar Boolean running;

        rule: "Start" {
            race.Start();
        }

        rule: "Watch" {
            elapsed = race.Elapsed;
            running = race.IsRunning;
            MinWait();
            Loop();
        }
        """).AssertOk().Emulate()
        .Tick().AssertVariable("running", true)
        // 32 ticks later, at 0.512 seconds: counted from the start, less the thousandth kept for 0.
        .RunFor(0.5).AssertVariable("running", true).AssertVariableNear("elapsed", 0.511);
    }

    [TestMethod("Timers: time left and time counted as text")]
    public void Text()
    {
        Compile(Import + """
        globalvar Timer round;
        globalvar Stopwatch race;
        globalvar Number go;

        rule: "Text" if (go == 1) {
            define roundText = round.Text;
            define raceText = race.Text;
        }
        """).AssertOk().Emulate()
        // Stopped with 61.2 seconds left, and with 65.34 counted.
        .SetVariable("round_EndsAt", -61.2)
        .SetVariable("race_StartedAt", -65.34)
        .SetVariable("go", 1).Tick()
        // A countdown rounds up.
        .AssertVariable("roundText", "1:02")
        .AssertVariable("raceText", "1:05.3");
    }

    [TestMethod("Timers: player variables, arrays and class fields")]
    public void Storage()
    {
        Compile(Import + """
        playervar Cooldown dash;
        playervar Number dashes;
        playervar Cooldown[] abilities;
        playervar Boolean firstReady;
        playervar Boolean thirdReady;
        playervar Number thirdLeft;

        class Turret {
            public Timer Reload;
        }
        globalvar Turret turret;
        globalvar Number reloadLeft;
        globalvar Boolean reloading;
        globalvar Timer[] waves;
        globalvar Number secondWaveLeft;
        globalvar Boolean firstWaveStopped;

        rule: "Dash" Event.OngoingPlayer if (dash.IsReady) {
            dashes += 1;
            dash.Start(1);
        }

        rule: "Abilities" Event.OngoingPlayer {
            abilities[2].Start(8);
            firstReady = abilities[0].IsReady;
            thirdReady = abilities[2].IsReady;
            thirdLeft = abilities[2].Remaining;
        }

        rule: "Turret" {
            turret = new Turret();
            turret.Reload.Start(3);
            reloadLeft = turret.Reload.Remaining;
            reloading = turret.Reload.IsRunning;
            waves[1].Start(5);
            waves[1].Stop();
            secondWaveLeft = waves[1].Remaining;
            firstWaveStopped = waves[0].IsStopped;
        }
        """).AssertOk().Emulate(null, TestUtils.HostName, "b").RunFor(2.5)
        // Each player's own cooldown: at 0, 1.008 and 2.016 seconds.
        .AssertPlayerVariable(TestUtils.HostName, "dashes", 3)
        .AssertPlayerVariable("b", "dashes", 3)
        .AssertPlayerVariable(TestUtils.HostName, "firstReady", true)
        .AssertPlayerVariable(TestUtils.HostName, "thirdReady", false)
        .AssertPlayerVariable("b", "thirdLeft", 8)
        .AssertVariable("reloadLeft", 3)
        .AssertVariable("reloading", true)
        .AssertVariable("secondWaveLeft", 5)
        .AssertVariable("firstWaveStopped", true);
    }

    [TestMethod("Timers: each is one variable, and the code is what you would write by hand")]
    public void OneVariableEach()
    {
        var code = Compile(Import + """
        globalvar Cooldown dash;
        globalvar Timer round;
        globalvar Stopwatch race;
        playervar Cooldown shield;

        rule: "Dash" if (dash.IsReady) {
            dash.Start(4);
            round.Start(90);
            race.Start();
        }

        rule: "Shield" Event.OngoingPlayer if (shield.IsReady) {
            shield.Start(8);
        }

        rule: "Round over" if (round.HasEnded) {
            race.Stop();
            SmallMessage(AllPlayers(), race.Text);
            dash.Reset();
        }
        """).AssertOk()
            .AssertText("Total Time Elapsed >= Global.dash_ReadyAt;")
            .AssertText("Global.dash_ReadyAt = Total Time Elapsed + 4;")
            .AssertText("Total Time Elapsed >= Event Player.shield_ReadyAt;")
            .AssertText("Event Player.shield_ReadyAt = Total Time Elapsed + 8;")
            .AssertText("Global.round_EndsAt = Total Time Elapsed + 90;")
            .AssertText("Global.dash_ReadyAt = 0;")
            .Code;
        CollectionAssert.AreEquivalent(new[] { "dash_ReadyAt", "round_EndsAt", "race_StartedAt", "shield_ReadyAt" }, VariableNames(code));
    }

    [TestMethod("Timers: the whole library compiles with them")]
    public void WholeLibrary()
    {
        Compile("""
        import "!OSTW library/library.ostw";

        playervar Cooldown dash;
        globalvar Timer round;
        globalvar Stopwatch race;

        rule: "Uses" Event.OngoingPlayer if (dash.IsReady) {
            dash.Start(4);
            dash.Add(-1);
            round.Start(90);
            round.Add(30);
            round.Stop();
            round.Resume();
            race.Start();
            race.Stop();
            race.Resume();
            SmallMessage(EventPlayer(), <"<0> <1> <2>", round.Text, race.Text, dash.Charge(4)>);
            round.Reset();
            race.Reset();
            dash.Reset();
        }
        """).AssertOk();
    }
}
