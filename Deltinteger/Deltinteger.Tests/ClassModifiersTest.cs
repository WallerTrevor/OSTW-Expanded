using System.Text.RegularExpressions;
using Deltin.Deltinteger.Emulator;

namespace Deltinteger.Tests;

/// <summary>
/// Class modifiers (Parse/ClassModifiers.cs): abstract classes and methods (<c>public abstract Number Speed();</c>, which
/// each class that extends its class overrides), sealed classes and sealed overrides, readonly variables (set by their
/// starting value and, for a field, its class's constructors only) and const values (known when the code compiles, with
/// no variable).
/// </summary>
[TestClass]
public class ClassModifiersTest
{
    static EmulateValue[] Values(params EmulateValue[] values) => values;

    static int Count(string code, string text) => Regex.Matches(code, Regex.Escape(text)).Count;

    /// <summary>Which method ran, as digits: 1 a Zombie's, 2 a Boss's, 3 a Runner's.</summary>
    const string Enemies = """
    globalvar Number log;
    abstract class Enemy
    {
        public Number health = 10;
        public abstract void Attack();
        public abstract Number Damage();
        public Number Hurt() { return Damage() * 2; }
    }
    class Zombie : Enemy
    {
        public Number bite = 3;
        public override void Attack() { log = log * 10 + 1; health -= bite; }
        public override Number Damage() { return 10; }
    }
    class Boss : Enemy
    {
        public override void Attack() { log = log * 10 + 2; }
        public override Number Damage(): 50;
    }

    """;

    [TestMethod("Class modifiers: an abstract method runs the override of the object's class")]
    public void AbstractDispatch()
    {
        Compile(Enemies + """
        globalvar Enemy[] enemies;
        globalvar Number[] damages;
        globalvar Number[] healths;
        rule: "Attack"
        {
            enemies = [new Zombie(), new Boss(), new Zombie()];
            for (define i = 0; i < enemies.Length; i++)
                enemies[i].Attack();
            damages = [enemies[0].Damage(), enemies[1].Damage(), enemies[1].Hurt()];
            healths = [enemies[0].health, enemies[1].health];
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 121)
        .AssertVariable("damages", Values(10, 50, 100))
        .AssertVariable("healths", Values(7, 10));
    }

    [TestMethod("Class modifiers: with one class that overrides it, an abstract method is a plain call that reads its fields")]
    public void OneOverride()
    {
        var result = Compile("""
        globalvar Number log;
        abstract class Enemy
        {
            public Number health = 10;
            public abstract void Attack();
        }
        class Zombie : Enemy
        {
            public Number bite = 3;
            public override void Attack() { log = bite; health -= bite; }
        }
        globalvar Enemy enemy;
        globalvar Number health;
        rule: "Attack"
        {
            enemy = new Zombie();
            enemy.Attack();
            health = enemy.health;
        }
        """).AssertOk();
        // No class-ID switch: Enemy itself can't be made, so a Zombie is the only object there is.
        Assert.AreEqual(0, Count(result.Code, "Skip"), result.Code);
        result.EmulateTick().AssertVariable("log", 3).AssertVariable("health", 7);
    }

    [TestMethod("Class modifiers: an abstract method whose overrides are all macros is a value, usable in a condition")]
    public void AllMacroOverrides()
    {
        Compile("""
        abstract class Enemy { public abstract Number Speed(); }
        class Zombie : Enemy { public override Number Speed(): 4; }
        class Runner : Enemy { public override Number Speed(): 9; }
        globalvar Enemy enemy;
        globalvar Number fast;
        globalvar Number[] speeds;
        rule: "Fast" if (enemy.Speed() > 5) { fast = 1; }
        rule: "Make"
        {
            enemy = new Runner();
            speeds = [new Zombie().Speed(), enemy.Speed()];
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("speeds", Values(4, 9));
    }

    [TestMethod("Class modifiers: an abstract method with an override that has actions can't be used in a condition")]
    public void ActionsInCondition()
    {
        Compile("""
        abstract class Enemy { public abstract Number Speed(); }
        class Zombie : Enemy { public override Number Speed() { return 4; } }
        globalvar Enemy enemy;
        rule: "Fast" if (enemy.Speed() > 5) { }
        rule: "Make" { enemy = new Zombie(); }
        """).AssertSearchError("generates actions");
    }

    [TestMethod("Class modifiers: overrides that mix macros and actions each give their value")]
    public void MixedOverrides()
    {
        Compile("""
        class Enemy { public virtual Number Damage(): 5; }
        class Zombie : Enemy { public override Number Damage() { return 10; } }
        abstract class Shape { public abstract Number Area(); }
        class Square : Shape { public Number side = 3; public override Number Area() { return side * side; } }
        class Circle : Shape { public override Number Area(): 7; }
        globalvar Enemy enemy;
        globalvar Number[] values;
        rule: "Use"
        {
            enemy = new Zombie();
            Shape square = new Square();
            Shape circle = new Circle();
            values = [enemy.Damage(), new Enemy().Damage(), square.Area(), circle.Area()];
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("values", Values(10, 5, 9, 7));
    }

    [TestMethod("Class modifiers: a call through a middle class reaches the override of a class below it")]
    public void ThreeLevels()
    {
        Compile("""
        globalvar Number log;
        class A { public virtual void F() { log = 1; } }
        class B : A { public override void F() { log = 2; } }
        class C : B { public override void F() { log = 3; } }
        globalvar B b;
        rule: "Use" { b = new C(); b.F(); }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 3);
    }

    [TestMethod("Class modifiers: an abstract class can implement an interface with abstract methods")]
    public void InterfaceAndAbstract()
    {
        Compile("""
        globalvar Number log;
        interface Damageable { void TakeDamage(Number amount); }
        abstract class Enemy : Damageable
        {
            public Number health = 10;
            public abstract void TakeDamage(Number amount);
        }
        class Zombie : Enemy { public override void TakeDamage(Number amount) { health -= amount; log = 1; } }
        class Skeleton : Enemy { public override void TakeDamage(Number amount) { log = 2; } }
        globalvar Damageable target;
        rule: "Hit" { target = new Skeleton(); target.TakeDamage(5); }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 2);
    }

    [TestMethod("Class modifiers: the mistakes of abstract and sealed each say what to do")]
    public void AbstractAndSealedErrors()
    {
        Compile("""
        abstract class Enemy {
            public abstract void Attack();
            public abstract Number Damage(Number level);
            public abstract void WithBody() { }
            public static abstract void St();
            public virtual abstract void Vi();
            private abstract void Pr();
            public void NoBody();
        }
        class Zombie : Enemy {
            public override void Attack() { }
        }
        class Plain {
            public abstract void Oops();
        }
        sealed class Boss : Enemy {
            public override void Attack() { }
            public override Number Damage(Number level): 5;
            public override void WithBody() { }
            public override void Vi() { }
            public override void Pr() { }
            public sealed void NotOverride() { }
        }
        class Minion : Boss { }
        abstract sealed class Both { }
        abstract struct S { public Number x; }
        class Shield : Boss { }
        class Guard : Zombie {
            public override Number Damage(Number level): 1;
            public override void WithBody() { }
            public override void Vi() { }
            public sealed override void Attack() { }
        }
        class BigGuard : Guard {
            public override void Attack() { }
        }
        globalvar Enemy enemy;
        rule: "Make" { enemy = new Enemy(); }
        """)
        .AssertSearchError("WithBody is abstract, so it has no body: end it with ; and give the body in the classes that extend Enemy")
        .AssertSearchError("St can't be both abstract and static")
        .AssertSearchError("An abstract method is already virtual: remove virtual")
        .AssertSearchError("Pr is abstract, so the classes that extend Enemy must see it: make it public or protected")
        .AssertSearchError("NoBody needs a body { ... }: only an abstract method has none")
        .AssertSearchError("Oops is abstract, so Plain must be too: write abstract class Plain")
        .AssertSearchError("Only an override can be sealed")
        .AssertSearchError("Boss is sealed, so Minion can't extend it")
        .AssertSearchError("Boss is sealed, so Shield can't extend it")
        .AssertSearchError("A class can't be both abstract and sealed")
        .AssertSearchError("A struct can't be abstract: no type extends a struct")
        .AssertSearchError("Guard.Attack is sealed, so BigGuard can't override it")
        .AssertSearchError("Zombie doesn't override Enemy.Damage, which is abstract: add public override Number Damage(Number level) { ... } to Zombie, or make Zombie abstract")
        .AssertSearchError("Enemy is abstract, so it can't be made with new: make one of the classes that extend it, as in new ");
    }

    [TestMethod("Class modifiers: an abstract class needs no overrides, and the class below it gives them")]
    public void AbstractMiddle()
    {
        Compile("""
        globalvar Number log;
        abstract class Enemy { public abstract void Attack(); public abstract Number Speed(); }
        abstract class Walker : Enemy { public override Number Speed(): 3; }
        class Zombie : Walker { public override void Attack() { log = Speed(); } }
        globalvar Enemy enemy;
        rule: "Use" { enemy = new Zombie(); enemy.Attack(); }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 3);

        Compile("""
        abstract class Enemy { public abstract void Attack(); }
        abstract class Walker : Enemy { }
        class Zombie : Walker { }
        """).AssertSearchError("Zombie doesn't override Enemy.Attack");
    }

    [TestMethod("Class modifiers: const is a value with no variable, folded where it is used")]
    public void Consts()
    {
        var result = Compile("""
        enum Difficulty { Easy, Normal, Hard }
        const Number MaxZombies = 20;
        const Number Doubled = MaxZombies * 2 + 1;
        const String Title = "Zombies";
        const Vector Spawn = Vector(1, 2, -3);
        const Boolean Hard = !false;
        const Difficulty Start = Difficulty.Normal;

        class Zombie {
            public const Number Limit = 10;
            public readonly Number MaxHealth = Limit * 10;
            public readonly Number Speed;
            constructor(Number speed) { Speed = speed; }
            public Number Room() { return Limit * 20 - MaxHealth; }
        }
        globalvar Zombie zombie;
        globalvar Number total;
        globalvar Number room;
        globalvar Number speed;
        globalvar Number hard;
        globalvar Vector place;
        globalvar Difficulty difficulty;
        rule: "Use" {
            zombie = new Zombie(2);
            const Number local = 5;
            total = MaxZombies + Doubled + Zombie.Limit + local;
            room = zombie.Room();
            speed = zombie.Speed;
            if (Hard) hard = 1;
            place = Spawn;
            difficulty = Start;
            SmallMessage(AllPlayers(), Title);
        }
        """).AssertOk();
        // No variable for any const: each use is its value (the tests compile without optimizing, so it is not added up here).
        result.AssertNoText("MaxZombies").AssertNoText("Doubled").AssertNoText("Limit");
        result.EmulateTick()
            .AssertVariable("total", 76)
            .AssertVariable("room", 100)
            .AssertVariable("speed", 2)
            .AssertVariable("hard", 1)
            .AssertVariable("difficulty", 1);
    }

    [TestMethod("Class modifiers: the mistakes of const and readonly each say what to do")]
    public void ConstAndReadonlyErrors()
    {
        Compile("""
        const Number Bad = Health(HostPlayer());
        const Number[] List = [1, 2, 3];
        const Number NoValue;
        const globalvar Number Glob = 3;
        readonly Number Mac: 5;
        const readonly Number Both = 1;
        @Setting("Zombies") const Number Lobby = 5;
        class Zombie {
            public static const Number Twice = 10;
            public virtual const Number Vc = 10;
            public readonly void Method() { }
            public const void Method2() { }
            public abstract Number Field;
            public sealed Number Field2;
        }
        void Takes(readonly Number x) { }
        """)
        .AssertSearchError("Bad is const, so its value must be known when the code compiles")
        .AssertSearchError("List is const, so it can't be an array")
        .AssertSearchError("A const needs its value, as in const Number MaxZombies = 20;")
        .AssertSearchError("A const is a value, not a variable: remove globalvar")
        .AssertSearchError("A macro can't be set anyway: remove readonly")
        .AssertSearchError("A const can't change anyway: remove readonly")
        .AssertSearchError("A const is fixed when the code compiles, so it can't be a lobby setting")
        .AssertSearchError("A const is already static: remove static")
        .AssertSearchError("A const can't be overridden")
        .AssertSearchError("readonly goes on a field, a globalvar or a playervar")
        .AssertSearchError("const goes on a variable with a value")
        .AssertSearchError("abstract goes on a class or a method")
        .AssertSearchError("sealed goes on a class, or on an override");
    }

    [TestMethod("Class modifiers: readonly is set by its starting value and the constructors of its class and the classes that extend it")]
    public void Readonly()
    {
        Compile("""
        class Zombie {
            public readonly Number MaxHealth = 100;
            public readonly Number Speed;
            constructor(Number speed) {
                Speed = speed;
                this.MaxHealth = 200;
            }
        }
        class Big : Zombie {
            constructor() { Speed = 1; this.MaxHealth = 500; }
        }
        struct Spawn { public readonly Vector Position; public Number Count; }
        readonly globalvar Number startWave = 3;
        globalvar Zombie zombie;
        globalvar Zombie big;
        globalvar Spawn spawn;
        globalvar Number[] values;
        rule: "Use" {
            zombie = new Zombie(2);
            big = new Big();
            spawn = { Position: Vector(1, 1, 1), Count: 2 };
            spawn.Count = 4;
            values = [zombie.MaxHealth, zombie.Speed, big.MaxHealth, big.Speed, startWave, spawn.Count];
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("values", Values(200, 2, 500, 1, 3, 4));

        Compile("""
        const Number MaxZombies = 20;
        class Zombie {
            public readonly Number Speed;
            public static readonly Number Count = 0;
            constructor(Number speed) { Speed = speed; Count = 1; }
            public void Change() { Speed = 3; }
        }
        class Big : Zombie { public void Change2() { this.Speed = 2; } }
        class Other { constructor(Zombie zombie) { zombie.Speed = 5; } }
        struct Spawn { public readonly Vector Position; }
        readonly globalvar Number startWave = 3;
        globalvar Zombie zombie;
        globalvar Spawn spawn;
        rule: "Use" {
            startWave = 1;
            MaxZombies = 3;
            zombie.Speed = 4;
            spawn.Position = Vector(0, 0, 0);
        }
        """)
        .AssertSearchError("Speed is readonly: only its starting value and the constructors of Zombie and the classes that extend it can set it")
        .AssertSearchError("Count is readonly: only its starting value can set it")
        .AssertSearchError("startWave is readonly: only its starting value can set it")
        .AssertSearchError("MaxZombies is const: its value can't change")
        .AssertSearchError("Position is readonly: it is set when a Spawn is made, as in { Position: ... }, and can't change after");

        // Each place is an error of its own: a method, a subclass's method, another class's constructor.
        foreach (var place in new[] {
            "class Zombie { public readonly Number Speed; public void Change() { Speed = 3; } }",
            "class Zombie { public readonly Number Speed; } class Big : Zombie { public void Change() { this.Speed = 2; } }",
            "class Zombie { public readonly Number Speed; } class Other { constructor(Zombie zombie) { zombie.Speed = 5; } }" })
            Compile(place).AssertSearchError("Speed is readonly");
    }

    [TestMethod("Class modifiers: an abstract class's constructor never runs, so it warns")]
    public void AbstractConstructor()
    {
        var result = Compile("""
        globalvar Number log;
        abstract class Enemy {
            public Number health = 10;
            constructor() { log = 1; }
            public abstract void Attack();
        }
        class Zombie : Enemy { public override void Attack() { log = log * 10 + 2; } }
        globalvar Enemy enemy;
        globalvar Number health;
        rule: "Use" { enemy = new Zombie(); enemy.Attack(); health = enemy.health; }
        """).AssertOk();
        Assert.IsTrue(result.Diagnostics.Enumerate().Any(diagnostic => diagnostic.message.StartsWith("Enemy is abstract, so this constructor never runs")),
            "no warning about the abstract class's constructor");
        // Starting values run for the classes it extends; constructors don't.
        result.EmulateTick().AssertVariable("log", 2).AssertVariable("health", 10);

        Compile("""
        class Enemy { constructor() { } }
        class Zombie : Enemy { constructor() { } }
        """).AssertOk().AssertNoWarnings();
    }

    [TestMethod("Class modifiers: abstract, sealed, readonly and const used as names still work")]
    public void WordsAsNames()
    {
        Compile("""
        globalvar Number abstract;
        globalvar Number sealed;
        playervar Number readonly;
        globalvar Number[] values;
        Number Sum(Number abstract, Number sealed): abstract + sealed;
        void Run(const () => void action) { action(); }
        rule: "Use" {
            abstract = 1;
            sealed = 2;
            HostPlayer().readonly = 3;
            define total = Sum(abstract, sealed);
            Run(() => { values = [abstract, sealed, total]; });
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("values", Values(1, 2, 3));
    }
}
