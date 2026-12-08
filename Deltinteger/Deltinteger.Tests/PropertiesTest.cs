using System.Text.RegularExpressions;

namespace Deltinteger.Tests;

/// <summary>
/// Properties: <c>Type Name { get: value; set { ... } }</c> in a class or at the top of a file (Parse/Properties). The
/// get is read like a macro; assigning the property (=, +=, ++...) runs the set with the new value as <c>value</c>.
/// </summary>
[TestClass]
public class PropertiesTest
{
    /// <summary>The names in the compiled code's variables block.</summary>
    static string[] VariableNames(string code)
    {
        var block = Regex.Match(code, @"variables\s*\{(.*?)\}", RegexOptions.Singleline).Groups[1].Value;
        return Regex.Matches(block, @"^\s*\d+:\s*(\w+)", RegexOptions.Multiline).Select(match => match.Groups[1].Value).ToArray();
    }

    const string Zombie = """
        globalvar Number deaths;

        class Zombie
        {
            Number health = 100;

            # From 0 to 100. A zombie set to 0 dies.
            public Number Health
            {
                get: health;
                set
                {
                    health = Min(Max(value, 0), 100);
                    if (health == 0)
                        deaths += 1;
                }
            }

            public void Hurt(Number amount)
            {
                Health -= amount;
            }
        }

        """;

    [TestMethod("Properties: =, the operators, ++ and -- run the set")]
    public void Operators()
    {
        Compile(Zombie + """
        globalvar Zombie zombie;

        rule: "Use"
        {
            zombie = new Zombie();
            define start = zombie.Health;
            zombie.Health = 150;
            define clamped = zombie.Health;
            zombie.Health -= 30;
            define afterHit = zombie.Health;
            zombie.Health += 10;
            define afterHeal = zombie.Health;
            zombie.Health *= 0.5;
            define halved = zombie.Health;
            zombie.Health /= 4;
            define quartered = zombie.Health;
            zombie.Health++;
            define plusOne = zombie.Health;
            zombie.Health--;
            zombie.Health--;
            define minusTwo = zombie.Health;
            zombie.Health %= 4;
            define remainder = zombie.Health;
            zombie.Health ^= 3;
            define cubed = zombie.Health;
            define deathsBefore = deaths;
            zombie.Health -= 1000;
            define dead = zombie.Health;
        }
        """).AssertOk().EmulateTick()
            .AssertVariable("start", 100)
            .AssertVariable("clamped", 100)
            .AssertVariable("afterHit", 70)
            .AssertVariable("afterHeal", 80)
            .AssertVariable("halved", 40)
            .AssertVariable("quartered", 10)
            .AssertVariable("plusOne", 11)
            .AssertVariable("minusTwo", 9)
            .AssertVariable("remainder", 1)
            .AssertVariable("cubed", 1)
            .AssertVariable("deathsBefore", 0)
            .AssertVariable("dead", 0)
            .AssertVariable("deaths", 1);
    }

    [TestMethod("Properties: a set that reads value once, first, takes the value as it is: no variable, as if written by hand")]
    public void ValueAsIs()
    {
        var code = Compile(Zombie + """
        globalvar Zombie zombie;

        rule: "Use"
        {
            zombie = new Zombie();
            zombie.Health -= 30;
            zombie.Health = 150;
            zombie.Health++;
        }
        """).AssertOk()
            .AssertText("Global._objectVariable_0[Global.zombie] = Min(Max(Global._objectVariable_0[Global.zombie] - 30, 0), 100);")
            .AssertText("Global._objectVariable_0[Global.zombie] = Min(Max(Global._objectVariable_0[Global.zombie] + 1, 0), 100);")
            .Code;
        CollectionAssert.AreEquivalent(new[] { "deaths", "_objectVariable_0", "zombie", "_classIndexes" }, VariableNames(code));
    }

    [TestMethod("Properties: a set that reads value again, or later, keeps it in a variable first")]
    public void ValueKept()
    {
        var result = Compile("""
        globalvar Number log;
        globalvar Number made;

        class Box
        {
            Number size = 5;

            # Reads value twice.
            public Number Size { get: size; set { size = value; log = value; } }

            # Reads value after changing what it is worked out from.
            public Number Later { get: size; set { size = 0; log = value; } }

            # Changes value.
            public Number Doubled { get: size; set { value *= 2; size = value; } }

            # A method in the first statement runs actions first.
            public Number Checked { get: size; set { size = Grow(value); } }

            # So does a new object.
            public Number Made { get: size; set { size = value + Count(new Box()); } }

            Number Grow(Number amount)
            {
                made += 1;
                return amount + made;
            }

            Number Count(Box box): 1;
        }

        globalvar Box box;

        rule: "Use"
        {
            box = new Box();
            box.Size = box.Size + 5;
            define sizeAfter = box.Size;
            define logAfter = log;
            box.Later = box.Size + 1;
            define laterLog = log;
            box.Doubled = 4;
            define doubled = box.Size;
            box.Checked = 3;
            define checkedSize = box.Size;
            box.Made = 2;
            define madeSize = box.Size;
        }
        """).AssertOk();
        result.EmulateTick()
            // The value assigned is worked out once, before the set runs.
            .AssertVariable("sizeAfter", 10)
            .AssertVariable("logAfter", 10)
            .AssertVariable("laterLog", 11)
            .AssertVariable("doubled", 8)
            .AssertVariable("checkedSize", 4)
            .AssertVariable("madeSize", 3);
        var variables = VariableNames(result.Code);
        Assert.AreEqual(5, variables.Count(name => name.StartsWith("value")), string.Join(", ", variables));
    }

    [TestMethod("Properties: the get is a value anywhere, rule conditions included")]
    public void GetInCondition()
    {
        Compile(Zombie + """
        globalvar Zombie zombie;
        globalvar Number go;
        globalvar Number ran;

        rule: "Make"
        {
            zombie = new Zombie();
        }

        rule: "Hurt" if (go == 1)
        {
            zombie.Hurt(60);
        }

        rule: "Weak" if (zombie.Health < 50)
        {
            ran += 1;
        }
        """).AssertOk().Emulate()
            .Tick().AssertVariable("ran", 0)
            .SetVariable("go", 1).Tick().AssertVariable("ran", 1);
    }

    [TestMethod("Properties: at the top of a file, and static in a class")]
    public void TopLevelAndStatic()
    {
        Compile("""
        globalvar Number score;
        globalvar Number changes;

        Number Score
        {
            get: score;
            set
            {
                score = Max(value, 0);
                changes += 1;
            }
        }

        class Wave
        {
            static Number count;

            public static Number Count { get: count; set { count = Min(value, 10); } }
        }

        rule: "Use"
        {
            Score = 5;
            Score += 2;
            Score++;
            Score -= 100;
            define afterScore = Score;
            Score = 3;
            define read = Score;
            Wave.Count = 4;
            Wave.Count += 20;
            define waves = Wave.Count;
        }
        """).AssertOk().EmulateTick()
            .AssertVariable("afterScore", 0)
            .AssertVariable("read", 3)
            .AssertVariable("changes", 5)
            .AssertVariable("waves", 10);
    }

    [TestMethod("Properties: in rules that run for each player, over player variables")]
    public void PlayerRules()
    {
        Compile(Zombie + """
        playervar Number money;
        playervar Zombie pet;

        # Never below 0.
        Number Money { get: money; set { money = Max(value, 0); } }

        rule: "Each" Event.OngoingPlayer
        {
            Money += 50;
            Money -= 80;
            Money += 30;
            pet = new Zombie();
            EventPlayer().pet.Health -= 15;
            pet.Health -= 5;
        }
        """).AssertOk().Emulate(null, TestUtils.HostName, "b").Tick()
            .AssertPlayerVariable(TestUtils.HostName, "money", 30)
            .AssertPlayerVariable("b", "money", 30);
    }

    [TestMethod("Properties: through arrays, method results, this, and classes that extend")]
    public void Chains()
    {
        Compile(Zombie + """
        class Boss : Zombie
        {
            public void Enrage()
            {
                this.Health = 1000;
                Health -= 25;
            }
        }

        globalvar Zombie[] horde;
        globalvar Boss boss;

        Zombie Second(): horde[1];

        rule: "Use"
        {
            horde = [new Zombie(), new Zombie(), new Zombie()];
            horde[1].Health -= 10;
            Second().Health -= 5;
            define second = horde[1].Health;
            define first = horde[0].Health;
            boss = new Boss();
            boss.Enrage();
            define bossHealth = boss.Health;
            boss.Hurt(80);
            define bossHurt = boss.Health;
        }
        """).AssertOk().EmulateTick()
            .AssertVariable("second", 85)
            .AssertVariable("first", 100)
            .AssertVariable("bossHealth", 75)
            .AssertVariable("bossHurt", 0)
            .AssertVariable("deaths", 1);
    }

    [TestMethod("Properties: a set with a subroutine name is compiled once and called")]
    public void SubroutineSet()
    {
        Compile("""
        globalvar Number calls;

        class Zombie
        {
            Number health = 100;

            public Number Health
            {
                get: health;
                set "Set Zombie Health"
                {
                    health = Min(Max(value, 0), 100);
                    calls += 1;
                }
            }
        }

        globalvar Zombie zombie;

        rule: "Use"
        {
            zombie = new Zombie();
            zombie.Health -= 30;
            zombie.Health = 500;
            define health = zombie.Health;
        }
        """).AssertOk()
            .AssertText("rule(\"Set Zombie Health\")")
            .AssertText("Call Subroutine(SetHealth);")
            .EmulateTick()
            .AssertVariable("health", 100)
            .AssertVariable("calls", 2);
    }

    [TestMethod("Properties: private set, no set, and what can't take a property")]
    public void AccessAndMistakes()
    {
        Compile("""
        class Zombie
        {
            Number health = 100;
            public Number Health { get: health; private set { health = value; } }
            public Number Twice { get: health * 2; }

            public void Reset() { Health = 100; }
        }
        globalvar Zombie zombie;
        void Change(ref Number amount) { amount = 1; }

        rule: "Use"
        {
            zombie.Health = 5;
            zombie.Twice = 4;
            zombie.Twice++;
            Change(zombie.Health);
        }
        """)
            .AssertSearchError("'Health' can't be assigned here: its set is private")
            .AssertSearchError("The property 'Twice' has no set, so it can't be assigned")
            .AssertSearchError("'Health' is a property, which has no variable of its own to use here");
    }

    [TestMethod("Properties: a set is no method code can call, and a static one has no object")]
    public void SetIsNoMethod()
    {
        Compile("""
        class Wave
        {
            Number size;
            static Number count;
            public static Number Count { get: count; set { count = value; size = 1; } }
        }
        class Zombie
        {
            Number health;
            public Number Health { get: health; set { health = value; } }
        }
        globalvar Zombie zombie;
        rule: "Use" { zombie.Health(5); }
        """)
            .AssertSearchError("The variable size does not exist in the current scope")
            .AssertSearchError("Method name expected");

        // Not by its own name either, even in its class.
        Compile("""
        class Zombie
        {
            Number vigor;
            public Number Vigor { get: vigor; set { vigor = value; } }
            public void Use() { SetVigor(5); }
        }
        """).AssertSearchError("The variable SetVigor does not exist in the current scope");
    }

    [TestMethod("Properties: a set that assigns value keeps it in a variable")]
    public void ValueAssigned()
    {
        Compile("""
        class Box
        {
            Number size;
            public Number Size { get: size; set { value = 0; size = 7; } }
        }
        globalvar Box box;
        rule: "Use"
        {
            box = new Box();
            box.Size = 3;
            define size = box.Size;
        }
        """).AssertOk().EmulateTick().AssertVariable("size", 7);
    }

    [TestMethod("Properties: declarations that can't have a property, or a set")]
    public void DeclarationMistakes()
    {
        Compile("""
        struct Point
        {
            public Number X;
            public Number Twice { get: X * 2; set { X = value / 2; } }
        }
        class Box<T>
        {
            T item;
            public T Item { get: item; set { item = value; } }
        }
        class Zombie
        {
            Number health;
            public virtual Number Health { get: health; set { health = value; } }
            public Number Broken { set { health = value; } }
            public Number Twice { get: health; get: health; }
        }
        globalvar Number score;
        globalvar Number Score { get: score; set { score = value; } }
        """)
            .AssertSearchError("A struct's property can't have a set")
            .AssertSearchError("A generic class's property can't have a set yet")
            .AssertSearchError("A property with a set can't be virtual or override another yet")
            .AssertSearchError("A property needs a get")
            .AssertSearchError("A property has one get")
            .AssertSearchError("A property keeps no value of its own, so it can't be 'globalvar'");
    }

    [TestMethod("Properties: a get alone is a macro, in a struct too")]
    public void GetAlone()
    {
        Compile("""
        struct Point
        {
            public Number X;
            public Number Twice { get: X * 2; }
        }
        globalvar Point point = {X: 4};

        rule: "Use"
        {
            define twice = point.Twice;
        }
        """).AssertOk().EmulateTick().AssertVariable("twice", 8);
    }

    [TestMethod("Properties: a set that assigns its own property is recursion; what it uses goes to where it is assigned")]
    public void CallGraph()
    {
        Compile("""
        class Zombie
        {
            Number health;
            public Number Health { get: health; set { Health = value; } }
        }
        """).AssertSearchError("Recursion is not allowed here, the function 'set Health' calls 'set Health'");

        Compile("""
        playervar Number hits;
        class Zombie
        {
            Number health;
            public Number Health { get: health; set { health = value; EventPlayer().hits += 1; } }
        }
        globalvar Zombie zombie;
        rule: "Global" { zombie.Health = 5; }
        """).AssertSearchError("Event Player");
    }
}
