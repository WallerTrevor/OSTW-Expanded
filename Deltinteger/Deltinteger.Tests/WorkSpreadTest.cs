using Deltin.Deltinteger.Emulator;

namespace Deltinteger.Tests;

/// <summary>Work spread over ticks (Parse/WorkSpread.cs): loops with a pace (foreach (...) 4 per tick { }) and work
/// queues (workqueue X(values) 2 per tick { }, X.Add, X.Count, X.Clear). Each behavior runs in every order the
/// workshop might start rules and subroutines in.</summary>
[TestClass]
public class WorkSpreadTest
{
    static void InEveryTiming(CompileResult compiled, Action<TickEmulationResult> test)
    {
        compiled.AssertOk();
        foreach (var options in EmulateOptions.All())
            try
            {
                test(compiled.Emulate(options));
            }
            catch (AssertFailedException failure)
            {
                throw new AssertFailedException($"{failure.Message} (with {options})", failure);
            }
    }

    // ~ Loops ~

    [TestMethod("Work spread: a foreach with a pace waits at the top of each pass but the first, counting with its index")]
    public void ForeachShape()
    {
        Compile("""
        globalvar Number[] values;
        globalvar Number total;
        rule: "Go"
        {
            foreach (Number value in values) 4 per tick
            {
                total += value;
            }
        }
        """).AssertOk().AssertNoWarnings()
            .AssertText("For Global Variable(value, 0, Count Of(Global.values), 1);\n            If(Global.value > 0 && Global.value % 4 == 0);\n                Wait(0.016, Ignore Condition);\n            End;\n            Global.total += Global.values[Global.value];")
            .AssertNoText("loopPasses");
    }

    [TestMethod("Work spread: while and for loops count their passes in a variable of their own; 1 at a time needs no remainder")]
    public void CounterShape()
    {
        Compile("""
        globalvar Number total;
        rule: "Go"
        {
            Number count = 0;
            while (count < 10) 3 per tick
            {
                count++;
            }
            for (Number index = 0; index < 5; index++) 1 every 0.5
            {
                total += index;
            }
        }
        """).AssertOk()
            .AssertText("Global.loopPasses = 0;\n        While(Global.count < 10);\n            If(Global.loopPasses > 0 && Global.loopPasses % 3 == 0);\n                Wait(0.016, Ignore Condition);\n            End;\n            Global.loopPasses += 1;\n            Global.count += 1;\n        End;")
            .AssertText("Global.index = 0;\n        Global.loopPasses_0 = 0;\n        While(Global.index < 5);\n            If(Global.loopPasses_0 > 0);\n                Wait(0.5, Ignore Condition);\n            End;\n            Global.loopPasses_0 += 1;");
    }

    [TestMethod("Work spread: a for (i = 0; n; 1) loop counts with its variable; another start or step gets a counter")]
    public void AutoForShape()
    {
        Compile("""
        globalvar Number total;
        globalvar Number slot;
        rule: "Go"
        {
            for (slot = 0; 8; 1) 2 per tick
            {
                total += slot;
            }
            for (define other = 2; 8; 2) 2 per tick
            {
                total += other;
            }
        }
        """).AssertOk()
            .AssertText("For Global Variable(slot, 0, 8, 1);\n            If(Global.slot > 0 && Global.slot % 2 == 0);")
            .AssertText("Global.loopPasses = 0;\n        For Global Variable(other, 2, 8, 2);\n            If(Global.loopPasses > 0 && Global.loopPasses % 2 == 0);\n                Wait(0.016, Ignore Condition);\n            End;\n            Global.loopPasses += 1;");
    }

    [TestMethod("Work spread: in a rule for each player the counter is a player variable")]
    public void PlayerRuleShape()
    {
        Compile("""
        playervar Number count;
        rule: "Go" Event.OngoingPlayer
        {
            while (count < 10) 2 per tick
            {
                count++;
            }
        }
        """).AssertOk()
            .AssertText("Event Player.loopPasses = 0;")
            .AssertText("If(Event Player.loopPasses > 0 && Event Player.loopPasses % 2 == 0);");
    }

    [TestMethod("Work spread: in a recursive method each call has its own counter")]
    public void RecursiveShape()
    {
        Compile("""
        globalvar Number total;
        recursive void Walk(Number depth) "Walk"
        {
            Number count = 0;
            while (count < 3) 1 per tick
            {
                count++;
                total += 1;
                if (depth > 0) Walk(depth - 1);
            }
        }
        rule: "Go" { Walk(2); }
        """).AssertOk()
            .AssertText("Global.loopPasses = Empty Array;")
            .AssertText("Modify Global Variable(loopPasses, Append To Array, Array(0));")
            .AssertText("If(Last Of(Global.loopPasses) > 0);")
            .AssertText("Global.loopPasses[Count Of(Global.loopPasses) - 1] += 1;")
            .AssertText("Modify Global Variable(loopPasses, Remove From Array By Index, Count Of(Global.loopPasses) - 1);");
    }

    const string Passes = """
    globalvar Number go;
    globalvar Number done;
    globalvar Number finished;
    globalvar Number[] values = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];

    """;

    [TestMethod("Work spread: 4 per tick does 4 passes, waits a tick, does 4 more")]
    public void ForeachRuns()
    {
        InEveryTiming(Compile(Passes + """
        rule: "Go" if (go == 1)
        {
            foreach (Number value in values) 4 per tick
            {
                done += 1;
            }
            finished = 1;
        }
        """), emulation => emulation
            .Tick(2).AssertVariable("done", 0)
            .SetVariable("go", 1).Tick().AssertVariable("done", 4).AssertVariable("finished", 0)
            .Tick().AssertVariable("done", 8).AssertVariable("finished", 0)
            .Tick().AssertVariable("done", 10).AssertVariable("finished", 1));
    }

    [TestMethod("Work spread: nothing waits after the last pass, and a loop no longer than its count doesn't wait")]
    public void NoWaitAfterLast()
    {
        InEveryTiming(Compile(Passes + """
        globalvar Number[] four = [1, 2, 3, 4];
        globalvar Number[] eight = [1, 2, 3, 4, 5, 6, 7, 8];
        globalvar Number finishedEight;
        rule: "Go" if (go == 1)
        {
            foreach (Number value in four) 4 per tick { done += 1; }
            finished = 1;
            foreach (Number value in eight) 4 per tick { done += 1; }
            finishedEight = 1;
        }
        """), emulation => emulation
            .SetVariable("go", 1).Tick().AssertVariable("finished", 1).AssertVariable("done", 8).AssertVariable("finishedEight", 0)
            .Tick().AssertVariable("done", 12).AssertVariable("finishedEight", 1));
    }

    [TestMethod("Work spread: continue still counts a pass, so the wait still comes; break stops the loop")]
    public void ContinueAndBreak()
    {
        InEveryTiming(Compile(Passes + """
        globalvar Number broken;
        rule: "Go" if (go == 1)
        {
            foreach (Number value in values) 2 per tick
            {
                if (value % 2 == 0) continue;
                done += 1;
            }
            finished = 1;
        }
        rule: "Break" if (go == 2)
        {
            foreach (Number value in values) 2 per tick
            {
                if (value == 5) break;
                broken += 1;
            }
            finished = 2;
        }
        """), emulation => emulation
            .SetVariable("go", 1).Tick().AssertVariable("done", 1).AssertVariable("finished", 0)
            .Tick(3).AssertVariable("done", 4).AssertVariable("finished", 0)
            .Tick().AssertVariable("done", 5).AssertVariable("finished", 1)
            .SetVariable("go", 2).Tick().AssertVariable("broken", 2)
            .Tick().AssertVariable("broken", 4).AssertVariable("finished", 1)
            .Tick().AssertVariable("broken", 4).AssertVariable("finished", 2));
    }

    [TestMethod("Work spread: a while loop with a pace counts its passes, and starts counting again each time")]
    public void WhileRuns()
    {
        InEveryTiming(Compile(Passes + """
        rule: "Go" if (go == 1)
        {
            Number count = 0;
            while (count < 10) 3 per tick
            {
                count++;
                done = count;
            }
            finished += 1;
        }
        """), emulation => emulation
            .SetVariable("go", 1).Tick().AssertVariable("done", 3)
            .Tick().AssertVariable("done", 6)
            .Tick().AssertVariable("done", 9).AssertVariable("finished", 0)
            .Tick().AssertVariable("done", 10).AssertVariable("finished", 1)
            .SetVariable("go", 0).Tick().SetVariable("go", 1).Tick().AssertVariable("done", 3)
            .Tick(3).AssertVariable("done", 10).AssertVariable("finished", 2));
    }

    [TestMethod("Work spread: a while whose condition needs actions waits after them, at the top of its pass")]
    public void WhileWithActionsRuns()
    {
        // Step() runs before each pass, 3 passes go between waits: 4 steps the first tick (the 4th pass waits), then 3
        // more, then the last 3, the 10th ending the loop.
        var compiled = Compile(Passes + """
        Number Step()
        {
            done += 1;
            return done;
        }
        rule: "Go" if (go == 1)
        {
            while (Step() < 10) 3 per tick
            {
                finished += 0;
            }
            finished += 1;
        }
        """);
        compiled.AssertText("While(True);").AssertText("Skip If(");
        InEveryTiming(compiled, emulation => emulation
            .SetVariable("go", 1).Tick().AssertVariable("done", 4)
            .Tick().AssertVariable("done", 7).AssertVariable("finished", 0)
            .Tick().AssertVariable("done", 10).AssertVariable("finished", 1));
    }

    [TestMethod("Work spread: a count worked out as the game runs is rounded up, and at least 1")]
    public void ComputedCountShape()
    {
        Compile("""
        globalvar Number[] values;
        globalvar Number total;
        workqueue Reward(Number amount) CountOf(values) / 3 per tick { total += amount; }
        rule: "Go"
        {
            foreach (Number value in values) CountOf(values) / 4 per tick
            {
                Reward.Add(value);
            }
        }
        """).AssertOk()
            .AssertText("If(Global.value > 0 && Global.value % Max(Round To Integer(Count Of(Global.values) / 4, Up), 1) == 0);")
            .AssertText("For Global Variable(RewardBatch, 0, Max(Round To Integer(Count Of(Global.values) / 3, Up), 1), 1);");
    }

    [TestMethod("Work spread: a loop whose count is worked out as 2.5 goes 3 at a time, and one worked out as 0 goes 1 at a time")]
    public void ComputedCountRuns()
    {
        InEveryTiming(Compile(Passes + """
        globalvar Number batch;
        rule: "Go" if (go == 1)
        {
            foreach (Number value in values) batch per tick
            {
                done += 1;
            }
            finished += 1;
        }
        """), emulation => emulation
            .SetVariable("batch", 2.5).SetVariable("go", 1).Tick().AssertVariable("done", 3)
            .Tick().AssertVariable("done", 6)
            .Tick(2).AssertVariable("done", 10).AssertVariable("finished", 1)
            .SetVariable("batch", 0).SetVariable("done", 0).SetVariable("go", 0).Tick()
            .SetVariable("go", 1).Tick().AssertVariable("done", 1)
            .Tick().AssertVariable("done", 2));
    }

    [TestMethod("Work spread: 1 every 0.5 waits half a second between passes")]
    public void EveryRuns()
    {
        InEveryTiming(Compile(Passes + """
        rule: "Go" if (go == 1)
        {
            for (Number index = 0; index < 4; index++) 1 every 0.5
            {
                done += 1;
            }
            finished = 1;
        }
        """), emulation => emulation
            .SetVariable("go", 1).Tick().AssertVariable("done", 1)
            .RunFor(0.4).AssertVariable("done", 1)
            .RunFor(0.2).AssertVariable("done", 2)
            .RunFor(1).AssertVariable("done", 4).AssertVariable("finished", 1));
    }

    [TestMethod("Work spread: a for (i = 0; n; 1) loop with a pace runs with its own variable")]
    public void AutoForRuns()
    {
        InEveryTiming(Compile(Passes + """
        rule: "Go" if (go == 1)
        {
            for (define slot = 0; 5; 1) 2 per tick
            {
                done += slot;
            }
            finished = 1;
        }
        """), emulation => emulation
            .SetVariable("go", 1).Tick().AssertVariable("done", 1)
            .Tick().AssertVariable("done", 6)
            .Tick().AssertVariable("done", 10).AssertVariable("finished", 1));
    }

    [TestMethod("Work spread: each call of a recursive method counts its own passes")]
    public void RecursiveRuns()
    {
        // Each loop makes 3 passes and waits once, before its third; a call in a pass waits its own. Walk(0) takes 1
        // tick, Walk(1) 1 + 3 x 1 = 4, Walk(2) 1 + 3 x 4 = 13. A counter the calls shared would be off after a call.
        // (A subroutine: the emulator can't follow OSTW's recursion without one through a loop, pace or not.)
        InEveryTiming(Compile(Passes + """
        recursive void Walk(Number depth) "Walk"
        {
            Number count = 0;
            while (count < 3) 2 per tick
            {
                count++;
                done += 1;
                if (depth > 0) Walk(depth - 1);
            }
        }
        rule: "Go" if (go == 1)
        {
            Walk(2);
            finished = 1;
        }
        """), emulation => emulation
            .SetVariable("go", 1).Tick().Tick(12).AssertVariable("finished", 0)
            .Tick().AssertVariable("finished", 1).AssertVariable("done", 39));
    }

    // ~ Work queues ~

    const string Rewards = """
    globalvar Number go;
    globalvar Number[] order;
    globalvar Number waiting;

    workqueue Reward(Number amount) 2 per tick
    {
        order[CountOf(order)] = amount;
    }

    rule: "Watch"
    {
        waiting = Reward.Count;
        MinWait();
        Loop();
    }

    """;

    [TestMethod("Work spread: a work queue is arrays of what waits and a rule that takes 2 at a time")]
    public void QueueShape()
    {
        Compile("""
        globalvar Number total;
        workqueue Reward(Player player, Vector at) 2 per tick
        {
            total += 1;
        }
        rule: "Go"
        {
            Reward.Add(HostPlayer(), Vector(1, 2, 3));
            total = Reward.Count;
            Reward.Clear();
        }
        """).AssertOk().AssertNoWarnings()
            .AssertText("Global.RewardPlayer[Count Of(Global.RewardPlayer)] = Host Player;\n        Global.RewardAt[Count Of(Global.RewardAt)] = Vector(1, 2, 3);")
            .AssertText("Global.total = Count Of(Global.RewardPlayer);")
            .AssertText("Global.RewardPlayer = Empty Array;\n        Global.RewardAt = Empty Array;")
            .AssertText("""
            rule("Work queue: Reward")
            {
                event
                {
                    Ongoing - Global;
                }

                conditions
                {
                    Count Of(Global.RewardPlayer) > 0;
                }

                actions
                {
                    For Global Variable(RewardBatch, 0, 2, 1);
                        Abort If Condition Is False;
                        Global.player = First Of(Global.RewardPlayer);
                        Modify Global Variable(RewardPlayer, Remove From Array By Index, 0);
                        Global.at = First Of(Global.RewardAt);
                        Modify Global Variable(RewardAt, Remove From Array By Index, 0);
                        Global.total += 1;
                    End;
                    Wait(0.016, Ignore Condition);
                    Loop If Condition Is True;
                }
            }
            """.Replace("\r\n", "\n"));
    }

    [TestMethod("Work spread: one at a time needs no loop; a queue without values counts what waits")]
    public void QueueShapes()
    {
        Compile("""
        globalvar Number total;
        workqueue Ping() 1 every 0.5
        {
            total += 1;
        }
        rule: "Go"
        {
            Ping.Add();
            total = Ping.Count;
            Ping.Clear();
        }
        """).AssertOk()
            .AssertText("Global.PingWaiting += 1;\n        Global.total = Global.PingWaiting;\n        Global.PingWaiting = 0;")
            .AssertText("Global.PingWaiting > 0;")
            .AssertText("Global.PingWaiting -= 1;\n        Global.total += 1;\n        Wait(0.5, Ignore Condition);\n        Loop If Condition Is True;")
            .AssertNoText("For Global Variable");

        // Without a pace: 1 per tick.
        Compile("""
        globalvar Number total;
        workqueue Ping(Number amount) { total += amount; }
        rule: "Go" { Ping.Add(2); }
        """).AssertOk()
            .AssertText("Global.amount = First Of(Global.PingAmount);\n        Modify Global Variable(PingAmount, Remove From Array By Index, 0);\n        Global.total += Global.amount;\n        Wait(0.016, Ignore Condition);\n        Loop If Condition Is True;")
            .AssertNoText("For Global Variable");
    }

    [TestMethod("Work spread: a work queue nothing adds to has no rule or variables")]
    public void QueueNeverAdded()
    {
        Compile("""
        globalvar Number total;
        workqueue Reward(Number amount) 2 per tick { total += amount; }
        rule: "Go"
        {
            total = Reward.Count;
            Reward.Clear();
        }
        """).AssertOk()
            .AssertText("Global.total = 0;")
            .AssertNoText("Work queue")
            .AssertNoText("RewardAmount")
            .AssertNoText("Empty Array");
    }

    [TestMethod("Work spread: work is done first added first, 2 a tick")]
    public void QueueRuns()
    {
        InEveryTiming(Compile(Rewards + """
        rule: "Add" if (go == 1)
        {
            Reward.Add(1); Reward.Add(2); Reward.Add(3); Reward.Add(4); Reward.Add(5);
        }
        """), emulation => emulation
            .Tick(2).AssertVariable("order", 0)
            .SetVariable("go", 1).Tick().AssertVariable("order", [1, 2])
            .Tick().AssertVariable("order", [1, 2, 3, 4])
            .Tick().AssertVariable("order", [1, 2, 3, 4, 5])
            .Tick(2).AssertVariable("order", [1, 2, 3, 4, 5]).AssertVariable("waiting", 0));
    }

    [TestMethod("Work spread: a work queue whose batch is worked out as 0 still takes one at a time")]
    public void QueueComputedCount()
    {
        // A batch of 0 would take nothing, and its rule would wait and loop forever while work waits.
        InEveryTiming(Compile("""
        globalvar Number go;
        globalvar Number batch;
        globalvar Number[] order;
        workqueue Reward(Number amount) batch per tick
        {
            order[CountOf(order)] = amount;
        }
        rule: "Add" if (go == 1)
        {
            Reward.Add(1); Reward.Add(2); Reward.Add(3); Reward.Add(4); Reward.Add(5);
        }
        """), emulation => emulation
            .SetVariable("batch", 2.5).SetVariable("go", 1).Tick().AssertVariable("order", [1, 2, 3])
            .Tick().AssertVariable("order", [1, 2, 3, 4, 5])
            .SetVariable("batch", 0).SetVariable("go", 0).Tick()
            .SetVariable("go", 1).Tick().AssertVariable("order", [1, 2, 3, 4, 5, 1])
            .Tick().AssertVariable("order", [1, 2, 3, 4, 5, 1, 2]));
    }

    [TestMethod("Work spread: work added after the queue emptied starts its rule again")]
    public void QueueRestarts()
    {
        InEveryTiming(Compile(Rewards + """
        rule: "Add" if (go == 1) { Reward.Add(1); }
        rule: "More" if (go == 2) { Reward.Add(2); Reward.Add(3); Reward.Add(4); }
        """), emulation => emulation
            .SetVariable("go", 1).Tick(5).AssertVariable("order", [1]).AssertVariable("waiting", 0)
            .SetVariable("go", 2).Tick().AssertVariable("order", [1, 2, 3])
            .Tick(3).AssertVariable("order", [1, 2, 3, 4]).AssertVariable("waiting", 0));
    }

    [TestMethod("Work spread: Count is what waits; Clear drops it")]
    public void QueueCountAndClear()
    {
        InEveryTiming(Compile(Rewards + """
        globalvar Number counted;
        rule: "Add" if (go == 1)
        {
            Reward.Add(1); Reward.Add(2); Reward.Add(3); Reward.Add(4); Reward.Add(5); Reward.Add(6); Reward.Add(7); Reward.Add(8);
            counted = Reward.Count;
        }
        rule: "Clear" if (go == 2) { Reward.Clear(); }
        """), emulation => emulation
            .SetVariable("go", 1).Tick().AssertVariable("counted", 8).AssertVariable("order", [1, 2])
            // Watch reads it before the queue's rule, which comes after the others, takes this tick's 2.
            .Tick().AssertVariable("order", [1, 2, 3, 4]).AssertVariable("waiting", 6)
            .SetVariable("go", 2).Tick(3).AssertVariable("order", [1, 2, 3, 4]).AssertVariable("waiting", 0));
    }

    [TestMethod("Work spread: return goes on to the next piece of work; work its actions add comes after the rest")]
    public void QueueReturnAndReadd()
    {
        InEveryTiming(Compile("""
        globalvar Number go;
        globalvar Number[] order;
        workqueue Reward(Number amount) 2 per tick
        {
            if (amount == 2) return;
            order[CountOf(order)] = amount;
            if (amount == 3) Reward.Add(30);
        }
        rule: "Add" if (go == 1) { Reward.Add(1); Reward.Add(2); Reward.Add(3); Reward.Add(4); }
        """), emulation => emulation
            .SetVariable("go", 1).Tick(5).AssertVariable("order", [1, 3, 4, 30]));
    }

    [TestMethod("Work spread: an array or a null value takes one place, so the values stay together")]
    public void QueueArraysAndNulls()
    {
        InEveryTiming(Compile("""
        globalvar Number go;
        globalvar Number[] tags;
        globalvar Number[] sizes;
        globalvar Number[] nulls;
        workqueue Reward(Player player, Number[] amounts, Number tag) 1 per tick
        {
            tags[CountOf(tags)] = tag;
            sizes[CountOf(sizes)] = CountOf(amounts);
            nulls[CountOf(nulls)] = player == null ? 1 : 0;
        }
        rule: "Add" if (go == 1) { Reward.Add(null, [1, 2], 7); Reward.Add(null, [3], 8); Reward.Add(null, [], 9); }
        """), emulation => emulation
            .SetVariable("go", 1).Tick(5)
            .AssertVariable("tags", [7, 8, 9])
            .AssertVariable("sizes", [2, 1, 0])
            .AssertVariable("nulls", [1, 1, 1]));
    }

    [TestMethod("Work spread: 1 every 0.5 takes one each half second; a queue without values counts")]
    public void QueueEvery()
    {
        InEveryTiming(Compile("""
        globalvar Number go;
        globalvar Number pings;
        workqueue Ping() 1 every 0.5 { pings += 1; }
        rule: "Add" if (go == 1) { Ping.Add(); Ping.Add(); Ping.Add(); }
        """), emulation => emulation
            .SetVariable("go", 1).Tick().AssertVariable("pings", 1)
            .RunFor(0.4).AssertVariable("pings", 1)
            .RunFor(0.2).AssertVariable("pings", 2)
            .RunFor(2).AssertVariable("pings", 3).AssertVariable("PingWaiting", 0));
    }

    // ~ Checks ~

    [TestMethod("Work spread: what a pace or a work queue can't be")]
    public void Errors()
    {
        Compile("""
        globalvar Number[] values;
        rule: "None" { foreach (Number value in values) 0 per tick { } }
        """).AssertSearchError("How many go between waits: a whole number, 1 or more");
        Compile("""
        globalvar Number[] values;
        rule: "A part" { foreach (Number value in values) 2.5 per tick { } }
        """).AssertSearchError("How many go between waits: a whole number, 1 or more");
        Compile("""
        globalvar Number[] values;
        rule: "Paces"
        {
            foreach (Number value in values) 1 every 0 { }
            foreach (Number value in values) "four" per tick { }
        }
        """)
            .AssertSearchError("Each wait lasts the seconds given, more than 0")
            .AssertSearchError("Expected a value of type 'Number'");

        Compile("""
        globalvar Number[] values;
        rule: "Frame" { foreach (Number value in values) 4 per frame { } }
        """).AssertSearchError("Write 'per tick', or 'every' and the seconds: 4 per tick, 1 every 0.5");

        Compile("""
        globalvar Number[] values;
        rule: "No count" { foreach (Number value in values) per tick { } }
        """).AssertSearchError("Write how many go between waits first: 4 per tick, 1 every 0.5");
        Compile("""
        globalvar Number[] values;
        rule: "No count" { foreach (Number value in values) every 0.5 { } }
        """).AssertSearchError("Write how many go between waits first: 4 per tick, 1 every 0.5");

        Compile("""
        struct Spot { public Vector At; }
        playervar workqueue Mine(Number amount) { }
        workqueue Spots(Spot spot) { }
        workqueue Refs(ref Number amount, in Number other) { }
        workqueue Uses() { SmallMessage(EventPlayer(), "hi"); }
        workqueue Respawn() { }
        class Turret
        {
            workqueue Inside() { }
        }
        rule: "Condition" if (Uses.Add()) { }
        """)
            .AssertSearchError("A work queue is the game's: one rule takes its work")
            .AssertSearchError("A work queue's value can't be a struct")
            .AssertSearchError("'ref' attribute not valid here.")
            .AssertSearchError("'in' attribute not valid here.")
            .AssertSearchError("A restricted value of type 'Event Player' cannot be called in this rule.")
            .AssertSearchError("The definition 'Respawn' already exists in the current scope")
            .AssertSearchError("Work queues go at the top of a file, outside classes and structs")
            .AssertSearchError("The function 'Add' cannot be used in a condition because it generates actions.");
    }

    [TestMethod("Work spread: a loop's action without braces is still the loop's, a call included")]
    public void LoopsWithoutBraces()
    {
        // Telling a pace from the action reads ahead without parsing (Parser.IsLoopPace): parsing a call in a
        // lookahead throws, which once left every loop with a call for its action compiling to nothing.
        Compile("""
        globalvar Number step;
        globalvar Number per;
        globalvar Number[] values;
        rule: "Go"
        {
            for (step = 0; 3; 1) SmallMessage(AllPlayers(), 1);
            while (step < 6) SmallMessage(AllPlayers(), step);
            foreach (Number value in values) SmallMessage(AllPlayers(), value);
            foreach (Player attacker in AllPlayers()) foreach (Player target in AllPlayers()) Kill(target, attacker);
            while (step < 9) if (step > 1) per += 1;
            foreach (Player player in AllPlayers()) CountOf(AllPlayers()) per tick Heal(player, null, 5);
        }
        """).AssertOk()
            .AssertText("For Global Variable(step, 0, 3, 1);\n            Small Message(All Players(All Teams), 1);\n        End;")
            .AssertText("While(Global.step < 6);\n            Small Message(All Players(All Teams), Global.step);\n        End;")
            .AssertText("For Global Variable(value, 0, Count Of(Global.values), 1);\n            Small Message(All Players(All Teams), Global.values[Global.value]);\n        End;")
            .AssertText("For Global Variable(attacker, 0, Count Of(All Players(All Teams)), 1);\n            For Global Variable(target, 0, Count Of(All Players(All Teams)), 1);\n                Kill(All Players(All Teams)[Global.target], All Players(All Teams)[Global.attacker]);\n            End;\n        End;")
            .AssertText("While(Global.step < 9);\n            If(Global.step > 1);\n                Global.per += 1;\n            End;\n        End;")
            .AssertText("For Global Variable(player, 0, Count Of(All Players(All Teams)), 1);\n            If(Global.player > 0 && Global.player % Max(Round To Integer(Count Of(All Players(All Teams)), Up), 1) == 0);\n                Wait(0.016, Ignore Condition);\n            End;\n            Heal(All Players(All Teams)[Global.player], Null, 5);\n        End;");
    }

    [TestMethod("Work spread: per, every and workqueue still work as names")]
    public void OldNamesStillWork()
    {
        Compile("""
        globalvar Number per;
        globalvar Number every;
        globalvar Number workqueue;
        globalvar Number[] values;
        rule: "Go"
        {
            foreach (Number value in values) per = value;
            foreach (Number value in values) every += value;
            while (per < 3) per++;
            workqueue = per + every;
        }
        """).AssertOk()
            .AssertText("Global.per = Global.values[Global.value];")
            .AssertText("Global.workqueue = Global.per + Global.every;")
            .AssertNoText("Wait(");

        // Declared as a loop's only action: the '=' or ';' after the name says it isn't a pace.
        Compile("""
        globalvar Number[] values;
        rule: "Go"
        {
            foreach (Number value in values) Number per = value;
            foreach (Number item in values) Number every;
        }
        """).AssertOk()
            .AssertText("Global.per = Global.values[Global.value];")
            .AssertNoText("Wait(");
    }
}
