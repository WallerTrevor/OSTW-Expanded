namespace Deltinteger.Tests;

/// <summary>
/// Switch expressions (<c>part switch { BossPart.Cannon => 10, _ => 0 }</c>) and switches over the project's enums,
/// which must handle every member or have a '_' or a default (Parse/SwitchExpressions.cs).
/// </summary>
[TestClass]
public class SwitchesTest
{
    const string BossPart = """
        enum BossPart { Cannon, Shield, Core }

        """;

    [TestMethod("Switches: a switch expression gives the first matching arm's result")]
    public void Values()
    {
        Compile(BossPart + """
        globalvar BossPart part;
        globalvar Number damage;
        globalvar Number bonus;
        globalvar String size;
        globalvar Number go;
        globalvar Number threshold = 10;
        globalvar Boolean atThreshold;
        globalvar String round;

        rule: "Use" if (go == 1)
        {
            damage = part switch { BossPart.Cannon => 10, BossPart.Shield or BossPart.Core => 20 };
            bonus = part switch { BossPart.Core => damage * 2, _ => damage + 1 };
            size = damage switch { 10 => "small", 20 => "big", _ => "huge" };
            // A variable's name alone, before =>: its value, not a lambda.
            atThreshold = damage switch { threshold => true, _ => false };
            round = damage switch { 10 or 20 => "round", _ => "odd" };
        }
        """).AssertOk().Emulate()
            .SetVariable("part", 0).SetVariable("go", 1).Tick()
            .AssertVariable("damage", 10).AssertVariable("bonus", 11).AssertVariable("size", "small").AssertVariable("atThreshold", true).AssertVariable("round", "round")
            .SetVariable("go", 0).Tick().SetVariable("part", 2).SetVariable("go", 1).Tick()
            .AssertVariable("damage", 20).AssertVariable("bonus", 40).AssertVariable("size", "big")
            .SetVariable("go", 0).Tick().SetVariable("part", 1).SetVariable("go", 1).Tick()
            .AssertVariable("damage", 20).AssertVariable("bonus", 21);
    }

    [TestMethod("Switches: compiled as a lookup when it can be, else If-Then-Else, as written by hand")]
    public void Output()
    {
        Compile(BossPart + """
        enum Weight { Light = 1, Heavy = 5 }
        enum Level { Low = 1, Mid = 2, High = 3 }
        globalvar Level level;
        globalvar Number speed;
        globalvar BossPart part;
        globalvar Weight weight;
        globalvar Number damage;
        globalvar Number cost;
        globalvar Number hot;

        rule: "Use"
        {
            damage = part switch { BossPart.Cannon => 10, BossPart.Shield or BossPart.Core => 20 };
            damage = part switch { BossPart.Core => damage * 2, BossPart.Cannon => 1, BossPart.Shield => 2 };
            cost = weight switch { Weight.Light => 3, Weight.Heavy => 9 };
            hot = (damage > 5) switch { true => 1, false => 0 };
            speed = level switch { Level.Low => 3, Level.Mid => 5, Level.High => 9 };
        }
        """).AssertOk()
            // A project enum numbered 0, 1, 2, constant results: one lookup.
            .AssertText("Global.damage = Array(10, 20, 20)[Global.part];")
            // A result that isn't constant: If-Then-Else, the last arm without a test.
            .AssertText("Global.damage = Global.part == 2 ? Global.damage * 2 : (Global.part == 0 ? 1 : 2);")
            // Members with keys of their own, and fewer than three: If-Then-Else.
            .AssertText("Global.cost = Global.weight == 1 ? 3 : 9;")
            // true and false test the value itself.
            .AssertText("Global.hot = Global.damage > 5 ? 1 : 0;")
            // Members with keys of their own: not places in a lookup.
            .AssertText("Global.speed = Global.level == 1 ? 3 : (Global.level == 2 ? 5 : 9);");
    }

    [TestMethod("Switches: a switch expression is a value: in conditions, results that are switches, any type")]
    public void Conditions()
    {
        Compile(BossPart + """
        globalvar BossPart part;
        globalvar Number heat;
        globalvar Number alarms;

        rule: "Alarm" if (part switch { BossPart.Core => heat > 5, _ => heat > 50 })
        {
            alarms += 1;
        }

        rule: "Vector"
        {
            define direction = part switch { BossPart.Cannon => Vector(1, 0, 0), _ => part switch { BossPart.Core => Vector(0, 1, 0), _ => Vector(0, 0, 1) } };
            define upward = YOf(direction);
        }
        """).AssertOk().Emulate()
            .SetVariable("part", 2).SetVariable("heat", 10).Tick()
            .AssertVariable("alarms", 1)
            .AssertVariable("upward", 1);
    }

    [TestMethod("Switches: a missing member, a member twice, an arm after '_', no '_', and arms with actions")]
    public void Mistakes()
    {
        Compile(BossPart + """
        enum Shape { Circle(Number), Square(Number) }
        globalvar BossPart part;
        globalvar Shape shape;
        globalvar Number damage;
        Number Hit() { damage += 1; return damage; }

        rule: "Use"
        {
            damage = part switch { BossPart.Cannon => 10, BossPart.Shield => 20 };
            damage = part switch { BossPart.Cannon => 1, BossPart.Cannon => 2, _ => 3 };
            damage = part switch { _ => 1, BossPart.Core => 2 };
            damage = damage switch { 1 => 2, 3 => 4 };
            damage = shape switch { Shape.Circle(1) => 1 };
            damage = part switch { BossPart.Cannon => Hit(), _ => 0 };
            damage = part switch { };
            switch (part)
            {
                case BossPart.Cannon:
                    damage = 1;
                    break;
            }
        }
        """)
            .AssertSearchError("This switch doesn't handle BossPart.Core: add an arm for it, or _ => …")
            .AssertSearchError("BossPart.Cannon is handled already, by an arm before this one")
            .AssertSearchError("This arm is never chosen: the '_' before it matches every value")
            .AssertSearchError("This switch on a Number needs a '_ => …' arm, for the values its arms don't name")
            // Shape's members hold values: Shape.Circle(1) is a member pattern with a value to equal (SwitchPatterns.cs).
            .AssertSearchError("This switch doesn't handle Shape.Square, or every Shape.Circle ('when' or a value to equal leaves some out): add an arm for each, or _ => …")
            .AssertSearchError("A switch expression's arms can't run actions: every arm is worked out, whichever is chosen. Use a switch statement")
            .AssertSearchError("A switch expression needs at least one arm, such as _ => 0")
            .AssertSearchError("This switch doesn't handle BossPart.Shield and BossPart.Core: add a case for each, or a default");
    }

    [TestMethod("Switches: a switch statement over a project enum is complete with every member or a default; others are free")]
    public void Statements()
    {
        Compile(BossPart + """
        globalvar BossPart part;
        globalvar define anything;
        globalvar Number damage;

        rule: "Use" Event.OngoingPlayer
        {
            switch (part)
            {
                case BossPart.Cannon:
                case BossPart.Shield:
                    damage = 1;
                    break;
                case BossPart.Core:
            }
            switch (part)
            {
                case BossPart.Cannon:
                    damage = 2;
                    break;
                default:
                    break;
            }
            switch (HeroOf(EventPlayer()))
            {
                case Hero.Ana:
                    damage = 3;
                    break;
            }
            switch (anything)
            {
                case 1:
                    damage = 4;
                    break;
            }
        }
        """).AssertOk();
    }
}
