using System.Text.RegularExpressions;
using Deltin.Deltinteger.Emulator;

namespace Deltinteger.Tests;

/// <summary>
/// Events: <c>event Name(parameters);</c> declares one, <c>on Name { ... }</c> listens, and calling it like a method fires
/// it, which runs every listener's block in order (inline, or in the event's subroutine). The listeners are known when
/// compiling, so nothing keeps a list of them while the game runs.
/// </summary>
[TestClass]
public class EventsTest
{
    static EmulateValue[] Values(params EmulateValue[] values) => values;

    /// <summary>The names in the compiled code's variables block.</summary>
    static string[] VariableNames(string code)
    {
        var block = Regex.Match(code, @"variables\s*\{(.*?)\}", RegexOptions.Singleline).Groups[1].Value;
        return Regex.Matches(block, @"^\s*\d+:\s*(\w+)", RegexOptions.Multiline).Select(match => match.Groups[1].Value).ToArray();
    }

    [TestMethod("Events: firing runs every listener, in order, with the event's parameters")]
    public void ListenersRunInOrder()
    {
        Compile("""
        globalvar Number total;
        globalvar Number[] order = [];

        event Scored(Number points);

        on Scored {
            total += points;
            order.ModAppend(1);
        }

        on Scored {
            total += points * 10;
            order.ModAppend(2);
        }

        rule: "Fire" {
            Scored(3);
            Scored(4);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("total", 77)
        .AssertVariable("order", Values(1, 2, 1, 2));
    }

    [TestMethod("Events: 'return' ends one listener, and the next still runs")]
    public void ReturnEndsOneListener()
    {
        Compile("""
        globalvar Number small;
        globalvar Number all;

        event Checked(Number value);

        on Checked {
            if (value > 5) return;
            small += 1;
        }

        on Checked {
            all += 1;
        }

        rule: "Fire" {
            Checked(10);
            Checked(1);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("small", 1)
        .AssertVariable("all", 2);
    }

    [TestMethod("Events: an event nobody listens to compiles to nothing")]
    public void NoListenersNoActions()
    {
        var result = Compile("""
        globalvar Number total;

        event Unheard(Number value);

        rule: "Fire" {
            Unheard(5);
            total = 1;
        }
        """).AssertOk();

        // No parameter stored, no subroutine: only the rule's own action.
        CollectionAssert.AreEqual(new[] { "total" }, VariableNames(result.Code));
        Assert.AreEqual(1, result.Rules.Single(rule => rule.Name == "Fire").Actions.Length);
    }

    [TestMethod("Events: a subroutine event compiles its listeners once, in one subroutine")]
    public void SubroutineEvent()
    {
        var result = Compile("""
        globalvar Number total;

        event Scored(Number points) "On Scored";

        on Scored {
            total += points;
        }

        on Scored {
            total += 100;
        }

        rule: "Fire" {
            Scored(3);
            Scored(4);
        }
        """).AssertOk();

        Assert.AreEqual(1, result.Rules.Count(rule => rule.Name == "On Scored"));
        Assert.AreEqual(2, Regex.Matches(result.Code, @"Call Subroutine\(Scored\)").Count);
        result.EmulateTick().AssertVariable("total", 207);
    }

    [TestMethod("Events: 'in', 'ref' and default parameters work as they do for methods")]
    public void ParameterKinds()
    {
        // 'in' stores nothing: the value is used where the listener reads it.
        var withIn = Compile("""
        globalvar Number total;

        event Added(in Number amount);

        on Added {
            total += amount;
        }

        rule: "Fire" {
            Added(5);
        }
        """).AssertOk();
        CollectionAssert.AreEqual(new[] { "total" }, VariableNames(withIn.Code));
        withIn.EmulateTick().AssertVariable("total", 5);

        // 'ref': listeners can change the value that was passed, one after another.
        Compile("""
        globalvar Number damage = 10;

        event Damaging(ref Number amount);

        on Damaging {
            amount *= 2;
        }

        on Damaging {
            amount -= 1;
        }

        rule: "Fire" {
            Damaging(damage);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("damage", 19);

        // A default value fills a parameter that is left out.
        Compile("""
        globalvar Number total;

        event Hit(Number amount = 7);

        on Hit {
            total += amount;
        }

        rule: "Fire" {
            Hit();
            Hit(1);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("total", 8);
    }

    [TestMethod("Events: listeners can fire other events and call methods")]
    public void ChainedEvents()
    {
        Compile("""
        globalvar Number total;

        event First(Number value);
        event Second(Number value);

        void Add(Number amount) {
            total += amount;
        }

        on First {
            Add(value);
            Second(value * 10);
        }

        on Second {
            Add(value);
        }

        rule: "Fire" {
            First(2);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("total", 22);
    }

    [TestMethod("Events: listeners in imported files run after the main file's, like rules")]
    [DeploymentItem(@"Assets/Events/EventsImported.ostw")]
    public void ListenersAcrossFiles()
    {
        Compile("""
        import "EventsImported.ostw";

        globalvar Number[] order = [];

        event Scored();

        on Scored {
            order.ModAppend(1);
        }

        rule: "Fire" {
            Scored();
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("order", Values(1, 2));
    }

    [TestMethod("Events: 'event' and 'on' still work as names")]
    public void WordsStillNames()
    {
        Compile("""
        globalvar Number on;
        globalvar Number total;

        void UsesNames(Number on, Number event) {
            total = on + event;
        }

        rule: "Names" {
            define event = 5;
            on = event + 1;
            UsesNames(2, 3);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("on", 6)
        .AssertVariable("total", 5);
    }

    [TestMethod("Events: mistakes are reported where they are")]
    public void Mistakes()
    {
        Compile("""
        globalvar Number total;

        event Twice();
        event Twice(Number value);
        on Missing { total += 1; }

        void Helper() {}
        on Helper { total += 1; }

        event Checked();
        on Checked { return 5; }

        class Thing {
            event Inside();
        }

        event Loop(Number depth);
        on Loop { Loop(depth + 1); }

        event Attacked();
        on Attacked { SmallMessage(Attacker(), "hit"); }
        rule: "Global" { Attacked(); }
        """)
        .AssertSearchError("There is already an event named 'Twice'")
        .AssertSearchError("No event named 'Missing'")
        .AssertSearchError("'Helper' is a method, not an event")
        .AssertSearchError("Return type is void, no value can be returned")
        .AssertSearchError("Events go at the top of a file, outside classes and structs")
        .AssertSearchError("Recursion is not allowed here, the event 'Loop(Number)' calls 'on Loop'")
        .AssertSearchError("The event 'Attacked' has a listener that uses a restricted value of type 'Attacker'");
    }

    [TestMethod("Events: firing from a rule where a listener's restricted value exists is fine")]
    public void RestrictedValueInTheRightRule()
    {
        Compile("""
        event Attacked();
        on Attacked { SmallMessage(Attacker(), "hit"); }
        rule: "Damage" Event.OnDamageDealt { Attacked(); }
        """).AssertOk();
    }
}
