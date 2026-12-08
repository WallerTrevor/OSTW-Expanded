using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Interfaces: <c>interface Damageable { void TakeDamage(Number amount); }</c> names methods, a class that implements
/// it (<c>class Zombie : Enemy, Damageable</c>) has them, and calling one on a Damageable value runs the method of the
/// object's class. The compiler knows every class, so a call is a switch on the object's class.
/// </summary>
[TestClass]
public class InterfacesTest
{
    static EmulateValue[] Values(params EmulateValue[] values) => values;

    static int Count(string code, string text) => Regex.Matches(code, Regex.Escape(text)).Count;

    /// <summary>Zombies and barrels both take damage: a zombie loses the amount, a barrel explodes at once.</summary>
    const string Damage = """
    globalvar Number zombieHealth;
    globalvar Number barrelExploded;
    globalvar Number hits;

    # Something that can be hurt.
    interface Damageable
    {
        # Hurts it.
        void TakeDamage(Number amount);
        Number Health();
    }

    class Zombie : Damageable
    {
        public Number health = 100;
        public void TakeDamage(Number amount)
        {
            health -= amount;
            zombieHealth = health;
            hits += 1;
        }
        public Number Health() { return health; }
    }

    class Barrel : Damageable
    {
        public Boolean exploded;
        public void TakeDamage(Number amount)
        {
            exploded = true;
            barrelExploded += 1;
            hits += 1;
        }
        public Number Health()
        {
            if (exploded) return 0;
            return 1;
        }
    }

    """;

    [TestMethod("Interfaces: a call runs the method of the object's class")]
    public void CallsTheObjectsMethod()
    {
        Compile(Damage + """
        globalvar Damageable[] targets;
        globalvar Number[] healths;
        rule: "Hit"
        {
            targets = [new Zombie(), new Barrel(), new Zombie()];
            targets[0].TakeDamage(30);
            targets[1].TakeDamage(30);
            targets[2].TakeDamage(5);
            targets[0].TakeDamage(10);
            healths = [];
            for (define i = 0; i < targets.Length; i++)
                healths.ModAppend(targets[i].Health());
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("zombieHealth", 60)
        .AssertVariable("barrelExploded", 1)
        .AssertVariable("hits", 4)
        .AssertVariable("healths", Values(60, 0, 95));
    }

    /// <summary>Which method ran, as digits: 1 Enemy's, 2 BigZombie's, 3 Skeleton's, 4 Turret's.</summary>
    const string Family = """
    globalvar Number log;
    interface Damageable { void TakeDamage(Number amount); }

    class Enemy
    {
        public Number health = 10;
        public virtual void TakeDamage(Number amount)
        {
            health -= amount;
            log = log * 10 + 1;
        }
    }
    class Zombie : Enemy, Damageable { }
    class BigZombie : Zombie
    {
        public override void TakeDamage(Number amount)
        {
            health -= amount / 2;
            log = log * 10 + 2;
        }
    }
    class Skeleton : Enemy
    {
        public override void TakeDamage(Number amount) { log = log * 10 + 3; }
    }
    class Turret : Damageable
    {
        public void TakeDamage(Number amount) { log = log * 10 + 4; }
    }

    """;

    [TestMethod("Interfaces: an inherited method, an override in a subclass and another class each run for their own")]
    public void InheritedAndOverridden()
    {
        Compile(Family + """
        globalvar Damageable[] targets;
        globalvar Number[] healths;
        globalvar Skeleton skeleton;
        rule: "Hit"
        {
            skeleton = new Skeleton();
            targets = [new Zombie(), new BigZombie(), new Turret()];
            for (define i = 0; i < targets.Length; i++)
                targets[i].TakeDamage(4);
            Enemy first = <Enemy>targets[0];
            Enemy second = <Enemy>targets[1];
            healths = [first.health, second.health];
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 124)
        .AssertVariable("healths", Values(6, 8));
    }

    [TestMethod("Interfaces: a class that doesn't implement it never runs, even cast to it")]
    public void OnlyImplementersRun()
    {
        Compile(Family + """
        globalvar Damageable fake;
        rule: "Hit"
        {
            Damageable[] real = [new Zombie(), new Turret()];
            fake = <Damageable>new Skeleton();
            fake.TakeDamage(1);
            real[1].TakeDamage(1);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 4);
    }

    [TestMethod("Interfaces: one class implementing it compiles to its actions, with no switch")]
    public void OneClassNoSwitch()
    {
        var compiled = Compile(Damage + """
        globalvar Damageable target;
        globalvar Number result;
        rule: "Hit"
        {
            target = new Zombie();
            target.TakeDamage(30);
            result = target.Health();
        }
        """).AssertOk();
        Assert.AreEqual(0, Count(compiled.Code, "Skip("), compiled.Code);
        compiled.EmulateTick().AssertVariable("result", 70).AssertVariable("zombieHealth", 70);
    }

    [TestMethod("Interfaces: no class that is used implements it: calls do nothing and give null")]
    public void NoImplementers()
    {
        Compile("""
        globalvar Number fear = 5;
        globalvar Number haunted;
        interface Ghost { void Haunt(); Number Fear(); }
        class Never : Ghost
        {
            public void Haunt() { haunted += 1; }
            public Number Fear() { return 9; }
        }
        globalvar Ghost ghost;
        rule: "Call" { ghost.Haunt(); fear = ghost.Fear(); }
        """).AssertOk().EmulateTick()
        .AssertVariable("fear", 0)
        .AssertVariable("haunted", 0);
    }

    [TestMethod("Interfaces: a subroutine name compiles the switch once, as a subroutine")]
    public void SubroutineInterfaceMethod()
    {
        var compiled = Compile(Damage.Replace("void TakeDamage(Number amount);", "void TakeDamage(Number amount) \"Take Damage\";") + """
        globalvar Damageable[] targets;
        rule: "Hit"
        {
            targets = [new Zombie(), new Barrel()];
            targets[0].TakeDamage(30);
            targets[1].TakeDamage(30);
            targets[0].TakeDamage(5);
        }
        """).AssertOk();
        // The implementations are written once, in the subroutine, and each call is a Call Subroutine.
        Assert.AreEqual(1, Count(compiled.Code, "barrelExploded += 1"), compiled.Code);
        Assert.AreEqual(3, Count(compiled.Code, "Call Subroutine(TakeDamage)"), compiled.Code);
        Assert.AreEqual(1, Count(compiled.Code, "rule(\"Take Damage\")"), compiled.Code);
        compiled.EmulateTick()
            .AssertVariable("zombieHealth", 65)
            .AssertVariable("barrelExploded", 1)
            .AssertVariable("hits", 3);
    }

    [TestMethod("Interfaces: an implementation that is a subroutine is called, with its value")]
    public void SubroutineImplementation()
    {
        var compiled = Compile(Damage
            .Replace("public void TakeDamage(Number amount)\n    {\n        health -= amount;", "public void TakeDamage(Number amount) \"Zombie Damage\"\n    {\n        health -= amount;")
            .Replace("public Number Health() { return health; }", "public Number Health() \"Zombie Health\" { return health; }") + """
        globalvar Damageable[] targets;
        globalvar Number[] healths;
        rule: "Hit"
        {
            targets = [new Zombie(), new Barrel()];
            targets[0].TakeDamage(30);
            targets[1].TakeDamage(30);
            targets[0].TakeDamage(5);
            healths = [targets[0].Health(), targets[1].Health()];
        }
        """).AssertOk();
        Assert.AreEqual(1, Count(compiled.Code, "rule(\"Zombie Damage\")"), compiled.Code);
        Assert.AreEqual(1, Count(compiled.Code, "Global.zombieHealth = "), compiled.Code);
        compiled.EmulateTick()
            .AssertVariable("zombieHealth", 65)
            .AssertVariable("healths", Values(65, 0))
            .AssertVariable("hits", 3);
    }

    [TestMethod("Interfaces: an interface includes the methods of the interfaces it includes")]
    public void IncludedInterfaces()
    {
        Compile("""
        globalvar Number log;
        interface Damageable { void TakeDamage(Number amount); }
        interface Boss : Damageable { void Roar(); }
        class Dragon : Boss
        {
            public void TakeDamage(Number amount) { log = log * 10 + amount; }
            public void Roar() { log = log * 10 + 9; }
        }
        class Zombie : Damageable
        {
            public void TakeDamage(Number amount) { log = log * 10 + 5; }
        }
        rule: "Hit"
        {
            Boss boss = new Dragon();
            boss.TakeDamage(1);
            boss.Roar();
            Damageable[] all = [boss, new Zombie()];
            all[0].TakeDamage(2);
            all[1].TakeDamage(7);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 1925);
    }

    [TestMethod("Interfaces: deleting through an interface frees the object and clears its variables")]
    public void DeleteThroughInterface()
    {
        Compile("""
        interface Thing { void Use(); }
        class Big : Thing
        {
            public Number a = 1;
            public Number b = 2;
            public Number c = 3;
            public void Use() { a += 1; }
        }
        class Small : Thing
        {
            public Number x = 4;
            public void Use() { x += 1; }
        }
        globalvar Thing small;
        globalvar Thing big;
        rule: "Make and delete"
        {
            small = new Small();
            big = new Big();
            delete big;
        }
        """).AssertOk().EmulateTick()
        // Small (class 1) is at 1. Big was at 2: its slot is free, and all three of its variables are cleared there,
        // though Small has only one.
        .AssertVariable("_classIndexes", Values(-1, 1, 0))
        .AssertVariable("_objectVariable_0", Values(0, 4, 0))
        .AssertVariable("_objectVariable_2", Values(0, 0, 0));
    }

    [TestMethod("Interfaces: parameters work as they do for methods: ref, in and default values")]
    public void Parameters()
    {
        Compile("""
        globalvar Number total;
        globalvar Number result;
        interface Counter
        {
            void Add(ref Number counted, Number amount = 1);
            Number Twice(in Number value);
        }
        class Ones : Counter
        {
            public void Add(ref Number counted, Number amount = 1) { counted += amount; }
            public Number Twice(in Number value) { return value * 2; }
        }
        class Tens : Counter
        {
            public void Add(ref Number counted, Number amount = 1) { counted += amount * 10; }
            public Number Twice(in Number value) { return value * 20; }
        }
        rule: "Count"
        {
            Counter ones = new Ones();
            Counter tens = new Tens();
            ones.Add(total);
            tens.Add(total, 2);
            result = ones.Twice(3) + tens.Twice(1);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("total", 21)
        .AssertVariable("result", 26);
    }

    [TestMethod("Interfaces: a method with no actions doesn't run the next class's")]
    public void EmptyMethod()
    {
        Compile("""
        globalvar Number touches;
        interface Touchable { void Touch(); }
        class Quiet : Touchable { public void Touch() { } }
        class Loud : Touchable { public void Touch() { touches += 1; } }
        rule: "Touch"
        {
            Touchable quiet = new Quiet();
            Touchable loud = new Loud();
            quiet.Touch();
            loud.Touch();
            quiet.Touch();
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("touches", 1);
    }

    [TestMethod("Interfaces: a generic parent's method can implement it")]
    public void GenericParent()
    {
        Compile("""
        globalvar Number stored;
        interface Keeper { void Keep(Number value); }
        class Holder<T>
        {
            public T value;
            public void Keep(Number amount) { stored += amount; }
        }
        class Box : Holder<Number>, Keeper { }
        class Jar : Keeper { public void Keep(Number value) { stored += value * 100; } }
        rule: "Keep"
        {
            Keeper[] keepers = [new Box(), new Jar()];
            keepers[0].Keep(3);
            keepers[1].Keep(2);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("stored", 203);
    }

    [TestMethod("Interfaces: values work like objects: player variables, null checks, Any and arrays")]
    public void ValuesLikeObjects()
    {
        Compile(Damage + """
        playervar Damageable mine;
        globalvar Number checks;
        globalvar Damageable nothing;
        rule: "Each player" Event.OngoingPlayer
        {
            mine = new Barrel();
            if (mine != null) checks += 1;
            if (nothing == null) checks += 10;
            define anything = mine;
            Damageable back = anything;
            back.TakeDamage(1);
        }
        """).AssertOk().Emulate(players: "player").Tick()
        .AssertVariable("checks", 11)
        .AssertVariable("barrelExploded", 1);
    }

    [TestMethod("Interfaces: an implementation can call the interface's methods on other objects")]
    public void CallsFromImplementations()
    {
        Compile("""
        globalvar Number count;
        interface Link { void Pass(Number left); }
        class Chain : Link
        {
            public Link next;
            public void Pass(Number left) "Pass Along"
            {
                count += 1;
                if (left > 0)
                    next.Pass(left - 1);
            }
        }
        class End : Link
        {
            public void Pass(Number left) { count += 100; }
        }
        rule: "Pass"
        {
            Chain first = new Chain();
            Chain second = new Chain();
            first.next = second;
            second.next = new End();
            first.Pass(2);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("count", 102);
    }

    [TestMethod("Interfaces: calling itself through an interface is recursion, unless a subroutine is between")]
    public void Recursion()
    {
        Compile("""
        interface Link { void Pass(Number left); }
        class Echo : Link
        {
            public Link other;
            public void Pass(Number left) { other.Pass(left); }
        }
        class Quiet : Link { public void Pass(Number left) { } }
        rule: "Go" { Link echo = new Echo(); echo.Pass(1); }
        """).AssertSearchError("Recursion is not allowed here");

        // A subroutine name makes the call a Call Subroutine, which can call itself.
        Compile("""
        globalvar Number passes;
        interface Link { void Pass(Number left) "Pass Along"; }
        class Echo : Link
        {
            public Link other;
            public void Pass(Number left) { passes += 1; if (left > 0) other.Pass(left - 1); }
        }
        rule: "Go" { Echo first = new Echo(); Echo second = new Echo(); first.other = second; second.other = first; first.Pass(3); }
        """).AssertOk().EmulateTick().AssertVariable("passes", 4);
    }

    [TestMethod("Interfaces: restricted values in an implementation are checked where the interface is called")]
    public void RestrictedValues()
    {
        const string code = """
        interface Hurtable { void Hurt(); }
        class Victim : Hurtable { public void Hurt() { SmallMessage(Attacker(), "hit"); } }
        rule: "Where" {0} { Hurtable victim = new Victim(); victim.Hurt(); }
        """;
        Compile(code.Replace("{0}", "")).AssertSearchError("The function 'Hurt' calls a restricted value of type 'Attacker'");
        Compile(code.Replace("{0}", "Event.OnDamageDealt")).AssertOk();
    }

    [TestMethod("Interfaces: 'interface' still works as a name")]
    public void InterfaceAsName()
    {
        Compile("""
        globalvar Number interface = 2;
        globalvar Number total;
        void Twice(Number interface) { total += interface * 2; }
        rule: "Names" { define face = interface; Twice(face); }
        """).AssertOk().EmulateTick().AssertVariable("total", 4);
    }

    [TestMethod("Interfaces: mistakes in interfaces")]
    public void InterfaceMistakes()
    {
        Compile("""
        globalvar Number Taken;
        interface Taken { void Use(); }
        interface Holds { Number value; void Use(); }
        interface Bodies { void Use() { } }
        interface Statics { static void Use(); }
        interface Twice { void Use(); void Use(); }
        interface Generic { void Use<T>(); }
        interface Builds { constructor() { } }
        interface Self : Self { }
        interface Loops : Around { }
        interface Around : Loops { }
        class Plain { }
        interface FromClass : Plain { }
        class Outer { interface Inner { } }
        """)
        .AssertSearchError("The definition 'Taken' already exists in the current scope")
        .AssertSearchError("An interface holds methods only")
        .AssertSearchError("An interface's method has no body")
        .AssertSearchError("An interface's methods are public and belong to objects: 'static' can't be used here")
        .AssertSearchError("Twice already has a method Use with these parameters")
        .AssertSearchError("An interface's methods can't have type arguments")
        .AssertSearchError("An interface has no constructor")
        .AssertSearchError("Self can't include itself")
        .AssertSearchError("Loops includes itself through the interfaces it includes")
        .AssertSearchError("'Plain' is not an interface: an interface can include only interfaces")
        .AssertSearchError("Interfaces go at the top of a file, outside classes and structs");
    }

    [TestMethod("Interfaces: mistakes in classes that implement them")]
    public void ClassMistakes()
    {
        Compile("""
        enum Color { Red }
        interface Damageable { void TakeDamage(Number amount); Number Health(); }
        class Missing : Damageable { public Number Health() { return 1; } }
        class OtherParameters : Damageable { public void TakeDamage(String amount) { } public Number Health() { return 1; } }
        class OtherReturn : Damageable { public void TakeDamage(Number amount) { } public String Health() { return "a"; } }
        class VoidHealth : Damageable { public void TakeDamage(Number amount) { } public void Health() { } }
        class Static : Damageable { public static void TakeDamage(Number amount) { } public Number Health() { return 1; } }
        class Private : Damageable { private void TakeDamage(Number amount) { } public Number Health() { return 1; } }
        class Macro : Damageable { public void TakeDamage(Number amount) { } public Number Health(): 1; }
        struct Point : Damageable { public Number x; }
        class Box<T> : Damageable { public void TakeDamage(Number amount) { } public Number Health() { return 1; } }
        class First { }
        class Second { }
        class Both : First, Second { }
        class Again : Damageable, Damageable { public void TakeDamage(Number amount) { } public Number Health() { return 1; } }
        class Colored : Color { }
        interface Healer { void Heal(ref Number amount); void Cure(in Number amount); }
        class NotRef : Healer { public void Heal(Number amount) { } public void Cure(in Number amount) { } }
        class NotIn : Healer { public void Heal(ref Number amount) { } public void Cure(Number amount) { } }
        """)
        .AssertSearchError("Missing doesn't implement Damageable.TakeDamage: add the method void TakeDamage(Number amount) { ... } to Missing")
        .AssertSearchError("OtherParameters doesn't implement Damageable.TakeDamage: Damageable has void TakeDamage(Number amount), and OtherParameters.TakeDamage takes other parameters")
        .AssertSearchError("OtherReturn.Health returns String, but Damageable.Health returns Number")
        .AssertSearchError("VoidHealth.Health is void, but Damageable.Health returns Number")
        .AssertSearchError("Static.TakeDamage implements Damageable.TakeDamage, so it can't be static")
        .AssertSearchError("Private.TakeDamage implements Damageable.TakeDamage, so it must be public")
        .AssertSearchError("Macro.Health implements Damageable.Health, so it needs a body { ... }, not a macro's value")
        .AssertSearchError("Point is a struct, so it can't implement an interface: only classes can")
        .AssertSearchError("Box has type arguments, so it can't implement an interface")
        .AssertSearchError("A class can extend only one class: Both already extends First")
        .AssertSearchError("Again already implements Damageable")
        .AssertSearchError("'Color' is not a class or an interface")
        .AssertSearchError("NotRef doesn't implement Healer.Heal: Healer has void Heal(ref Number amount), and NotRef.Heal takes other parameters")
        .AssertSearchError("NotIn doesn't implement Healer.Cure: Healer has void Cure(in Number amount), and NotIn.Cure takes other parameters");
    }

    [TestMethod("Interfaces: a call can't be in a condition, and an interface value isn't a class value")]
    public void ValueMistakes()
    {
        Compile("""
        interface Damageable { Number Health(); }
        class Fine : Damageable { public Number Health() { return 1; } }
        globalvar Damageable target;
        rule: "Condition" if (target.Health() == 1) { }
        rule: "Narrowing" { target = new Fine(); Fine fine = target; }
        """)
        .AssertSearchError("The function 'Health' cannot be used in a condition because it generates actions")
        .AssertSearchError("Expected a value of type 'Fine'");
    }

    [TestMethod("Interfaces: hovers, completion and rename")]
    public void EditorSupport()
    {
        const string code = """
        interface Damageable
        {
            void TakeDamage(Number amount);
        }
        class Zombie : Damageable
        {
            public void TakeDamage(Number amount) { }
        }
        class Barrel : Damageable
        {
            public void TakeDamage(Number amount) { }
        }
        rule: "Hit"
        {
            Damageable target = new Zombie();
            target.TakeDamage(1);
            Zombie zombie = new Zombie();
            zombie.TakeDamage(2);
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int Line(string text) => Array.FindIndex(lines, line => line.Contains(text));

        // The interface's hover lists the classes that implement it.
        var hover = file.GetHoverRanges().Last(range => range.Range.Start.Line == 0).Content.ToString(false);
        StringAssert.Contains(hover, "Implemented by Zombie, Barrel.");

        // After "target.": its method.
        int callLine = Line("target.TakeDamage");
        var position = new DocPos(callLine, lines[callLine].IndexOf("TakeDamage") + 1);
        var labels = file.GetCompletionRanges().Where(range => range.Range.IsInside(position)).OrderBy(range => range.Range)
            .First().GetCompletion(position, true).Select(item => item.Label).ToArray();
        CollectionAssert.Contains(labels, "TakeDamage", string.Join(", ", labels));

        int[] LinkedLines(int line, string name)
        {
            var key = file.Elements.KeyFromPosition(new DocPos(line, lines[line].IndexOf(name) + 1)).key;
            Assert.IsNotNull(key, name);
            return script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link => link.Location.range.Start.Line).ToArray();
        }

        // The interface's method, both implementations, the call through the interface and the call on a Zombie are
        // one name: renaming any of them renames all.
        int[] all = [2, 6, 10, callLine, Line("zombie.TakeDamage")];
        CollectionAssert.AreEquivalent(all, LinkedLines(2, "TakeDamage"));
        CollectionAssert.AreEquivalent(all, LinkedLines(6, "TakeDamage"));
        CollectionAssert.AreEquivalent(all, LinkedLines(callLine, "TakeDamage"));
        // The interface's name: its declaration and each use.
        CollectionAssert.AreEquivalent(new[] { 0, 4, 8, Line("Damageable target") }, LinkedLines(0, "Damageable"));
    }
}
