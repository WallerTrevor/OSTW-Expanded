using Deltin.Deltinteger.Emulator;

namespace Deltinteger.Tests;

/// <summary>Shows (Parse/Shows.cs): <c>show Name [for each player] [while (condition)] { create actions }</c>. What the
/// create actions make is there while the condition holds, for the game or for each player; the compiler keeps the
/// ids, destroys what they name when the condition stops holding or the player leaves, and makes it again. Each
/// behavior runs in every order the workshop might start rules in.</summary>
[TestClass]
public class ShowsTest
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

    static EmulateValue Players(params string[] names) => EmulateValue.From(names.Select(name => (EmulateValue)new EmulateValue.Player(name)));

    const string ShieldRing = """
        playervar Number shield;

        # The ring under each shielded player.
        show ShieldRing for each player while (EventPlayer().shield > 0)
        {
            CreateEffect(AllPlayers(), Effect.Ring, Color.SkyBlue, EventPlayer(), 2, EffectRev.VisibleToPositionAndRadius);
        }
        """;

    const string DoorSign = """
        globalvar Boolean doorLocked;
        globalvar Vector doorSpot;

        show DoorSign while (doorLocked)
        {
            CreateInWorldText(AllPlayers(), "Locked", doorSpot, 2, Clipping.ClipAgainstSurfaces, InworldTextRev.VisibleToPositionAndString);
            CreateIcon(AllPlayers(), doorSpot, Icon.Warning, IconRev.VisibleToAndPosition);
        }
        """;

    // ~ What they compile to ~

    [TestMethod("Shows: one for the game with no condition is just its create actions, with no ids kept")]
    public void GameShape()
    {
        Compile("""
        globalvar Number wave;
        show Scoreboard
        {
            CreateHudText(AllPlayers(), <"Wave <0>", wave>, null, null, Location.Top, 0, Color.White, Color.White, Color.White, HudTextRev.VisibleToAndString);
        }
        """).AssertOk().AssertNoWarnings()
            .AssertText("rule(\"Show: Scoreboard\")\n{\n    event\n    {\n        Ongoing - Global;\n    }\n\n    actions\n    {\n        Create HUD Text(All Players(All Teams), Custom String(\"Wave {0}\", Global.wave), Null, Null, Top, 0, Color(White), Color(White), Color(White), Visible To And String, Default Visibility);\n    }\n}")
            .AssertNoText("Last Text ID")
            .AssertNoText("Scoreboard\n")
            .AssertNoText("Player Left Match");
    }

    [TestMethod("Shows: with a condition, each id is kept in a variable of its own, destroyed when the condition stops holding, and made again")]
    public void GameWhileShape()
    {
        Compile(DoorSign).AssertOk().AssertNoWarnings()
            .AssertText("conditions\n    {\n        Global.doorLocked == True;\n    }")
            .AssertText("Create In-World Text(All Players(All Teams), Custom String(\"Locked\"), Global.doorSpot, 2, Clip Against Surfaces, Visible To Position and String, Color(White), Default Visibility);\n        Global.DoorSignText = Last Text ID;\n        Create Icon(All Players(All Teams), Global.doorSpot, Warning, Visible To And Position, Color(White), True);\n        Global.DoorSignIcon = Last Created Entity;\n        Wait Until(!Global.doorLocked, 9999);\n        Destroy In-World Text(Global.DoorSignText);\n        Destroy Icon(Global.DoorSignIcon);\n        Loop If Condition Is True;")
            .AssertNoText("Player Left Match");
    }

    [TestMethod("Shows: one create action keeps its id under the show's name; two of a kind are numbered")]
    public void IdNames()
    {
        Compile("""
        globalvar Boolean on;
        show Glow while (on)
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
        }
        show Pair while (on)
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
            CreateEffect(AllPlayers(), Effect.Ring, Color.Blue, Vector(0, 0, 0), 2);
            CreateBeamEffect(AllPlayers(), BeamType.GoodBeam, Vector(0, 0, 0), Vector(0, 5, 0), Color.Green);
            CreateProgressBarHudText(AllPlayers(), 50, "Half");
        }
        """).AssertOk()
            .AssertText("Global.Glow = Last Created Entity;")
            .AssertText("Global.PairEffect = Last Created Entity;")
            .AssertText("Global.PairEffect2 = Last Created Entity;")
            .AssertText("Global.PairBeam = Last Created Entity;")
            .AssertText("Global.PairBar = Last Text ID;")
            .AssertText("Destroy Effect(Global.PairBeam);")
            .AssertText("Destroy Progress Bar HUD Text(Global.PairBar);");
    }

    [TestMethod("Shows: for each player, ids go in arrays beside whose they are, and a player's are found by their place")]
    public void PlayerShape()
    {
        Compile(ShieldRing).AssertOk().AssertNoWarnings()
            .AssertText("rule(\"Initial Global\")\n{\n    event\n    {\n        Ongoing - Global;\n    }\n\n    actions\n    {\n        Global.ShieldRing = Empty Array;\n        Global.ShieldRingOwners = Empty Array;\n    }\n}")
            .AssertText("Ongoing - Each Player;\n        All;\n        All;\n    }\n\n    conditions\n    {\n        Event Player.shield > 0;\n    }")
            .AssertText("Create Effect(All Players(All Teams), Ring, Color(Sky Blue), Event Player, 2, Visible To Position and Radius);\n        Modify Global Variable(ShieldRing, Append To Array, Last Created Entity);\n        Modify Global Variable(ShieldRingOwners, Append To Array, Event Player);\n        Wait Until(!(Event Player.shield > 0), 9999);\n        Destroy Effect(Global.ShieldRing[Index Of Array Value(Global.ShieldRingOwners, Event Player)]);\n        Modify Global Variable(ShieldRing, Remove From Array By Index, Index Of Array Value(Global.ShieldRingOwners, Event Player));\n        Modify Global Variable(ShieldRingOwners, Remove From Array By Value, Event Player);\n        Loop If Condition Is True;");
    }

    [TestMethod("Shows: one rule cleans up after players who leave, for every show made for each player")]
    public void LeftShape()
    {
        Compile(ShieldRing + """

        show Nameplate for each player
        {
            CreateInWorldText(AllPlayers(), EventPlayer(), EventPlayer(), 1, Clipping.ClipAgainstSurfaces, InworldTextRev.VisibleToPositionAndString);
        }
        """).AssertOk()
            .AssertText("Create In-World Text(All Players(All Teams), Event Player, Event Player, 1, Clip Against Surfaces, Visible To Position and String, Color(White), Default Visibility);\n        Modify Global Variable(Nameplate, Append To Array, Last Text ID);\n        Modify Global Variable(NameplateOwners, Append To Array, Event Player);\n    }")
            .AssertText("rule(\"Show: a player left\")\n{\n    event\n    {\n        Player Left Match;\n        All;\n        All;\n    }\n\n    actions\n    {\n        For Global Variable(ShowLeftIndex, 0, Count Of(Global.ShieldRingOwners), 1);\n            If(!Entity Exists(Global.ShieldRingOwners[Global.ShowLeftIndex]));\n                Destroy Effect(Global.ShieldRing[Global.ShowLeftIndex]);\n            End;\n        End;\n        Global.ShieldRing = Filtered Array(Global.ShieldRing, Entity Exists(Global.ShieldRingOwners[Current Array Index]));\n        Global.ShieldRingOwners = Filtered Array(Global.ShieldRingOwners, Entity Exists(Current Array Element));\n        For Global Variable(ShowLeftIndex, 0, Count Of(Global.NameplateOwners), 1);\n            If(!Entity Exists(Global.NameplateOwners[Global.ShowLeftIndex]));\n                Destroy In-World Text(Global.Nameplate[Global.ShowLeftIndex]);\n            End;\n        End;\n        Global.Nameplate = Filtered Array(Global.Nameplate, Entity Exists(Global.NameplateOwners[Current Array Index]));\n        Global.NameplateOwners = Filtered Array(Global.NameplateOwners, Entity Exists(Current Array Element));\n    }\n}");
    }

    [TestMethod("Shows: a show with nothing in it is a warning, and makes no rule")]
    public void EmptyShow()
    {
        Compile("""
        show Nothing for each player { }
        """).AssertOk().AssertSearchError("Nothing shows nothing: add a create action").AssertNoText("Show:");
    }

    // ~ What they do ~

    [TestMethod("Shows: one for the game is made while its condition holds, destroyed when it stops, and made again")]
    public void GameWhileRuns()
    {
        InEveryTiming(Compile(DoorSign), emulation => emulation
            .Tick(3).AssertEntities(0)
            .SetVariable("doorLocked", true).Tick(2).AssertEntities(2).AssertEntities(1, "In-World Text").AssertEntities(1, "Icon")
            .SetVariable("doorLocked", false).Tick(2).AssertEntities(0)
            .SetVariable("doorLocked", true).Tick(2).AssertEntities(2)
            .Tick(5).AssertEntities(2));
    }

    [TestMethod("Shows: one for each player is made for each player its condition holds for, and only theirs goes when it stops")]
    public void PlayerWhileRuns()
    {
        // Entities are numbered as they are made (1, 2, 3...): ShieldRing says whose are left.
        InEveryTiming(Compile(ShieldRing), emulation => emulation
            .AddPlayer("ana").AddPlayer("bob").Tick(2).AssertEntities(0)
            .SetPlayerVariable("ana", "shield", 50).Tick(2).AssertEntities(1).AssertVariable("ShieldRingOwners", Players("ana"))
            .SetPlayerVariable("bob", "shield", 20).Tick(2).AssertEntities(2).AssertVariable("ShieldRingOwners", Players("ana", "bob"))
            .AssertVariable("ShieldRing", new EmulateValue[] { 1, 2 })
            .SetPlayerVariable("ana", "shield", 0).Tick(2).AssertEntities(1).AssertVariable("ShieldRingOwners", Players("bob"))
            .AssertVariable("ShieldRing", new EmulateValue[] { 2 })
            .SetPlayerVariable("ana", "shield", 10).Tick(2).AssertEntities(2).AssertVariable("ShieldRingOwners", Players("bob", "ana"))
            .AssertVariable("ShieldRing", new EmulateValue[] { 2, 3 })
            // The later one's goes first: found by its place in the arrays, not taken from the front.
            .SetPlayerVariable("ana", "shield", 0).Tick(2).AssertEntities(1).AssertVariable("ShieldRingOwners", Players("bob"))
            .AssertVariable("ShieldRing", new EmulateValue[] { 2 })
            .SetPlayerVariable("ana", "shield", 10).Tick(2).AssertEntities(2)
            .SetPlayerVariable("bob", "shield", 0).SetPlayerVariable("ana", "shield", 0).Tick(2).AssertEntities(0)
            .AssertVariable("ShieldRingOwners", Players()).AssertVariable("ShieldRing", Players()));
    }

    [TestMethod("Shows: a player who joins later gets theirs; one who leaves has theirs destroyed and dropped, the others' stay")]
    public void JoinAndLeave()
    {
        InEveryTiming(Compile(ShieldRing + """

        show Nameplate for each player
        {
            CreateInWorldText(AllPlayers(), EventPlayer(), EventPlayer(), 1, Clipping.ClipAgainstSurfaces, InworldTextRev.VisibleToPositionAndString);
        }
        """), emulation => emulation
            .AddPlayer("ana").Tick(2).AssertEntities(1, "In-World Text")
            .AddPlayer("bob").AddPlayer("cid").Tick(2).AssertEntities(3, "In-World Text").AssertVariable("NameplateOwners", Players("ana", "bob", "cid"))
            .SetPlayerVariable("bob", "shield", 5).SetPlayerVariable("cid", "shield", 5).Tick(2).AssertEntities(2, "Effect")
            .RemovePlayer("bob").Tick(2)
            .AssertEntities(2, "In-World Text").AssertEntities(1, "Effect")
            .AssertVariable("NameplateOwners", Players("ana", "cid")).AssertVariable("ShieldRingOwners", Players("cid"))
            .SetPlayerVariable("cid", "shield", 0).Tick(2).AssertEntities(0, "Effect").AssertVariable("ShieldRingOwners", Players())
            .RemovePlayer("ana").RemovePlayer("cid").Tick(2).AssertEntities(0)
            .AssertVariable("NameplateOwners", Players()).AssertVariable("Nameplate", Players()));
    }

    [TestMethod("Shows: one that holds while a player is alive goes when they die and comes back when they respawn")]
    public void WhileAlive()
    {
        // The emulator has no deaths: a variable stands in for Is Alive.
        InEveryTiming(Compile("""
        playervar Boolean alive;
        show Halo for each player while (EventPlayer().alive)
        {
            CreateIcon(AllPlayers(), EventPlayer(), Icon.Halo, IconRev.VisibleToAndPosition);
            CreateEffect(AllPlayers(), Effect.Ring, Color.Yellow, EventPlayer(), 1);
        }
        """), emulation => emulation
            .AddPlayer("ana").SetPlayerVariable("ana", "alive", true).Tick(2).AssertEntities(2)
            .SetPlayerVariable("ana", "alive", false).Tick(2).AssertEntities(0).AssertVariable("HaloIcon", Players()).AssertVariable("HaloEffect", Players())
            .SetPlayerVariable("ana", "alive", true).Tick(2).AssertEntities(2).AssertVariable("HaloOwners", Players("ana")));
    }

    // ~ Checks ~

    [TestMethod("Shows: a statement that isn't a create action is an error")]
    public void OnlyCreates()
    {
        Compile("""
        globalvar Number wave;
        show Busy
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
            wave = 2;
        }
        """).AssertSearchError("A show holds create actions only");
        Compile("""
        show Busy
        {
            SmallMessage(AllPlayers(), "Hi");
        }
        """).AssertSearchError("A show holds create actions only");
        Compile("""
        show Busy
        {
            StartDamageOverTime(AllPlayers(), null, 5, 10);
        }
        """).AssertSearchError("A show holds create actions only");
    }

    [TestMethod("Shows: one for the game can't use Event Player; one for each player can")]
    public void EventPlayerUse()
    {
        Compile("""
        show Mine
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, EventPlayer(), 1);
        }
        """).AssertSearchError("Event Player");
        Compile("""
        playervar Boolean ready;
        show Mine while (EventPlayer().ready)
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
        }
        """).AssertSearchError("Event Player");
        Compile("""
        playervar Boolean ready;
        show Mine for each player while (EventPlayer().ready)
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, EventPlayer(), 1);
        }
        """).AssertOk();
    }

    [TestMethod("Shows: a condition can't run actions, a method's x++ among them, and is a value")]
    public void ConditionWithActions()
    {
        const string message = "A show's condition is checked as the game runs, so it can't run actions";
        Compile("""
        show Mine while (CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1) != null)
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
        }
        """).AssertSearchError(message);
        // x++ in a method is an action, as x += 1 is (RuleTest.IncrementInCondition).
        Compile("""
        globalvar Number count;
        Boolean Bump() { count++; return count > 2; }
        show Mine while (Bump())
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
        }
        """).AssertSearchError(message);
        Compile("""
        show Mine while (EffectRev.Color)
        {
            CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
        }
        """).AssertSearchError("The value of a condition cannot be a constant or parallel value");
    }

    [TestMethod("Shows: two shows can't share a name, and a show goes outside classes")]
    public void Placement()
    {
        Compile("""
        show Twice { CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1); }
        show Twice { CreateEffect(AllPlayers(), Effect.Ring, Color.Red, Vector(0, 0, 0), 1); }
        """).AssertSearchError("There is already a show named Twice");
        Compile("""
        class Turret
        {
            show Glow { CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1); }
        }
        """).AssertSearchError("Shows go at the top of a file, outside classes and structs");
        Compile("""
        show Half for each { CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1); }
        """).AssertSearchError("Write 'for each player', or nothing for one for the game");
    }

    [TestMethod("Shows: everyone seeing it with Visible To worked out once is a warning: players who join later wouldn't")]
    public void JoinersWarning()
    {
        const string warning = "Players who join after it is made won't see it";
        string Show(string create) => $$"""
            show Seen for each player
            {
                {{create}}
            }
            """;
        Compile(Show("CreateInWorldText(AllPlayers(), \"Hi\", EventPlayer(), 1, Clipping.ClipAgainstSurfaces, InworldTextRev.String);")).AssertOk().AssertSearchError(warning);
        Compile(Show("CreateIcon(AllLivingPlayers(), EventPlayer(), Icon.Warning, IconRev.Position);")).AssertOk().AssertSearchError(warning);
        Compile(Show("CreateEffect(Reevaluation: EffectRev.PositionAndRadius, Type: Effect.Ring, Position: EventPlayer());")).AssertOk().AssertSearchError(warning);
        // Reevaluated, seen by one player, or with the workshop's reevaluation (which has Visible To in it): no warning.
        Compile(Show("CreateInWorldText(AllPlayers(), \"Hi\", EventPlayer(), 1, Clipping.ClipAgainstSurfaces, InworldTextRev.VisibleToPositionAndString);")).AssertOk().AssertNoWarnings();
        Compile(Show("CreateHudText(EventPlayer(), \"Hi\", null, null, Location.Top, 0, Color.White, Color.White, Color.White, HudTextRev.String);")).AssertOk().AssertNoWarnings();
        Compile(Show("CreateEffect(AllPlayers(), Effect.Ring, Color.Red, EventPlayer(), 1);")).AssertOk().AssertNoWarnings();
    }

    [TestMethod("Shows: a show can be in a namespace, where its name is the namespace's")]
    public void InNamespace()
    {
        Compile("""
        globalvar Boolean on;
        namespace Shapes
        {
            show Splash while (on)
            {
                CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
            }
        }
        """).AssertOk().AssertText("rule(\"Show: Splash\")").AssertText("Global.Splash = Last Created Entity;");
        // One at the top of a file with the same name is another show.
        Compile("""
        globalvar Boolean on;
        namespace Shapes
        {
            show Splash while (on) { CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1); }
        }
        show Splash while (on) { CreateEffect(AllPlayers(), Effect.Ring, Color.Blue, Vector(0, 0, 0), 2); }
        """).AssertOk().AssertText("Create Effect(All Players(All Teams), Sphere").AssertText("Create Effect(All Players(All Teams), Ring");
    }

    [TestMethod("Shows: show is still a name everywhere else")]
    public void OldNamesStillWork()
    {
        Compile("""
        globalvar Number show;
        class Lamp
        {
            public Number brightness;
        }
        Number Twice(Number value) { return value * 2; }
        rule: "Go"
        {
            show = Twice(show + 1);
            Number each = show;
            Number player = each;
        }
        """).AssertOk().AssertText("Global.show = Global.value * 2;").AssertText("Global.each = Global.show;");

        // A type named show: its properties, with get or set first, at the top or in a class.
        const string type = """
            class show { public Number size; }
            globalvar show held;

            """;
        Compile(type + """
        show Current { get: held; }
        rule: "Go" { held = new show(); held.size = Current.size + 1; }
        """).AssertOk();
        Compile(type + """
        show Current { set { held = value; } get: held; }
        rule: "Go" { Current = new show(); }
        """).AssertOk();
        Compile(type + """
        show Current { private set { held = value; } get: held; }
        rule: "Go" { Current = new show(); }
        """).AssertOk();
        Compile(type + """
        class Box { show inner; show Inner { get: inner; } }
        """).AssertOk();
        // A vanilla variable's name after it: a variable, which needs globalvar.
        Compile(type + """
        show other {"Other"};
        """).AssertSearchError("Expected the globalvar, playervar or teamvar attribute");
    }
}
