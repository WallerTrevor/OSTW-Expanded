using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Destructuring (Parse/Destructuring.cs): a tuple, or a record, taken apart into variables. <c>(x, y) = Find();</c> sets
/// variables that exist, <c>(Number health, Vector at) = Find();</c> and <c>define (health, at) = Find();</c> make new
/// ones, <c>_</c> skips a value, parentheses take a tuple in a tuple apart, and <c>foreach ((Number id, Vector at) in
/// pairs)</c> takes each value of an array apart. Every value is worked out before anything is set; then each variable is
/// set in turn, with its own Set Variable action. Only a value that reads a variable set before it is kept first.
/// </summary>
[TestClass]
public class DestructuringTest
{
    static int Count(string code, string text) => Regex.Matches(code, Regex.Escape(text)).Count;

    /// <summary>The values kept in a variable of their own before the others are set.</summary>
    static int Kept(string code) => Regex.Matches(code, @"Global\._extendedGlobalCollection\[\d+\] = ").Count;

    const string Outputs = """
    globalvar Number outA;
    globalvar Number outB;
    globalvar Number outC;
    globalvar Number outD;
    globalvar Number outE;
    globalvar Number outF;

    """;

    [TestMethod("Destructuring: new variables, define, variables that exist and a mix; a Set Variable for each value")]
    public void Basics()
    {
        var result = Compile(Outputs + """
        (Number health, Number armor) Strongest(Number pick)
        {
            if (pick == 1)
                return (100, 50);
            return (health: 200, armor: 25);
        }

        rule: "Basics"
        {
            (Number health, Number armor) = Strongest(1);
            outA = health * 1000 + armor;
            define (first, second) = Strongest(2);
            outB = first * 1000 + second;
            (outC, outD) = Strongest(1);
            (define hp, Number shield) = Strongest(2);
            (Number mixed, outE) = Strongest(1);
            outF = hp * 1000 + shield + mixed;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 100050)
            .AssertVariable("outB", 200025)
            .AssertVariable("outC", 100)
            .AssertVariable("outD", 50)
            .AssertVariable("outE", 50)
            .AssertVariable("outF", 200125);
        // Each value straight from what the method gives back (each call its own variables): nothing kept, no tuple
        // variable.
        result.AssertText("Global.health = Global.returnValue_Strongest_health;")
            .AssertText("Global.armor = Global.returnValue_Strongest_armor;")
            .AssertText("Global.outC = Global.returnValue_Strongest_health_")
            .AssertText("Global.outD = Global.returnValue_Strongest_armor_")
            .AssertText("Global.mixed = Global.returnValue_Strongest_health_");
        Assert.AreEqual(0, Kept(result.Code), result.Code);
    }

    [TestMethod("Destructuring: a swap keeps one value first; a value no variable before it changes isn't kept")]
    public void Swap()
    {
        var result = Compile(Outputs + """
        rule: "Swap"
        {
            outA = 1;
            outB = 2;
            (outA, outB) = (outB, outA);
            outC = 3;
            outD = 4;
            outE = 5;
            (outC, outD, outE) = (outE, outC, outD);
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 2)
            .AssertVariable("outB", 1)
            .AssertVariable("outC", 5)
            .AssertVariable("outD", 3)
            .AssertVariable("outE", 4);
        // The swap: outA kept, then the two sets. The rotation keeps outC and outD, set before the values reading them.
        result.AssertText("Global._extendedGlobalCollection[0] = Global.outA;")
            .AssertText("Global.outA = Global.outB;")
            .AssertText("Global.outB = Global._extendedGlobalCollection[0];");
        Assert.AreEqual(3, Kept(result.Code), result.Code);

        // A value set to itself sets nothing, and a constant or a variable not set before it is never kept.
        var plain = Compile(Outputs + """
        rule: "Plain"
        {
            outA = 1;
            (outA, outB) = (outA, outA + 1);
            (outC, outD) = (outD, 5);
            // A value skipped is never worked out into a variable, even one that reads a variable set before it.
            (outE, _) = (1, outE);
        }
        """).AssertOk();
        plain.EmulateTick()
            .AssertVariable("outA", 1)
            .AssertVariable("outB", 2)
            .AssertVariable("outC", 0)
            .AssertVariable("outD", 5)
            .AssertVariable("outE", 1);
        Assert.AreEqual(0, Kept(plain.Code), plain.Code);
        plain.AssertNoText("Global.outA = Global.outA;");
    }

    [TestMethod("Destructuring: the variables are set left to right, each one's own parts read when it is set")]
    public void LeftToRight()
    {
        var result = Compile(Outputs + """
        globalvar Number[] list;
        globalvar Number index;
        Number Pick() { outD = 1; return 0; }
        Number Bump() { outD = outD * 10 + 2; return outD; }
        rule: "Order"
        {
            list = [0, 0, 0];
            (index, list[index]) = (1, 5);
            outA = list[1];
            outB = list[0];
            outC = index;
            // The actions of a variable's own parts run before the value's, as in list[Pick()] = Bump();.
            (list[Pick()], outE) = (Bump(), 6);
            outF = list[0];
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outA", 5)
            .AssertVariable("outB", 0)
            .AssertVariable("outC", 1)
            .AssertVariable("outD", 12)
            .AssertVariable("outE", 6)
            .AssertVariable("outF", 12);
        result.AssertText("Global.index = 1;").AssertText("Global.list[Global.index] = 5;");
    }

    [TestMethod("Destructuring: fields, struct values and their values, struct array values and player variables")]
    public void Targets()
    {
        var result = Compile(Outputs + """
        globalvar (Number low, Number high) range;
        globalvar (Number, Number)[] pairs;
        class Zombie { public Number hp; }

        rule: "Globals"
        {
            range = (1, 2);
            (range.low, range.high) = (range.high, range.low);
            outA = range.low * 10 + range.high;
            Zombie first = new Zombie();
            Zombie second = new Zombie();
            first.hp = 30;
            second.hp = 40;
            (first.hp, second.hp) = (second.hp, first.hp);
            outB = first.hp * 100 + second.hp;
            pairs = [(1, 2), (3, 4)];
            (pairs[0], pairs[1]) = (pairs[1], pairs[0]);
            outC = pairs[0].Item1 * 1000 + pairs[0].Item2 * 100 + pairs[1].Item1 * 10 + pairs[1].Item2;
            // A struct value set whole: what the values after it read of it is kept first.
            outD = 7;
            (range, outE) = ((outD, 9), range.low);
            outF = range.low * 100 + range.high * 10 + outE;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 21)
            .AssertVariable("outB", 4030)
            .AssertVariable("outC", 3412)
            .AssertVariable("outF", 792);

        var players = Compile(Outputs + """
        playervar Number score;
        playervar (Number low, Number high) bounds;
        rule: "Players" Event.OngoingPlayer
        {
            (score, bounds.low) = (10, 20);
            (score, bounds.low) = (bounds.low, score);
            (bounds, outA) = ((score, 1), bounds.low);
            (HostPlayer().score, outB) = (HostPlayer().score + 5, 3);
        }
        """).AssertOk().AssertNoWarnings();
        players.EmulateTick(new EmulateTickSettings(WithHostPlayer: true))
            .AssertPlayerVariable(TestUtils.HostName, "score", 25)
            .AssertPlayerVariable(TestUtils.HostName, "bounds_low", 20)
            .AssertPlayerVariable(TestUtils.HostName, "bounds_high", 1)
            .AssertVariable("outA", 10)
            .AssertVariable("outB", 3);
        players.AssertText("Event Player._extendedPlayerCollection[0] = Event Player.score;");

        // A struct set whole: only a value that reads its values is kept, not one that reads another variable.
        var whole = Compile(Outputs + """
        globalvar (Number low, Number high) range;
        rule: "Whole"
        {
            outD = 4;
            (range, outE) = ((1, 2), outD);
            (range, outF) = ((3, 4), range.low);
        }
        """).AssertOk().AssertNoWarnings();
        whole.EmulateTick()
            .AssertVariable("outE", 4)
            .AssertVariable("outF", 1);
        Assert.AreEqual(1, Kept(whole.Code), whole.Code);
        whole.AssertText("Global._extendedGlobalCollection[0] = Global.range_low;");

        // A filtered struct array that reads a variable set before it: kept as the filter gives it.
        var filtered = Compile(Outputs + """
        globalvar (Number, Number)[] pairs;
        globalvar (Number, Number)[] others;
        rule: "Filtered"
        {
            pairs = [(1, 2), (3, 4)];
            others = [(5, 6), (7, 8)];
            (others, pairs) = (pairs, others.Filter(pair => pair.Item1 > 5));
            outA = pairs.Length * 100 + pairs[0].Item1 * 10 + pairs[0].Item2;
            outB = others.Length * 100 + others[1].Item1 * 10 + others[1].Item2;
        }
        """).AssertOk().AssertNoWarnings();
        filtered.EmulateTick()
            .AssertVariable("outA", 178)
            .AssertVariable("outB", 234);
    }

    [TestMethod("Destructuring: tuples in tuples, _ to skip a value, and a tuple kept whole in a new variable")]
    public void NestedAndSkipped()
    {
        var result = Compile(Outputs + """
        ((Number, Number), Number) Nested() { return ((1, 2), 3); }

        rule: "Nested"
        {
            ((Number a, Number b), Number c) = Nested();
            outA = a * 100 + b * 10 + c;
            define ((d, _), e) = Nested();
            outB = d * 10 + e;
            (Number _, outC) = (7, 8);
            ((outD, outE), _) = Nested();
            ((Number, Number) pair, Number third) = Nested();
            outF = pair.Item1 * 100 + pair.Item2 * 10 + third;
            // Swapping inside a tuple in a tuple.
            ((outD, outE), outC) = ((outE, outC), outD);
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 123)
            .AssertVariable("outB", 13)
            .AssertVariable("outD", 2)
            .AssertVariable("outE", 8)
            .AssertVariable("outC", 1)
            .AssertVariable("outF", 123);
        // A skipped value is never set: d and e only, no variable for the 2.
        result.AssertNoText("Global._ =");
        result.AssertText("Global.pair_Item1 = ");
    }

    [TestMethod("Destructuring: a record is taken apart in the order it declares its values")]
    public void Records()
    {
        var result = Compile(Outputs + """
        record Stats(Number Hp, Number Speed = 5);
        globalvar Stats[] all = [new Stats(1, 2), new Stats(3, 4)];

        rule: "Records"
        {
            Stats stats = new Stats(10, 20);
            (Number hp, Number speed) = stats;
            outA = hp * 100 + speed;
            define (fresh, quick) = new Stats(3);
            outB = fresh * 100 + quick;
            (outC, outD) = stats with { Speed = 7 };
            foreach ((Number each, Number pace) in all)
                outE += each * pace;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 1020)
            .AssertVariable("outB", 305)
            .AssertVariable("outC", 10)
            .AssertVariable("outD", 7)
            .AssertVariable("outE", 14);
    }

    [TestMethod("Destructuring: what subroutines, recursive methods and generic methods give back")]
    public void Methods()
    {
        var result = Compile(Outputs + """
        (Number, Number) Pair() "Pair Sub" { return (outA, outB); }
        recursive (Number levels, Number seven) Count(Number depth)
        {
            if (depth > 0)
            {
                (Number down, Number up) = Count(depth - 1);
                return (down + 1, up);
            }
            return (0, 7);
        }
        (T, T) Twice<T>(T value) { return (value, value); }

        rule: "Methods"
        {
            outA = 4;
            outB = 9;
            (outC, outD) = Pair();
            define (levels, seven) = Count(3);
            outE = levels * 10 + seven;
            define (left, right) = Twice(6);
            outF = left + right;
        }
        """).AssertOk();
        result.EmulateTick()
            .AssertVariable("outC", 4)
            .AssertVariable("outD", 9)
            .AssertVariable("outE", 37)
            .AssertVariable("outF", 12);
        // In the recursive method each call's new variables are its own: pushed, then popped.
        result.AssertText("Modify Global Variable(down, Append To Array, Array(Last Of(Global.returnValue_Count_levels)));")
            .AssertText("Modify Global Variable(down, Remove From Array By Index, Count Of(Global.down) - 1);");
    }

    [TestMethod("Destructuring: in a for loop's start and step, and a call as a for loop's start")]
    public void ForLoops()
    {
        var result = Compile(Outputs + """
        void Reset() { outE = 0; outF = 42; }

        rule: "For"
        {
            for ((outA, outB) = (0, 10); outA < outB; (outA, outB) = (outA + 1, outB - 1))
                outC += 1;
            for (define (low, high) = (0, 3); low < high; low++)
                outD += high;
            // Any statement starts a for loop: a call was dropped without a word before.
            for (Reset(); outE < 3; outE++) { }
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 5)
            .AssertVariable("outB", 5)
            .AssertVariable("outC", 5)
            .AssertVariable("outD", 9)
            .AssertVariable("outE", 3)
            .AssertVariable("outF", 42);
    }

    [TestMethod("Destructuring: foreach takes each value of an array apart, with no variable for the value")]
    public void Foreach()
    {
        var result = Compile(Outputs + """
        globalvar (Number, Vector)[] pairs = [(1, Vector(1, 0, 0)), (2, Vector(2, 0, 0)), (3, Vector(3, 0, 0))];
        globalvar ((Number, Number), Number)[] nested = [((1, 2), 3), ((4, 5), 6)];

        rule: "Foreach"
        {
            foreach ((Number id, Vector at) in pairs)
                outA += id * XOf(at);
            foreach (define (id, _) in pairs.Filter(pair => pair.Item1 > 1))
                outB += id;
            foreach (((Number a, Number b), define c) in nested)
                outC += a * b * c;
            foreach ((Number, Vector) pair in pairs)
                outD += pair.Item1;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 14)
            .AssertVariable("outB", 5)
            .AssertVariable("outC", 126)
            .AssertVariable("outD", 6);
        // The loop's index is named after the first new variable; each name reads its value in the array.
        result.AssertText("For Global Variable(id, 0, Count Of(Global.pairs_Item1), 1);")
            .AssertText("Global.outA += Global.pairs_Item1[Global.id] * X Component Of(Global.pairs_Item2[Global.id]);");
        result.AssertNoText("Global.at =");
        result.AssertText("For Global Variable(a, 0, Count Of(Global.nested_Item1_Item1), 1);");
    }

    [TestMethod("Destructuring: a property's set runs; the values after it that aren't constant are kept first")]
    public void Properties()
    {
        var result = Compile(Outputs + """
        globalvar Vector spot;
        class Box
        {
            Number stored;
            public Number Value { get: stored; set { stored = value * 2; } }
        }

        rule: "Property"
        {
            Box box = new Box();
            outE = 3;
            (box.Value, outD, outC, spot) = (5, outE, 7, Vector(1, 2, 3));
            outF = box.Value;
            (outA, box.Value) = (box.Value, 1);
            outB = box.Value;
            // Not a constant: the vector reads outE, which the set might change.
            (box.Value, spot) = (4, Vector(outE, 0, 0));
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outD", 3)
            .AssertVariable("outC", 7)
            .AssertVariable("outF", 10)
            .AssertVariable("outA", 10)
            .AssertVariable("outB", 2);
        // outE after the set is kept; not the 7 and the vector after it, which are constants, nor box.Value before it.
        // Then the vector that reads outE.
        Assert.AreEqual(2, Kept(result.Code), result.Code);
        result.AssertText("Global._extendedGlobalCollection[0] = Global.outE;")
            .AssertText("Global.outC = 7;")
            .AssertText("Global.spot = Vector(1, 2, 3);");

        // A property of what a method gives back: the method's actions run once.
        var once = Compile(Outputs + """
        class Box
        {
            Number stored;
            public Number Value { get: stored; set { stored = value * 2; } }
        }
        globalvar Box shared;
        Box Counted() { outA += 1; return shared; }

        rule: "Once"
        {
            shared = new Box();
            (Counted().Value, outB) = (5, 6);
            outC = shared.Value;
        }
        """).AssertOk().AssertNoWarnings();
        once.EmulateTick()
            .AssertVariable("outA", 1)
            .AssertVariable("outB", 6)
            .AssertVariable("outC", 10);
    }

    [TestMethod("Destructuring: null checks, owned fields, @Inspect and comments see each value")]
    public void WithOtherFeatures()
    {
        var result = Compile(Outputs + """
        playervar Number score;
        globalvar Player target;
        @Inspect globalvar Number watched;
        class Holder { public owned Any glow; }
        Player? MaybeSomeone() { return null; }
        (Number, Number) Pair() { return (1, 2); }

        rule: "Features"
        {
            (Player? maybe, Number other) = (MaybeSomeone(), 2);
            maybe.score = 5;
            (Player someone, Number count) = (MaybeSomeone(), 2);
            (target, outD) = (MaybeSomeone(), 3);
            // Set to a player, spare isn't null after.
            Player? spare = MaybeSomeone();
            (spare, outE) = (HostPlayer(), 4);
            spare.score = 1;
            Holder holder = new Holder();
            (holder.glow, outA) = (CreateEffect(AllPlayers(), Effect.Sphere, Color.Red, Vector(0, 0, 0), 1), 5);
            (holder.glow, outB) = (null, 6);
            # Swap them
            (watched, outC) = (outC, watched);
        }
        """).AssertOk();
        var warnings = result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();
        CollectionAssert.AreEquivalent(new[]
        {
            "maybe may be null here: check it first, as in if (maybe != null), or give a value for null, as in maybe ?? …",
            "MaybeSomeone() may be null here, and someone can't hold null: keep it in a variable declared with ? and check that, or give a value for null, as in MaybeSomeone() ?? …, or declare someone as Player?",
            "MaybeSomeone() may be null here, and target can't hold null: keep it in a variable declared with ? and check that, or give a value for null, as in MaybeSomeone() ?? …, or declare target as Player?",
        }, warnings, string.Join("\n", warnings));
        result.AssertText("Log To Inspector(Custom String(\"watched = {0}\", Global.watched));")
            .AssertText("\"Swap them\"");
        Assert.AreEqual(1, Count(result.Code, "Log To Inspector"), result.Code);

        // An owned field needs a create action written in the tuple value.
        Compile(Outputs + """
        class Holder { public owned Any glow; }
        (Any, Number) Pair() { return (null, 2); }
        rule: "Owned"
        {
            Holder holder = new Holder();
            (holder.glow, outA) = Pair();
        }
        """).AssertSearchError("glow is owned, so delete destroys what it holds: set it with a create action, such as glow = CreateEffect(...), or with null");
    }

    [TestMethod("Destructuring: errors for values that don't fit and variables that can't be set")]
    public void Errors()
    {
        var result = Compile(Outputs + """
        record Stats(Number Hp, Number Speed);
        struct Point { public Number X; public Number Y; }
        class Thing { public readonly Number fixedValue; public const Number Limit: 5; }
        class Enemy { }
        globalvar Number[] list;
        globalvar (Number, Vector)[] found;
        (Number health, Vector at) Find() { return (1, Vector(0, 0, 0)); }
        rule: "Errors"
        {
            (Number a, Number b) = Find();
            (outA, outB, outC) = Find();
            (outA, outB) += (1, 2);
            (outA, outB) = 5;
            define (x) = Find();
            outC = x;
            Stats stats = new Stats(1, 2);
            (stats.Hp, outA) = (5, 6);
            Thing thing = new Thing();
            (thing.fixedValue, outB) = (1, 2);
            (Thing.Limit, outB) = (1, 2);
            (outA + 1, outB) = (1, 2);
            (outA + 1, outB) = ((1, 2), 3);
            (missing, outB) = (1, 2);
            (Number _, Number skip) = Find();
            (Vector _, Vector at) = Find();
            (outA, outB) = ((1, 2), 3);
            foreach ((id, at) in Find()) { }
            foreach (define (one, two) in list) { }
            (Number dup, Number dup) = (1, 2);
            ((Number p, Number q), Number r) = (1, 2);
            Point point = { X: 1, Y: 2 };
            (outA, outB) = point;
            (Enemy foe, Number n) = (1, 2);
            foreach ((Number id, Vector spot) in found)
                id = 5;
            // A variable that doesn't exist: that error only.
            (outA, outB) = nothingHere;
            foreach (define (one, two) in nothingHere) { }
        }
        """);
        var messages = result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();
        string all = string.Join("\n", messages);
        foreach (var expected in new[]
        {
            "The 2nd value is a Vector, which can't go into b, a Number",
            "(Number health, Vector at) has 2 values, not 3: give a variable for each, or _ to skip one",
            "Only = takes a tuple apart: += can't",
            "Only a tuple or a record can be taken apart: Number is neither",
            "(Number health, Vector at) has 2 values, not 1: give a variable for each, or _ to skip one",
            "'Hp' is a value of the record Stats, which can't change: make a changed copy with 'with' instead, such as stats = stats with { Hp = ... }",
            "fixedValue is readonly: only its starting value and the constructors of Thing and the classes that extend it can set it",
            "Limit is const: its value can't change",
            "Expected a variable.",
            "The variable missing does not exist in the current scope.",
            "The 2nd value is a Vector, which can't go into skip, a Number",
            "The 1st value is a Number, not a Vector",
            "The 1st value is a (Number, Number), which can't go into outA, a Number",
            "A foreach takes its values apart into new variables: give this one a type (Number id), or write define before the parentheses",
            "Only an array's values can be taken apart: (Number health, Vector at) isn't one",
            "The definition 'dup' already exists in the current scope",
            "Only a tuple or a record can be taken apart: Point is neither",
            "The 1st value is a Number, which can't go into foe, an Enemy",
            "The variable 'id' cannot be set",
            "The variable nothingHere does not exist in the current scope.",
        })
            Assert.IsTrue(messages.Contains(expected), $"No error '{expected}' in:\n{all}");
        // Two names in the foreach without types; the Number taken apart, at the top and in the parentheses.
        Assert.AreEqual(2, messages.Count(message => message.StartsWith("A foreach takes its values apart")), all);
        Assert.AreEqual(3, messages.Count(message => message == "Only a tuple or a record can be taken apart: Number is neither"), all);
        Assert.AreEqual(4, messages.Count(message => message.StartsWith("Only a tuple or a record can be taken apart")), all);
        Assert.AreEqual(1, messages.Count(message => message.StartsWith("Only an array's values can be taken apart")), all);
        Assert.IsFalse(messages.Any(message => message.Contains("Any is neither") || message.Contains("Any isn't one")), all);
        // The variables are made even when the value doesn't fit them.
        Assert.IsFalse(messages.Any(message => message.StartsWith("The variable x ")), all);
    }

    [TestMethod("Destructuring: the variables' types reach the value: a lambda in it gets its parameters' types")]
    public void ExpectedTypes()
    {
        var result = Compile(Outputs + """
        rule: "Lambdas"
        {
            (Number, Number) => Number join = (left, right) => left + right;
            (join, outA) = ((left, right) => left * right, 2);
            outB = join(outA, 4);
            ((Number, Number) => Number scale, Number base) = ((left, right) => left * right + 1, 3);
            outC = scale(base, 4);
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 2)
            .AssertVariable("outB", 8)
            .AssertVariable("outC", 13);
    }

    [TestMethod("Destructuring: parentheses still group values, make tuple and method types, and set one variable")]
    public void StillParses()
    {
        var result = Compile(Outputs + """
        globalvar (Number, Number) kept = (1, 2);
        globalvar Number[] slots = [0, 0];
        rule: "Groups"
        {
            (outA) = 5;
            // A comma deeper in the parentheses: one variable, set.
            (slots[Max(0, 1)]) = 7;
            // A variable in parentheses of its own is one target, not parentheses to take apart.
            ((outA), outB) = (5, 1);
            (Number, Number) pair = (3, 4);
            (Number first, Number second) named = pair;
            (Number, Number) => Number add = (left, right) => left + right;
            outB = add(pair.Item1, named.second);
            outC = (outA + 1) * 2;
            (outD, outE) = kept;
            ((outF)) = 6;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 5)
            .AssertVariable("outB", 7)
            .AssertVariable("outC", 12)
            .AssertVariable("outD", 1)
            .AssertVariable("outE", 2)
            .AssertVariable("outF", 6);
        result.AssertText("Global.slots[Max(0, 1)] = 7;");
    }

    [TestMethod("Destructuring: a new variable's hover shows its type, from the tuple when defined, and its name is colored")]
    public void Hover()
    {
        const string code = """
        (Number health, Vector at) Find() { return (5, Vector(0, 0, 0)); }
        rule: "Hover"
        {
            define (health, at) = Find();
            (Number hp, Vector spot) = Find();
            Number total = health + hp;
            (Any loose, Vector place) = Find();
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var hovers = file.GetHoverRanges().ToArray();
        string all = string.Join("\n---\n", hovers.Select(hover => hover.Range + ": " + hover.Content.ToString(false)));
        // 'health' starts at the 13th character of line 3, 'at' at the 21st: their types are the tuple's.
        Assert.IsTrue(hovers.Any(hover => hover.Range.Start.Line == 3 && hover.Range.Start.Character == 12 && hover.Content.ToString(false).Contains("Number health")), all);
        Assert.IsTrue(hovers.Any(hover => hover.Range.Start.Line == 3 && hover.Range.Start.Character == 20 && hover.Content.ToString(false).Contains("Vector at")), all);
        Assert.IsTrue(hovers.Any(hover => hover.Range.Start.Line == 4 && hover.Content.ToString(false).Contains("Vector spot")), all);
        // The type written, not the value's.
        Assert.IsTrue(hovers.Any(hover => hover.Range.Start.Line == 6 && hover.Content.ToString(false).Contains("Any loose")), all);
        Assert.IsTrue(file.GetSemanticTokens().Any(token => token.Range.Start.Line == 3 && token.Range.Start.Character == 12
            && token.TokenType == "variable"), "no token for health");
    }
}
