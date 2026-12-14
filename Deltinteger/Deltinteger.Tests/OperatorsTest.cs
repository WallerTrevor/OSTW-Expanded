using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Operators of structs and records (Parse/OperatorOverloads.cs): <c>Vec2 operator +(Vec2 left, Vec2 right): {X: left.X +
/// right.X, Y: left.Y + right.Y};</c> in a struct makes <c>spot + step</c> call it. A value after ':' is a macro, so it
/// compiles to what would be written by hand; a block body is inlined as a method's. One value is the struct, the other
/// may be on either side (2 * spot). += uses the operator, != is the opposite of == (and == of !=), and a record's own
/// == replaces the one it has.
/// </summary>
[TestClass]
public class OperatorsTest
{
    static int Count(string code, string text) => Regex.Matches(code, Regex.Escape(text)).Count;

    const string Outputs = """
    globalvar Number outA;
    globalvar Number outB;
    globalvar Number outC;
    globalvar Number outD;

    """;

    const string Vec2 = """
    struct Vec2
    {
        public Number X;
        public Number Y;
        public Vec2 operator +(Vec2 left, Vec2 right): {X: left.X + right.X, Y: left.Y + right.Y};
        public Vec2 operator -(Vec2 left, Vec2 right): {X: left.X - right.X, Y: left.Y - right.Y};
        public Vec2 operator *(Vec2 vector, Number scale): {X: vector.X * scale, Y: vector.Y * scale};
        public Number operator *(Vec2 left, Vec2 right): left.X * right.X + left.Y * right.Y;
        public Vec2 operator *(Number scale, Vec2 vector): vector * scale;
        public Vec2 operator /(Vec2 vector, Number by): {X: vector.X / by, Y: vector.Y / by};
        public Vec2 operator ^(Vec2 vector, Number power): {X: vector.X ^ power, Y: vector.Y ^ power};
        public Vec2 operator -(Vec2 value): {X: -value.X, Y: -value.Y};
        public Vec2 operator %(Vec2 vector, Number quarterTurns): {X: vector.Y * -1, Y: vector.X};
        public Boolean operator ==(Vec2 left, Vec2 right): left.X == right.X && left.Y == right.Y;
    }
    globalvar Vec2 spot;
    globalvar Vec2 step;

    """;

    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    [TestMethod("Operators: + - * (the struct on either side) and -value give what was written by hand, with nothing of their own")]
    public void Basics()
    {
        var result = Compile(Outputs + Vec2 + """
        rule: "Basics"
        {
            spot = {X: 1, Y: 2};
            step = {X: 10, Y: 20};
            Vec2 sum = spot + step;
            Vec2 difference = step - spot;
            Vec2 scaled = spot * 3;
            Vec2 scaledFirst = 2 * step;
            Vec2 flipped = -spot;
            Vec2 chained = spot + step * 2 - spot;
            outA = spot * step;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("sum_X", 11).AssertVariable("sum_Y", 22)
            .AssertVariable("difference_X", 9).AssertVariable("difference_Y", 18)
            .AssertVariable("scaled_X", 3).AssertVariable("scaled_Y", 6)
            .AssertVariable("scaledFirst_X", 20).AssertVariable("scaledFirst_Y", 40)
            .AssertVariable("flipped_X", -1).AssertVariable("flipped_Y", -2)
            .AssertVariable("chained_X", 20).AssertVariable("chained_Y", 40)
            // Two operators * with a Vec2 on the left: the one whose right side takes a Vec2.
            .AssertVariable("outA", 50);
        // As written by hand: one Set Variable a value, no variable or action of the operator's own.
        result.AssertText("Global.sum_X = Global.spot_X + Global.step_X;")
            .AssertText("Global.sum_Y = Global.spot_Y + Global.step_Y;")
            .AssertText("Global.scaledFirst_X = Global.step_X * 2;")
            .AssertText("Global.flipped_X = Global.spot_X * -1;")
            .AssertNoText("returnValue")
            .AssertNoText("left_X")
            .AssertNoText("_extendedGlobalCollection");
    }

    [TestMethod("Operators: += -= *= /= %= ^= use the operator; a value one set changes is read before it, as the struct's turn needs")]
    public void Compound()
    {
        var result = Compile(Outputs + Vec2 + """
        globalvar Vec2 turned;
        class Box
        {
            public Number Size;
            constructor(Number size) { Size = size; }
        }
        single struct Pair
        {
            public Number A;
            public Number B;
            public Pair operator +(Pair start, Box box): {A: start.A + box.Size, B: start.B + box.Size};
        }
        globalvar Pair pair;
        rule: "Compound"
        {
            spot = {X: 1, Y: 2};
            step = {X: 10, Y: 20};
            spot += step;
            spot -= {X: 1, Y: 2};
            spot *= 2;
            spot /= 4;
            turned = {X: 3, Y: 4};
            turned %= 1;
            step ^= 2;
            pair = {A: 1, B: 2};
            pair += new Box(5);
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("spot_X", 5).AssertVariable("spot_Y", 10)
            // The new Box is kept in a variable of its own: pair, which += reads, is not where it goes.
            .AssertVariable("pair", new EmulateValue[] { 6, 7 })
            // (3, 4) turned is (-4, 3): Y is set to what X was, not to X's new value.
            .AssertVariable("turned_X", -4).AssertVariable("turned_Y", 3)
            .AssertVariable("step_X", 100).AssertVariable("step_Y", 400);
        result.AssertText("Global.spot_X = Global.spot_X + Global.step_X;")
            .AssertText("Global.spot_X = Global.spot_X * 2;")
            .AssertText("Global.spot_X = Global.spot_X / 4;")
            .AssertText("Global.step_X = Global.step_X ^ 2;");
        // Only the turn keeps a value first.
        Assert.AreEqual(1, Count(result.Code, "Global._extendedGlobalCollection[0] = Global.turned_X;"), result.Code);
        Assert.AreEqual(1, Count(result.Code, "_extendedGlobalCollection[0] = "), result.Code);

        // spot * step gives a Number (the dot product), which spot can't be: the message says so.
        var wrong = Messages(Compile(Outputs + Vec2 + """
        struct Meter
        {
            public Number Metres;
            public Number operator *(Meter length, Number by): length.Metres * by;
        }
        globalvar Meter meter;
        rule: "Wrong"
        {
            spot *= step;
            meter *= 2;
        }
        """));
        CollectionAssert.AreEquivalent(new[]
        {
            "Operator '*=' cannot be applied to the types 'Vec2' and 'Vec2': Vec2 * Vec2 gives a Number, not a Vec2.",
            "Operator '*=' cannot be applied to the types 'Meter' and 'Number': Meter * Number gives a Number, not a Meter.",
        }, wrong, string.Join("\n", wrong));
    }

    [TestMethod("Operators: != is the opposite of ==, == of !=; a record's own == replaces the one it has; == in a condition")]
    public void Equality()
    {
        var result = Compile(Outputs + Vec2 + """
        struct Cell
        {
            public Number Row;
            public Number Column;
            public Boolean operator !=(Cell left, Cell right): left.Row != right.Row || left.Column != right.Column;
        }
        record Stats(Number Hp, Number Speed)
        {
            public Boolean operator ==(Stats left, Stats right): left.Hp == right.Hp;
        }
        globalvar Cell here;
        globalvar Cell there;
        globalvar Stats mine;
        globalvar Stats theirs;
        rule: "Equality"
        {
            spot = {X: 1, Y: 2};
            step = {X: 1, Y: 2};
            here = {Row: 1, Column: 1};
            there = {Row: 1, Column: 2};
            mine = new Stats(5, 1);
            theirs = new Stats(5, 2);
            outA = (spot == step ? 1 : 0) + (spot != step ? 10 : 0);
            outB = (here == there ? 1 : 0) + (here != there ? 10 : 0);
            outC = (mine == theirs ? 1 : 0) + (mine != theirs ? 10 : 0);
            Number sameHp = mine == {Hp: 5, Speed: 9} ? 1 : 0;
        }
        rule: "Same place"
        if (spot == step)
        {
            outD = 1;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 1)
            .AssertVariable("outB", 10)
            // Same Hp: equal by the record's own ==, and so not different; a struct written out uses it too.
            .AssertVariable("outC", 1)
            .AssertVariable("sameHp", 1);
        result.AssertText("!(Global.spot_X == Global.step_X && Global.spot_Y == Global.step_Y)")
            .AssertText("!(Global.here_Row != Global.there_Row || Global.here_Column != Global.there_Column)")
            .AssertText("(Global.spot_X == Global.step_X && Global.spot_Y == Global.step_Y) == True;")
            .AssertNoText("Global.mine_Speed == Global.theirs_Speed");
    }

    [TestMethod("Operators: a block body is a method's; it runs actions, so a condition can't use it")]
    public void BlockBody()
    {
        const string blockVec2 = """
        struct Vec2
        {
            public Number X;
            public Number Y;
            public Vec2 operator +(Vec2 left, Vec2 right)
            {
                if (left.X > 100)
                    return left;
                return {X: left.X + right.X, Y: left.Y + right.Y};
            }
            public Vec2 operator -(Vec2 value)
            {
                if (value.X > 1000)
                    return value;
                return {X: -value.X, Y: -value.Y};
            }
        }
        globalvar Vec2 spot;
        globalvar Vec2 step;

        """;
        var result = Compile(Outputs + blockVec2 + """
        rule: "Block"
        {
            spot = {X: 1, Y: 2};
            step = {X: 10, Y: 20};
            Vec2 sum = spot + step;
            spot = {X: 200, Y: 0};
            Vec2 kept = spot + step;
            Vec2 flipped = -step;
            step += {X: 1, Y: 1};
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("sum_X", 11).AssertVariable("sum_Y", 22)
            .AssertVariable("kept_X", 200).AssertVariable("kept_Y", 0)
            .AssertVariable("flipped_X", -10).AssertVariable("flipped_Y", -20)
            .AssertVariable("step_X", 11).AssertVariable("step_Y", 21);
        // Two returns: the value is kept in a variable named from the struct and the operator.
        result.AssertText("Global.returnValue_Vec2Add_X = ").AssertText("Global.returnValue_Vec2Negate_X = ").AssertText("Global.left_X = Global.spot_X;");

        var condition = Compile(Outputs + blockVec2 + """
        rule: "Condition"
        if ((spot + step).X > 3)
        {
            outA = 1;
        }
        """);
        CollectionAssert.Contains(Messages(condition), "The operator Vec2 + Vec2 runs actions (its body is a block), so it can't be used here: give it a value after ':' instead");

        // A switch's arms are one value: an == with actions can't compare in them.
        var inSwitch = Messages(Compile(Outputs + """
        struct Cell
        {
            public Number Row;
            public Boolean operator ==(Cell left, Cell right)
            {
                return left.Row == right.Row;
            }
        }
        globalvar Cell here;
        rule: "Switch"
        {
            outA = here switch { {Row: 1} => 1, _ => 2 };
        }
        """));
        CollectionAssert.Contains(inSwitch, "A switch expression's arms can't run actions: every arm is worked out, whichever is chosen. Use a switch statement", string.Join("\n", inSwitch));
    }

    [TestMethod("Operators: the struct on the right finds its operator, for + and +=; both sides' structs having one is an error")]
    public void FromTheRight()
    {
        var result = Compile(Outputs + """
        struct Vec2 { public Number X; public Number Y; }
        struct Offset
        {
            public Number By;
            public Vec2 operator +(Vec2 at, Offset offset): {X: at.X + offset.By, Y: at.Y + offset.By};
            public Number operator -(Vec2 at, Offset offset): at.X - offset.By;
        }
        class Mover
        {
            Vec2 _at;
            public Vec2 At { get: _at; set { _at = value; } }
        }
        globalvar Vec2 spot;
        globalvar Offset nudge;
        globalvar Mover mover;
        rule: "Right"
        {
            spot = {X: 1, Y: 2};
            nudge = {By: 5};
            Vec2 moved = spot + nudge;
            spot += nudge;
            mover = new Mover();
            mover.At = {X: 1, Y: 1};
            mover.At += nudge;
            outA = mover.At.X * 100 + mover.At.Y;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("moved_X", 6).AssertVariable("moved_Y", 7)
            .AssertVariable("spot_X", 6).AssertVariable("spot_Y", 7)
            .AssertVariable("outA", 606);

        // Offset's - gives a Number, which spot can't be.
        var notAVec2 = Messages(Compile(Outputs + """
        struct Vec2 { public Number X; public Number Y; }
        struct Offset
        {
            public Number By;
            public Number operator -(Vec2 at, Offset offset): at.X - offset.By;
        }
        globalvar Vec2 spot;
        globalvar Offset nudge;
        rule: "Wrong"
        {
            spot -= nudge;
        }
        """));
        CollectionAssert.AreEquivalent(new[] { "Operator '-=' cannot be applied to the types 'Vec2' and 'Offset': Vec2 - Offset gives a Number, not a Vec2." }, notAVec2, string.Join("\n", notAVec2));

        // A single struct is one value, which a value of any type can be: its own operator comes before Any's +.
        var single = Compile(Outputs + """
        single struct Pair
        {
            public Number A;
            public Number B;
            public Pair operator +(Pair left, Pair right): {A: left.A + right.A, B: left.B + right.B};
            public Pair operator -(Pair value): {A: value.B, B: value.A};
        }
        globalvar Pair pair;
        globalvar Any loose;
        rule: "Single"
        {
            pair = {A: 1, B: 2};
            loose = pair;
            pair = loose + pair;
            pair = -pair;
        }
        """).AssertOk().AssertNoWarnings();
        single.EmulateTick().AssertVariable("pair", new EmulateValue[] { 4, 2 });
        single.AssertNoText("Global.loose + Global.pair");

        var both = Compile(Outputs + """
        struct Vec2
        {
            public Number X;
            public Number Y;
            public Vec2 operator *(Vec2 at, Scale scale): at;
        }
        struct Scale
        {
            public Number By;
            public Vec2 operator *(Vec2 at, Scale scale): at;
        }
        class Mover
        {
            Vec2 _at;
            public Vec2 At { get: _at; set { _at = value; } }
        }
        globalvar Vec2 spot;
        globalvar Scale twice;
        globalvar Mover mover;
        rule: "Both"
        {
            spot = spot * twice;
            spot *= twice;
            mover.At *= twice;
        }
        """);
        // Once for each: *= says so as * does, a property's as a variable's.
        const string bothSay = "Both Vec2 and Scale have an operator * for these values: remove one of them";
        CollectionAssert.AreEquivalent(new[] { bothSay, bothSay, bothSay }, Messages(both), string.Join("\n", Messages(both)));
    }

    [TestMethod("Operators: in a switch, a property's +=, an array's value, a player's variable, < and !, a generic struct")]
    public void Elsewhere()
    {
        var result = Compile(Outputs + """
        struct Vec2
        {
            public Number X;
            public Number Y;
            public Vec2 operator +(Vec2 left, Vec2 right): {X: left.X + right.X, Y: left.Y + right.Y};
            public Boolean operator ==(Vec2 left, Vec2 right): left.X == right.X && left.Y == right.Y;
            public Boolean operator <(Vec2 left, Vec2 right): left.X < right.X;
            public Boolean operator !(Vec2 value): value.X == 0 && value.Y == 0;
            public Vec2 operator -(Vec2 value): {X: -value.X, Y: -value.Y};
            public Vec2 operator -(Vec2 left, Vec2 right): {X: left.X - right.X, Y: left.Y - right.Y};
        }
        struct Pair<T>
        {
            public T First;
            public T Second;
            public Pair<T> operator -(Pair<T> value): {First: value.Second, Second: value.First};
        }
        class Mover
        {
            Vec2 _at;
            public Vec2 At { get: _at; set { _at = value; } }
        }
        globalvar Vec2 spot;
        globalvar Vec2[] spots;
        globalvar Mover mover;
        globalvar Pair<Number> counts;
        playervar Vec2 mine;
        rule: "Elsewhere"
        {
            spot = {X: 0, Y: 0};
            outA = spot switch { {X: 1, Y: 1} => 1, {X: 0, Y: 0} => 2, _ => 3 };
            mover = new Mover();
            mover.At = {X: 1, Y: 2};
            mover.At += {X: 10, Y: 10};
            outB = mover.At.X * 100 + mover.At.Y;
            spots = [{X: 1, Y: 1}, {X: 2, Y: 2}];
            spots[1] += {X: 5, Y: 5};
            outC = (spots[0] < spots[1] ? 1 : 0) + (!spot ? 10 : 0);
            // The one-value - comes first in Vec2: each use finds the one for its values.
            outD = (spots[1] - spots[0]).X + (-spots[0]).Y * 100;
            counts = {First: 1, Second: 2};
            counts = -counts;
        }
        rule: "Player" Event.OngoingPlayer
        {
            mine += {X: 1, Y: 1};
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 2)
            .AssertVariable("outB", 1112)
            .AssertVariable("spots_X", new EmulateValue[] { 1, 7 })
            .AssertVariable("outC", 11)
            .AssertVariable("outD", -94)
            .AssertVariable("counts_First", 2).AssertVariable("counts_Second", 1);
        result.AssertText("Global.outA = Global.spot_X == 1 && Global.spot_Y == 1 ? 1 : (Global.spot_X == 0 && Global.spot_Y == 0 ? 2 : 3);")
            .AssertText("Event Player.mine_X = Event Player.mine_X + 1;");
    }

    [TestMethod("Operators: where they go, which, how many values, their types, modifiers, a body, two alike, this")]
    public void Mistakes()
    {
        var mistakes = Messages(Compile(Outputs + """
        struct Vec2
        {
            public Number X;
            public Number Y;
            public Vec2 operator &&(Vec2 left, Vec2 right): left;
            public Vec2 operator ++(Vec2 value): value;
            public Vec2 operator +(Vec2 value): value;
            public Boolean operator !(Vec2 left, Vec2 right): true;
            public Vec2 operator -(Vec2 a, Vec2 b, Vec2 c): a;
            public Number operator *(Number left, Number right): left;
            void operator /(Vec2 left, Vec2 right): left;
            public Vec2 operator %(Vec2 left, Number right = 2): left;
            public Vec2 operator ^(Vec2 left, ref Vec2 right): left;
            private Vec2 operator <(Vec2 left, Vec2 right): left;
            virtual Vec2 operator >(Vec2 left, Vec2 right): left;
            recursive Vec2 operator <=(Vec2 left, Vec2 right): left;
            public Vec2 operator >=(Vec2 left, Vec2 right);
            public Vec2 operator ==(this Vec2 left, Vec2 right): left;
            public Vec2 operator -(Vec2 left, Vec2 right): left;
            public Vec2 operator -(Vec2 first, Vec2 second): first;
            public Vec2 operator ||(Vec2 left, Vec2 right): left;
            @Inspect public Vec2 operator /(Vec2 left, Number right): left;
            ref Vec2 operator *(Vec2 left, Number right): left;
            public Boolean operator !(Vec2 value): true;
            public Boolean operator !(Vec2 other): false;
        }
        record Health(Number Hp)
        {
            public Vec2 operator +(Vec2 left, Vec2 right): left;
        }
        class Thing
        {
            public Boolean operator ==(Thing left, Thing right): true;
        }
        Number operator +(Number left, Number right): left;
        rule: "Nothing" { }
        """));
        string[] expected =
        [
            "&& can't be an operator of a struct: it works out its right side only when it needs it. These can: + - * / % ^ == != < <= > >= and !",
            "++ can't be an operator of a struct. These can: + - * / % ^ == != < <= > >= and !",
            "operator + takes two values, its left side and its right: (Vec2 left, Vec2 right)",
            "operator ! takes one value, the one it is before: Boolean operator !(Vec2 value)",
            "operator - takes one value, as in -spot, or two, as in spot - step: (Vec2 value) or (Vec2 left, Vec2 right)",
            "One of operator *'s values must be a Vec2, the struct it is in",
            "operator / must give a value: give it a type, as in Vec2 operator /(...)",
            "An operator's values can't have defaults: both sides of the operator are always given",
            "An operator's values can't be ref: an operator gives a new value and changes none",
            "An operator can't be private: it is used wherever its struct is",
            "An operator can't be virtual: no type extends a struct",
            "An operator can't be recursive: give it a value, or call a recursive subroutine from it",
            "operator >= needs a value: Vec2 operator >=(...): value; or a body { ... }",
            "An operator can't take this: its values are the two sides of the operator, as left and right in Vec2 operator +(Vec2 left, Vec2 right)",
            "Vec2 already has an operator for Vec2 - Vec2: this one would never be used",
            "|| can't be an operator of a struct: it works out its right side only when it needs it. These can: + - * / % ^ == != < <= > >= and !",
            "Tags go on variables: @Inspect can't be on an operator",
            "An operator can't be ref: it gives a new value and changes none",
            "Vec2 already has an operator for !Vec2: this one would never be used",
            "One of operator +'s values must be a Health, the record it is in",
            "Operators go in a struct or a record: Thing is a class, and == compares its objects",
            "An operator goes in the struct or record whose values it works on: move operator + into one",
        ];
        foreach (var message in expected)
            CollectionAssert.Contains(mistakes, message, string.Join("\n", mistakes));
        // A void inline operator says so once, as an operator.
        CollectionAssert.DoesNotContain(mistakes, "Inline functions cannot be void");

        // Where it is used: Event Player in a rule without one; an operator that uses itself never ends.
        var uses = Messages(Compile(Outputs + """
        struct Vec2
        {
            public Number X;
            public Number Y;
            public Vec2 operator +(Vec2 left, Vec2 right): {X: left.X + PositionOf(EventPlayer()).X, Y: right.Y};
            public Vec2 operator -(Vec2 left, Vec2 right): left - right;
            public Boolean operator !(Vec2 value): IsAlive(EventPlayer());
        }
        struct Score
        {
            public Number Points;
            public Number operator +(Score left, Score right): left.Points + right.Points;
        }
        class Holder
        {
            Score _score;
            public Score Total { get: _score; set { _score = value; } }
        }
        globalvar Vec2 spot;
        globalvar Holder holder;
        rule: "Global"
        {
            spot = spot + spot;
            spot = spot - spot;
            outA = !spot ? 1 : 0;
            holder.Total += holder.Total;
        }
        """));
        CollectionAssert.Contains(uses, "The operator Vec2 + Vec2 uses a restricted value of type 'Event Player'.", string.Join("\n", uses));
        CollectionAssert.Contains(uses, "The operator !Vec2 uses a restricted value of type 'Event Player'.", string.Join("\n", uses));
        // Score + Score gives a Number, which the property can't be: said once, as for a variable.
        CollectionAssert.Contains(uses, "Operator '+=' cannot be applied to the types 'Score' and 'Score': Score + Score gives a Number, not a Score.", string.Join("\n", uses));
        Assert.AreEqual(1, uses.Count(message => message.Contains("Score")), string.Join("\n", uses));
        Assert.IsTrue(uses.Any(message => message.StartsWith("Recursion is not allowed here, the function 'operator -(Vec2 left, Vec2 right)'")), string.Join("\n", uses));
    }

    [TestMethod("Operators: a struct without one gives an error, not a crash, and once (fixed: ! and - crashed)")]
    public void WithoutAnOperator()
    {
        var result = Compile(Outputs + """
        struct Vec2 { public Number X; public Number Y; }
        struct Odd
        {
            public Number Hp;
            public Odd operator ==(Odd left, Odd right): left;
        }
        globalvar Vec2 spot;
        globalvar Vec2 step;
        globalvar Odd odd;
        rule: "Without"
        {
            outA = !spot;
            outB = -spot;
            Vec2 sum = spot + step;
            spot += step;
            outC = odd != odd ? 1 : 0;
        }
        """);
        var messages = Messages(result);
        CollectionAssert.AreEquivalent(new[]
        {
            "Operator '!' cannot be applied to the type 'Vec2'.",
            "Operator '-' cannot be applied to the type 'Vec2'.",
            "Operator '+' cannot be applied to the types 'Vec2' and 'Vec2'.",
            "Operator '+=' cannot be applied to the types 'Vec2' and 'Vec2'.",
            // An == that gives an Odd has no opposite.
            "Operator '!=' cannot be applied to the types 'Odd' and 'Odd'.",
        }, messages, string.Join("\n", messages));
    }

    [TestMethod("Operators: an operator, a static method and a static variable's value have no 'this': an error, not a crash (fixed)")]
    public void NoThis()
    {
        var messages = Messages(Compile(Outputs + """
        struct Vec2
        {
            public Number X;
            public Number Y;
            public Vec2 operator +(Vec2 left, Vec2 right): {X: this.X, Y: Y};
            public static Number Twice(): this.X * 2;
            public static Number Origin = this.Y;
        }
        class Thing
        {
            public Number Hp = 5;
            public Number Double = this.Hp * 2;
            public static Number Base = this.Hp;
            public static Number Make()
            {
                return this.Hp;
            }
            public Number Own(): this.Hp;
        }
        globalvar Vec2 spot;
        globalvar Thing thing;
        rule: "Uses"
        {
            spot = spot + spot;
            outA = Vec2.Twice() + Thing.Base + Thing.Make() + thing.Own();
        }
        """));
        CollectionAssert.AreEquivalent(new[]
        {
            "An operator has no 'this': it works on its values, as left and right in Vec2 operator +(Vec2 left, Vec2 right)",
            // Nor are the struct's values its own: it has left and right.
            "The variable Y does not exist in the current scope.",
            "Twice is static, so it has no 'this': it belongs to Vec2, not to one of its values",
            "Origin is static, so its value has no 'this': there is one Vec2.Origin, not one for each of its values",
            "Base is static, so its value has no 'this': there is one Thing.Base, not one for each of its objects",
            "Make is static, so it has no 'this': it belongs to Thing, not to one of its objects",
        }, messages, string.Join("\n", messages));
    }

    [TestMethod("Operators: 'operator' is still a name for variables, parameters and methods")]
    public void OperatorIsAName()
    {
        Compile(Outputs + """
        globalvar Number operator;
        Number operator2(Number operator): operator + 1;
        struct Box
        {
            public Number operator;
            public Number Twice(): operator * 2;
        }
        globalvar Box box;
        rule: "Names"
        {
            operator = operator2(2);
            box = {operator: 4};
            outA = box.Twice();
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
            .AssertVariable("operator", 3)
            .AssertVariable("outA", 8);
    }

    [TestMethod("Operators: hover, go to definition and find uses on the operator where it is used")]
    public void Editor()
    {
        string code = Vec2 + """
        class Mover
        {
            Vec2 _at;
            public Vec2 At { get: _at; set { _at = value; } }
        }
        globalvar Mover mover;
        rule: "Use"
        {
            spot = spot + step;
            spot += step;
            spot = step * 2;
            mover.At += step;
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int Line(string text) => Array.FindIndex(lines, line => line.Contains(text));
        int declaration = Line("operator +(");
        int use = Line("spot + step");
        var at = new DocPos(use, lines[use].IndexOf('+'));

        var hover = file.GetHoverRanges().Last(range => range.Range.IsInside(at)).Content.ToString(false);
        StringAssert.Contains(hover, "Vec2 operator +(Vec2 left, Vec2 right)");

        var link = file.GetDefinitionLinks().Single(link => link.OriginSelectionRange!.Start.Line == use && link.OriginSelectionRange.Start.Character == at.Character);
        Assert.AreEqual(declaration, link.TargetRange.Start.Line);

        // Its uses: the declaration, + and += (a property's too), not * or the other operators.
        int[] Uses(int line, int character)
        {
            var key = file.Elements.KeyFromPosition(new DocPos(line, character)).key;
            Assert.IsNotNull(key);
            Assert.AreEqual("+", key.Name);
            return script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key).Select(link => link.Location.range.Start.Line).ToArray();
        }
        int[] expected = [declaration, use, Line("spot += step"), Line("mover.At += step")];
        CollectionAssert.AreEquivalent(expected, Uses(use, lines[use].IndexOf('+')));
        CollectionAssert.AreEquivalent(expected, Uses(declaration, lines[declaration].IndexOf("+(")));

        // Where it is declared: its hover, a count of its uses (code lens), and 'operator' shown as a keyword.
        var declared = new DocPos(declaration, lines[declaration].IndexOf("+("));
        Assert.IsTrue(file.GetHoverRanges().Any(range => range.Range.IsInside(declared) && range.Content.ToString(false).Contains("Vec2 operator +(Vec2 left, Vec2 right)")), "no hover where it is declared");
        Assert.IsTrue(file.GetCodeLensRanges().Any(lens => lens.SourceType == CodeLensSourceType.Function && lens.Range.Start.Line == declaration), "no code lens");
        Assert.IsTrue(file.GetSemanticTokens().Any(token => token.Range.Start.Line == declaration && token.Range.Start.Character == lines[declaration].IndexOf("operator")
            && token.TokenType == "keyword"), "'operator' is not a keyword");
    }
}
