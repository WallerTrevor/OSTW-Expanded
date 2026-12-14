using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Tuples and multiple returns (Parse/Tuples.cs): <c>(Number health, Vector at) Find()</c> gives back two values,
/// <c>(5, v)</c> and <c>(health: 5, at: v)</c> are tuple values, and <c>found.health</c> reads one. A tuple is a struct
/// the compiler makes: one workshop variable for each value (found_health). Values are kept by position, so tuples
/// with other names, or none (found.Item1), can be given to each other. == and != compare every value.
/// </summary>
[TestClass]
public class TuplesTest
{
    static int Count(string code, string text) => Regex.Matches(code, Regex.Escape(text)).Count;

    const string Outputs = """
    globalvar Number outA;
    globalvar Number outB;
    globalvar Number outC;
    globalvar Number outD;
    globalvar Number outE;
    globalvar Number outF;

    """;

    [TestMethod("Tuples: a method gives back two values; each is its own workshop variable, named after the value")]
    public void MultipleReturns()
    {
        var result = Compile(Outputs + """
        (Number health, Number armor) Strongest(Number pick)
        {
            if (pick == 1)
                return (health: 100, armor: 50);
            return (200, 25);
        }

        rule: "Tuples"
        {
            define found = Strongest(1);
            outA = found.health;
            outB = found.armor;
            define other = Strongest(2);
            outC = other.health + other.armor;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 100)
            .AssertVariable("outB", 50)
            .AssertVariable("outC", 225);
        // A variable for each value: the method's return values and the tuple's.
        result.AssertText("Global.returnValue_Strongest_health = 100;")
            .AssertText("Global.returnValue_Strongest_armor = 50;")
            .AssertText("Global.found_health = Global.returnValue_Strongest_health;")
            .AssertText("Global.found_armor = Global.returnValue_Strongest_armor;");
    }

    [TestMethod("Tuples: without names the values are Item1, Item2...; names don't change what fits")]
    public void NamesDontMatter()
    {
        var result = Compile(Outputs + """
        (Number, Number) Plain() { return (3, 4); }
        (Number health, Number armor) Stats() { return (7, 8); }

        rule: "Tuples"
        {
            define plain = Plain();
            outA = plain.Item1 * 10 + plain.Item2;
            // Other names, the same types in the same order.
            (Number hp, Number shield) renamed = Stats();
            outB = renamed.hp * 10 + renamed.shield;
            (Number first, Number second) fromPlain = Plain();
            outC = fromPlain.first * 10 + fromPlain.second;
            renamed = plain;
            outD = renamed.hp * 10 + renamed.shield;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 34)
            .AssertVariable("outB", 78)
            .AssertVariable("outC", 34)
            .AssertVariable("outD", 34);
        result.AssertText("Global.plain_Item1 = 3;").AssertText("Global.renamed_hp = Global.plain_Item1;");
    }

    [TestMethod("Tuples: a subroutine and a recursive method give back tuples")]
    public void SubroutineAndRecursive()
    {
        var result = Compile(Outputs + """
        (Number total, Number count) Sum(Number[] values) "Sum values"
        {
            Number total = 0;
            foreach (Number value in values)
                total += value;
            return (total, CountOf(values));
        }

        recursive (Number depth, Number product) Down(Number at)
        {
            if (at <= 1)
                return (1, 1);
            define below = Down(at - 1);
            return (below.depth + 1, below.product * at);
        }

        rule: "Tuples"
        {
            define sum = Sum([1, 2, 3, 4]);
            outA = sum.total * 100 + sum.count;
            define down = Down(4);
            outB = down.depth * 100 + down.product;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 1004)
            .AssertVariable("outB", 424);
        // The subroutine sets the return values; the caller reads them.
        result.AssertText("Global.returnValue_Sum_total = Global.total;")
            .AssertText("Call Subroutine(Sum);")
            .AssertText("Global.sum_total = Global.returnValue_Sum_total;");
    }

    [TestMethod("Tuples: == and != compare every value, by position")]
    public void Equality()
    {
        var result = Compile(Outputs + """
        (Number health, Number armor) Stats(Number health) { return (health, 2); }

        rule: "Tuples"
        {
            define found = Stats(1);
            (Number, Number) same = (1, 2);
            outA = found == same ? 1 : 0;
            outB = found != same ? 1 : 0;
            outC = found == (1, 3) ? 1 : 0;
            outD = found != (5, 2) ? 1 : 0;
            outE = ((1, 2), 3) == ((1, 2), 3) ? 1 : 0;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 1)
            .AssertVariable("outB", 0)
            .AssertVariable("outC", 0)
            .AssertVariable("outD", 1)
            .AssertVariable("outE", 1);
        result.AssertText("Global.found_health == Global.same_Item1 && Global.found_armor == Global.same_Item2")
            .AssertText("Global.found_health != Global.same_Item1 || Global.found_armor != Global.same_Item2");
    }

    [TestMethod("Tuples: an array of tuples is a workshop array for each value")]
    public void Arrays()
    {
        var result = Compile(Outputs + """
        globalvar (Number, Number[])[] list = [];
        globalvar (Number id, Number[] values)[] named = [];

        rule: "Tuples"
        {
            list.ModAppend((1, [2, 3]));
            list.ModAppend((4, [5]));
            outA = list.Length * 1000 + list[0].Item2[1] * 100 + CountOf(list[1].Item2) * 10 + list[1].Item1;
            (Number, Number)[] pairs = [(1, 10), (2, 20), (3, 30)];
            define big = pairs.Filter(pair => pair.Item1 > 1);
            outB = big.Length * 1000 + big[0].Item2;
            named.ModAppend((7, [8, 9]));
            outC = pairs.IndexOf((2, 20)) * 10 + (pairs.Contains((3, 30)) ? 1 : 0) + CountOf(named[0].values) * 100
                + (pairs.IsTrueForAll(pair => pair.Item1 > 0) ? 1000 : 0) + (pairs.IsTrueForAll(pair => pair.Item1 > 1) ? 5000 : 0);
            define mapped = [1, 2].Map(value => (value, value * 3));
            outD = mapped[1].Item1 * 10 + mapped[1].Item2;
            define sorted = pairs.SortedArray(pair => pair.Item2 * -1);
            outE = sorted[0].Item1 * 100 + sorted[1].Item1 * 10 + sorted[2].Item1;
            Number total = 0;
            foreach ((Number, Number) pair in pairs.Filter(pair => pair.Item1 != 2))
                total += pair.Item2;
            outF = total;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 2314)
            .AssertVariable("outB", 2020)
            .AssertVariable("outC", 1211)
            .AssertVariable("outD", 26)
            .AssertVariable("outE", 321)
            .AssertVariable("outF", 40);
        // An array value of a tuple is wrapped, or Append To Array would add its values one by one.
        result.AssertText("Modify Global Variable(list_Item2, Append To Array, Array(Array(2, 3)));")
            .AssertText("Modify Global Variable(named_values, Append To Array, Array(Array(8, 9)));")
            .AssertText("Global.pairs_Item1 = Array(1, 2, 3);")
            .AssertText("Global.pairs_Item2 = Array(10, 20, 30);");
    }

    [TestMethod("Filtered and sorted struct arrays: stored, indexed and looped over, they keep only what was picked")]
    public void FilteredStructArrays()
    {
        // Before, storing pairs.Filter(...) kept every element, indexing it gave the unfiltered element, and foreach
        // went through the whole array.
        var result = Compile(Outputs + """
        struct Pair { public Number a; public Number b; }
        globalvar Pair[] pairs = [{a: 3, b: 30}, {a: 1, b: 10}, {a: 2, b: 20}];
        rule: "Structs"
        {
            define big = pairs.Filter(pair => pair.a > 1);
            outA = big.Length * 1000 + big[1].b + pairs.Filter(pair => pair.a < 3)[1].b * 100;
            pairs = pairs.Filter(pair => pair.a != 3);
            outB = pairs.Length * 1000 + pairs[0].a * 100 + pairs[1].b;
            define sorted = pairs.SortedArray(pair => pair.b * -1);
            outC = sorted[0].a * 10 + sorted[1].a;
            Number total = 0;
            foreach (Pair pair in pairs.Filter(pair => pair.a > 1))
                total += pair.b;
            outD = total;
            ((Number, Number) at, Number id)[] places = [((1, 2), 1), ((3, 4), 2), ((5, 6), 3)];
            define far = places.Filter(place => place.id > 1);
            outE = far.Length * 100 + far[0].at.Item2 * 10 + far[1].at.Item1;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 4020)
            .AssertVariable("outB", 2120)
            .AssertVariable("outC", 21)
            .AssertVariable("outD", 20)
            .AssertVariable("outE", 245);
        // Setting the array it is filtered from: the indexes are worked out first, then each value is set from them.
        result.AssertText("Global._extendedGlobalCollection[0] = Filtered Array(Mapped Array(Global.pairs_a, Current Array Index), Global.pairs_a[Current Array Element] != 3);")
            .AssertText("Global.pairs_a = Mapped Array(Global._extendedGlobalCollection[0], Global.pairs_a[Current Array Element]);")
            .AssertText("Global.pairs_b = Mapped Array(Global._extendedGlobalCollection[0], Global.pairs_b[Current Array Element]);");
        // A variable of its own needs no copy of the indexes.
        result.AssertText("Global.big_a = Mapped Array(Filtered Array(");
        // foreach works out the indexes once, not each time it reads a value.
        result.AssertText("] = Filtered Array(Mapped Array(Global.pairs_a, Current Array Index), Global.pairs_a[Current Array Element] > 1);");
    }

    [TestMethod("Tuples: generic methods and classes take tuples, and work out T from one")]
    public void Generics()
    {
        var result = Compile(Outputs + """
        T First<T>((T, Number) pair) { return pair.Item1; }
        (T, T) Twice<T>(T value) { return (value, value); }

        class Box<T>
        {
            public T held;
            public constructor(T held) { this.held = held; }
            public T Get() { return held; }
        }

        rule: "Tuples"
        {
            outA = First((7, 8)) * 10 + Twice(3).Item2;
            Box<(Number, Number)> box = new Box<(Number, Number)>((8, 9));
            outB = box.Get().Item1 * 10 + box.held.Item2;
            define twice = Twice((1, 2));
            outC = twice.Item1.Item2 * 10 + twice.Item2.Item1;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 73)
            .AssertVariable("outB", 89)
            .AssertVariable("outC", 21);
    }

    [TestMethod("Tuples: class fields, read-only fields, overrides, default values and player variables")]
    public void ClassesAndPlayers()
    {
        var result = Compile(Outputs + """
        playervar (Number kills, Number deaths) score;

        class Holder
        {
            public (Number id, Number score) entry;
            public constructor(Number id) { entry = (id, id * 2); }
        }

        class Spawner
        {
            public readonly (Number, Number) spot = (4, 5);
            public virtual (Number a, Number b) Pick() { return (1, 2); }
        }
        class Late : Spawner
        {
            public override (Number a, Number b) Pick() { return (spot.Item1, spot.Item2); }
        }

        Number Total((Number, Number) pair = (6, 7)) { return pair.Item1 + pair.Item2; }

        rule: "Tuples"
        {
            Holder holder = new Holder(5);
            holder.entry.score += 1;
            outA = holder.entry.id * 100 + holder.entry.score;
            Spawner spawner = new Late();
            outB = spawner.Pick().a * 10 + spawner.Pick().b;
            outC = Total() + Total((1, 1)) * 100;
        }

        rule: "Players" Event.OngoingPlayer
        {
            score = (3, 1);
            EventPlayer().score.kills += 1;
            outD = score.kills * 10 + score.deaths;
        }
        """).AssertOk();
        result.EmulateTick(new EmulateTickSettings(WithHostPlayer: true))
            .AssertVariable("outA", 511)
            .AssertVariable("outB", 45)
            .AssertVariable("outC", 213)
            .AssertVariable("outD", 41);
        result.AssertText("Event Player.score_kills = 3;");
    }

    [TestMethod("Tuples: nested tuples, a method in a tuple, and tuples from Map")]
    public void NestedAndLambdas()
    {
        var result = Compile(Outputs + """
        rule: "Tuples"
        {
            ((Number, Number) inner, Number outer) nested = ((1, 2), 3);
            outA = nested.inner.Item1 * 100 + nested.inner.Item2 * 10 + nested.outer;
            ((Number) => Number add, Number start) step = (value => value + 1, 5);
            outB = step.add(step.start);
            define named = (health: 1, armor: 2);
            outC = named.health * 10 + named.armor;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 123)
            .AssertVariable("outB", 6)
            .AssertVariable("outC", 12);
        result.AssertText("Global.nested_inner_Item1 = 1;").AssertText("Global.named_health = 1;");
    }

    [TestMethod("Tuples: a switch expression and a ternary choose a tuple value by value")]
    public void SwitchAndTernary()
    {
        var result = Compile(Outputs + """
        globalvar (Number, Number)[] first = [(1, 1), (2, 2)];
        globalvar (Number, Number)[] second = [(3, 3)];

        rule: "Tuples"
        {
            define pick = 2;
            define chosen = pick switch { 1 => (1, 2), 2 => (3, 4), _ => (5, 6) };
            outA = chosen.Item1 * 10 + chosen.Item2;
            define flip = pick > 5 ? (1, 2) : (3, 4);
            outB = flip.Item1 * 10 + flip.Item2;
            // The length of the array the condition picks, not always the first's.
            outC = (pick > 5 ? first : second).Length;
            outD = first.IndexOf(pick > 5 ? (1, 1) : (2, 2)) * 10 + ((pick > 5 ? first : second).Contains((3, 3)) ? 1 : 0);
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 34)
            .AssertVariable("outB", 34)
            .AssertVariable("outC", 1)
            .AssertVariable("outD", 11);
        result.AssertText("Global.chosen_Item1 = Global.pick == 1 ? 1 : (Global.pick == 2 ? 3 : 5);");
    }

    [TestMethod("Tuples: extension methods, interface methods and event values")]
    public void WithOtherFeatures()
    {
        Compile(Outputs + """
        Number Sum(this (Number, Number) pair) { return pair.Item1 + pair.Item2; }

        interface IFinder { (Number, Number) Find(); }
        class Finder : IFinder
        {
            public (Number spot, Number size) Find() { return (7, 3); }
        }

        event Scored((Number points, Number bonus) gained);
        on Scored { outC = gained.points * 10 + gained.bonus; }

        rule: "Tuples"
        {
            outA = (4, 5).Sum();
            IFinder finder = new Finder();
            outB = finder.Find().Item1 * 10 + finder.Find().Item2;
            Scored((5, 1));
        }
        """).AssertOk().EmulateTick()
            .AssertVariable("outA", 9)
            .AssertVariable("outB", 73)
            .AssertVariable("outC", 51);
    }

    [TestMethod("Values that read what they replace read it first: a swap, removing the last element, a copy that swaps")]
    public void SelfReadingAssignments()
    {
        // A struct's values are set one by one. Before, range = (range.high, range.low) set range_high to the new
        // range_low, and pairs.ModRemoveByIndex(pairs.Length - 1) took the last a and the b before the last.
        var result = Compile(Outputs + """
        struct Pair { public Number a; public Number b; }
        record Stats(Number Hp, Number Speed);
        globalvar (Number low, Number high) range = (2, 9);
        globalvar Pair pair = {a: 1, b: 2};
        globalvar Pair[] pairs = [{a: 3, b: 30}, {a: 1, b: 10}, {a: 2, b: 20}];
        globalvar Stats stats = new Stats(4, 7);

        rule: "Swaps"
        {
            range = (range.high, range.low);
            outA = range.low * 10 + range.high;
            pair = {a: 5, b: pair.a};
            outB = pair.a * 10 + pair.b;
            stats = stats with { Hp = stats.Speed, Speed = stats.Hp };
            outC = stats.Hp * 10 + stats.Speed;
            pairs.ModRemoveByIndex(pairs.Length - 1);
            pairs.ModAppend({a: 5, b: pairs.Length});
            pairs[0] = {a: pairs[0].b, b: pairs[0].a};
            outD = pairs[0].a * 100 + pairs[0].b;
            outE = pairs.Length * 100 + pairs[2].a * 10 + pairs[2].b;
            outF = CountOf(pairs.Map(item => item.b)) * 100 + pairs[1].b;
            // Reading only what is set later, or itself: set as before.
            range = (range.high, range.high + 1);
            stats = stats with { Speed = stats.Hp + 1 };
            pairs[1] = {a: pairs[2].b, b: pairs[2].a};
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 92)
            .AssertVariable("outB", 51)
            .AssertVariable("outC", 74)
            .AssertVariable("outD", 3003)
            .AssertVariable("outE", 352)
            .AssertVariable("outF", 310);
        // One kept value for each of the six that read what is set before them, and none for the last two.
        Assert.AreEqual(6, Regex.Matches(result.Code, @"Global\._extendedGlobalCollection\[\d+\] = ").Count, result.Code);
        result.AssertText("Global._extendedGlobalCollection[0] = Global.range_low;\n        Global.range_low = Global.range_high;\n        Global.range_high = Global._extendedGlobalCollection[0];")
            .AssertText("Global._extendedGlobalCollection[3] = Count Of(Global.pairs_a) - 1;");
        result.AssertText("Global.range_low = Global.range_high;")
            .AssertText("Global.range_high = Global.range_high + 1;")
            .AssertText("Global.stats_Speed = Global.stats_Hp + 1;")
            .AssertText("Global.pairs_a[1] = Global.pairs_b[2];")
            .AssertText("Global.pairs_b[1] = Global.pairs_a[2];");
    }

    [TestMethod("Values that read what they replace: a player variable, a class field and a recursive method's parameter")]
    public void SelfReadingPlayersAndFields()
    {
        var result = Compile(Outputs + """
        playervar (Number low, Number high) mine;
        globalvar ((Number, Number), Number) nested = ((1, 2), 3);
        class Holder { public (Number, Number) spot = (1, 2); }
        globalvar Holder holder;

        recursive (Number, Number) Flip((Number, Number) pair, Number times)
        {
            if (times == 0)
                return pair;
            return Flip((pair.Item2, pair.Item1), times - 1);
        }

        rule: "Fields"
        {
            holder = new Holder();
            holder.spot = (holder.spot.Item2, holder.spot.Item1);
            outA = holder.spot.Item1 * 10 + holder.spot.Item2;
            define flipped = Flip((1, 2), 1);
            outB = flipped.Item1 * 10 + flipped.Item2;
            define twice = Flip((1, 2), 2);
            outC = twice.Item1 * 10 + twice.Item2;
            nested = ((nested.Item1.Item2, nested.Item1.Item1), nested.Item2);
            outE = nested.Item1.Item1 * 100 + nested.Item1.Item2 * 10 + nested.Item2;
        }

        rule: "Players" Event.OngoingPlayer
        {
            mine = (3, 8);
            mine = (mine.high, mine.low);
            outD = mine.low * 10 + mine.high;
        }
        """).AssertOk();
        result.EmulateTick(new EmulateTickSettings(WithHostPlayer: true))
            .AssertVariable("outA", 21)
            .AssertVariable("outB", 21)
            .AssertVariable("outC", 12)
            .AssertVariable("outD", 83)
            .AssertVariable("outE", 213);
    }

    [TestMethod("Struct arrays from Map: after a Filter, their length, a Filter or foreach after, set from a map of themselves")]
    public void MappedStructArrays()
    {
        // Before, a Map that gives structs after a Filter used the structs as the picked indexes, and the length of a
        // Map that gives structs (or of a Slice) counted something else.
        var result = Compile(Outputs + """
        struct Pair { public Number a; public Number b; }
        globalvar Pair[] pairs = [{a: 3, b: 30}, {a: 1, b: 10}, {a: 2, b: 20}];

        rule: "Maps"
        {
            define swapped = pairs.Filter(pair => pair.a < 3).Map(pair => {a: pair.b, b: pair.a});
            outA = swapped.Length * 1000 + swapped[0].a * 10 + swapped[1].b;
            outB = pairs.Map(pair => {a: pair.b + 1, b: pair.a}).Length * 100 + [1, 2, 3, 4].Map(value => (value, value * 2)).Length * 10
                + pairs.Slice(0, 2).Length;
            define big = pairs.Map(pair => (pair.b, pair.a)).Filter(pair => pair.Item1 > 15);
            outC = big.Length * 1000 + big[1].Item1 * 10 + big[1].Item2;
            Number total = 0;
            foreach ((Number, Number) pair in pairs.Map(pair => (pair.a * 2, pair.b)))
                total += pair.Item1;
            outD = total;
            pairs = pairs.Filter(pair => pair.a != 1).Map(pair => {a: pair.b, b: pair.a});
            outE = pairs.Length * 1000 + pairs[0].a * 10 + pairs[1].b;
            pairs.ModAppend(pairs.Map(pair => {a: pair.a, b: pair.a}));
            outF = CountOf(pairs.Map(pair => pair.b)) * 100 + pairs[3].b;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 2102)
            .AssertVariable("outB", 342)
            .AssertVariable("outC", 2202)
            .AssertVariable("outD", 12)
            .AssertVariable("outE", 2302)
            .AssertVariable("outF", 420);
    }

    [TestMethod("Tuples: errors for tuples written wrong")]
    public void Errors()
    {
        var result = Compile(Outputs + """
        struct Pair { public Number a; public Number b; }
        (Number health) One() { return (health: 1); }
        (Number same, Vector same) Twin() { return (1, Vector(0, 0, 0)); }
        (Number Item2, Vector) Shift() { return (1, Vector(0, 0, 0)); }
        (void, Number) Empty() { return (1, 2); }
        void Takes((Number x, Number y) => Number method) { }
        (Number health, Number armor) Stats() { return (1, 2); }
        rule: "Errors"
        {
            define stats = Stats();
            define copied = stats with { health: 5 };
            (Number a, Number b) fromStruct = {a: 1, b: 2};
            define spread = {..stats};
            (Number, Number) tooMany = (1, 2, 3);
            define doubled = (same: 1, same: 2);
            Stats().health = 5;
            outA = stats == (1, 2, 3) ? 1 : 0;
            Pair pair = (1, 2);
            outB = stats.Item1;
            (Number, Vector) mixed = (1, 2);
        }
        """);
        var messages = result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();
        string all = string.Join("\n", messages);
        foreach (var expected in new[]
        {
            "A tuple has two values or more",
            "A method type's parameters have no names",
            "Two values of a tuple can't have the same name: same",
            "Two values of a tuple can't have the same name: Item2 is the 2nd value's, which has no name of its own",
            "A tuple's values can't be void",
            "Only a struct or a record can be copied with 'with': (Number health, Number armor) is neither",
            "Expected a value of type '(Number a, Number b)'",
            "Spread value must be a struct",
            "Expected a value of type '(Number, Number)'",
            "The variable 'health' cannot be set in the current context",
            "Operator '==' cannot be applied to the types '(Number health, Number armor)' and '(Number, Number, Number)'.",
            "Expected a value of type 'Pair'",
            "No variable by the name of 'Item1' exists in the tuple (Number health, Number armor).",
            "Expected a value of type '(Number, Vector)'",
        })
            Assert.IsTrue(messages.Contains(expected), $"No error '{expected}' in:\n{all}");
        // The one-value tuple is an error as a type and as a value; the doubled name, in the type and the value.
        Assert.AreEqual(2, messages.Count(message => message == "A tuple has two values or more"), all);
        Assert.AreEqual(2, messages.Count(message => message == "Two values of a tuple can't have the same name: same"), all);
        Assert.AreEqual(2, messages.Count(message => message == "A method type's parameters have no names"), all);
    }

    [TestMethod("Tuples: a value whose name differs from the tuple it goes into warns that the name isn't used")]
    public void UnusedName()
    {
        var result = Compile("""
        globalvar (Number health, Number armor) stats = (hp: 1, armor: 2);
        """).AssertOk();
        var warnings = result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();
        CollectionAssert.AreEqual(new[] { "The name hp isn't used: (Number health, Number armor) calls its 1st value health" }, warnings);
        // A value without a name, or with the tuple's, gives none.
        Compile("globalvar (Number health, Number armor) stats = (1, armor: 2);").AssertOk().AssertNoWarnings();
    }

    [TestMethod("Tuples: the parentheses still group values and types, and make method types")]
    public void StillParses()
    {
        var result = Compile(Outputs + """
        void readonly(Number value) { outC = value; }
        globalvar (Number)[] grouped = [1, 2];

        class Spot
        {
            public readonly (Number, Number) at = (1, 2);
            public readonly (Number) => Number triple = value => value * 3;
            public readonly (Number) single = 4;
        }

        rule: "Groups"
        {
            outA = (1 + 2) * (grouped[1]);
            (Number, Number) => Number add = (left, right) => left + right;
            (Number) => Number twice = value => value * 2;
            outB = add(3, 4);
            outE = twice(5);
            readonly(8);
            outD = new Spot().at.Item2;
            Spot spot = new Spot();
            outF = spot.triple(3) * 10 + spot.single;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outF", 94)
            .AssertVariable("outA", 6)
            .AssertVariable("outB", 7)
            .AssertVariable("outC", 8)
            .AssertVariable("outD", 2)
            .AssertVariable("outE", 10);
    }

    [TestMethod("Tuples: hovering a tuple's name shows its type; types are written as they are in code")]
    public void Hover()
    {
        const string code = """
        (Number health, Vector at) Find() { return (5, Vector(0, 0, 0)); }
        rule: "Hover"
        {
            define found = Find();
            Number health = found.health;
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var hovers = file.GetHoverRanges().Select(range => range.Content.ToString(false)).ToArray();
        string all = string.Join("\n---\n", hovers);
        Assert.IsTrue(hovers.Any(hover => hover.Contains("Number health")), all);
        Assert.IsTrue(hovers.Any(hover => hover.Contains("Vector at")), all);
        Assert.IsTrue(hovers.Any(hover => hover.Contains("(Number health, Vector at)")), all);
        Assert.IsTrue(file.GetHoverRanges().Any(range => range.Range.Start.Line == 0 && range.Range.Start.Character == 8
            && range.Content.ToString(false).Contains("Number health")), "no hover on the name health: " + all);
        // The names are colored as declared properties: 'health' starts at the 9th character.
        Assert.IsTrue(file.GetSemanticTokens().Any(token => token.Range.Start.Line == 0 && token.Range.Start.Character == 8
            && token.TokenType == "property" && token.Modifiers.Contains("declaration")), "no token for health");
    }
}
