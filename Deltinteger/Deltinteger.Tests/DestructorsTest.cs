using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Destructors and owned entities (Parse/Destructors.cs): <c>destructor() { ... }</c> runs when delete deletes an
/// object of its class, while the object's fields can still be read; an owned field (<c>owned Any glow;</c>) holds what
/// a create action made, and delete destroys it with the matching action. A class runs its destructor, then destroys
/// what its owned fields hold, then the class it extends does the same. The emulator counts the entities left.
/// </summary>
[TestClass]
public class DestructorsTest
{
    static int Count(string code, string text) => Regex.Matches(code, Regex.Escape(text)).Count;

    /// <summary>A zone with an effect and a HUD text, made by its constructor; its destructor logs its size.</summary>
    const string Zones = """
    globalvar Number log;
    class Zone
    {
        public Number size;
        owned Any glow;
        owned Any label;
        public constructor(Number size)
        {
            this.size = size;
            glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), size);
            label = CreateHudText(AllPlayers(), "zone");
        }
        # Logs the zone's size.
        destructor()
        {
            log = log * 10 + size;
        }
    }

    """;

    [TestMethod("Destructors: delete runs the destructor and destroys what owned fields hold; other objects keep theirs")]
    public void OwnedAndDestructor()
    {
        var result = Compile(Zones + """
        globalvar Zone small;
        globalvar Zone big;
        rule: "Make two, delete one"
        {
            small = new Zone(3);
            big = new Zone(7);
            delete small;
        }
        """).AssertOk();
        result.EmulateTick()
        .AssertVariable("log", 3)
        .AssertEntities(1, "Effect")
        .AssertEntities(1, "HUD Text")
        .AssertEntities(2);
        // Every class a Zone can be has the one cleanup: it runs without checking the object's class.
        Assert.AreEqual(0, Count(result.Code, "If(Global._classIndexes["), result.Code);
        Assert.AreEqual(0, Count(result.Code, "Skip("), result.Code);
    }

    [TestMethod("Destructors: the destructor reads the fields before they are cleared, and runs once")]
    public void FieldsReadOnce()
    {
        Compile(Zones + """
        globalvar Zone zone;
        globalvar Number sizeAfter;
        rule: "Delete twice"
        {
            zone = new Zone(4);
            delete zone;
            delete zone;
            sizeAfter = zone.size;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 4)
        .AssertVariable("sizeAfter", 0)
        .AssertEntities(0);
    }

    [TestMethod("Destructors: deleting null runs nothing")]
    public void NullDeletesNothing()
    {
        Compile(Zones + """
        globalvar Zone zone;
        globalvar Zone none;
        rule: "Delete null"
        {
            zone = new Zone(5);
            delete none;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 0)
        .AssertEntities(2);
    }

    [TestMethod("Destructors: a class's destructor, its owned fields, then the class it extends")]
    public void Order()
    {
        var result = Compile("""
        globalvar Number log;
        class Shape
        {
            protected owned Any outline;
            destructor() { log = log * 10 + 1; }
        }
        class Square : Shape
        {
            protected owned Any marker;
            destructor() { log = log * 10 + 2; }
        }
        class Tile : Square
        {
            owned Any label;
            public constructor()
            {
                outline = CreateEffect(AllPlayers(), Effect.Ring, Color.Blue, Vector(0, 0, 0), 2);
                marker = CreateIcon(AllPlayers(), Vector(0, 0, 0));
                label = CreateHudText(AllPlayers(), "tile");
            }
            destructor() { log = log * 10 + 3; }
        }
        globalvar Tile tile;
        rule: "Delete"
        {
            tile = new Tile();
            delete tile;
        }
        """).AssertOk();
        result.EmulateTick().AssertVariable("log", 321).AssertEntities(0);

        // In the code: 3, the text, 2, the icon, 1, the effect, with no check of the class (only a Tile can be one).
        string code = result.Code;
        int[] order = [
            code.IndexOf("log * 10 + 3"), code.IndexOf("Destroy HUD Text"),
            code.IndexOf("log * 10 + 2"), code.IndexOf("Destroy Icon"),
            code.IndexOf("log * 10 + 1"), code.IndexOf("Destroy Effect")];
        CollectionAssert.AreEqual(order.OrderBy(index => index).ToArray(), order, code);
        Assert.IsTrue(order.All(index => index > 0), code);
        Assert.AreEqual(0, Count(code, "Skip("), code);
    }

    [TestMethod("Classes: in three levels of classes, each class's fields have variables of their own")]
    public void ThreeLevels()
    {
        // Classes are placed in the order they are first used: Tile, the last, was placed before Square, and their
        // fields shared a variable (fixed in ClassWorkshopInitializer.cs).
        var result = Compile("""
        class Shape { protected Number outline; }
        class Square : Shape { protected Number marker; }
        class Tile : Square
        {
            Number label;
            public constructor()
            {
                outline = 1;
                marker = 2;
                label = 3;
            }
            public Number Sum() { return outline * 100 + marker * 10 + label; }
        }
        globalvar Tile tile;
        globalvar Number sum;
        rule: "Make"
        {
            tile = new Tile();
            sum = tile.Sum();
        }
        """).AssertOk();
        result.EmulateTick().AssertVariable("sum", 123);
        StringAssert.Contains(result.Code, "_objectVariable_2");
    }

    /// <summary>Enemies of three classes: each runs its own cleanup, then the base class's.</summary>
    const string Enemies = """
    globalvar Number log;
    class Enemy
    {
        protected owned Any marker;
        destructor() { log = log * 10 + 1; }
    }
    class Zombie : Enemy
    {
        owned Any label;
        public constructor()
        {
            marker = CreateIcon(AllPlayers(), Vector(0, 0, 0));
            label = CreateInWorldText(AllPlayers(), "zombie", Vector(0, 0, 0));
        }
        destructor() { log = log * 10 + 2; }
    }
    class Boss : Enemy
    {
        public constructor() { marker = CreateIcon(AllPlayers(), Vector(0, 0, 0)); }
        destructor() { log = log * 10 + 3; }
    }
    class Runner : Enemy
    {
        public constructor() { marker = CreateIcon(AllPlayers(), Vector(0, 0, 0)); }
    }
    globalvar Enemy[] enemies;

    """;

    [TestMethod("Destructors: deleting through the base class runs the cleanup of the object's own class")]
    public void ByClass()
    {
        var result = Compile(Enemies + """
        rule: "Delete each"
        {
            enemies = [new Zombie(), new Boss(), new Runner()];
            delete enemies[0];
            delete enemies[1];
            delete enemies[2];
        }
        """).AssertOk();
        result.EmulateTick().AssertVariable("log", 21311).AssertEntities(0);
        // Three cleanups: a switch on the class at each delete.
        Assert.AreEqual(3, Count(result.Code, "Index Of Array Value(Array("), result.Code);
    }

    [TestMethod("Destructors: deleting through an interface or Any runs the class's cleanup; a class without one runs nothing")]
    public void ByInterfaceAndAny()
    {
        Compile("""
        globalvar Number log;
        interface Breakable { void Break(); }
        class Crate : Breakable
        {
            owned Any glow;
            public constructor() { glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Green, Vector(0, 0, 0), 1); }
            public void Break() { }
            destructor() { log = log * 10 + 4; }
        }
        class Barrel : Breakable
        {
            public void Break() { }
        }
        globalvar Breakable[] things;
        globalvar Any thing;
        rule: "Delete"
        {
            things = [new Barrel(), new Crate()];
            delete things[0];
            delete things[1];
            thing = new Crate();
            delete thing;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 44)
        .AssertEntities(0);
    }

    [TestMethod("Destructors: a class whose destructor runs no actions doesn't run the next class's")]
    public void QuietCase()
    {
        // Quiet's case of the switch has no actions: it must end there, not fall into Loud's.
        Compile("""
        globalvar Number log;
        class Quiet { destructor() { { } } }
        class Loud { destructor() { log += 1; } }
        globalvar Any first;
        globalvar Any second;
        rule: "Delete both"
        {
            first = new Quiet();
            second = new Loud();
            delete first;
            delete second;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 1);
    }

    [TestMethod("Destructors: a destructor that changes the deleted variable still deletes its own object")]
    public void KeepsTheObject()
    {
        var result = Compile("""
        globalvar Number log;
        globalvar Zone first;
        globalvar Zone second;
        globalvar Zone copy;
        class Zone
        {
            public Number size;
            owned Any glow;
            public constructor(Number size)
            {
                this.size = size;
                glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), size);
            }
            destructor()
            {
                log = log * 10 + size;
                first = second;
            }
        }
        globalvar Number firstSize;
        globalvar Number secondSize;
        globalvar Number copySize;
        rule: "Delete"
        {
            first = new Zone(3);
            second = new Zone(7);
            copy = first;
            delete first;
            firstSize = first.size;
            secondSize = second.size;
            copySize = copy.size;
        }
        """).AssertOk();
        result.EmulateTick()
        .AssertVariable("log", 3)
        .AssertVariable("firstSize", 7)
        .AssertVariable("secondSize", 7)
        .AssertVariable("copySize", 0)
        .AssertEntities(1);
        // The object is kept in a variable before the destructor runs.
        Assert.AreEqual(1, Count(result.Code, "_extendedGlobalCollection[0] = Global.first;"), result.Code);
    }

    [TestMethod("Destructors: a local, this, or a delete with only owned fields needs no kept variable")]
    public void SteadyNeedsNoVariable()
    {
        var withLocal = Compile(Zones + """
        rule: "Delete a local"
        {
            define zone = new Zone(2);
            delete zone;
        }
        """).AssertOk();
        withLocal.EmulateTick().AssertVariable("log", 2).AssertEntities(0);
        Assert.AreEqual(0, Count(withLocal.Code, "_extendedGlobalCollection"), withLocal.Code);

        var withThis = Compile(Zones.Replace("destructor()", "public void Remove() { delete this; }\n    destructor()") + """
        globalvar Zone zone;
        rule: "Remove"
        {
            zone = new Zone(6);
            zone.Remove();
        }
        """).AssertOk();
        withThis.EmulateTick().AssertVariable("log", 6).AssertEntities(0);
        Assert.AreEqual(0, Count(withThis.Code, "_extendedGlobalCollection"), withThis.Code);

        var ownedOnly = Compile("""
        class Marker
        {
            owned Any icon;
            public constructor() { icon = CreateIcon(AllPlayers(), Vector(0, 0, 0)); }
        }
        globalvar Marker marker;
        rule: "Delete"
        {
            marker = new Marker();
            delete marker;
        }
        """).AssertOk();
        ownedOnly.EmulateTick().AssertEntities(0);
        Assert.AreEqual(0, Count(ownedOnly.Code, "_extendedGlobalCollection"), ownedOnly.Code);
        StringAssert.Contains(ownedOnly.Code, "Destroy Icon(Global._objectVariable_0[Global.marker]);");
    }

    [TestMethod("Destructors: a class with neither compiles its deletes as before, and so does an empty destructor")]
    public void NothingChanges()
    {
        const string program = """
        class Plain
        {
            public Number value = 1;
            // DESTRUCTOR
        }
        globalvar Plain plain;
        rule: "Delete"
        {
            plain = new Plain();
            delete plain;
        }
        """;
        var before = Compile(program).AssertOk();
        var empty = Compile(program.Replace("// DESTRUCTOR", "destructor() { }")).AssertOk();
        Assert.AreEqual(before.Code, empty.Code);
        StringAssert.Contains(before.Code, "If(Global.plain);");
    }

    [TestMethod("Destructors: an owned field's starting value, null, and a create action in a method")]
    public void SetOtherWays()
    {
        Compile("""
        class Light
        {
            owned Any glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Yellow, Vector(0, 0, 0), 1);
            owned Any label;
            public void Show() { label = CreateHudText(AllPlayers(), "light"); }
            public void Hide()
            {
                DestroyHudText(label);
                label = null;
            }
        }
        globalvar Light light;
        globalvar Light other;
        rule: "Make and delete"
        {
            light = new Light();
            other = new Light();
            light.Show();
            light.Hide();
            light.Show();
            other.Show();
            other.Hide();
            delete light;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
        .AssertEntities(1, "Effect")
        .AssertEntities(0, "HUD Text");
    }

    [TestMethod("Destructors: every kind of entity is destroyed with its action; a dummy bot only if it is still there")]
    public void EveryKind()
    {
        var result = Compile("""
        class Everything
        {
            owned Any effect; owned Any beam; owned Any projectile; owned Any icon; owned Any hud; owned Any inWorld;
            owned Any barHud; owned Any barInWorld; owned Any damageOverTime; owned Any healOverTime;
            owned Any damageModification; owned Any healingModification; owned Any pool; owned Any assist; owned Player bot;
            public constructor()
            {
                effect = CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
                beam = CreateBeamEffect(AllPlayers(), BeamType.GoodBeam, Vector(0, 0, 0), Vector(1, 0, 0));
                projectile = CreateProjectileEffect(AllPlayers(), ProjectileType.OrbProjectile, null, Vector(0, 0, 0));
                icon = CreateIcon(AllPlayers(), Vector(0, 0, 0));
                hud = CreateHudText(AllPlayers(), "hud");
                inWorld = CreateInWorldText(AllPlayers(), "text", Vector(0, 0, 0));
                barHud = CreateProgressBarHudText(AllPlayers(), 50);
                barInWorld = CreateProgressBarInWorldText(AllPlayers(), 50, "bar", Vector(0, 0, 0));
                damageOverTime = StartDamageOverTime(HostPlayer(), null);
                healOverTime = StartHealOverTime(HostPlayer(), null);
                damageModification = StartDamageModification(HostPlayer());
                healingModification = StartHealingModification(HostPlayer());
                pool = AddHealthPoolToPlayer(HostPlayer());
                assist = StartAssist(HostPlayer());
                bot = CreateDummyBot();
            }
        }
        globalvar Everything everything;
        globalvar Number made;
        rule: "Make and delete"
        {
            everything = new Everything();
            made = 1;
            delete everything;
        }
        """).AssertOk();
        result.Emulate().Tick().AssertEntities(0);

        string[] destroys = [
            "Destroy Effect(", "Destroy Icon(", "Destroy HUD Text(", "Destroy In-World Text(", "Destroy Progress Bar HUD Text(",
            "Destroy Progress Bar In-World Text(", "Stop Damage Over Time(", "Stop Heal Over Time(", "Stop Damage Modification(",
            "Stop Healing Modification(", "Remove Health Pool From Player(", "Stop Assist("];
        foreach (var destroy in destroys)
            StringAssert.Contains(result.Code, destroy);
        Assert.AreEqual(3, Count(result.Code, "Destroy Effect("), result.Code);
        StringAssert.Contains(result.Code, "If(Entity Exists(Global._objectVariable_14[Global.everything]));");
        StringAssert.Contains(result.Code, "Destroy Dummy Bot(Team Of(Global._objectVariable_14[Global.everything]), Slot Of(Global._objectVariable_14[Global.everything]));");
    }

    [TestMethod("Destructors: a destructor can delete objects of other classes")]
    public void DeletesOthers()
    {
        Compile("""
        globalvar Number log;
        class Label
        {
            owned Any text;
            public constructor() { text = CreateInWorldText(AllPlayers(), "label", Vector(0, 0, 0)); }
            destructor() { log = log * 10 + 2; }
        }
        class Zone
        {
            Label label;
            owned Any glow;
            public constructor()
            {
                label = new Label();
                glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
            }
            destructor()
            {
                log = log * 10 + 1;
                delete label;
            }
        }
        globalvar Zone zone;
        rule: "Delete"
        {
            zone = new Zone();
            delete zone;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 12)
        .AssertEntities(0);
    }

    [TestMethod("Destructors: 'return' ends the destructor, and what owned fields hold is still destroyed")]
    public void ReturnEndsEarly()
    {
        Compile(Zones.Replace("log = log * 10 + size;", "if (size > 5) return;\n        log = log * 10 + size;") + """
        globalvar Zone big;
        globalvar Zone small;
        rule: "Delete"
        {
            big = new Zone(9);
            small = new Zone(2);
            delete big;
            delete small;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 2)
        .AssertEntities(0);
    }

    [TestMethod("Destructors: a destructor with a subroutine name runs as that subroutine, with each object")]
    public void Subroutine()
    {
        var result = Compile(Zones.Replace("destructor()", "destructor() \"Zone cleanup\"") + """
        globalvar Zone first;
        globalvar Zone second;
        rule: "Delete"
        {
            first = new Zone(3);
            second = new Zone(8);
            delete first;
            delete second;
        }
        """).AssertOk();
        result.EmulateTick().AssertVariable("log", 38).AssertEntities(0);
        Assert.AreEqual(1, Count(result.Code, "log * 10"), result.Code);
        Assert.AreEqual(2, Count(result.Code, "Call Subroutine(Zone_destructor);"), result.Code);
        StringAssert.Contains(result.Code, "rule(\"Zone cleanup\")");
    }

    [TestMethod("Destructors: an abstract class's destructor runs for the classes that extend it, and a generic class's for each type")]
    public void AbstractAndGeneric()
    {
        var result = Compile("""
        globalvar Number log;
        abstract class Pickup
        {
            protected owned Any glow;
            destructor() { log = log * 10 + 1; }
        }
        class Medkit : Pickup
        {
            public constructor() { glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Green, Vector(0, 0, 0), 1); }
            destructor() { log = log * 10 + 3; }
        }
        class Box<T>
        {
            public T value;
            owned Any label;
            public constructor(T value)
            {
                this.value = value;
                label = CreateHudText(AllPlayers(), "box");
            }
            destructor() { log = log * 10 + 2; }
        }
        globalvar Pickup pickup;
        globalvar Box<Number> numbers;
        globalvar Box<String> words;
        rule: "Delete"
        {
            pickup = new Medkit();
            numbers = new Box<Number>(5);
            words = new Box<String>("five");
            delete pickup;
            delete numbers;
            delete words;
        }
        """).AssertOk();
        result.EmulateTick()
        .AssertVariable("log", 3122)
        .AssertEntities(0);
        // No object is a Pickup itself, so a Pickup is always a Medkit: no check of its class.
        Assert.AreEqual(0, Count(result.Code, "Index Of Array Value(Array("), result.Code);
    }

    [TestMethod("Destructors: a generic class's destructor knows its type arguments, structs included")]
    public void GenericStruct()
    {
        Compile("""
        globalvar Number log;
        struct Pair { public Number a; public Number b; }
        class Box<T>
        {
            public T value;
            public constructor(T value) { this.value = value; }
            destructor()
            {
                define kept = value;
                define copies = [kept, value, kept];
                log = copies.Length;
            }
        }
        globalvar Box<Pair> pairs;
        rule: "Delete"
        {
            pairs = new Box<Pair>({ a: 1, b: 2 });
            delete pairs;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 3);
    }

    [TestMethod("Destructors: one cleanup for several classes, but not every class, checks the class once")]
    public void OneCleanupForSome()
    {
        var result = Compile("""
        globalvar Number log;
        class Plain { public Number size; }
        class Base { destructor() { log += 1; } }
        class Left : Base { }
        class Right : Base { }
        globalvar Any[] things;
        rule: "Delete"
        {
            things = [new Plain(), new Base(), new Left(), new Right()];
            delete things[0];
            delete things[1];
            delete things[2];
            delete things[3];
        }
        """).AssertOk();
        result.EmulateTick().AssertVariable("log", 3);
        // Base, Left and Right share the one cleanup: an If on the object's class, not a switch.
        Assert.AreEqual(0, Count(result.Code, "Index Of Array Value(Array("), result.Code);
    }

    [TestMethod("Destructors: deletes in a player rule and with class generations")]
    public void PlayerRuleAndGenerations()
    {
        Compile(Zones + """
        playervar Zone zone;
        rule: "Each player"
        Event.OngoingPlayer
        {
            zone = new Zone(2);
            delete zone;
        }
        """).AssertOk().Emulate(null, "host", "guest").Tick()
        .AssertVariable("log", 22)
        .AssertEntities(0);

        Compile(Zones + """
        globalvar Zone zone;
        rule: "Delete twice"
        {
            zone = new Zone(4);
            delete zone;
            delete zone;
        }
        """, classGenerations: true).AssertOk().EmulateTick()
        .AssertVariable("log", 4)
        .AssertEntities(0)
        .AssertSearchLog("Attempted to delete invalid reference");
    }

    [TestMethod("Classes: a '#' comment before a constructor or destructor is its documentation")]
    public void Comments()
    {
        const string code = """
        globalvar Number log;
        class Zone
        {
            public Number size;

            # Makes a zone.
            # - `size`: How big it is.
            public constructor(Number size) { this.size = size; }

            # Logs the zone's size.
            destructor() { log = size; }
        }
        rule: "Make one"
        {
            define zone = new Zone(4);
            delete zone;
        }
        """;
        Compile(code).AssertOk().EmulateTick().AssertVariable("log", 4);

        // Before, a comment before 'constructor' was a parse error. Now hovering new Zone(4) shows it, and the
        // parameter has its line.
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var hovers = file.GetHoverRanges().Select(range => range.Content.ToString(false)).ToArray();
        string all = string.Join("\n---\n", hovers);
        Assert.IsTrue(hovers.Any(hover => hover.Contains("new Zone") && hover.Contains("Makes a zone.")), all);
        Assert.IsTrue(hovers.Any(hover => hover.Contains("How big it is.")), all);
        Assert.IsTrue(hovers.Any(hover => hover.Contains("Zone.destructor()") && hover.Contains("Logs the zone's size.")), all);
        // In an interface, the error is at the word, not the comment.
        var inInterface = Compile("interface Breakable\n{\n    # Makes one.\n    constructor() { }\n}");
        Assert.IsTrue(inInterface.Diagnostics.Enumerate().Any(diagnostic => diagnostic.message.StartsWith("An interface has no constructor")
            && diagnostic.range.Start.Line == 3), string.Join("; ", inInterface.Diagnostics.Enumerate().Select(diagnostic => $"{diagnostic.range.Start.Line}: {diagnostic.message}")));
    }

    [TestMethod("Destructors: 'destructor' and 'owned' are still names elsewhere")]
    public void StillNames()
    {
        Compile("""
        globalvar Number owned = 3;
        class Words
        {
            public Number destructor = 5;
            public Number owned = 2;
            public Number Destroy() { return destructor + owned; }
        }
        globalvar Number total;
        rule: "Names"
        {
            define words = new Words();
            define destructor = 4;
            owned = owned + destructor;
            total = owned + words.Destroy();
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("total", 14);
    }

    [TestMethod("Destructors: where owned can't go")]
    public void OwnedPlaces()
    {
        Compile("globalvar owned Any glow;").AssertSearchError("Only an object's field can be owned");
        Compile("rule: \"x\" { owned Any glow = null; }").AssertSearchError("Only an object's field can be owned");
        Compile("struct Point { public Number X; owned Any glow; }").AssertSearchError("Only an object's field can be owned");
        Compile("class Zone { owned void Show() { } }").AssertSearchError("Only an object's field can be owned");
        Compile("class Zone { static owned Any glow; }").AssertSearchError("A static field belongs to no object");
        Compile("class Zone { owned Any[] glows; }").AssertSearchError("An owned field holds one entity, not an array");
        Compile("class Zone { owned Any glow: CreateEffect(); }").AssertSearchError("A macro holds no entity");
        Compile("class Zone { owned const Number Limit = 3; }").AssertSearchError("A const holds no entity: remove owned");
        Compile("class Zone { Any glow; owned Any Glow { get: glow; set { glow = value; } } }").AssertSearchError("A property has no variable to hold an entity");
    }

    [TestMethod("Destructors: what an owned field can be set with")]
    public void OwnedValues()
    {
        Compile("""
        class Zone
        {
            owned Any glow;
            public void Show(Any other) { glow = other; }
        }
        """).AssertSearchError("glow is owned, so delete destroys what it holds: set it with a create action");
        Compile("""
        class Zone
        {
            owned Any glow;
            public void Show() { glow += CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1); }
        }
        """).AssertSearchError("glow is owned and holds one entity: set it with =");
        Compile("""
        class Zone
        {
            owned Any glow;
            public void Show() { glow++; }
        }
        """).AssertSearchError("glow is owned and holds one entity: set it with =");
        Compile("""
        class Zone
        {
            owned Any glow;
            public void Show()
            {
                glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
                glow = CreateHudText(AllPlayers(), "zone");
            }
        }
        """).AssertSearchError("glow already holds an effect, so it can't hold a HUD text");
        var neverSet = Compile("""
        class Zone
        {
            owned Any glow;
            public void Clear() { glow = null; }
        }
        rule: "Delete one"
        {
            define zone = new Zone();
            zone.Clear();
            delete zone;
        }
        """).AssertOk().AssertSearchError("glow is owned, but no create action sets it");
        Assert.IsFalse(neverSet.Diagnostics.ContainsErrors());
        // It holds nothing to destroy: delete destroys nothing.
        neverSet.EmulateTick().AssertEntities(0);
        Assert.AreEqual(0, Count(neverSet.Code, "Destroy"), neverSet.Code);

        // A rule's create action sets it: rules are read after the classes, and the warning waits for them.
        var setInRule = Compile("""
        class Zone
        {
            public owned Any glow;
        }
        rule: "Make one"
        {
            define zone = new Zone();
            zone.glow = CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1);
            delete zone;
        }
        """).AssertOk().AssertNoWarnings();
        setInRule.EmulateTick().AssertEntities(0);
    }

    [TestMethod("Destructors: one per class, with no parameters or modifiers, and only in classes")]
    public void DestructorPlaces()
    {
        Compile("class Zone { destructor() { } destructor() { } }").AssertSearchError("A class has one destructor: Zone already has one");
        Compile("class Zone { destructor(Number size) { } }").AssertSearchError("A destructor takes no parameters");
        Compile("class Zone { public destructor() { } }").AssertSearchError("A destructor takes no modifiers");
        Compile("struct Point { public Number X; destructor() { } }").AssertSearchError("A struct is a value, which is never deleted, so it has no destructor");
        Compile("record Stats(Number Hp) { destructor() { } }").AssertSearchError("A record is a value, which is never deleted, so it has no destructor");
        Compile("interface Breakable { destructor() { } }").AssertSearchError("An interface has no destructor");
    }

    [TestMethod("Destructors: a destructor that deletes its own class, directly or through a function, is recursion")]
    public void Recursion()
    {
        Compile("""
        class Node
        {
            public Node next;
            destructor() { delete next; }
        }
        """).AssertSearchError("Recursion is not allowed here");
        Compile("""
        class Node
        {
            public Node next;
            destructor() { Drop(next); }
        }
        void Drop(Node node) { delete node; }
        """).AssertSearchError("Recursion is not allowed here");
        // A value of a class can be an object of a class that extends it, of an interface any class that implements it,
        // and Any any class.
        Compile("""
        class Node { public Node next; }
        class Leaf : Node { destructor() { delete next; } }
        """).AssertSearchError("Recursion is not allowed here");
        Compile("""
        interface Breakable { void Break(); }
        class Node : Breakable
        {
            public Breakable next;
            public void Break() { }
            destructor() { delete next; }
        }
        """).AssertSearchError("Recursion is not allowed here");
        Compile("""
        class Node
        {
            public Any next;
            destructor() { delete next; }
        }
        """).AssertSearchError("Recursion is not allowed here");
        // Deleting another class, which can't be this one, is not.
        Compile("""
        class Node { public Leaf next; }
        class Leaf { public Number size; }
        class Root
        {
            public Leaf leaf;
            destructor() { delete leaf; }
        }
        """).AssertOk();
    }
}
