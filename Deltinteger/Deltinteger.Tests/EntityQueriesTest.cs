using System.Text.RegularExpressions;
using Deltin.Deltinteger.Parse;
using Deltin.Deltinteger.Parse.Lambda;
using DeltinScript = Deltin.Deltinteger.Parse.DeltinScript;
using Diagnostics = Deltin.Deltinteger.Parse.Diagnostics;
using TestResult = Deltin.Deltinteger.Parse.TestResult;

namespace Deltinteger.Tests;

/// <summary>
/// Entity queries (Parse/Types/Classes/EntityQueries.cs): every class and interface has <c>Drone.All</c> (every object
/// of it that exists, in slot order), <c>Drone.Count</c> and <c>Drone.Where(drone => ...)</c>, compiled to a Filtered
/// Array over the class index array's slots. Arrays have Where too, another name for Filter. A lambda of an array
/// function reading the value of one it is in is an error: both are the workshop's one Current Array Element.
/// </summary>
[TestClass]
public class EntityQueriesTest
{
    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    static EmulateValue[] Numbers(params double[] values) => values.Select(value => (EmulateValue)value).ToArray();

    /// <summary>A compile as the editor does it, to read what it keeps for the editor.</summary>
    static DeltinScript Build(string text)
    {
        TestUtils.Setup();
        var script = new DeltinScript(new(new Diagnostics(), text)
        {
            SourcedSettings = new(null, new() { CompileMiscellaneousComments = false, CStyleWorkshopOutput = true, OptimizeOutput = true })
        });
        return script;
    }

    static CodeType TypeNamed(DeltinScript script, string name) =>
        script.Types.DefinedTypes.OfType<DefinedClassInitializer>().FirstOrDefault(type => type.Name == name)?.WorkingInstance
        ?? script.GetComponent<Deltin.Deltinteger.Parse.Interfaces.InterfacesComponent>().Interfaces.First(type => type.Name == name).Type;

    const string Drones = """
    class Drone
    {
        public Number Health;
        public constructor(Number health) { Health = health; }
    }

    """;

    [TestMethod("Queries: All, Count and Where give the class's objects that exist, in slot order, as written by hand")]
    public void AllCountWhere()
    {
        var result = Compile(Drones + """
        class Turret { public Number Heat; }
        globalvar Drone[] slots;
        globalvar Number count;
        globalvar Number[] healths;
        globalvar Number[] hurt;
        rule: "Setup"
        {
            new Drone(100);
            new Turret();
            new Drone(40);
            Drone gone = new Drone(60);
            new Drone(10);
            delete gone;
            slots = Drone.All;
            count = Drone.Count;
            healths = Drone.All.Map(drone => drone.Health);
            hurt = Drone.Where(drone => drone.Health < 50).Map(drone => drone.Health);
        }
        """).AssertOk().AssertNoWarnings();
        // Slots 1, 3 and 5: the turret took 2, and the deleted drone's 4 is free.
        result.EmulateTick()
            .AssertVariable("slots", Numbers(1, 3, 5))
            .AssertVariable("count", 3)
            .AssertVariable("healths", Numbers(100, 40, 10))
            .AssertVariable("hurt", Numbers(40, 10));
        result.AssertText("Global.slots = Filtered Array(Mapped Array(Global._classIndexes, Current Array Index), Global._classIndexes[Current Array Element] == 1);")
            .AssertText("Global.count = Count Of(Filtered Array(Global._classIndexes, Current Array Element == 1));")
            // Where's condition is in the same Filtered Array.
            .AssertText("Filtered Array(Mapped Array(Global._classIndexes, Current Array Index), Global._classIndexes[Current Array Element] == 1 && Global._objectVariable_0[Current Array Element] < 50)");
    }

    [TestMethod("Queries: a class's include the objects of the classes that extend it; an abstract class's only theirs")]
    public void Subclasses()
    {
        var result = Compile("""
        class Drone { public Number Health = 100; }
        class FastDrone : Drone { }
        abstract class Shape { }
        class Square : Shape { }
        class Circle : Shape { }
        globalvar Number drones;
        globalvar Number fast;
        globalvar Number shapes;
        globalvar Number squares;
        rule: "Setup"
        {
            new Drone();
            new FastDrone();
            new FastDrone();
            new Square();
            new Circle();
            new Circle();
            drones = Drone.Count;
            fast = FastDrone.Count;
            shapes = Shape.All.Length;
            squares = Square.Count;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("drones", 3)
            .AssertVariable("fast", 2)
            .AssertVariable("shapes", 3)
            .AssertVariable("squares", 1);
        // Drone is 1 and FastDrone 3 (Shape took 2).
        result.AssertText("Global.drones = Count Of(Filtered Array(Global._classIndexes, Array Contains(Array(1, 3), Current Array Element)));")
            .AssertText("Global.fast = Count Of(Filtered Array(Global._classIndexes, Current Array Element == 3));");
        // Shape's ID isn't among its classes': no object is ever a Shape itself.
        var shapes = Regex.Match(result.Code, @"Global\.shapes = Count Of\(Filtered Array\(Mapped Array\(Global\._classIndexes, Current Array Index\), Array Contains\(Array\((\d+), (\d+)\)").Groups;
        Assert.IsTrue(shapes[1].Success, "Shape.All lists two classes: " + result.Code);
        var squareId = Regex.Match(result.Code, @"Global\.squares = Count Of\(Filtered Array\(Global\._classIndexes, Current Array Element == (\d+)\)\)").Groups[1].Value;
        CollectionAssert.Contains(new[] { shapes[1].Value, shapes[2].Value }, squareId);
    }

    [TestMethod("Queries: with class generations, the references of the objects, Vector(slot, generation, 0); their lambdas' references aren't checked before the statement")]
    public void Generations()
    {
        var result = Compile(Drones + """
        globalvar Drone gone;
        globalvar Number[] healths;
        globalvar Number[] hurt;
        globalvar Number count;
        globalvar Number firstHealth;
        globalvar Number done;
        rule: "Setup"
        {
            gone = new Drone(100);
            new Drone(40);
            delete gone;
            // Slot 1 again, in its next generation.
            new Drone(10);
            healths = Drone.All.Map(drone => drone.Health);
            hurt = Drone.Where(drone => drone.Health < 50).Map(drone => drone.Health);
            count = Drone.Count;
            firstHealth = Drone.All[0].Health;
            done = 1;
        }
        """, classGenerations: true).AssertOk();
        result.EmulateTick()
            .AssertVariable("healths", Numbers(10, 40))
            .AssertVariable("hurt", Numbers(10, 40))
            .AssertVariable("count", 2)
            .AssertVariable("firstHealth", 10)
            .AssertVariable("done", 1);
        result.AssertText("Mapped Array(Filtered Array(Mapped Array(Global._classIndexes, Current Array Index), Global._classIndexes[Current Array Element] == 1), Vector(Current Array Element, Global._classGenerations[Current Array Element], 0))")
            .AssertText("Global._objectVariable_0[X Component Of(Current Array Element)] < 50")
            // Drone.All[0] is checked: its Current Array Element is the one of its own Filtered Array.
            .AssertText("Global._classValidationInput = Array(1, 22, Mapped Array(")
            .AssertNoText(", Current Array Element);");
    }

    [TestMethod("Queries: a lambda over objects with class generations no longer stops the rule (its reference was checked outside the array)")]
    public void LambdasOverObjects()
    {
        var result = Compile(Drones + """
        globalvar Drone[] list;
        globalvar Drone one;
        globalvar Number[] healths;
        globalvar Number done;
        rule: "Setup"
        {
            one = new Drone(50);
            Drone low = new Drone(10);
            Drone high = new Drone(90);
            list = [low, high, one];
            healths = list.Filter(drone => drone.Health < one.Health).Map(drone => drone.Health);
            done = 1;
        }
        """, classGenerations: true).AssertOk();
        result.EmulateTick()
            .AssertVariable("healths", Numbers(10))
            .AssertVariable("done", 1);
        // one is still checked.
        result.AssertText("Global._classValidationInput = Array(1, 16, Global.one);")
            .AssertNoText(", Current Array Element);");
    }

    [TestMethod("Queries: with class generations, a lambda's references made from its index, or from an outer lambda's value in an inner array, aren't checked before the statement; references made with an array function outside any lambda still are")]
    public void ValidationInLambdas()
    {
        var result = Compile(Drones + """
        class Turret { public Drone[] Targets; }
        globalvar Drone gone;
        globalvar Drone[] list;
        globalvar Turret[] turrets;
        globalvar Number[] byIndex;
        globalvar Number[] firstTargets;
        globalvar Number sorted;
        globalvar Number mapped;
        globalvar Number filtered;
        globalvar Number anyAlive;
        globalvar Number allAlive;
        globalvar Number done;
        rule: "Setup"
        {
            gone = new Drone(100);
            Drone kept = new Drone(40);
            list = [gone, kept];
            delete gone;
            Turret tower = new Turret();
            tower.Targets = [kept];
            turrets = [tower];
            // list[0] is deleted: checked outside the array, list[Current Array Index] would be it, and the rule would stop.
            byIndex = list.Filter((drone, place) => place > 0 && list[place].Health > 30).Map(drone => drone.Health);
            // The inner Filtered Array goes over the outer value's Targets: outside the arrays, slot 0's.
            firstTargets = turrets.Map(turret => turret.Targets.Filter(target => target.Health > 0)[0].Health);
            // Made with an array function, outside any lambda: each is checked.
            sorted = Drone.All.SortedArray(drone => drone.Health)[0].Health;
            mapped = Drone.All.Map(drone => drone)[0].Health;
            filtered = Drone.All.Filter(drone => drone.Health > 0)[0].Health;
            anyAlive = (Drone.All.IsTrueForAny(drone => drone.Health > 0) ? Drone.All[0] : kept).Health;
            allAlive = (Drone.All.IsTrueForAll(drone => drone.Health > 0) ? Drone.All[0] : kept).Health;
            done = 1;
        }
        """, classGenerations: true).AssertOk();
        result.EmulateTick()
            .AssertVariable("byIndex", Numbers(40))
            .AssertVariable("firstTargets", Numbers(40))
            .AssertVariable("sorted", 40)
            .AssertVariable("mapped", 40)
            .AssertVariable("filtered", 40)
            .AssertVariable("anyAlive", 40)
            .AssertVariable("allAlive", 40)
            .AssertVariable("done", 1);
        foreach (var function in new[] { "Sorted Array", "Mapped Array", "Filtered Array", "Is True For Any", "Is True For All" })
            StringAssert.Matches(result.Code, new Regex(@"_classValidationInput = Array\(1, \d+, [^;]*" + function + @"\("), function + " is checked");
    }

    [TestMethod("Queries: none made, an empty list and 0; an interface no class implements, Empty Array and 0 as they are")]
    public void NoneMade()
    {
        var result = Compile("""
        class Wing { public Number Span; }
        interface Damageable { void Hurt(Number amount); }
        globalvar Wing[] wings;
        globalvar Wing[] wide;
        globalvar Number count;
        globalvar Damageable[] things;
        globalvar Number thingCount;
        globalvar Damageable[] someThings;
        rule: "Setup"
        {
            wings = Wing.All;
            wide = Wing.Where(wing => wing.Span > 2);
            count = Wing.Count;
            things = Damageable.All;
            thingCount = Damageable.Count;
            someThings = Damageable.Where(thing => thing != null);
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("wings", Numbers())
            .AssertVariable("wide", Numbers())
            .AssertVariable("count", 0);
        result.AssertText("Global.things = Empty Array;")
            .AssertText("Global.thingCount = 0;")
            .AssertText("Global.someThings = Empty Array;");
    }

    [TestMethod("Queries: a member of the class's own, or its parent's, with the name wins")]
    public void OwnMembersWin()
    {
        const string code = """
        class Base { public static Number Count = 7; }
        class Drone : Base
        {
            public static Drone[] All() { return []; }
            public static Number Where(Number value) { return value * 2; }
        }
        globalvar Number count;
        globalvar Drone[] list;
        globalvar Number doubled;
        globalvar Number bases;
        rule: "Setup"
        {
            new Drone();
            count = Drone.Count;
            list = Drone.All();
            doubled = Drone.Where(4);
            bases = Base.All.Length;
        }
        """;
        Compile(code).AssertOk().AssertNoWarnings().EmulateTick()
            .AssertVariable("count", 7)
            .AssertVariable("list", Numbers())
            .AssertVariable("doubled", 8)
            // Base has All and Where still: a Drone is one of its objects.
            .AssertVariable("bases", 1);

        var script = Build(code);
        CollectionAssert.AreEqual(new[] { "All", "Where" }, EntityQueries.QueryNames(TypeNamed(script, "Base")));
        CollectionAssert.AreEqual(Array.Empty<string>(), EntityQueries.QueryNames(TypeNamed(script, "Drone")));
    }

    [TestMethod("Queries: an interface's give the objects of every class that implements it, and of the classes that extend those")]
    public void Interfaces()
    {
        var result = Compile("""
        interface Damageable { void Hurt(Number amount); }
        class Drone : Damageable
        {
            public Number Health = 100;
            public void Hurt(Number amount) { Health -= amount; }
        }
        class BigDrone : Drone { }
        class Wall : Damageable
        {
            public Number Cracks = 0;
            public void Hurt(Number amount) { Cracks += 1; }
        }
        class Turret { }
        globalvar Drone drone;
        globalvar BigDrone big;
        globalvar Wall wall;
        globalvar Number count;
        globalvar Number droneHealth;
        globalvar Number bigHealth;
        globalvar Number cracks;
        globalvar Number others;
        rule: "Setup"
        {
            drone = new Drone();
            new Turret();
            big = new BigDrone();
            wall = new Wall();
            count = Damageable.Count;
            foreach (Damageable thing in Damageable.All)
                thing.Hurt(10);
            droneHealth = drone.Health;
            bigHealth = big.Health;
            cracks = wall.Cracks;
            others = Damageable.Where(thing => thing != wall).Length;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("count", 3)
            .AssertVariable("droneHealth", 90)
            .AssertVariable("bigHealth", 90)
            .AssertVariable("cracks", 1)
            .AssertVariable("others", 2);
    }

    [TestMethod("Queries: foreach works the list out once, so deleting the objects or changing what Where checks skips none")]
    public void ForeachKeepsTheList()
    {
        var result = Compile(Drones + """
        globalvar Number[] healths;
        globalvar Number left;
        globalvar Number[] numbers;
        globalvar Number total;
        rule: "Setup"
        {
            numbers = [1, 2];
            foreach (Number number in numbers)
                total += number;
            new Drone(1);
            new Drone(2);
            new Drone(5);
            new Drone(1);
            foreach (Drone drone in Drone.Where(drone => drone.Health < 3))
                drone.Health += 5;
            healths = Drone.All.Map(drone => drone.Health);
            foreach (Drone drone in Drone.All)
                delete drone;
            left = Drone.Count;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("healths", Numbers(6, 7, 5, 6))
            .AssertVariable("left", 0);
        result.AssertText("Global._extendedGlobalCollection[5] = Filtered Array(Mapped Array(Global._classIndexes, Current Array Index), Global._classIndexes[Current Array Element] == 1);")
            .AssertText("For Global Variable(drone_0, 0, Count Of(Global._extendedGlobalCollection[5]), 1);")
            // Another array is gone over as it is.
            .AssertText("For Global Variable(number, 0, Count Of(Global.numbers), 1);");
    }

    [TestMethod("Queries: in a recursive method a foreach over one works it out each pass, as loops there did, so a call inside it doesn't change the caller's list")]
    public void RecursiveForeach()
    {
        // A subroutine: the emulator runs a recursive method that isn't one wrong. Its calls Skip into and out of loops,
        // and the emulator matches an End to the loop it last ran, not the one it closes.
        Compile(Drones + """
        globalvar Number total;
        recursive void Visit(Number depth) "Visit"
        {
            foreach (Drone drone in Drone.Where(drone => drone.Health > depth))
            {
                total += 1;
                if (depth == 0)
                    Visit(depth + 1);
            }
        }
        rule: "Setup"
        {
            new Drone(1);
            new Drone(2);
            Visit(0);
        }
        """).AssertOk().EmulateTick()
            // Depth 0 goes over both; depth 1, called for each, over the second.
            .AssertVariable("total", 4);
    }

    [TestMethod("Queries: arrays have Where, another name for Filter, with the value or the value and its index; and Sort, Any and All")]
    public void ArraysWhere()
    {
        var result = Compile("""
        globalvar Number[] big;
        globalvar Number[] later;
        globalvar Number[] weak;
        globalvar Number[] sorted;
        globalvar Boolean anyBig;
        globalvar Boolean allBig;
        rule: "Setup"
        {
            big = [1, 5, 9].Where(number => number > 3);
            later = [1, 5, 9].Where((number, place) => place > 0);
            sorted = [5, 1, 9].Sort(number => number);
            anyBig = [1, 5, 9].Any(number => number > 8);
            allBig = [1, 5, 9].All(number => number > 8);
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("big", Numbers(5, 9))
            .AssertVariable("later", Numbers(5, 9))
            .AssertVariable("sorted", Numbers(1, 5, 9))
            .AssertVariable("anyBig", true)
            .AssertVariable("allBig", false);
        result.AssertText("Global.big = Filtered Array(Array(1, 5, 9), Current Array Element > 3);")
            .AssertText("Global.later = Filtered Array(Array(1, 5, 9), Current Array Index > 0);");
        // Players too (the emulator has none of these to run).
        Compile("""
        globalvar Number[] weak;
        rule: "Setup" { weak = AllLivingPlayers(Team.Team2).Where(player => Health(player) < 50).Map(player => Health(player)); }
        """).AssertOk().AssertNoWarnings()
            .AssertText("Global.weak = Mapped Array(Filtered Array(All Living Players(Team 2), Health(Current Array Element) < 50), Health(Current Array Element));");
    }

    [TestMethod("Queries: an array function's lambda can't read the value of the one it is in; the array it goes over can")]
    public void NestedLambdas()
    {
        const string lists = """
        globalvar Number[] a;
        globalvar Number[] b;
        globalvar Number[] c;
        class Box { public Number[] Items; }
        globalvar Box[] boxes;
        class Turret { public Drone Target; }
        class Drone { public Number Health; }
        globalvar Drone[] drones;

        """;
        void Wrong(string statement, string name, bool index = false)
        {
            var messages = Messages(Compile(lists + $"rule: \"Use\" {{ {statement} }}"));
            Assert.IsTrue(messages.Contains(ArrayLambdas.Message(name, index)), $"No error for {name} in '{statement}': {string.Join(" | ", messages)}");
        }
        void Right(string statement) => Compile(lists + $"rule: \"Use\" {{ {statement} }}").AssertOk();

        Wrong("a = a.Where(x => b.Any(y => y == x));", "x");
        Wrong("a = a.Map((x, i) => b.Where(y => y > i).Length);", "i", index: true);
        Wrong("a = a.Where(x => b.Any(y => c.Any(z => z == y)));", "y");
        Wrong("drones = Drone.Where(drone => Turret.Where(turret => turret.Target == drone).Length > 0);", "drone");
        Wrong("a = a.SortedArray(x => b.Map(y => y * x).Length);", "x");
        // The array an inner function goes over is worked out outside it.
        Right("boxes = boxes.Where(box => box.Items.Any(item => item > 3));");
        Right("a = a.Where(x => b.Contains(x));");
        Right("a = a.Where(x => b.Any(y => y > 0));");
        Right("drones = Drone.Where(drone => Turret.All.Map(turret => turret.Target).Contains(drone));");
        // An outer lambda that isn't an array function's: its value is what it is called with.
        Right("""
        Boolean found = AnyAbove(limit => b.Any(number => number > limit));
        }
        Boolean AnyAbove(const (Number) => Boolean test) { return test(5); }
        rule: "More" {
        """);
        // A lambda that isn't an array function's.
        Right("""
        a = a.Where(x => x > 0);
        }
        Number Twice(Number value): value * 2;
        rule: "More" {
        a = a.Map(x => Twice(x));
        """);
    }

    [TestMethod("Queries: in a rule's conditions, the workshop checks them as objects come and go")]
    public void InConditions()
    {
        var result = Compile("""
        class Drone { }
        globalvar Number alarms;
        rule: "Alarm" if (Drone.Count >= 3)
        {
            alarms += 1;
        }
        rule: "Make"
        {
            new Drone();
            Wait(1);
            new Drone();
            Wait(1);
            new Drone();
        }
        """).AssertOk().AssertNoWarnings();
        result.Emulate().RunFor(3).AssertVariable("alarms", 1);
        result.AssertText("Count Of(Filtered Array(Global._classIndexes, Current Array Element == 1)) >= 3;");
    }

    [TestMethod("Queries: in the class's own methods a name alone is still what it was: the queries are only Drone.Count")]
    public void InMethods()
    {
        var result = Compile("""
        globalvar Number Count = 4;
        class Drone
        {
            public Number Others(): Count + Drone.Count;
        }
        globalvar Number out;
        rule: "Setup"
        {
            out = new Drone().Others();
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick().AssertVariable("out", 5);
        result.AssertText("Global.Count + Count Of(Filtered Array(Global._classIndexes, Current Array Element == 1))");
    }

    [TestMethod("Queries: tests can use them")]
    public void InTests()
    {
        var script = Build("""
        class Drone { public Number Health = 100; }
        test "drones" {
            new Drone();
            Drone hurt = new Drone();
            hurt.Health = 20;
            assert(Drone.Count == 2);
            assert(Drone.Where(drone => drone.Health < 50).Length == 1);
            assert(Drone.All[1] == hurt);
        }
        """);
        var results = script.GetComponent<TestsComponent>().All.Select(test => test.Result!).ToArray();
        Assert.AreEqual(1, results.Length);
        Assert.AreEqual(TestStatus.Passed, results[0].Status, results[0].Message);
    }

    [TestMethod("Queries: what the editor gets: each type's queries, the classes they give, costs and uses")]
    public void ForTheEditor()
    {
        const string code = """
        class Drone { public Number Health = 100; }
        class FastDrone : Drone { }
        abstract class Shape { }
        class Square : Shape { }
        interface Damageable { void Hurt(Number amount); }
        class Wall : Damageable { public void Hurt(Number amount) { } }
        class Spare { }
        class Box<T> { public T Value; }
        globalvar Drone[] list;
        globalvar Number count;
        rule: "Setup"
        {
            new FastDrone();
            new Square();
            list = Drone.All;
            count = Drone.Count + FastDrone.Count;
            list = Drone.Where(drone => drone.Health > 3);
        }
        rule: "Count {name}" for name in [1, 2] { count = Drone.Count; }
        """;
        var script = Build(code);
        var drone = TypeNamed(script, "Drone");
        CollectionAssert.AreEqual(new[] { "All", "Count", "Where" }, EntityQueries.QueryNames(drone));
        CollectionAssert.AreEquivalent(new[] { "Drone", "FastDrone" }, EntityQueries.ClassesOf(script, drone));
        CollectionAssert.AreEquivalent(new[] { "Square" }, EntityQueries.ClassesOf(script, TypeNamed(script, "Shape")));
        CollectionAssert.AreEquivalent(new[] { "Wall" }, EntityQueries.ClassesOf(script, TypeNamed(script, "Damageable")));

        // Two IDs: Array Contains(Array(1, 2), ...).
        var costs = EntityQueries.Costs(script, drone);
        Assert.IsNotNull(costs);
        Assert.AreEqual(costs.Value.All + 1, costs.Value.Where);
        Assert.IsTrue(costs.Value.All > costs.Value.Count, $"All {costs.Value.All}, Count {costs.Value.Count}");

        var uses = script.GetComponent<EntityQueriesComponent>().Uses;
        // The rule template's use once, though it makes two rules.
        CollectionAssert.AreEqual(new[] { "All", "Count", "Where", "Count" }, uses.Where(use => use.IsOf(drone)).Select(use => use.Query).ToArray());
        Assert.AreEqual(1, uses.Count(use => use.IsOf(TypeNamed(script, "FastDrone"))));
        // Each at its name.
        var lines = code.Split('\n');
        foreach (var use in uses)
            Assert.AreEqual(use.Query, lines[use.Range.Start.Line][use.Range.Start.Character..use.Range.End.Character]);

        // A class never made: an empty array, or 0, one element each.
        Assert.AreEqual<(int, int, int)?>((1, 1, 1), EntityQueries.Costs(script, TypeNamed(script, "Spare")));
        // A generic class has none.
        CollectionAssert.AreEqual(Array.Empty<string>(), EntityQueries.QueryNames(TypeNamed(script, "Box")));
        // VS Code's hover.
        var hovers = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!.GetHoverRanges().Select(hover => hover.Content.ToString(false)).ToArray();
        Assert.IsTrue(hovers.Any(hover => hover.Contains("Drone[] Drone.All")), string.Join("\n---\n", hovers));
        Assert.IsTrue(hovers.Any(hover => hover.Contains("Number Drone.Count")), string.Join("\n---\n", hovers));
    }

    [TestMethod("Queries: they can't be set, and a generic class has none")]
    public void Errors()
    {
        void Error(string code, string? message = null)
        {
            var messages = Messages(Compile(code));
            Assert.IsTrue(message is null ? messages.Length > 0 : messages.Contains(message), $"No error {message} for: {code}\n{string.Join(" | ", messages)}");
        }
        Error("""
        class Drone { }
        rule: "Setup" { Drone.All = []; }
        """, "The variable 'All' cannot be set");
        Error("""
        class Drone { }
        rule: "Setup" { Drone.Count += 1; }
        """, "The variable 'Count' cannot be set");
        Error("""
        class Box<T> { public T Value; }
        globalvar Number count;
        rule: "Setup" { count = Box.Count; }
        """, "No variable by the name of 'Count' exists in the current scope.");
        Error("""
        class Drone { public Number Health; }
        globalvar Drone[] list;
        rule: "Setup" { list = Drone.Where((drone, slot) => slot > 2); }
        """);
    }
}
