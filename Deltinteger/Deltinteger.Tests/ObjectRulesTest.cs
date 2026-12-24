using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Rules of a class, run for each of its objects (Parse/ObjectRules.cs): <c>rule every 0.25 { ... }</c> is one global
/// rule that goes over the class's objects (and those of the classes that extend it) on that interval, and
/// <c>rule for self { ... }</c> a rule for each player whose player variable self holds one of them. <c>this</c> is the
/// object, as in a method.
/// </summary>
[TestClass]
public class ObjectRulesTest
{
    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    const string Outputs = """
    globalvar Number outA;
    globalvar Number outB;
    globalvar Number outC;

    """;

    [TestMethod("Object rules: every 0.25, one loop over the class's objects, each whose conditions hold, as written by hand")]
    public void Loop()
    {
        var result = Compile(Outputs + """
        class Turret
        {
            public Number Heat = 0;
            public Number Passes = 0;
            # Cools a hot turret.
            rule every 0.25 if (Heat > 0)
            {
                Heat -= 1;
            }
            rule: "Count" every 1
            {
                Passes += 1;
            }
        }
        globalvar Turret hot;
        globalvar Turret cold;
        rule: "Setup"
        {
            hot = new Turret();
            hot.Heat = 20;
            cold = new Turret();
            Wait(2.1);
            outA = hot.Heat;
            outB = cold.Heat;
            outC = hot.Passes + cold.Passes;
        }
        """).AssertOk().AssertNoWarnings();
        // Hot cooled 9 times by 2.1 seconds, at 0, 0.25 ... 2; cold never did (its condition never held). Both counted 3
        // passes, at 0, 1 and 2.
        result.Emulate().RunFor(2.5)
            .AssertVariable("outA", 11)
            .AssertVariable("outB", 0)
            .AssertVariable("outC", 6);
        result.AssertText("rule(\"Turret: every 0.25\")")
            .AssertText("For Global Variable(TurretEach, 1, Count Of(Global._classIndexes), 1);")
            .AssertText("If(Global._classIndexes[Global.TurretEach] == 1 && Global._objectVariable_0[Global.TurretEach] > 0);")
            .AssertText("Wait(0.25, Ignore Condition);")
            .AssertText("rule(\"Turret: Count\")");
    }

    [TestMethod("Object rules: the objects of a class that extends it too; its own rules only for its own; this and its methods; return")]
    public void Classes()
    {
        var result = Compile(Outputs + """
        class Turret
        {
            public Number Shots = 0;
            public virtual Number Power(): 1;
            rule every 1
            {
                if (Shots >= 2)
                    return;
                Shots += this.Power();
            }
        }
        class Sentry : Turret
        {
            public override Number Power(): 10;
            public Number Scans = 0;
            rule every 1
            {
                Scans += 1;
            }
        }
        globalvar Turret plain;
        globalvar Sentry sentry;
        rule: "Setup"
        {
            // The sentry first: its return goes on to the plain turret after it.
            sentry = new Sentry();
            plain = new Turret();
            Wait(2.5);
            outA = plain.Shots;
            outB = sentry.Shots;
            outC = sentry.Scans;
        }
        """).AssertOk().AssertNoWarnings();
        // sentry: 10, then return, which goes on to plain: 1, 2, then return. Sentry's own rule counts its passes.
        result.Emulate().RunFor(3)
            .AssertVariable("outA", 2)
            .AssertVariable("outB", 10)
            .AssertVariable("outC", 3);
        // Turret's rule runs for both classes' objects; Sentry's for Sentry's only.
        result.AssertText("Array Contains(Array(1, 2), Global._classIndexes[Global.TurretEach])")
            .AssertText("If(Global._classIndexes[Global.SentryEach] == 2);");
    }

    [TestMethod("Object rules: for self, a rule for each player whose player variable holds one; Event Player is the player")]
    public void ForAPlayer()
    {
        var result = Compile(Outputs + """
        playervar Drone self;
        playervar Number seen;
        class Drone
        {
            public Number Fuel = 10;
            rule for self every 0.5 if (Fuel > 0)
            {
                Fuel -= 1;
                // The player's own variable: Event Player is the player whose self this is.
                seen += 1;
            }
            rule: "Crashed" for self Event.OnDeath
            {
                Fuel = 0;
            }
        }
        rule: "Pilot" Event.OngoingPlayer
        {
            self = new Drone();
            Wait(1.25);
            outA = self.Fuel;
            outB = seen;
        }
        """).AssertOk().AssertNoWarnings();
        // Three times by then: at the start, 0.5 and 1 seconds.
        result.Emulate(null, TestUtils.HostName).RunFor(1.5).AssertVariable("outA", 7).AssertVariable("outB", 3);
        result.AssertText("rule(\"Drone: for self\")")
            .AssertText("Global._classIndexes[Event Player.self] == 1;")
            .AssertText("Global._objectVariable_0[Event Player.self] > 0;")
            .AssertText("Loop If Condition Is True;")
            .AssertText("rule(\"Drone: Crashed\")")
            .AssertText("Player Died;");
    }

    [TestMethod("Object rules: a player's rule's Team, a field as its interval, Team.All alone, and a disabled rule")]
    public void Settings()
    {
        Compile(Outputs + """
        playervar Drone self;
        class Drone
        {
            public Number Fuel = 10;
            public Number Delay = 0.5;
            rule for self every Delay Team.Team2 if (Fuel > 0)
            {
                Fuel -= 1;
            }
            rule: "Refuel" for self Team.All
            {
                Fuel += 1;
            }
            rule: "Watch" for self Player.Slot3
            {
                Fuel += 2;
            }
            disabled rule every 1
            {
                Fuel = 0;
            }
        }
        rule: "Pilot" Event.OngoingPlayer { self = new Drone(); }
        """).AssertOk().AssertNoWarnings()
            .AssertText("Team 2;")
            .AssertText("Wait(Global._objectVariable_1[Event Player.self], Ignore Condition);")
            .AssertText("rule(\"Drone: Refuel\")")
            .AssertText("Slot 3;")
            .AssertText("disabled rule(\"Drone: every 1\")");
    }

    [TestMethod("Object rules: what the conditions check is known in the actions, as in a rule")]
    public void NullChecks()
    {
        const string guard = """
        class Guard
        {
            public Player? Target;
            rule every 1 CONDITION
            {
                Heal(Target, null, 10);
            }
        }
        globalvar Guard guard;
        rule: "Setup" { guard = new Guard(); }
        """;
        Compile(Outputs + guard.Replace("CONDITION", "if (Target != null)")).AssertOk().AssertNoWarnings();
        Compile(Outputs + guard.Replace("CONDITION", "")).AssertSearchError("Target may be null here");
    }

    [TestMethod("Object rules: a class the code never uses has none in the workshop")]
    public void NoObjects()
    {
        var result = Compile(Outputs + """
        class Unused
        {
            public Number Count;
            rule every 1 { Count += 1; }
        }
        rule: "Nothing" { outA = 1; }
        """).AssertOk().AssertNoWarnings();
        // The workshop code, with its own rule (a crash while translating gives only its message).
        result.AssertText("rule(\"Nothing\")").AssertNoText("Unused:");
    }

    [TestMethod("Object rules: what each kind needs, where rules go, and what a global rule has, each with its message")]
    public void Mistakes()
    {
        var messages = Messages(Compile(Outputs + """
        playervar Number count;
        globalvar Drone pilot;
        class Drone
        {
            public Number Fuel;
            rule { Fuel = 1; }
            rule every 1 Event.OnDeath { Fuel = 2; }
            rule for missing { Fuel = 3; }
            rule for count { Fuel = 4; }
            rule for pilot { Fuel = 5; }
            rule every 1 { ApplyImpulse(EventPlayer(), Up(), 1, Relative.ToWorld, ContraryMotion.Cancel); }
            rule for self Event.OngoingGlobal { Fuel = 6; }
            rule every Fuel { Fuel = 7; }
            rule every "soon" { Fuel = 8; }
            public Number Refill() { Fuel = 10; return Fuel; }
            rule every 1 if (Refill() > 0) { Fuel = 9; }
            rule every 1 if (IsAlive(EventPlayer())) { Fuel = 10; }
            rule every 1 if ({ A: 1 }) { Fuel = 11; }
        }
        playervar Drone self;
        class Wing<T>
        {
            rule every 1 { }
        }
        struct Spot
        {
            public Number X;
            rule every 1 { }
        }
        record Stats(Number Hp)
        {
            rule every 1 { }
        }
        rule: "Top" every 1 { outA = 1; }
        """));
        string[] expected =
        [
            "A rule over every Drone runs on an interval: rule every 0.25 { ... }, or rule for self { ... } for the object a player variable holds",
            "A rule over every Drone is one loop, a global rule: Event, Team and Player go on a rule for a player variable's object, as in rule for self Event.OnDeath { ... }",
            "missing isn't a player variable: rule for missing runs for the object a player's missing holds, as in playervar Drone missing;",
            "count holds a Number, which can't be a Drone: give it the type Drone, as in playervar Drone count;",
            "pilot isn't a player variable: rule for pilot runs for the object a player's pilot holds, as in playervar Drone pilot;",
            "A restricted value of type 'Event Player' cannot be called in this rule.",
            "A rule for a player variable's object runs for each player: give it a player event, as in Event.OngoingPlayer",
            "Fuel is each Drone's own, and a rule over every Drone waits once for all of them: give it a number, or run it for a player variable's object, as in rule for self every Fuel",
            "Expected a value of type 'Number'",
            "The function 'Refill' cannot be used in a condition because it generates actions.",
            "The value of a condition cannot be a constant or parallel value",
            "Wing has type parameters, so it can't have rules: its objects of each type given would each need their own",
            "Rules run for a class's objects, and a struct's values aren't kept where a rule could find them: make Spot a class for its rules",
            "Rules run for a class's objects, and a struct's values aren't kept where a rule could find them: make Stats a class for its rules",
            "for and every go on a rule in a class, which runs for each of its objects: rule every 0.25 { ... } or rule for self { ... }",
        ];
        foreach (var message in expected)
            CollectionAssert.Contains(messages, message, string.Join("\n", messages));
        // Event Player in an action and in a condition.
        Assert.AreEqual(2, messages.Count(message => message == "A restricted value of type 'Event Player' cannot be called in this rule."), string.Join("\n", messages));
    }

    [TestMethod("Object rules: 'every' is still a name, and a rule setting called every still reads as one")]
    public void EveryIsAName()
    {
        Compile(Outputs + """
        globalvar Number every;
        Number Twice(Number every): every * 2;
        rule: "Names"
        {
            every = Twice(3);
            outA = every;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
            .AssertVariable("outA", 6);
        // every followed by a dot is a setting, which a rule can't have.
        var messages = Messages(Compile(Outputs + """rule: "Odd" every.Thing { outA = 1; }"""));
        CollectionAssert.Contains(messages, "Expected an enumerator of type 'Event', 'Team', or 'Player'.", string.Join("\n", messages));
        CollectionAssert.DoesNotContain(messages, ObjectRules.OnlyInClass);
    }

    [TestMethod("Object rules: 'for' and 'every' are keywords there, and for self is a use of self")]
    public void Editor()
    {
        string code = """
        playervar Drone self;
        class Drone
        {
            public Number Fuel;
            rule for self every 0.5 { Fuel -= 1; }
        }
        rule: "Pilot" Event.OngoingPlayer { self = new Drone(); }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int Line(string text) => Array.FindIndex(lines, line => line.Contains(text));
        int rule = Line("rule for self");
        foreach (var word in new[] { "for", "every" })
            Assert.IsTrue(file.GetSemanticTokens().Any(token => token.Range.Start.Line == rule && token.Range.Start.Character == lines[rule].IndexOf(word + " ")
                && token.TokenType == "keyword"), $"'{word}' is not a keyword");
        int declaration = Line("playervar Drone self");
        var key = file.Elements.KeyFromPosition(new DocPos(declaration, lines[declaration].IndexOf("self"))).key;
        Assert.IsNotNull(key);
        var uses = script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link => (link.Location.range.Start.Line, link.Location.range.Start.Character)).ToArray();
        CollectionAssert.Contains(uses, (rule, lines[rule].IndexOf("self")));
    }
}
