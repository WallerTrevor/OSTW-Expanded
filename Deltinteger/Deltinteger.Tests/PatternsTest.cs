using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Parse;
using DeltinScript = Deltin.Deltinteger.Parse.DeltinScript;
using Diagnostics = Deltin.Deltinteger.Parse.Diagnostics;

namespace Deltinteger.Tests;

/// <summary>
/// Patterns and 'when' guards in switches (Parse/SwitchPatterns.cs). In a switch over an enum whose members hold values,
/// an arm or a case names a member and its values: <c>Circle(radius) => radius * 2</c>, <c>Square(_, 0)</c>. 'when' adds
/// a condition: <c>Circle(radius) when radius > 5 => …</c>. A switch statement with patterns or 'when' finds its case by
/// its tests, <c>Index Of Array Value(Array(test1, test2), True)</c>; without them it is the jump table it always was.
/// </summary>
[TestClass]
public class PatternsTest
{
    const string Shapes = """
    enum Shape { Circle(Number), Square(Number, Number), Empty }

    """;

    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    [TestMethod("Patterns: an arm names a member and its values, skips one with '_', or gives a value to equal")]
    public void ArmsWithNames()
    {
        var result = Compile(Shapes + """
        globalvar Shape shape;
        globalvar Number circleArea;
        globalvar Number squareArea;
        globalvar Number emptyArea;
        globalvar Number big;
        globalvar Number flat;
        globalvar Number notFlat;
        rule: "Measure"
        {
            shape = Shape.Circle(2);
            circleArea = shape switch { Circle(radius) => radius * radius * 3, Shape.Square(width, height) => width * height, Empty => 0 };
            big = shape switch { Circle(radius) when radius > 5 => 2, Circle(_) => 1, _ => 0 };
            shape = Shape.Square(3, 4);
            squareArea = shape switch { Circle(radius) => radius * radius * 3, Shape.Square(width, height) => width * height, Empty => 0 };
            notFlat = shape switch { Square(_, 0) or Square(0, _) => 1, _ => 0 };
            shape = Shape.Square(5, 0);
            flat = shape switch { Square(_, 0) or Square(0, _) => 1, _ => 0 };
            shape = Shape.Empty;
            emptyArea = shape switch { Circle(radius) => radius * radius * 3, Shape.Square(width, height) => width * height, Empty => 0 };
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("circleArea", 12)
            .AssertVariable("big", 1)
            .AssertVariable("squareArea", 12)
            .AssertVariable("notFlat", 0)
            .AssertVariable("flat", 1)
            .AssertVariable("emptyArea", 0);
        // The member's key compared, as 'is' does; names read the variable's slots. Every member is handled: the last arm has no test.
        result.AssertText("Global.circleArea = Global.shape == 0 ? Global.shape_slot0 * Global.shape_slot0 * 3 : (Global.shape == 1 ? Global.shape_slot0 * Global.shape_slot1 : 0);")
            .AssertText("Global.big = Global.shape == 0 && Global.shape_slot0 > 5 ? 2 : (Global.shape == 0 ? 1 : 0);")
            // '_' reads nothing; a value to equal is compared, And-ed to the key.
            .AssertText("Global.flat = Global.shape == 1 && Global.shape_slot1 == 0 || Global.shape == 1 && Global.shape_slot0 == 0 ? 1 : 0;");
    }

    [TestMethod("Patterns: a single enum's names read its array, from its second value")]
    public void SingleEnums()
    {
        var result = Compile("""
        single enum Shape { Circle(Number), Square(Number, Number), Empty }
        globalvar Shape shape;
        globalvar Number area;
        globalvar Number big;
        globalvar Number grown;
        rule: "Measure"
        {
            shape = Shape.Square(3, 4);
            area = shape switch { Circle(radius) => radius * 2, Square(width, height) => width * height, Empty => 0 };
            shape = Shape.Circle(7);
            big = shape switch { Circle(radius) when radius > 5 => 1, Circle(_) => 2, _ => 0 };
            switch (shape)
            {
                case Circle(radius):
                    radius = 9;
                    break;
                default:
                    break;
            }
            grown = shape switch { Circle(radius) => radius, _ => 0 };
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick().AssertVariable("area", 12).AssertVariable("big", 1).AssertVariable("grown", 9);
        result.AssertText("Global.area = First Of(Global.shape) == 0 ? Global.shape[1] * 2 : (First Of(Global.shape) == 1 ? Global.shape[1] * Global.shape[2] : 0);")
            .AssertText("Global.big = First Of(Global.shape) == 0 && Global.shape[1] > 5 ? 1 : (First Of(Global.shape) == 0 ? 2 : 0);");
    }

    [TestMethod("Patterns: 'when' on any arm; its condition ends at the arm's '=>', so 'when ready => 10' isn't a lambda")]
    public void WhenGuards()
    {
        var result = Compile("""
        enum Mode { Easy, Normal, Hard }
        globalvar Number level;
        globalvar Number limit;
        globalvar Boolean ready;
        globalvar Number[] list;
        globalvar Mode mode;
        globalvar Number byLevel;
        globalvar Number byList;
        globalvar Number byMode;
        globalvar Number lookup;
        globalvar Number nested;
        globalvar Number nestedWhen;
        rule: "Pick"
        {
            level = 3;
            limit = 2;
            ready = true;
            list = [1, 5];
            mode = Mode.Normal;
            byLevel = level switch { 1 when ready => 10, 3 when level > limit => 30, 3 => 31, _ => 0 };
            byList = level switch { _ when list.IsTrueForAny(item => item > 4) => 40, _ => 0 };
            byMode = mode switch { Mode.Easy => 1, Mode.Normal when !ready => 2, Mode.Normal => 3, Mode.Hard => 4 };
            lookup = mode switch { Mode.Easy => 1, Mode.Normal => 3, Mode.Hard => 4 };
            nested = level switch { 3 when mode switch { Mode.Normal => true, _ => false } => 5, _ => 0 };
            nestedWhen = level switch { 3 when mode switch { Mode.Normal when ready => true, _ => false } && ready => 6, _ => 0 };
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("byLevel", 30)
            .AssertVariable("byList", 40)
            .AssertVariable("byMode", 3)
            .AssertVariable("lookup", 3)
            .AssertVariable("nested", 5)
            .AssertVariable("nestedWhen", 6);
        result.AssertText("Global.byLevel = Global.level == 1 && Global.ready ? 10 : (Global.level == 3 && Global.level > Global.limit ? 30 : (Global.level == 3 ? 31 : 0));")
            // '_ when …' is the condition alone; a lambda inside it is still a lambda.
            .AssertText("Global.byList = Is True For Any(Global.list, Current Array Element > 4) ? 40 : 0;")
            // With 'when', a switch over an enum isn't a lookup; without, it still is.
            .AssertText("Global.byMode = Global.mode == 0 ? 1 : (Global.mode == 1 && !Global.ready ? 2 : (Global.mode == 1 ? 3 : 4));")
            .AssertText("Global.lookup = Array(1, 3, 4)[Global.mode];");
    }

    [TestMethod("Patterns: arms of names and '_' only handle their member; bare members too; '_ when …' then '_' is fine")]
    public void Complete()
    {
        Compile(Shapes + """
        globalvar Shape shape;
        globalvar Number size;
        globalvar Boolean ready;
        rule: "Measure"
        {
            size = shape switch { Circle(radius) => radius, Square(width, _) => width, Empty => 0 };
            size = shape switch { Circle(radius) when radius > 5 => 1, Circle(_) => 2, Square(_, _) => 3, Empty => 0 };
            size = shape switch { Circle => 1, Shape.Square => 2, Empty => 3 };
            size = shape switch { _ when ready => 1, _ => 0 };
            switch (shape)
            {
                case Circle(radius):
                    size = radius;
                    break;
                case Square(_, height):
                    size = height;
                    break;
                case Empty:
                    break;
            }
            switch (shape)
            {
                case Circle(radius):
                    size = radius;
                case Empty:
                    size += 1;
                    break;
                default:
                    break;
            }
            switch (shape)
            {
                case Empty:
                    return;
                case Circle(radius):
                    size = radius;
                    break;
                default:
                    break;
            }
        }
        """).AssertOk().AssertNoWarnings();
    }

    [TestMethod("Patterns: a switch statement with patterns or 'when' finds its case by its tests; names can set the variable")]
    public void Statements()
    {
        var result = Compile(Shapes + """
        globalvar Shape shape;
        globalvar Number size;
        globalvar Number level;
        globalvar Boolean ready;
        globalvar Number picked;
        globalvar Number plain;
        enum Mode { Easy, Normal, Hard }
        globalvar Mode mode;
        globalvar Number byMode;
        rule: "Measure"
        {
            shape = Shape.Square(3, 4);
            switch (shape)
            {
                case Circle(radius) when radius > 5:
                    size = radius;
                    break;
                case Square(width, height):
                    size = width * height;
                    width = 10;
                    break;
                default:
                    size = -1;
                    break;
            }
            level = 2;
            ready = true;
            switch (level)
            {
                case 1: picked = 1; break;
                case 2 when !ready: picked = 2; break;
                case 2: picked = 3; break;
            }
            switch (level)
            {
                case 1: plain = 1; break;
                case 2: plain = 2; break;
            }
            mode = Mode.Normal;
            switch (mode)
            {
                case Mode.Easy: byMode = 1; break;
                case Mode.Normal: byMode = 2; break;
                case Mode.Hard: byMode = 3; break;
            }
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("size", 12)
            .AssertVariable("shape_slot0", 10)
            .AssertVariable("picked", 3)
            .AssertVariable("plain", 2)
            .AssertVariable("byMode", 2);
        // The first test that is True picks the case; none, the default (the first skip count).
        result.AssertText("Skip(Array(5, 0, 2)[Index Of Array Value(Array(Global.shape == 0 && Global.shape_slot0 > 5, Global.shape == 1), True) + 1]);")
            // Setting a name sets the variable's slot.
            .AssertText("Global.shape_slot0 = 10;")
            .AssertText("Skip(Array(5, 0, 2, 4)[Index Of Array Value(Array(Global.level == 1, Global.level == 2 && !Global.ready, Global.level == 2), True) + 1]);")
            // Without patterns or 'when', the jump table on the value, as before.
            .AssertText("Skip(Array(3, 0, 2)[Index Of Array Value(Array(1, 2), Global.level) + 1]);")
            // An enum without values: its members are values, so the jump table too.
            .AssertText("Skip(Array(5, 0, 2, 4)[Index Of Array Value(Array(0, 1, 2), Global.mode) + 1]);");
    }

    [TestMethod("Patterns: a switch expression compiled twice in one place (a parameter's default value) gives its names each time")]
    public void CompiledTwice()
    {
        var result = Compile(Shapes + """
        globalvar Shape shape;
        globalvar Number size;
        Number Twice(Number amount = shape switch { Circle(radius) => radius, _ => 0 }) { return amount * 2; }
        rule: "Twice"
        {
            shape = Shape.Circle(3);
            size = Twice() + Twice();
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick().AssertVariable("size", 12);
    }

    [TestMethod("Patterns: a statement's value that isn't a variable is kept in one when names read it, or when it is random")]
    public void KeptValues()
    {
        var result = Compile(Shapes + """
        globalvar Number size;
        globalvar Number pick;
        globalvar Number other;
        globalvar Number level;
        globalvar Boolean ready;
        globalvar Number inside;
        globalvar Number ofStruct;
        Shape Make(Number value) { return Shape.Square(value, value + 1); }
        rule: "Measure"
        {
            switch (Make(5))
            {
                case Square(width, height):
                    size = width * height;
                    break;
                default:
                    break;
            }
            switch (RandomInteger(1, 1))
            {
                case 1 when size > 0:
                    pick = 1;
                    break;
                default:
                    pick = 2;
                    break;
            }
            switch (level + 1)
            {
                case 1 when ready:
                    other = 1;
                    break;
                default:
                    other = 2;
                    break;
            }
            switch (RandomInteger(1, 1) + 1)
            {
                case 2 when ready:
                    inside = 1;
                    break;
                default:
                    inside = 2;
                    break;
            }
            switch (Shape.Circle(RandomInteger(5, 5)))
            {
                case Circle(5):
                    ofStruct = 1;
                    break;
                default:
                    ofStruct = 2;
                    break;
            }
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick().AssertVariable("size", 30).AssertVariable("pick", 1).AssertVariable("other", 2).AssertVariable("inside", 2).AssertVariable("ofStruct", 1);
        result.AssertText("Global.switchValue_slot1 = Global.value + 1;")
            .AssertText("Skip(Array(1, 0)[Index Of Array Value(Array(Global.switchValue == 1), True) + 1]);")
            .AssertText("Global.size = Global.switchValue_slot0 * Global.switchValue_slot1;")
            .AssertText("Global.switchValue_0 = Random Integer(1, 1);")
            .AssertText("Index Of Array Value(Array(Global.switchValue_0 == 1 && Global.size > 0), True)")
            // No names and nothing random: worked out where it is tested.
            .AssertText("Index Of Array Value(Array(Global.level + 1 == 1 && Global.ready), True)")
            // Random inside the value, or inside a struct's values: kept too.
            .AssertText("Global.switchValue_1 = Random Integer(1, 1) + 1;")
            .AssertText("Global.switchValue_slot0_0 = Random Integer(5, 5);")
            .AssertText("Index Of Array Value(Array(Global.switchValue_2 == 0 && Global.switchValue_slot0_0 == 5), True)")
            .AssertNoText("switchValue_3");
    }

    [TestMethod("Patterns: over an object's variable or a player's, names read and set it there; struct values work")]
    public void ObjectsPlayersAndStructs()
    {
        var result = Compile(Shapes + """
        struct Point { public Number X; public Number Y; public Boolean operator ==(Point left, Point right): left.X == right.X; }
        enum Spot { At(Point), Nowhere }
        globalvar Number fromClass;
        globalvar Number fromPlayer;
        globalvar Number spotSum;
        globalvar Number sameX;
        globalvar Number playerPick;
        playervar Shape playerShape;
        class Holder
        {
            public Shape Kind;
            public Number Grow()
            {
                switch (Kind)
                {
                    case Circle(radius):
                        radius = radius + 1;
                        return radius;
                    case Square(width, height):
                        return width + height;
                    default:
                        return 0;
                }
            }
        }
        rule: "Setup"
        {
            Holder holder = new Holder();
            holder.Kind = Shape.Circle(4);
            fromClass = holder.Grow();
            Spot spot = Spot.At({ X: 3, Y: 4 });
            spotSum = spot switch { At(point) => point.X + point.Y, Nowhere => 0 };
            // Point's == compares X alone.
            sameX = spot switch { At({X: 3, Y: 0}) => 1, _ => 0 };
        }
        rule: "Player" Event.OngoingPlayer
        {
            EventPlayer().playerShape = Shape.Square(2, 6);
            switch (EventPlayer().playerShape)
            {
                case Square(width, height) when height > 5:
                    height = 1;
                    fromPlayer = width + height;
                    break;
                default:
                    break;
            }
            switch (RandomInteger(1, 1))
            {
                case 1 when fromPlayer > 0:
                    playerPick = 1;
                    break;
                default:
                    playerPick = 2;
                    break;
            }
        }
        """).AssertOk().AssertNoWarnings();
        result.Emulate(null, "host").Tick()
            .AssertVariable("sameX", 1)
            .AssertVariable("playerPick", 1)
            .AssertVariable("fromClass", 5)
            .AssertVariable("spotSum", 7)
            .AssertVariable("fromPlayer", 3);
        result.AssertText("Global._objectVariable_1[Global.holder] = Global._objectVariable_1[Global.holder] + 1;")
            .AssertText("Index Of Array Value(Array(Event Player.playerShape == 1 && Event Player.playerShape_slot1 > 5), True)")
            .AssertText("Event Player.playerShape_slot1 = 1;")
            // Each player's own: two players running the rule at once can't mix them up.
            .AssertText("Event Player.switchValue = Random Integer(1, 1);");
    }

    [TestMethod("Patterns: a switch expression with names and 'when' works in a rule's condition")]
    public void Conditions()
    {
        var result = Compile(Shapes + """
        globalvar Shape shape;
        globalvar Number fired;
        rule: "Big" if (shape switch { Circle(radius) when radius > 5 => true, _ => false })
        {
            fired += 1;
        }
        """).AssertOk().AssertNoWarnings();
        result.AssertText("(Global.shape == 0 && Global.shape_slot0 > 5 ? True : False) == True;");
        result.EmulateTick()
            .AssertVariable("fired", 0)
            .SetVariable("shape", 0).SetVariable("shape_slot0", 3).Tick()
            .AssertVariable("fired", 0)
            .SetVariable("shape_slot0", 9).Tick()
            .AssertVariable("fired", 1);
    }

    [TestMethod("Patterns: mistakes")]
    public void Mistakes()
    {
        var result = Compile(Shapes + """
        enum Mode { Easy, Normal, Hard }
        struct Box { public Shape Kind; }
        struct Cell { public Number Row; public Boolean operator ==(Cell left, Cell right) { return left.Row == right.Row; } }
        enum Place { In(Cell), Out }
        globalvar Shape shape;
        globalvar Shape saved;
        globalvar Mode mode;
        globalvar Number size;
        globalvar Boolean ready;
        globalvar Box box;
        globalvar Place place;
        playervar Number marks;
        Number Hit() { size += 1; return size; }
        Shape MakeShape() { return Shape.Square(1, 2); }
        rule: "Measure"
        {
            size = shape switch { Circle(radius) when radius > 5 => 1, Square(width, height) => 2, Empty => 0 };
            size = shape switch { Circle(5) => 1, Empty => 0 };
            size = shape switch { Circle(radius) => 1, Circle(other) when other > 2 => 2, _ => 0 };
            size = shape switch { Circel(radius) => 1, _ => 0 };
            size = shape switch { Shape.Sqare => 1, _ => 0 };
            size = shape switch { Circle(radius, extra) => 1, _ => 0 };
            size = shape switch { Empty(value) => 1, _ => 0 };
            size = shape switch { Circle(radius) or Square(radius, _) => radius, _ => 0 };
            size = shape switch { Circle(radius: across) => across, _ => 0 };
            size = mode switch { Mode.Easy when ready => 1, Mode.Normal => 2, Mode.Hard => 3 };
            size = size switch { 1 => 2, _ when ready => 3 };
            size = size switch { 1 when Hit() > 0 => 2, _ => 0 };
            size = size switch { _ => 1, 2 when ready => 2 };
            switch (shape)
            {
                case Circle(radius):
                case Square(width, height):
                    size = 1;
                    break;
                case Empty:
                    break;
            }
            switch (shape)
            {
                case Square(width, height):
                default:
                    break;
            }
            switch (shape)
            {
                case Circle(across):
                case Empty:
                    break;
                case Square(_, _):
                    break;
            }
            switch (shape)
            {
                case Circle(radius):
                    size = radius;
                case Square(width, height):
                    size = width;
                    break;
                default:
                    break;
            }
            switch (size)
            {
                case 1 when Hit() > 0:
                    break;
            }
            switch (shape)
            {
                case Circle(radius) when radius > 1:
                    break;
                case Square(_, _):
                    break;
            }
            switch (shape)
            {
                case saved:
                    break;
                default:
                    break;
            }
            size = shape switch { box.Kind => 1, _ => 0 };
            switch (MakeShape())
            {
                case Square(width, height):
                    width = 1;
                    break;
                default:
                    break;
            }
            size = shape switch { Circle(box.Kind) => 1, _ => 0 };
            size = shape switch { Circle(radius) when marks > 0 => 1, _ => 0 };
            size = ready switch { true when size > 1 => 1, false => 0 };
            switch (shape)
            {
                case Circle(_):
                case Square(_, 0):
                case Empty:
                    break;
            }
            switch (shape)
            {
                case Circle(radius):
                    size = radius;
                    break;
                case Empty:
                    size = radius;
                    break;
                default:
                    break;
            }
            size = place switch { In({Row: 1}) => 1, _ => 0 };
        }
        """);
        var messages = Messages(result);
        string all = string.Join("\n", messages);
        void Has(string message, int count = 1) => Assert.AreEqual(count, messages.Count(text => text == message), message + "\n---\n" + all);
        Has("This switch doesn't handle every Shape.Circle: 'when' or a value to equal leaves some out. Add an arm without them, or _ => …");
        Has("This switch doesn't handle Shape.Square, or every Shape.Circle ('when' or a value to equal leaves some out): add an arm for each, or _ => …");
        Has("Shape.Circle is handled already, by an arm before this one");
        Has("Shape has no member called Circel");
        Has("Shape has no member called Sqare");
        Has("Shape.Circle holds 1 value: this pattern gives 2");
        Has("Shape.Empty holds no values");
        // One for each name; and no second error for 'radius' given twice.
        Has("An arm with 'or' can't give names: they'd have no value when its other pattern matched. Give each pattern its own arm", 2);
        Has("A pattern's values go by place: leave out the name and ':'");
        Has("This switch doesn't handle every Mode.Easy: 'when' or a value to equal leaves some out. Add an arm without them, or _ => …");
        Has("This switch on a Number needs a '_ => …' arm, for the values its arms don't name");
        // One for 'when Hit() > 0', and one for an == with actions in a value to equal.
        Has("A switch expression's arms can't run actions: every arm is worked out, whichever is chosen. Use a switch statement", 2);
        Has("This arm is never chosen: the '_' before it matches every value");
        Has("A case that gives names needs statements of its own: the case or default before it shares them, and the names would have no values when that one is chosen");
        Has("This default shares its statements with a case that gives names, which would have no values when the default is chosen: give it statements of its own");
        Has("This case shares its statements with a case that gives names, which would have no values when this one is chosen: give it statements of its own");
        Has("The case before this one runs on into it, with no break: its names would be read from the other case's member. End that case with break");
        Has("A case's 'when' can't run actions: every case's test is worked out at the start of the switch");
        Has("This switch doesn't handle Shape.Empty, or every Shape.Circle ('when' or a value to equal leaves some out): add a case for each, or a default");
        // A case that is a value (case saved:), and an arm whose value isn't the enum's name (box.Kind).
        Has("A Shape can't be compared with a Shape", 2);
        // A name over a value that isn't a variable can't be set.
        Has("The variable 'width' cannot be set");
        Has("A Number can't be compared with a Shape");
        // A restricted value in a 'when' still counts for the rule.
        Has("The variable 'marks' is a player variable and no player was provided in a global rule.");
        // 'true when …' doesn't handle true.
        Has("This switch on a Boolean needs a '_ => …' arm, for the values its arms don't name");
        Has("This switch doesn't handle every Shape.Square: 'when' or a value to equal leaves some out. Add a case without them, or a default");
        // A case's names are its own: the statements of the case after it can't read them.
        Has("The variable radius does not exist in the current scope.");
        Assert.IsFalse(messages.Any(text => text.Contains("already exists")), all);
        // And nothing else: each mistake is said once.
        Assert.AreEqual(29, messages.Length, all);
        // The run-on is a warning; the rest are errors.
        Assert.AreEqual(Deltin.Deltinteger.LanguageServer.Diagnostic.Warning,
            result.Diagnostics.Enumerate().First(diagnostic => diagnostic.message.StartsWith("The case before this one")).severity);
    }

    [TestMethod("Patterns: a pattern can write the enum with its namespace, Geo.Shape.Circle(radius)")]
    public void Namespaces()
    {
        const string code = """
        namespace Geo
        {
            enum Shape { Circle(Number), Square(Number, Number), Empty }
        }
        globalvar Geo.Shape shape;
        globalvar Number size;
        globalvar Number again;
        rule: "Measure"
        {
            shape = Geo.Shape.Square(3, 4);
            size = shape switch { Geo.Shape.Circle(radius) => radius, Geo.Shape.Square(width, height) => width * height, Empty => 0 };
            switch (shape)
            {
                case Geo.Shape.Square(width, _):
                    again = width;
                    break;
                default:
                    break;
            }
        }
        """;
        Compile(code).AssertOk().AssertNoWarnings().EmulateTick().AssertVariable("size", 12).AssertVariable("again", 3);

        // The namespace in a pattern is a use of it: renaming the namespace renames it.
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int armLine = Array.FindIndex(lines, line => line.Contains("size = shape switch"));
        var key = file.Elements.KeyFromPosition(new DocPos(0, lines[0].IndexOf("Geo") + 1)).key;
        Assert.IsNotNull(key, "no key for the namespace");
        CollectionAssert.Contains(script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link => link.Location.range.Start.Line).ToArray(), armLine);

        // A namespace that isn't there.
        var wrong = Messages(Compile(code.Replace("Geo.Shape.Circle(radius)", "Gee.Shape.Circle(radius)")));
        CollectionAssert.Contains(wrong, "There's no namespace called Gee", string.Join("\n", wrong));
    }

    [TestMethod("Patterns: names hover with their type; members in patterns are renamed with the member, and complete")]
    public void EditorSupport()
    {
        const string code = """
        enum Shape { Circle(Number), Square(Number, Number), Empty }
        globalvar Shape shape;
        globalvar Number size;
        rule: "Measure"
        {
            size = shape switch { Circle(radius) => radius, Shape.Square(width, height) => width * height, Empty => 0 };
            switch (shape)
            {
                case Circle(across) when across > 1:
                    size = across;
                    break;
                default:
                    break;
            }
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int Line(string text) => Array.FindIndex(lines, line => line.Contains(text));
        int armLine = Line("size = shape switch"), caseLine = Line("case Circle(across)");

        var hovers = file.GetHoverRanges().ToArray();
        string allHovers = string.Join("\n---\n", hovers.Select(hover => hover.Range + ": " + hover.Content.ToString(false)));
        Assert.IsTrue(hovers.Any(hover => hover.Range.Start.Line == armLine && hover.Content.ToString(false).Contains("Number radius")), allHovers);
        Assert.IsTrue(hovers.Any(hover => hover.Range.Start.Line == caseLine && hover.Content.ToString(false).Contains("Number across")), allHovers);

        int[] LinkedLines(int line, string name)
        {
            var key = file.Elements.KeyFromPosition(new DocPos(line, lines[line].IndexOf(name) + 1)).key;
            Assert.IsNotNull(key, name);
            return script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link => link.Location.range.Start.Line).ToArray();
        }
        // The member's declaration and its patterns: renaming one renames all.
        CollectionAssert.AreEquivalent(new[] { 0, armLine, caseLine }, LinkedLines(0, "Circle"));
        CollectionAssert.AreEquivalent(new[] { 0, armLine, caseLine }, LinkedLines(caseLine, "Circle"));
        // The enum's name before a member: renaming the enum renames it.
        CollectionAssert.Contains(LinkedLines(0, "Shape"), armLine);
        // A case's name: in its pattern, its 'when' and its statements.
        CollectionAssert.AreEquivalent(new[] { caseLine, caseLine, Line("size = across") }, LinkedLines(caseLine, "across"));

        // After "Shape.": the members.
        var position = new DocPos(armLine, lines[armLine].IndexOf("Square") + 1);
        var labels = file.GetCompletionRanges().Where(range => range.Range.IsInside(position)).OrderBy(range => range.Range)
            .First().GetCompletion(position, true).Select(item => item.Label).ToArray();
        CollectionAssert.IsSubsetOf(new[] { "Circle", "Square", "Empty" }, labels, string.Join(", ", labels));

        // A member in a pattern is colored as one.
        Assert.IsTrue(file.GetSemanticTokens().Any(token => token.Range.Start.Line == armLine
            && token.Range.Start.Character == lines[armLine].IndexOf("Circle") && token.TokenType == "enummember"), "no token for Circle");
    }
}
