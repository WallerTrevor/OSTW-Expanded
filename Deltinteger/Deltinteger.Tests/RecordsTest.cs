using Deltin.Deltinteger.Emulator;

namespace Deltinteger.Tests;

/// <summary>
/// Records: <c>record Stats(Number Hp, Number Speed = 5);</c> (Parse/Records). A record is a struct whose values can't
/// be assigned; new Stats(...) makes one, <c>stats with { Hp = 50 }</c> a changed copy, and == compares every value.
/// </summary>
[TestClass]
public class RecordsTest
{
    static EmulateValue[] Values(params EmulateValue[] values) => values;

    const string Stats = """
        # A zombie's stats.
        record Stats(Number Hp, Number Speed = 5);

        """;

    [TestMethod("Records: new, defaults, named values, with, == and !=")]
    public void Basics()
    {
        Compile(Stats + """
        globalvar Stats stats;
        globalvar Stats other;

        rule: "Use"
        {
            stats = new Stats(100);
            define hp = stats.Hp;
            define speed = stats.Speed;
            other = stats with { Hp = 50 };
            define otherHp = other.Hp;
            define otherSpeed = other.Speed;
            define same = stats == other;
            define differ = stats != other;
            other = other with { Hp = 100 };
            define sameAgain = stats == other;
            define differAgain = stats != other;
            stats = new Stats(Speed: 2, Hp: 7);
            define named = stats.Hp * 10 + stats.Speed;
            stats = stats with { Hp: 1, Speed = stats.Speed + 1 };
            define both = stats.Hp * 10 + stats.Speed;
            stats = {Hp: 3, Speed: 4};
            define fromLiteral = stats.Hp;
        }
        """).AssertOk().EmulateTick()
            .AssertVariable("hp", 100)
            .AssertVariable("speed", 5)
            .AssertVariable("otherHp", 50)
            .AssertVariable("otherSpeed", 5)
            .AssertVariable("same", false)
            .AssertVariable("differ", true)
            .AssertVariable("sameAgain", true)
            .AssertVariable("differAgain", false)
            .AssertVariable("named", 72)
            .AssertVariable("both", 13)
            .AssertVariable("fromLiteral", 3);
    }

    [TestMethod("Records: what they compile to is what you would write by hand")]
    public void Output()
    {
        Compile(Stats + """
        globalvar Stats stats;
        globalvar Stats other;
        globalvar Boolean same;

        rule: "Use"
        {
            stats = new Stats(100, 2);
            other = stats with { Hp = 50 };
            stats = stats with { Speed = stats.Speed + 1 };
            same = stats == other;
        }
        """).AssertOk()
            .AssertText("Global.stats_Hp = 100;")
            .AssertText("Global.stats_Speed = 2;")
            .AssertText("Global.other_Hp = 50;")
            .AssertText("Global.other_Speed = Global.stats_Speed;")
            // Copying into the variable it copies sets only what changes.
            .AssertText("Global.stats_Speed = Global.stats_Speed + 1;")
            .AssertNoText("Global.stats_Hp = Global.stats_Hp;")
            .AssertText("Global.same = Global.stats_Hp == Global.other_Hp && Global.stats_Speed == Global.other_Speed;");
    }

    [TestMethod("Records: in arrays, player variables, class fields, and other records")]
    public void Storage()
    {
        Compile(Stats + """
        record Spawn(Vector Position, Stats Stats);

        globalvar Stats[] wave;
        playervar Stats mine;
        globalvar Spawn first;
        globalvar Spawn second;

        class Zombie
        {
            public Stats Stats = new Stats(80);
        }
        globalvar Zombie zombie;

        rule: "Global"
        {
            wave = [new Stats(1), new Stats(2), new Stats(3)];
            wave[1] = wave[1] with { Hp = 20 };
            define waveHp = wave[1].Hp;
            define waveCount = wave.Length;
            zombie = new Zombie();
            zombie.Stats = zombie.Stats with { Speed = 9 };
            define zombieStats = zombie.Stats.Hp * 10 + zombie.Stats.Speed;
            first = new Spawn(Vector(1, 2, 3), new Stats(10));
            second = first with { Stats = first.Stats with { Hp = 11 } };
            define nestedDiffer = first != second;
            second = second with { Stats = first.Stats };
            define nestedSame = first == second;
            define secondHp = second.Stats.Hp;
        }

        rule: "Each" Event.OngoingPlayer
        {
            mine = new Stats(4, 4);
            mine = mine with { Hp = mine.Hp * 2 };
        }
        """).AssertOk().Emulate(null, TestUtils.HostName).Tick()
            .AssertVariable("waveHp", 20)
            .AssertVariable("waveCount", 3)
            .AssertVariable("zombieStats", 809)
            .AssertVariable("nestedDiffer", true)
            .AssertVariable("nestedSame", true)
            .AssertVariable("secondHp", 10)
            .AssertPlayerVariable(TestUtils.HostName, "mine_Hp", 8)
            .AssertPlayerVariable(TestUtils.HostName, "mine_Speed", 4);
    }

    [TestMethod("Records: type arguments, members, and conditions")]
    public void GenericsMembersConditions()
    {
        Compile("""
        record Pair<T>(T First, T Second);

        record Stats(Number Hp, Number Speed = 5)
        {
            public Number Total: Hp + Speed;
            public Number Scaled(Number by): Hp * by;
        }

        globalvar Pair<Number> pair;
        globalvar Stats stats;
        globalvar Stats goal;
        globalvar Number reached;

        rule: "Use"
        {
            pair = new Pair<Number>(1, 2);
            pair = pair with { Second = 3 };
            define second = pair.Second;
            define pairSame = pair == new Pair<Number>(1, 3);
            stats = new Stats(10);
            define total = stats.Total;
            define scaled = stats.Scaled(3);
            goal = new Stats(12);
        }

        rule: "Reached" if (stats == goal)
        {
            reached += 1;
        }

        rule: "Grow" if (reached == 0)
        {
            Wait(0.1);
            stats = stats with { Hp = stats.Hp + 1 };
            Loop();
        }
        """).AssertOk().Emulate().RunFor(1)
            .AssertVariable("second", 3)
            .AssertVariable("pairSame", true)
            .AssertVariable("total", 15)
            .AssertVariable("scaled", 30)
            .AssertVariable("reached", 1);
    }

    [TestMethod("Records: 'with' copies any struct")]
    public void WithOnStructs()
    {
        Compile("""
        struct Point { public Number X; public Number Y; }
        globalvar Point point = {X: 1, Y: 2};

        rule: "Use"
        {
            define moved = point with { X = 5 };
            define movedX = moved.X;
            define movedY = moved.Y;
            point = point with { Y = point.Y * 10 };
            define pointY = point.Y;
        }
        """).AssertOk().EmulateTick()
            .AssertVariable("movedX", 5)
            .AssertVariable("movedY", 2)
            .AssertVariable("pointY", 20);
    }

    [TestMethod("Records: their values can't change, and mistakes say what to do")]
    public void Mistakes()
    {
        var mistakes = Compile(Stats + """
        globalvar Stats stats;
        class Zombie { public Number Hp; }
        globalvar Zombie zombie;
        void Grow(ref Number amount) { amount += 1; }

        rule: "Use"
        {
            stats.Hp = 5;
            stats.Speed += 1;
            stats.Hp++;
            Grow(stats.Hp);
            define copy = zombie with { Hp = 1 };
            define wrong = stats with { Armor = 1 };
            define typed = stats with { Hp = "a" };
            define missing = nothingHere with { Hp = 1 };
        }
        """)
            .AssertSearchError("'Hp' is a value of the record Stats, which can't change: make a changed copy with 'with' instead")
            .AssertSearchError("'Speed' is a value of the record Stats, which can't change")
            .AssertSearchError("Only a struct or a record can be copied with 'with': Zombie is neither")
            .AssertSearchError("Unexpected struct variable 'Armor'")
            .AssertSearchError("Expected value of type 'Number'")
            .AssertSearchError("The variable nothingHere does not exist in the current scope.");
        // A variable that doesn't exist has its own error only: not a second one that calls it Any.
        Assert.IsFalse(mistakes.Diagnostics.Enumerate().Any(diagnostic => diagnostic.message.Contains("Any is neither")),
            string.Join("\n", mistakes.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message)));

        Compile("""
        record Empty();
        record Extra(Number Hp)
        {
            public Number Armor;
        }
        record Refs(ref Number Hp);
        class Box
        {
            record Inner(Number X);
        }
        record Stats(Number Hp)
        {
            public ref void Heal() { Hp = 100; }
        }
        """)
            .AssertSearchError("A record needs at least one value, such as record Empty(Number Value)")
            .AssertSearchError("A record's fields are its values, in its parentheses: give Extra a value Armor there instead")
            .AssertSearchError("A record's values are its fields: 'ref' can't be used here")
            .AssertSearchError("Records go at the top of a file, outside classes and structs")
            .AssertSearchError("'Hp' is a value of this record, which can't change: give back a changed copy instead, such as this with { Hp = ... }");
    }

    [TestMethod("Records: a method gives back a changed copy with this with")]
    public void ThisWith()
    {
        Compile("""
        record Stats(Number Hp, Number Speed)
        {
            public Stats Healed: this with { Hp = 100 };
            public Stats Faster(Number by): this with { Speed = Speed + by };
        }
        globalvar Stats stats;
        rule: "Use"
        {
            stats = new Stats(5, 1);
            stats = stats.Healed;
            stats = stats.Faster(2);
            define both = stats.Hp * 10 + stats.Speed;
        }
        """).AssertOk()
            .AssertText("Global.stats_Hp = 100;")
            .AssertNoText("Global.stats_Speed = Global.stats_Speed;")
            .EmulateTick().AssertVariable("both", 1003);
    }
}
