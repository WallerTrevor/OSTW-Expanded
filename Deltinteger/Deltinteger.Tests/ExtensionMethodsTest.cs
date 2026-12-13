using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Extension methods (Parse/ExtensionMethods.cs): a function outside classes and structs whose first parameter is
/// <c>this</c>, <c>void Heal(this Player player, Number amount)</c>, is also called on a value of that type:
/// <c>EventPlayer().Heal(50)</c> is <c>Heal(EventPlayer(), 50)</c>, with the value before the dot worked out once.
/// </summary>
[TestClass]
public class ExtensionMethodsTest
{
    static EmulateValue[] Values(params EmulateValue[] values) => values;

    static int Count(string code, string text) => Regex.Matches(code, Regex.Escape(text)).Count;

    static void AssertNoMessage(CompileResult result, string text) =>
        Assert.IsFalse(result.Diagnostics.Enumerate().Any(diagnostic => diagnostic.message.Contains(text)), $"Unexpected message with '{text}'");

    [TestMethod("Extension methods: called on a value, which is given first; still callable plainly; declared after the use")]
    public void CalledOnValue()
    {
        Compile("""
        globalvar Number[] values;
        globalvar Number doubled;
        globalvar Number plain;
        globalvar Number total;
        rule: "Use"
        {
            values = [4, 7];
            doubled = values[1].Doubled();
            values.AddFirst(5);
            plain = Doubled(3);
        }
        Number Doubled(this Number value): value * 2;
        void AddFirst(this Number[] list, Number amount) { total = list[0] + amount; }
        """).AssertOk().EmulateTick()
        .AssertVariable("doubled", 14)
        .AssertVariable("total", 9)
        .AssertVariable("plain", 6);
    }

    [TestMethod("Extension methods: the value before the dot is worked out once, for a macro and for a function")]
    public void WorkedOutOnce()
    {
        var result = Compile("""
        globalvar Number counter;
        globalvar Number log;
        globalvar Number twice;
        Number Next() { counter += 1; return counter * 10; }
        Number Twice(this Number value): value + value;
        void Record(this Number value) { log = log * 100 + value; }
        rule: "Once"
        {
            twice = Next().Twice();
            Next().Record();
        }
        """).AssertOk();
        result.EmulateTick()
        .AssertVariable("counter", 2)
        .AssertVariable("twice", 20)
        .AssertVariable("log", 20);
        // Next's actions are in the rule once for each call, not once for each use of its value.
        Assert.AreEqual(2, Count(result.Code, "Global.counter += 1;"), result.Code);
    }

    [TestMethod("Extension methods: a method of the type's own wins, with a warning where the extension method is declared")]
    public void OwnMethodWins()
    {
        Compile("""
        globalvar Number log;
        globalvar Number[] values;
        globalvar Zombie zombie;
        globalvar Number health;
        globalvar Boolean found;
        class Zombie
        {
            public Number health = 10;
            public void Hurt(Number amount) { health -= amount; }
            public void Roar() { health += 1; }
        }
        void Hurt(this Zombie target, Number amount) { log = 99; }
        void Roar(this Zombie target) { log = 98; }
        Boolean Contains(this Number[] list, Number value): false;
        rule: "Own"
        {
            values = [1, 2];
            zombie = new Zombie();
            zombie.Hurt(3);
            health = zombie.health;
            found = values.Contains(2);
            Hurt(zombie, 1);
        }
        """).AssertOk()
        .AssertSearchError("Zombie already has Hurt: target.Hurt(…) calls that one, so call this one as Hurt(target, …)")
        .AssertSearchError("Number[] already has Contains: list.Contains(…) calls that one, so call this one as Contains(list, …)")
        .AssertSearchError("Zombie already has Roar: target.Roar() calls that one, so call this one as Roar(target)")
        .EmulateTick()
        .AssertVariable("health", 7)
        .AssertVariable("found", true)
        .AssertVariable("log", 99);
    }

    [TestMethod("Extension methods: on structs, enums, classes, arrays with type arguments, and chained")]
    public void Receivers()
    {
        Compile("""
        globalvar Number total;
        globalvar Number bonus;
        globalvar Number health;
        globalvar Number first;
        globalvar String firstName;
        globalvar Number chained;
        globalvar Stats current;
        globalvar Zombie zombie;
        globalvar Number[] numbers;
        globalvar String[] names;
        struct Stats { public Number Hp; public Number Armor; }
        enum Tier { Low, High }
        class Zombie { public Number health = 10; }
        Number Total(this Stats stats): stats.Hp + stats.Armor;
        Number Bonus(this Tier tier): tier == Tier.High ? 5 : 1;
        void Hurt(this Zombie target, Number amount) { target.health -= amount; }
        T First<T>(this T[] list): list[0];
        Number Doubled(this Number value): value * 2;
        rule: "Receivers"
        {
            current = { Hp: 30, Armor: 12 };
            total = current.Total();
            bonus = Tier.High.Bonus();
            zombie = new Zombie();
            zombie.Hurt(4);
            health = zombie.health;
            numbers = [8, 9];
            names = ["Ana", "Bob"];
            first = numbers.First();
            firstName = names.First();
            chained = (2 + 3).Doubled().Doubled();
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("total", 42)
        .AssertVariable("bonus", 5)
        .AssertVariable("health", 6)
        .AssertVariable("first", 8)
        .AssertVariable("firstName", "Ana")
        .AssertVariable("chained", 20);
    }

    [TestMethod("Extension methods: one named like a workshop action calls the action inside; a subroutine one is a subroutine call")]
    public void WorkshopNamesAndSubroutines()
    {
        // The emulator has no Heal action: the code is checked instead.
        Compile("""
        globalvar Player boss;
        void Heal(this Player player, Number amount) { Heal(player, null, amount); }
        rule: "Use" { boss.Heal(50); }
        """).AssertOk().AssertNoWarnings()
        .AssertText("Global.player = Global.boss;")
        .AssertText("Heal(Global.player, Null, Global.amount);");

        Compile("""
        globalvar Number log;
        void Reset(this Number value) "Reset Value" { log = value; }
        rule: "Use" { (5).Reset(); }
        """).AssertOk().AssertNoWarnings()
        .AssertText("Call Subroutine(Reset);")
        .EmulateTick().AssertVariable("log", 5);
    }

    [TestMethod("Extension methods: this is only a top-level function's first parameter, and not ref nor with a default")]
    public void Errors()
    {
        Compile("""
        void Second(Number amount, this Player player) { }
        void WithRef(this ref Number value) { }
        void WithDefault(this Player player = null) { }
        class Zombie
        {
            public void Hurt(this Player player) { }
            public constructor(this Number start) { }
        }
        event Scored(this Player player);
        sequence Burn(this Player player) { Wait(1); }
        interface Damageable { void Hit(this Number amount); }
        record Stats(this Number Hp);
        globalvar Player boss;
        void Heal(this Player player, Number amount) { }
        rule: "Errors"
        {
            (5).Heal(1);
            boss.Heal(1, 2);
            boss.Heal();
        }
        """)
        .AssertSearchError("Only the first parameter can be this: it is the value the function is called on")
        .AssertSearchError("this can't go with ref")
        .AssertSearchError("player is the value the function is called on, so it can't have a default")
        .AssertSearchError("Hurt is in Zombie, so it is already called on a Zombie: only a function outside classes and structs can take this")
        .AssertSearchError("A constructor can't take this")
        .AssertSearchError("An event can't take this")
        .AssertSearchError("A sequence can't take this")
        .AssertSearchError("An interface's method can't take this")
        .AssertSearchError("A record's values are its fields: 'this' can't be used here")
        .AssertSearchError("Heal is called on a Player, not on a Number")
        .AssertSearchError("No overload of Heal takes 2 values after the one it is called on")
        .AssertSearchError("The amount parameter is missing in the method 'Heal'");
    }

    [TestMethod("Extension methods: the value before the dot is read as any value is; a type before it is not a value")]
    public void ReadAsAnyValue()
    {
        // A player variable in a global rule needs a player, before a dot as anywhere.
        Compile("""
        globalvar Number log;
        playervar Number score;
        Number Doubled(this Number value): value * 2;
        rule: "Global" { log = score.Doubled(); }
        """).AssertSearchError("The variable 'score' is a player variable and no player was provided in a global rule");
        // Zombie.Hurt() would be a static method of Zombie's: an extension method is called on a value.
        Compile("""
        class Zombie { public Number health = 10; }
        void Hurt(this Zombie target) { target.health -= 1; }
        rule: "Type" { Zombie.Hurt(); }
        """).AssertSearchError("The variable Hurt does not exist");
        // Nor is a function's name before the dot, though it has a lambda's type: Echo would take any value.
        Compile("""
        globalvar Number log;
        void Ping() { log += 1; }
        T Echo<T>(this T value): value;
        rule: "Function" { log = Ping.Echo(); }
        """).AssertSearchError("The variable Echo does not exist");
    }

    [TestMethod("Extension methods: a value that may be null needs a check, unless the first parameter takes null")]
    public void NullSafety()
    {
        const string Declarations = """
        globalvar Player? maybe;
        globalvar Number log;
        void Ping(this Player? player) { log += 1; }
        void Pong(this Player player) { log += 2; }

        """;
        Compile(Declarations + """
        rule: "Takes null" { maybe.Ping(); if (maybe != null) maybe.Pong(); }
        """).AssertOk().AssertNoWarnings();
        Compile(Declarations + """
        rule: "Needs a check" { maybe.Pong(); }
        """).AssertOk().AssertSearchError("maybe may be null here");
    }

    [TestMethod("Extension methods: this stays a value everywhere else: this.health, and this given to a function")]
    public void ThisElsewhere()
    {
        var result = Compile("""
        globalvar Number log;
        globalvar Zombie zombie;
        class Zombie
        {
            public Number health = 10;
            public void Hit() { this.health -= 1; Record(this); }
        }
        void Record(Zombie target) { log = target.health; }
        rule: "Use" { zombie = new Zombie(); zombie.Hit(); }
        """).AssertOk();
        AssertNoMessage(result, "this");
        result.EmulateTick().AssertVariable("log", 9);
    }

    [TestMethod("Extension methods: completion after a dot offers those the value can be called with, and a type's own method once")]
    public void Completion()
    {
        const string code = """
        globalvar Number log;
        globalvar Zombie zombie;
        class Zombie
        {
            public Number health = 10;
            public void Bite(Number amount) { health -= amount; }
        }
        void Hurt(this Zombie target) { target.health -= 1; }
        void Bite(this Zombie target, Number amount) { target.health -= amount; }
        Number Doubled(this Number value): value * 2;
        rule: "Use"
        {
            zombie.Hurt();
            log = log.Doubled();
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        string[] CompletionAt(string text)
        {
            int line = Array.FindIndex(lines, line => line.Contains(text));
            var position = new DocPos(line, lines[line].IndexOf(text) + text.IndexOf('.') + 2);
            return file.GetCompletionRanges().Where(range => range.Range.IsInside(position)).OrderBy(range => range.Range)
                .First().GetCompletion(position, true).Select(item => item.Label).ToArray();
        }

        var onZombie = CompletionAt("zombie.Hurt");
        CollectionAssert.Contains(onZombie, "Hurt", string.Join(", ", onZombie));
        CollectionAssert.DoesNotContain(onZombie, "Doubled", string.Join(", ", onZombie));
        Assert.AreEqual(1, onZombie.Count(label => label == "Bite"), string.Join(", ", onZombie));
        var onNumber = CompletionAt("log.Doubled");
        CollectionAssert.Contains(onNumber, "Doubled", string.Join(", ", onNumber));
        CollectionAssert.DoesNotContain(onNumber, "Hurt", string.Join(", ", onNumber));
    }
}
