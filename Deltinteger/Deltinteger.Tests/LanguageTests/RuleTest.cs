namespace Deltinteger.Tests;

[TestClass]
public class RuleTest
{
    [TestMethod("Invalid condition value type")]
    public void InvalidConditionValueType()
    {
        Compile(
            """
            rule: ""
            if ({ A: 1 })
            {}
            """)
        .AssertSearchError("The value of a condition cannot be a constant or parallel value");

        Compile(
            """
            rule: ""
            if (EffectRev.Color)
            {}
            """)
        .AssertSearchError("The value of a condition cannot be a constant or parallel value");
    }

    [TestMethod("A method with x++ or x-- can't be used in a condition: they are actions, as x += 1 is")]
    public void IncrementInCondition()
    {
        // Before, its ++ went among the rule's actions with no error.
        const string methods = """
            globalvar Number count;
            Boolean Bump() { count++; return count > 2; }
            Boolean Drop() { count--; return count < 0; }

            """;
        Compile(methods + "rule: \"Go\" if (Bump()) { count = 1; }").AssertSearchError("The function 'Bump' cannot be used in a condition because it generates actions.");
        Compile(methods + "rule: \"Go\" if (Drop()) { count = 1; }").AssertSearchError("The function 'Drop' cannot be used in a condition because it generates actions.");
        // As an action, it is fine.
        Compile(methods + "rule: \"Go\" { if (Bump()) count = 1; }").AssertOk().AssertText("Global.count += 1;");
    }

    [TestMethod("A for loop counting in a class's field starts from its start value and goes by its step, up or down")]
    public void ForLoopStartsAtItsStart()
    {
        // A field isn't a workshop variable of its own, so the loop is a While: before, it counted from 0 whatever the
        // start, and by 1 whatever the step, so from 5 to 8 ran 8 times, not 3.
        Compile("""
            class Box { public Number count; }
            globalvar Box box;
            globalvar Number seen;
            globalvar Number byTwo;
            globalvar Number down;
            globalvar Number step = -2;
            globalvar Number counted;
            globalvar Number downAuto;
            rule: "Loop"
            {
                box = new Box();
                for (box.count = 5; 8; 1) { seen += 1; }
                // 2, 4 and 6.
                for (box.count = 2; 8; 2) { byTwo += 1; }
                // 5, 3 and 1: a negative step goes down while above the stop.
                for (box.count = 5; 0; -2) { down += 1; }
                // The same, with a step worked out as the game runs.
                for (box.count = 5; 0; step) { counted += 1; }
                // A workshop For, which goes down too: 5, 4, 3, 2 and 1.
                for (define i = 5; 0; -1) { downAuto += 1; }
            }
            """).AssertOk().AssertText("= 5;").EmulateTick()
            .AssertVariable("seen", 3)
            .AssertVariable("byTwo", 3)
            .AssertVariable("down", 3)
            .AssertVariable("counted", 3)
            .AssertVariable("downAuto", 5);
    }
}