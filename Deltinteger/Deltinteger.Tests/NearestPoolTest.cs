using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// The OSTW library's nearest pools (Modules/OSTW library/effects/nearest.ostw). NearestPool chooses which points a
/// set of effects shows each player, and a point that stays chosen keeps its slot. GridPointNear works out a grid point
/// for a slot with nothing kept. The effects read Local Player, which the emulator can't run, so their positions are
/// checked in the compiled code. Most tests keep the pool in a globalvar, which chooses the same way with no players.
/// </summary>
[TestClass]
public class NearestPoolTest
{
    const string Import = """import "!OSTW library/effects/nearest.ostw";""" + "\n";

    static EmulateValue Point(double x, double y = 0, double z = 0) => EmulateValue.From(x, y, z);
    static readonly EmulateValue Parked = Point(0, -1000, 0);
    static EmulateValue[] Points(params EmulateValue[] points) => points;

    /// <summary>A build with the compiler's usual settings (optimized), for what the workshop gets.</summary>
    static DeltinScript Build(string text)
    {
        TestUtils.Setup();
        return new DeltinScript(new(new Diagnostics(), text)
        {
            // RemoveDeadCode off: the pools' results are only read by the tests.
            SourcedSettings = new(null, new() { CompileMiscellaneousComments = false, CStyleWorkshopOutput = true, OptimizeOutput = true, RemoveDeadCode = false })
        });
    }

    /// <summary>The elements of the actions of the rule with this name, optimized as the workshop code is.</summary>
    static int ActionElements(DeltinScript script, string rule) =>
        script.WorkshopRules.Single(workshopRule => workshopRule.Name == rule).Actions.Sum(action => action.Optimized().ElementCount());

    /// <summary>A value and every value inside it.</summary>
    static IEnumerable<Element> All(IWorkshopTree value) => value is Element element
        ? element.ParameterValues.SelectMany<IWorkshopTree, Element>(All).Prepend(element)
        : [];

    static readonly string[] ArrayFunctions = ["Filtered Array", "Mapped Array", "Sorted Array", "Is True For Any", "Is True For All"];

    /// <summary>Overwatch refuses an array function inside another's per-element value ("cannot nest more than 1
    /// level"), and OSTW doesn't catch it.</summary>
    static void AssertNoNestedArrayFunctions(IEnumerable<Rule> rules)
    {
        foreach (var rule in rules)
            foreach (var element in rule.Actions.Concat(rule.Conditions?.Select(condition => condition.Element) ?? []).SelectMany(All))
                if (ArrayFunctions.Contains(element.Function.Name))
                {
                    var nested = All(element.ParameterValues[1]).FirstOrDefault(inner => ArrayFunctions.Contains(inner.Function.Name));
                    Assert.IsNull(nested, $"'{rule.Name}' has {nested?.Function.Name} inside {element.Function.Name}'s value for each element");
                }
    }

    // Points along X, at 1, 3, 5, 8 and 10 meters.
    const string Line = "Vector[] Line(): [Vector(10, 0, 0), Vector(1, 0, 0), Vector(5, 0, 0), Vector(3, 0, 0), Vector(8, 0, 0)];\n";

    [TestMethod("Nearest pools: ChooseNearest keeps the slots of points still chosen; SortNearest sorts them")]
    public void ChooseNearest()
    {
        Compile(Import + Line + """
        globalvar NearestPool orbs;
        globalvar Vector[] first;
        globalvar Vector[] moved;
        globalvar Vector[] sorted;
        globalvar Vector from;
        globalvar Vector[] sortedFar;
        globalvar Vector sortedFrom;

        rule: "Choose" {
            orbs.ChooseNearest(Line(), 3, Vector(0, 0, 0));
            first = orbs.Slots;
            orbs.ChooseNearest(Line(), 3, Vector(6, 0, 0));
            moved = orbs.Slots;
            from = orbs.From;
            orbs.SortNearest(Line(), 3, Vector(6, 0, 0));
            sorted = orbs.Slots;
            orbs.SortNearest(Line(), 3, Vector(9.4, 0, 0));
            sortedFar = orbs.Slots;
            sortedFrom = orbs.From;
        }
        """).AssertOk().EmulateTick()
        // The first choice fills the slots in order, nearest first.
        .AssertVariable("first", Points(Point(1), Point(3), Point(5)))
        // From 6 the nearest are 5, 8 and 3: 3 and 5 keep their slots, and 8 takes the one 1 left.
        .AssertVariable("moved", Points(Point(8), Point(3), Point(5)))
        .AssertVariable("from", Point(6))
        // Sorted, slot 0 has the nearest.
        .AssertVariable("sorted", Points(Point(5), Point(8), Point(3)))
        .AssertVariable("sortedFar", Points(Point(10), Point(8), Point(5)))
        .AssertVariable("sortedFrom", Point(9.4));
    }

    [TestMethod("Nearest pools: Choose gives new points the freed slots in order, parks the slots left over, adds the rest at the end")]
    public void ChooseOwnPoints()
    {
        Compile(Import + """
        globalvar NearestPool orbs;
        globalvar Vector[] swapped;
        globalvar Vector[] fewer;
        globalvar Vector slotTwo;
        globalvar Vector slotZero;
        globalvar Vector pastTheEnd;
        globalvar Vector atTheEnd;
        globalvar Vector lastSlot;
        globalvar Vector[] refilled;
        globalvar Vector[] more;
        globalvar Vector[] mixed;
        globalvar Vector[] none;
        globalvar Vector[] fromNone;

        Vector A(): Vector(1, 0, 0);
        Vector B(): Vector(2, 0, 0);
        Vector C(): Vector(3, 0, 0);
        Vector D(): Vector(4, 0, 0);
        Vector E(): Vector(5, 0, 0);
        Vector X(): Vector(0, 1, 0);
        Vector Y(): Vector(0, 2, 0);
        Vector Z(): Vector(0, 3, 0);
        Vector W(): Vector(0, 4, 0);

        rule: "Choose" {
            orbs.Choose([A(), B(), C(), D(), E()]);
            orbs.Choose([E(), X(), C(), Y(), A()]);
            swapped = orbs.Slots;

            orbs.Choose([C()]);
            fewer = orbs.Slots;
            slotTwo = orbs.Slot(2);
            slotZero = orbs.Slot(0);
            pastTheEnd = orbs.Slot(9);
            atTheEnd = orbs.Slot(5);
            lastSlot = orbs.Slot(4);
            orbs.Choose([Y(), Z(), C(), W()]);
            refilled = orbs.Slots;

            orbs.Slots = [];
            orbs.Choose([A(), B()]);
            orbs.Choose([B(), C(), D(), A(), E()]);
            more = orbs.Slots;

            orbs.Slots = [];
            orbs.Choose([A(), B(), C()]);
            orbs.Choose([D(), A(), E(), X()]);
            mixed = orbs.Slots;

            orbs.Choose([]);
            none = orbs.Slots;
            orbs.Choose([W(), Z()]);
            fromNone = orbs.Slots;
        }
        """).AssertOk().EmulateTick()
        // A, C and E stay; X and Y take the slots of B and D, in the order they were given.
        .AssertVariable("swapped", Points(Point(1), Point(0, 1), Point(3), Point(0, 2), Point(5)))
        // Only C is still chosen: the other slots are parked.
        .AssertVariable("fewer", Points(Parked, Parked, Point(3), Parked, Parked))
        .AssertVariable("slotTwo", Point(3))
        .AssertVariable("slotZero", Parked)
        // A slot past the ones chosen so far is parked too.
        .AssertVariable("pastTheEnd", Parked)
        .AssertVariable("atTheEnd", Parked)
        .AssertVariable("lastSlot", Parked)
        // Parked slots take new points like freed ones.
        .AssertVariable("refilled", Points(Point(0, 2), Point(0, 3), Point(3), Point(0, 4), Parked))
        // No slot was freed: the new points go at the end.
        .AssertVariable("more", Points(Point(1), Point(2), Point(3), Point(4), Point(5)))
        // Two freed slots for three new points: the third goes at the end.
        .AssertVariable("mixed", Points(Point(1), Point(4), Point(5), Point(0, 1)))
        // Nothing chosen: every slot is parked, and the next choice fills them from the first.
        .AssertVariable("none", Points(Parked, Parked, Parked, Parked))
        .AssertVariable("fromNone", Points(Point(0, 4), Point(0, 3), Parked, Parked));
    }

    // Seen from the middle, facing along X: 1 is straight ahead, 10 is 5.7 degrees off, 2 is 26.6, 5 is 45 and -5 is
    // behind.
    const string Around = "Vector[] Around(): [Vector(10, 0, 1), Vector(5, 0, 5), Vector(1, 0, 0), Vector(-5, 0, 0), Vector(2, 0, -1)];\n";

    [TestMethod("Nearest pools: the InView choices, by angle and by distance within the angle")]
    public void ChooseInView()
    {
        Compile(Import + Around + """
        globalvar NearestPool orbs;
        globalvar Vector[] inView;
        globalvar Vector facing;
        globalvar Vector[] turned;
        globalvar Vector[] sortedTurned;
        globalvar Vector[] nearestInView;
        globalvar Vector[] sortedNearestInView;
        globalvar Vector[] widerView;
        globalvar Vector[] chosenWider;
        globalvar Vector[] behind;
        globalvar Vector sortedFrom;
        globalvar Vector sortedFacing;

        rule: "Choose" {
            // Where the pool was last chosen from, and facing, is set by each choice before it sorts.
            orbs.From = Vector(7, 7, 7);
            orbs.Facing = Vector(0, 1, 0);
            orbs.ChooseInView(Around(), 3, Vector(0, 0, 0), Vector(1, 0, 0));
            inView = orbs.Slots;
            facing = orbs.Facing;
            orbs.ChooseInView(Around(), 3, Vector(0, 0, 0), Vector(1, 0, 1));
            turned = orbs.Slots;
            orbs.SortInView(Around(), 3, Vector(0, 0, 0), Vector(1, 0, 1));
            sortedTurned = orbs.Slots;

            orbs.From = Vector(7, 7, 7);
            orbs.Facing = Vector(0, 1, 0);
            orbs.SortInView(Around(), 3, Vector(0, 0, 0), Vector(-1, 0, 0));
            behind = orbs.Slots;
            sortedFrom = orbs.From;
            sortedFacing = orbs.Facing;

            orbs.Slots = [];
            orbs.From = Vector(7, 7, 7);
            orbs.Facing = Vector(0, 1, 0);
            orbs.ChooseNearestInView(Around(), 4, Vector(0, 0, 0), Vector(1, 0, 0), 30);
            nearestInView = orbs.Slots;
            orbs.From = Vector(7, 7, 7);
            orbs.Facing = Vector(0, 1, 0);
            orbs.SortNearestInView(Around(), 5, Vector(0, 0, 0), Vector(1, 0, 0), 30);
            sortedNearestInView = orbs.Slots;
            orbs.SortNearestInView(Around(), 5, Vector(0, 0, 0), Vector(1, 0, 0));
            widerView = orbs.Slots;
            orbs.Slots = [];
            orbs.ChooseNearestInView(Around(), 5, Vector(0, 0, 0), Vector(1, 0, 0));
            chosenWider = orbs.Slots;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("inView", Points(Point(1), Point(10, 0, 1), Point(2, 0, -1)))
        .AssertVariable("facing", Point(1))
        // Facing between X and Z, the nearest to the middle are (5, 0, 5), (10, 0, 1) and (1, 0, 0): the last two keep
        // their slots and (5, 0, 5) takes the slot of (2, 0, -1).
        .AssertVariable("turned", Points(Point(1), Point(10, 0, 1), Point(5, 0, 5)))
        .AssertVariable("sortedTurned", Points(Point(5, 0, 5), Point(10, 0, 1), Point(1)))
        // Facing back: -5 straight ahead, then (5, 0, 5) at 135 degrees and (2, 0, -1) at 153.
        .AssertVariable("behind", Points(Point(-5), Point(5, 0, 5), Point(2, 0, -1)))
        .AssertVariable("sortedFrom", Point(0))
        .AssertVariable("sortedFacing", Point(-1))
        // Within 30 degrees, nearest first: 1, 2 and 10; then the nearest of the others, -5.
        .AssertVariable("nearestInView", Points(Point(1), Point(2, 0, -1), Point(10, 0, 1), Point(-5)))
        .AssertVariable("sortedNearestInView", Points(Point(1), Point(2, 0, -1), Point(10, 0, 1), Point(-5), Point(5, 0, 5)))
        // 60 degrees by default: (5, 0, 5) is in view, and nearer than (10, 0, 1).
        .AssertVariable("widerView", Points(Point(1), Point(2, 0, -1), Point(5, 0, 5), Point(10, 0, 1), Point(-5)))
        .AssertVariable("chosenWider", Points(Point(1), Point(2, 0, -1), Point(5, 0, 5), Point(10, 0, 1), Point(-5)));
    }

    [TestMethod("Nearest pools: IsOutOfDate and IsOutOfDateInView")]
    public void OutOfDate()
    {
        Compile(Import + Around + """
        globalvar NearestPool orbs;

        rule: "Check" {
            define never = orbs.IsOutOfDate(Vector(0, 0, 0));
            define neverInView = orbs.IsOutOfDateInView(Vector(0, 0, 0), Vector(1, 0, 0));
            orbs.ChooseNearestInView(Around(), 2, Vector(0, 0, 0), Vector(1, 0, 0));
            define same = orbs.IsOutOfDate(Vector(0, 0, 0));
            define little = orbs.IsOutOfDate(Vector(0.5, 0, 0));
            define meter = orbs.IsOutOfDate(Vector(0, 1, 0));
            define underTwo = orbs.IsOutOfDate(Vector(0, 1, 0), 2);
            define sameView = orbs.IsOutOfDateInView(Vector(0, 0, 0), Vector(1, 0, 0));
            define turned = orbs.IsOutOfDateInView(Vector(0, 0, 0), Vector(0, 0, 1));
            define turnedLess = orbs.IsOutOfDateInView(Vector(0, 0, 0), Vector(0, 0, 1), 1, 100);
            define moved = orbs.IsOutOfDateInView(Vector(0, 0, 3), Vector(1, 0, 0));
            define movedLess = orbs.IsOutOfDateInView(Vector(0, 0, 3), Vector(1, 0, 0), 5);
        }
        """).AssertOk().EmulateTick()
        // Nothing chosen yet.
        .AssertVariable("never", true)
        .AssertVariable("neverInView", true)
        .AssertVariable("same", false)
        .AssertVariable("little", false)
        // 1 meter is enough.
        .AssertVariable("meter", true)
        .AssertVariable("underTwo", false)
        .AssertVariable("sameView", false)
        .AssertVariable("turned", true)
        .AssertVariable("turnedLess", false)
        .AssertVariable("moved", true)
        .AssertVariable("movedLess", false);
    }

    [TestMethod("Nearest pools: each player has their own pools")]
    public void EachPlayer()
    {
        Compile(Import + Line + """
        playervar NearestPool orbs;
        playervar NearestPool rings;

        rule: "Choose" Event.OngoingPlayer {
            orbs.ChooseNearest(Line(), 2, EventPlayer() == HostPlayer() ? Vector(0, 0, 0) : Vector(9.6, 0, 0));
            rings.ChooseNearest(Line(), 1, Vector(5.2, 0, 0));
            orbs.ChooseNearest(Line(), 2, EventPlayer() == HostPlayer() ? Vector(2.2, 0, 0) : Vector(9.6, 0, 0));
        }
        """).AssertOk().Emulate(null, TestUtils.HostName, "guest").Tick()
        // From 0, 1 and 3; then from 2.2, 3 and 1 (sorted, 3 first) keep their slots.
        .AssertPlayerVariable(TestUtils.HostName, "orbs_Slots", Points(Point(1), Point(3)))
        .AssertPlayerVariable("guest", "orbs_Slots", Points(Point(10), Point(8)))
        .AssertPlayerVariable(TestUtils.HostName, "rings_Slots", Points(Point(5)))
        .AssertPlayerVariable("guest", "rings_Slots", Points(Point(5)))
        .AssertPlayerVariable(TestUtils.HostName, "orbs_From", Point(2.2))
        .AssertPlayerVariable("guest", "orbs_From", Point(9.6));
    }

    [TestMethod("Nearest pools: Show makes the effects 16 a tick, each at its slot of Local Player's pool")]
    public void Show()
    {
        var compiled = Compile(Import + """
        playervar NearestPool orbs;
        globalvar Number loop;

        rule: "Show" {
            LocalPlayer().orbs.Show(loop, 40, Effect.Sphere, Color.Red, 0.4);
        }
        """).AssertOk()
        .AssertText("For Global Variable(loop, 0, 40, 1);")
        // Each effect reads Local Player's slots, its slot fixed when it's made.
        .AssertText("Create Effect(All Players(All Teams), Sphere, Color(Red), Evaluate Once(Global.loop) < Count Of(Local Player.orbs_Slots) ? " +
            "Local Player.orbs_Slots[Evaluate Once(Global.loop)] : Vector(0, -1000, 0), 0.4, Visible To Position and Radius);")
        .AssertText("If(Global.loop % 16 == 15);\n                Wait(0.016, Ignore Condition);");

        // By default: white orbs half a meter wide, for everyone.
        Compile(Import + """
        playervar NearestPool orbs;
        globalvar Number loop;
        rule: "Show" { LocalPlayer().orbs.Show(loop, 8); }
        """).AssertOk().AssertText("Create Effect(All Players(All Teams), Orb, Color(White), Evaluate Once(Global.loop) < Count Of(Local Player.orbs_Slots) ? " +
            "Local Player.orbs_Slots[Evaluate Once(Global.loop)] : Vector(0, -1000, 0), 0.5, Visible To Position and Radius);");

        compiled.Emulate().Tick().AssertEntities(16, "Effect").Tick().AssertEntities(32, "Effect").Tick(5).AssertEntities(40, "Effect");
    }

    [TestMethod("Nearest pools: FlatGridPointNear and GridPlaceNear")]
    public void FlatGrid()
    {
        // A grid of 10 by 8 points, 2 meters apart, seen in 4 by 4 slots.
        Compile(Import + """
        Vector Near(Vector viewer, Number slot): FlatGridPointNear(viewer, slot, Vector(0, 0, 0), 2, 10, 8, 4);
        globalvar Vector[] seen;
        globalvar Vector[] movedOn;
        globalvar Vector[] farEnd;
        globalvar Vector[] beforeTheGrid;
        globalvar Vector cornered;
        globalvar Number placeZero;
        globalvar Number placeThree;

        rule: "Grid" {
            seen = [Near(Vector(5.1, 7, 3.2), 0), Near(Vector(5.1, 7, 3.2), 1), Near(Vector(5.1, 7, 3.2), 6), Near(Vector(5.1, 7, 3.2), 15)];
            movedOn = [Near(Vector(7.1, 7, 3.2), 0), Near(Vector(7.1, 7, 3.2), 1), Near(Vector(7.1, 7, 3.2), 2), Near(Vector(7.1, 7, 3.2), 3)];
            farEnd = [Near(Vector(100, 0, 100), 0), Near(Vector(100, 0, 100), 15)];
            beforeTheGrid = [Near(Vector(-50, 0, -50), 0), Near(Vector(-50, 0, -50), 5)];
            cornered = FlatGridPointNear(Vector(-4.9, 9, 7.2), 6, Vector(-10, 2, 4), 2, 10, 8, 4);
            placeZero = GridPlaceNear(5.2, 0, 1, 10, 4);
            placeThree = GridPlaceNear(5.2, 3, 1, 10, 4);
        }
        """).AssertOk().EmulateTick()
        // Along X the nearest point is 3 (at 6 meters): the box is points 1 to 4, and place 0 shows point 4 (the one
        // in the box that is 0 every 4). Along Z the box is points 0 to 3. The grid is flat: Y is the corner's.
        .AssertVariable("seen", Points(Point(8, 0, 0), Point(2, 0, 0), Point(4, 0, 2), Point(6, 0, 6)))
        // A point further along X: the box is points 2 to 5, and only place 1 changes (point 1 to point 5).
        .AssertVariable("movedOn", Points(Point(8, 0, 0), Point(10, 0, 0), Point(4, 0, 0), Point(6, 0, 0)))
        // Past the far end, the box stays inside the grid: points 6 to 9 along X, 4 to 7 along Z.
        .AssertVariable("farEnd", Points(Point(16, 0, 8), Point(14, 0, 14)))
        .AssertVariable("beforeTheGrid", Points(Point(0, 0, 0), Point(2, 0, 2)))
        // The same as (5.1, 7, 3.2) with the grid moved to (-10, 2, 4).
        .AssertVariable("cornered", Point(-6, 2, 6))
        .AssertVariable("placeZero", 4)
        .AssertVariable("placeThree", 3);
    }

    [TestMethod("Nearest pools: GridPointNear, with layers")]
    public void Grid()
    {
        // From (10, 20, 30), 5 columns, 5 rows and 4 layers, 2 meters apart, seen in 3 by 3 slots 2 layers tall.
        Compile(Import + """
        Vector Near(Vector viewer, Number slot): GridPointNear(viewer, slot, Vector(10, 20, 30), 2, 5, 5, 4, 3, 2);
        globalvar Vector[] seen;
        globalvar Vector[] fromAbove;

        rule: "Grid" {
            seen = [Near(Vector(14.4, 26.8, 30.8), 0), Near(Vector(14.4, 26.8, 30.8), 4), Near(Vector(14.4, 26.8, 30.8), 9), Near(Vector(14.4, 26.8, 30.8), 17),
                Near(Vector(14.4, 26.8, 30.8), 3), Near(Vector(14.4, 26.8, 30.8), 14)];
            fromAbove = [Near(Vector(14.4, 38, 30.8), 0), Near(Vector(14.4, 38, 30.8), 9)];
        }
        """).AssertOk().EmulateTick()
        // In points from the corner: X 1 to 3 (the viewer is nearest 2); Y layers 2 and 3 (nearest 3); Z 0 to 2. Slots 0, 4,
        // 9 and 17 have the same X and Z places; slots 3 (X 0, Z 1) and 14 (X 2, Z 1, layer 1) don't.
        .AssertVariable("seen", Points(Point(16, 24, 30), Point(12, 24, 32), Point(16, 26, 30), Point(14, 26, 34), Point(16, 24, 32), Point(14, 26, 32)))
        // High above the grid, the box stays in its top two layers.
        .AssertVariable("fromAbove", Points(Point(16, 24, 30), Point(16, 26, 30)));
    }

    [TestMethod("Nearest pools: what choosing costs, in the optimized workshop code")]
    public void Costs()
    {
        static DeltinScript Calls(string calls) => Build(Import + $$"""
        playervar NearestPool orbs;
        globalvar Vector[] points;
        globalvar Number loop;
        rule: "Calls" Event.OngoingPlayer {
            {{calls}}
        }
        """);

        var choose = Calls("orbs.ChooseNearest(points, 64, EyePosition(EventPlayer()));");
        var sort = Calls("orbs.SortNearest(points, 64, EyePosition(EventPlayer()));");
        Assert.AreEqual(119, ActionElements(choose, "Calls"), "ChooseNearest");
        Assert.AreEqual(15, ActionElements(sort, "Calls"), "SortNearest");
        // The header says the Sort... methods are about 105 elements cheaper.
        Assert.AreEqual(104, ActionElements(Calls("orbs.ChooseInView(points, 64, EyePosition(EventPlayer()), FacingDirectionOf(EventPlayer()));"), "Calls")
            - ActionElements(Calls("orbs.SortInView(points, 64, EyePosition(EventPlayer()), FacingDirectionOf(EventPlayer()));"), "Calls"));

        // The spot is read once, into From, and the sort reads From: an "in" value is worked out again at each use.
        var code = choose.WorkshopCode;
        Assert.AreEqual(1, Regex.Matches(code, "Eye Position").Count, code);
        StringAssert.Contains(code, "Sorted Array(Global.points, Distance Between(Event Player.orbs_From, Current Array Element))");
        // 5 player variables per pool, and no global ones.
        StringAssert.Contains(code, "player:\n        0: orbs_Slots\n        1: orbs_From\n        2: orbs_Facing\n        3: orbs_Incoming\n        4: orbs_Freed\n}");
        StringAssert.Contains(code, "global:\n        0: points\n        1: loop\n");

        var everything = Calls("""
            orbs.ChooseNearest(points, 64, EyePosition(EventPlayer()));
            orbs.ChooseInView(points, 64, EyePosition(EventPlayer()), FacingDirectionOf(EventPlayer()));
            orbs.ChooseNearestInView(points, 64, EyePosition(EventPlayer()), FacingDirectionOf(EventPlayer()));
            orbs.SortNearestInView(points, 64, EyePosition(EventPlayer()), FacingDirectionOf(EventPlayer()));
            if (orbs.IsOutOfDateInView(EyePosition(EventPlayer()), FacingDirectionOf(EventPlayer()))) LogToInspector("Choose");
            LocalPlayer().orbs.Show(loop, 64);
            CreateEffect(AllPlayers(), Effect.Orb, Color.White, GridPointNear(PositionOf(LocalPlayer()), EvaluateOnce(loop), Vector(0, 0, 0), 2, 20, 20, 3, 6, 2), 1);
            """);
        Assert.IsFalse(everything.Diagnostics.ContainsErrors(), everything.Diagnostics.ToString());
        AssertNoNestedArrayFunctions(everything.WorkshopRules);
    }

    [TestMethod("Nearest pools: importing them adds nothing until used, and library.ostw has them")]
    public void NothingUntilUsed()
    {
        var unused = Build(Import + """rule: "Nothing" { LogToInspector("Hello"); }""");
        Assert.IsFalse(unused.Diagnostics.ContainsErrors());
        StringAssert.DoesNotMatch(unused.WorkshopCode, new Regex("NearestPool|variables|Initial"), unused.WorkshopCode);

        Compile("""
        import "!OSTW library/library.ostw";
        playervar NearestPool orbs;
        globalvar Vector[] points;
        rule: "Choose" Event.OngoingPlayer { orbs.ChooseNearest(points, 8, PositionOf(EventPlayer())); }
        """).AssertOk();

        // Every member used, with no warnings.
        Compile(Import + """
        playervar NearestPool orbs;
        globalvar Vector[] points;
        globalvar Number loop;
        rule: "Show" { LocalPlayer().orbs.Show(loop, 8); }
        rule: "Choose" Event.OngoingPlayer
        if (orbs.IsOutOfDate(PositionOf(EventPlayer())) || orbs.IsOutOfDateInView(PositionOf(EventPlayer()), FacingDirectionOf(EventPlayer())))
        {
            orbs.ChooseNearest(points, 8, PositionOf(EventPlayer()));
            orbs.ChooseInView(points, 8, PositionOf(EventPlayer()), FacingDirectionOf(EventPlayer()));
            orbs.ChooseNearestInView(points, 8, PositionOf(EventPlayer()), FacingDirectionOf(EventPlayer()), 45);
            orbs.Choose(points);
            orbs.SortNearest(points, 8, PositionOf(EventPlayer()));
            orbs.SortInView(points, 8, PositionOf(EventPlayer()), FacingDirectionOf(EventPlayer()));
            orbs.SortNearestInView(points, 8, PositionOf(EventPlayer()), FacingDirectionOf(EventPlayer()));
            LogToInspector(orbs.Slot(0));
            LogToInspector(GridPointNear(PositionOf(EventPlayer()), 0, Vector(0, 0, 0), 1, 9, 9, 3, 3, 1));
            LogToInspector(FlatGridPointNear(PositionOf(EventPlayer()), 0, Vector(0, 0, 0), 1, 9, 9, 3));
            LogToInspector(NearestPoolParked());
        }
        """).AssertOk().AssertNoWarnings();
    }

    [TestMethod("Nearest pools: a pool starts as an empty array, not the workshop's unset 0")]
    public void StartsEmpty()
    {
        var code = Compile(Import + """
        playervar NearestPool orbs;
        globalvar NearestPool shared;
        globalvar Vector[] points;
        rule: "Choose" Event.OngoingPlayer
        {
            orbs.ChooseNearest(points, 8, PositionOf(EventPlayer()));
            shared.ChooseNearest(points, 8, Vector(0, 0, 0));
        }
        """).AssertOk().Code;
        StringAssert.Contains(code, "Event Player.orbs_Slots = Empty Array;", code);
        StringAssert.Contains(code, "Global.shared_Slots = Empty Array;", code);
    }

    [TestMethod("Nearest pools: the README's examples compile, with no warnings and nothing Overwatch refuses")]
    public void ReadmeExamples()
    {
        // OSTW-Expanded's README.md, "Nearest pools": the two examples, as one file.
        var readme = Compile("""
        import "!OSTW library/library.ostw";

        globalvar Vector[] lights;
        globalvar Number loop;
        playervar NearestPool glow;

        rule: "Show the pool"
        {
            LocalPlayer().glow.Show(loop, 64, Effect.Orb, Color.SkyBlue, 0.3);
        }

        rule: "Each player's nearest lights" Event.OngoingPlayer
        if (glow.IsOutOfDate(EyePosition(EventPlayer()), 2))
        {
            glow.ChooseNearest(lights, 64, EyePosition(EventPlayer()));
            Wait(0.1);
            LoopIfConditionIsTrue();
        }

        rule: "Sparkles around each player"
        {
            for (loop = 0; 100; 1)
                CreateEffect(AllPlayers(), Effect.Sparkles, Color.White, FlatGridPointNear(PositionOf(LocalPlayer()), EvaluateOnce(loop),
                    Vector(-100, 0, -100), 4, 50, 50, 10), 1, EffectRev.VisibleToPositionAndRadius);
        }
        """).AssertOk().AssertNoWarnings();
        AssertNoNestedArrayFunctions(readme.Rules);
    }
}
