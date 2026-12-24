using Deltin.Deltinteger.LanguageServer;

namespace Deltinteger.Tests;

/// <summary>
/// Kinds (Parse/Kinds.cs): Position and Direction over Vector, Seconds, Meters, Degrees and Radians over Number. They
/// compile exactly as their Vector or Number. A value of one kind given where another goes is a warning, never an error;
/// a plain Vector or Number goes anywhere. The Workshop's values give kinds (Position Of a Position) and its parameters
/// take them (Teleport's Position a Position), and arithmetic works kinds out (a Position minus a Position is a Direction).
/// </summary>
[TestClass]
public class KindsTest
{
    static string[] Warnings(CompileResult result) => result.Diagnostics.Enumerate()
        .Where(diagnostic => diagnostic.severity == Diagnostic.Warning).Select(diagnostic => diagnostic.message).ToArray();

    static CompileResult AssertWarning(CompileResult result, string message)
    {
        var warnings = Warnings(result);
        Assert.IsTrue(warnings.Any(found => found.Contains(message)), $"No warning '{message}' among: {string.Join(" | ", warnings)}");
        return result;
    }

    /// <summary>The warning given for the code in a rule for each player.</summary>
    static void Warns(string actions, string message, string declarations = "") =>
        AssertWarning(Compile(declarations + "\nrule: \"Kinds\" Event.OngoingPlayer\n{\n" + actions + "\n}").AssertOk(), message);

    /// <summary>No warnings for the code in a rule for each player.</summary>
    static void Fine(string actions, string declarations = "") =>
        Compile(declarations + "\nrule: \"Kinds\" Event.OngoingPlayer\n{\n" + actions + "\n}").AssertOk().AssertNoWarnings();

    [TestMethod("Kinds: compile exactly as their Vector or Number")]
    public void Free()
    {
        string Program(string position, string direction, string seconds) => $$"""
            globalvar {{position}} home = Vector(0, 10, 0);
            playervar {{seconds}} started;
            {{direction}} Away({{position}} from, {{position}} to): DirectionTowards(to, from);
            rule: "Kinds" Event.OngoingPlayer
            {
                {{position}} spot = PositionOf(EventPlayer());
                {{direction}} way = FacingDirectionOf(EventPlayer());
                EventPlayer().started = TotalTimeElapsed();
                Teleport(EventPlayer(), spot + way * 3);
                ApplyImpulse(EventPlayer(), Away(spot, home), 10, Relative.ToWorld, ContraryMotion.Cancel);
                {{seconds}} took = TotalTimeElapsed() - EventPlayer().started;
                Wait(took);
            }
            """;
        var kinds = Compile(Program("Position", "Direction", "Seconds")).AssertOk().AssertNoWarnings();
        var plain = Compile(Program("Vector", "Vector", "Number")).AssertOk().AssertNoWarnings();
        Assert.AreEqual(plain.Code, kinds.Code);
    }

    [TestMethod("Kinds: a value of another kind than the Workshop's parameter takes warns")]
    public void WorkshopParameters()
    {
        Warns("ApplyImpulse(EventPlayer(), PositionOf(EventPlayer()), 10, Relative.ToWorld, ContraryMotion.Cancel);",
            "ApplyImpulse's Direction takes a Direction, and this is a Position: to aim at a place, give DirectionTowards(from, place), or write <Vector> before it to give it as it is");
        Warns("Teleport(EventPlayer(), FacingDirectionOf(EventPlayer()));",
            "Teleport's Position takes a Position, and this is a Direction: the place a distance that way is place + direction * distance, or write <Vector> before it to give it as it is");
        Warns("Wait(DistanceBetween(EventPlayer(), Vector(0, 0, 0)));",
            "Wait's Time takes Seconds, and this is Meters: write <Number> before it to give it as it is");
        Warns("SmallMessage(EventPlayer(), CosineFromRadians(HorizontalFacingAngleOf(EventPlayer())));",
            "CosineFromRadians's Angle takes Radians, and this is Degrees: degrees * 0.0174533 are radians, or write <Number> before it to give it as it is");
        Warns("SmallMessage(EventPlayer(), CosineFromDegrees(ArccosineInRadians(0.5)));",
            "CosineFromDegrees's Angle takes Degrees, and this is Radians: radians * 57.2958 are degrees");
        Warns("Damage(PlayersWithinRadius(EventPlayer(), TotalTimeElapsed()), null, 10);",
            "PlayersWithinRadius's Radius takes Meters, and this is Seconds");
        Warns("StartFacing(EventPlayer(), PositionOf(EventPlayer()), 100, Relative.ToWorld, FacingRev.DirectionAndTurnRate);",
            "StartFacing's Direction takes a Direction, and this is a Position");
        Warns("Wait(HorizontalFacingAngleOf(EventPlayer()));", "Wait's Time takes Seconds, and this is Degrees");
    }

    [TestMethod("Kinds: the Workshop's values give their kinds, and the right ones warn nowhere")]
    public void WorkshopValues()
    {
        Fine("""
            Teleport(EventPlayer(), PositionOf(EventPlayer()));
            Teleport(EventPlayer(), EyePosition(EventPlayer()) + FacingDirectionOf(EventPlayer()) * 5);
            Teleport(EventPlayer(), NearestWalkablePosition(RayCastHitPosition(EyePosition(EventPlayer()), EyePosition(EventPlayer()) + FacingDirectionOf(EventPlayer()) * 20)));
            ApplyImpulse(EventPlayer(), DirectionTowards(EventPlayer(), Vector(0, 0, 0)), 10, Relative.ToWorld, ContraryMotion.Cancel);
            ApplyImpulse(EventPlayer(), Up(), 10, Relative.ToWorld, ContraryMotion.Cancel);
            ApplyImpulse(EventPlayer(), VelocityOf(EventPlayer()), 10, Relative.ToWorld, ContraryMotion.Cancel);
            Wait(TotalTimeElapsed() - MatchTime());
            SmallMessage(EventPlayer(), CosineFromDegrees(HorizontalFacingAngleOf(EventPlayer())));
            SmallMessage(EventPlayer(), SineFromRadians(ArcsineInRadians(0.5)));
            SmallMessage(EventPlayer(), DirectionFromAngles(HorizontalAngleTowards(EventPlayer(), Vector(0, 0, 0)), 0));
            Damage(PlayersWithinRadius(EventPlayer(), DistanceBetween(EventPlayer(), Vector(0, 0, 0))), null, 10);
            """);
        // Distance Between takes either: how near a player aims is the distance between two directions.
        Fine("SmallMessage(EventPlayer(), DistanceBetween(FacingDirectionOf(EventPlayer()), DirectionTowards(EventPlayer(), Vector(0, 0, 0))) < 0.2);");
        // The Player and Vector members too.
        Warns("Teleport(EventPlayer(), EventPlayer().FacingDirection());", "Teleport's Position takes a Position, and this is a Direction");
        Warns("Wait(EventPlayer().DistanceTo(Vector(0, 0, 0)));", "Wait's Time takes Seconds, and this is Meters");
        Warns("Wait(FacingDirectionOf(EventPlayer()).HorizontalAngle);", "Wait's Time takes Seconds, and this is Degrees");
        Warns("Teleport(EventPlayer(), PositionOf(EventPlayer()).DirectionTowards(Vector(0, 0, 0)));", "this is a Direction");
        Warns("EventPlayer().Teleport(FacingDirectionOf(EventPlayer()));", "position takes a Position, and this is a Direction");
        Fine("Teleport(EventPlayer(), EventPlayer().Position() + EventPlayer().FacingDirection() * 2);");
        Warns("ApplyImpulse(EventPlayer(), EventPlayer().Position(), 10, Relative.ToWorld, ContraryMotion.Cancel);", "Direction takes a Direction, and this is a Position");
        Warns("Wait(PositionOf(EventPlayer()).DistanceTo(Vector(0, 0, 0)));", "Wait's Time takes Seconds, and this is Meters");
        // Spawn Points gives a Position[].
        Warns("ApplyImpulse(EventPlayer(), SpawnPoints(Team.All)[0], 10, Relative.ToWorld, ContraryMotion.Cancel);", "Direction takes a Direction, and this is a Position");
    }

    [TestMethod("Kinds: a plain Vector or Number goes anywhere, and a kind goes where a plain one does")]
    public void PlainGoesAnywhere()
    {
        Fine("""
            Position spot = Vector(1, 2, 3);
            Direction way = Vector(0, 1, 0);
            Seconds time = 5;
            Teleport(EventPlayer(), Vector(0, 10, 0));
            ApplyImpulse(EventPlayer(), Vector(0, 1, 0), 10, Relative.ToWorld, ContraryMotion.Cancel);
            Wait(3);
            Vector any = PositionOf(EventPlayer());
            any = FacingDirectionOf(EventPlayer());
            Number count = TotalTimeElapsed();
            count = DistanceBetween(EventPlayer(), spot);
            Teleport(EventPlayer(), any);
            ApplyImpulse(EventPlayer(), any, 10, Relative.ToWorld, ContraryMotion.Cancel);
            Wait(count);
            """);
        // <Vector> before a value takes its kind off.
        Fine("Teleport(EventPlayer(), <Vector>FacingDirectionOf(EventPlayer()));");
        Fine("Wait(<Number>DistanceBetween(EventPlayer(), Vector(0, 0, 0)));");
    }

    [TestMethod("Kinds: a variable's value of another kind warns, wherever it is given")]
    public void Variables()
    {
        const string declarations = """
            globalvar Position home = FacingDirectionOf(HostPlayer());
            struct Spot { public Position Place; public Direction Way; }
            record Shot(Position From, Direction Way);
            class Turret
            {
                public Direction Facing = PositionOf(HostPlayer());
                public void Move(Position to = FacingDirectionOf(HostPlayer())) { }
            }
            """;
        var result = Compile(declarations + """
            rule: "Kinds" Event.OngoingPlayer
            {
                Position spot = FacingDirectionOf(EventPlayer());
                Seconds started = DistanceBetween(EventPlayer(), Vector(0, 0, 0));
                define here = PositionOf(EventPlayer());
                here = FacingDirectionOf(EventPlayer());
                Spot made = { Place: FacingDirectionOf(EventPlayer()), Way: FacingDirectionOf(EventPlayer()) };
                Shot shot = new Shot(PositionOf(EventPlayer()), PositionOf(EventPlayer()));
                Shot moved = shot with { From: FacingDirectionOf(EventPlayer()) };
                Direction[] ways = [FacingDirectionOf(EventPlayer())];
                foreach (Position stop in ways) { }
                Position[] stops = [FacingDirectionOf(EventPlayer())];
                stops[0] = FacingDirectionOf(EventPlayer());
                (Position, Direction) pair = (FacingDirectionOf(EventPlayer()), PositionOf(EventPlayer()));
                Position there;
                Direction along;
                (there, along) = (FacingDirectionOf(EventPlayer()), PositionOf(EventPlayer()));
                (Position first, Direction second) = (FacingDirectionOf(EventPlayer()), FacingDirectionOf(EventPlayer()));
            }
            """).AssertOk();
        AssertWarning(result, "home holds a Position, and this is a Direction: the place a distance that way is place + direction * distance, or declare home as Vector to hold either");
        AssertWarning(result, "Facing holds a Direction, and this is a Position: to aim at a place, give DirectionTowards(from, place), or declare Facing as Vector to hold either");
        AssertWarning(result, "to holds a Position, and this is a Direction");
        AssertWarning(result, "spot holds a Position, and this is a Direction");
        AssertWarning(result, "started holds Seconds, and this is Meters: declare started as Number to hold either");
        // define: the first value's kind.
        AssertWarning(result, "here holds a Position, and this is a Direction");
        AssertWarning(result, "Place holds a Position, and this is a Direction");
        AssertWarning(result, "Shot's Way takes a Direction, and this is a Position");
        AssertWarning(result, "From holds a Position, and this is a Direction");
        AssertWarning(result, "stop holds a Position, and this is a Direction");
        AssertWarning(result, "stops holds a Position[], and this is a Direction[]: declare stops as Vector[] to hold either");
        AssertWarning(result, "pair holds a (Position, Direction), and this is a (Direction, Position): give it values of the kinds it holds");
        AssertWarning(result, "there holds a Position, and this is a Direction");
        AssertWarning(result, "along holds a Direction, and this is a Position");
        AssertWarning(result, "first holds a Position, and this is a Direction");
        AssertWarning(result, "stops[…] holds a Position, and this is a Direction: the place a distance that way is place + direction * distance, or declare stops as Vector[] to hold either");
        Assert.AreEqual(16, Warnings(result).Length, string.Join(" | ", Warnings(result)));
    }

    [TestMethod("Kinds: a value given back of another kind warns, from a method or a macro")]
    public void Returns()
    {
        var result = Compile("""
            Direction Aim(Position from, Position to) { return to; }
            Position Ahead(): FacingDirectionOf(HostPlayer());
            (Position, Direction) Pair(): (FacingDirectionOf(HostPlayer()), PositionOf(HostPlayer()));
            Direction Fine(Position from, Position to): DirectionTowards(from, to);
            rule: "Kinds" Event.OngoingPlayer
            {
                Teleport(EventPlayer(), Ahead());
                ApplyImpulse(EventPlayer(), Aim(PositionOf(EventPlayer()), Vector(0, 0, 0)), 10, Relative.ToWorld, ContraryMotion.Cancel);
                ApplyImpulse(EventPlayer(), Fine(PositionOf(EventPlayer()), Vector(0, 0, 0)), 10, Relative.ToWorld, ContraryMotion.Cancel);
                define pair = Pair();
            }
            """).AssertOk();
        AssertWarning(result, "A Direction is given back here, and this is a Position: to aim at a place, give DirectionTowards(from, place), or write <Vector> before it to give it as it is");
        AssertWarning(result, "A Position is given back here, and this is a Direction: the place a distance that way is place + direction * distance");
        AssertWarning(result, "A (Position, Direction) is given back here, and this is a (Direction, Position): give back values of the kinds it gives back");
        Assert.AreEqual(3, Warnings(result).Length, string.Join(" | ", Warnings(result)));
    }

    [TestMethod("Kinds: arithmetic works kinds out, from kinds only")]
    public void Arithmetic()
    {
        const string impulse = "ApplyImpulse(EventPlayer(), {0}, 10, Relative.ToWorld, ContraryMotion.Cancel);";
        string Impulse(string value) => string.Format(impulse, value);
        // A Position minus a Position is the Direction between them; a Position plus or minus a Direction a Position.
        Warns("define between = PositionOf(EventPlayer()) - PositionOf(HostPlayer());\nTeleport(EventPlayer(), between);", "this is a Direction");
        Fine("define between = PositionOf(EventPlayer()) - PositionOf(HostPlayer());\n" + Impulse("between"));
        Warns("define ahead = PositionOf(EventPlayer()) + FacingDirectionOf(EventPlayer());\n" + Impulse("ahead"), "this is a Position");
        Warns("define ahead = FacingDirectionOf(EventPlayer()) + PositionOf(EventPlayer());\n" + Impulse("ahead"), "this is a Position");
        Warns("define behind = PositionOf(EventPlayer()) - FacingDirectionOf(EventPlayer());\n" + Impulse("behind"), "this is a Position");
        // A Direction times or divided by a number, or two Directions: a Direction.
        Warns("Teleport(EventPlayer(), FacingDirectionOf(EventPlayer()) * 5);", "this is a Direction");
        Warns("Teleport(EventPlayer(), 5 * FacingDirectionOf(EventPlayer()));", "this is a Direction");
        Warns("Teleport(EventPlayer(), FacingDirectionOf(EventPlayer()) / 2);", "this is a Direction");
        Warns("Teleport(EventPlayer(), FacingDirectionOf(EventPlayer()) * TotalTimeElapsed());", "this is a Direction");
        Warns("Teleport(EventPlayer(), Up() + FacingDirectionOf(EventPlayer()));", "this is a Direction");
        Warns("Teleport(EventPlayer(), -FacingDirectionOf(EventPlayer()));", "this is a Direction");
        // A plain value could be any kind: what it makes has none.
        Fine("""
            Teleport(EventPlayer(), PositionOf(EventPlayer()) + PositionOf(HostPlayer()));
            ApplyImpulse(EventPlayer(), PositionOf(EventPlayer()) + PositionOf(HostPlayer()), 10, Relative.ToWorld, ContraryMotion.Cancel);
            Teleport(EventPlayer(), (PositionOf(EventPlayer()) + PositionOf(HostPlayer())) / 2);
            ApplyImpulse(EventPlayer(), PositionOf(EventPlayer()) * 2, 10, Relative.ToWorld, ContraryMotion.Cancel);
            ApplyImpulse(EventPlayer(), PositionOf(EventPlayer()) + Vector(0, 1, 0), 10, Relative.ToWorld, ContraryMotion.Cancel);
            Teleport(EventPlayer(), PositionOf(EventPlayer()) - Vector(0, 1, 0));
            Teleport(EventPlayer(), FacingDirectionOf(EventPlayer()) + Vector(0, 1, 0));
            ApplyImpulse(EventPlayer(), -PositionOf(EventPlayer()), 10, Relative.ToWorld, ContraryMotion.Cancel);
            """);
        // Units: Seconds minus Seconds are Seconds; times a number, none (the number may be a speed).
        Warns("Teleport(EventPlayer(), Vector(TotalTimeElapsed() - MatchTime(), 0, 0));\nDamage(PlayersWithinRadius(EventPlayer(), TotalTimeElapsed() - MatchTime()), null, 1);",
            "Radius takes Meters, and this is Seconds");
        Fine("Damage(PlayersWithinRadius(EventPlayer(), TotalTimeElapsed() * 2), null, 1);\nWait(DistanceBetween(EventPlayer(), Vector(0, 0, 0)) / 5);\nWait(TotalTimeElapsed() + 1);");
        Fine("Damage(PlayersWithinRadius(EventPlayer(), TotalTimeElapsed() + 1), null, 1);\nTeleport(EventPlayer(), FacingDirectionOf(EventPlayer()) * Vector(1, 0, 1));");
        // Times a value of any type, which may be a vector: none either.
        Fine("Teleport(EventPlayer(), FacingDirectionOf(EventPlayer()) * thing);", "globalvar Any thing;");
        Warns("Wait(-DistanceBetween(EventPlayer(), Vector(0, 0, 0)));", "this is Meters");
    }

    [TestMethod("Kinds: two different units added, taken away or compared warn")]
    public void Mixing()
    {
        Warns("SmallMessage(EventPlayer(), TotalTimeElapsed() + DistanceBetween(EventPlayer(), Vector(0, 0, 0)));",
            "This adds Meters to Seconds, which don't mix: write <Number> before one to use it as it is");
        Warns("SmallMessage(EventPlayer(), TotalTimeElapsed() - DistanceBetween(EventPlayer(), Vector(0, 0, 0)));", "This takes Meters from Seconds, which don't mix");
        Warns("if (TotalTimeElapsed() > HorizontalFacingAngleOf(EventPlayer())) { }", "This compares Seconds with Degrees, which don't mix");
        Warns("SmallMessage(EventPlayer(), HorizontalFacingAngleOf(EventPlayer()) + ArccosineInRadians(0.5));",
            "This adds Radians to Degrees, which don't mix: radians * 57.2958 are degrees, or write <Number> before one to use it as it is");
        Warns("Seconds left = 5;\nleft += DistanceBetween(EventPlayer(), Vector(0, 0, 0));", "This adds Meters to Seconds");
        // A unit and a plain number, or the same units, mix.
        Fine("""
            SmallMessage(EventPlayer(), TotalTimeElapsed() + 5);
            if (TotalTimeElapsed() > 10) { }
            if (DistanceBetween(EventPlayer(), Vector(0, 0, 0)) < EventPlayer().DistanceTo(Vector(1, 0, 0))) { }
            SmallMessage(EventPlayer(), TotalTimeElapsed() * DistanceBetween(EventPlayer(), Vector(0, 0, 0)));
            """);
    }

    [TestMethod("Kinds: += and -= that would make the variable another kind warn")]
    public void Modify()
    {
        Warns("Position spot = PositionOf(EventPlayer());\nspot -= PositionOf(HostPlayer());",
            "spot holds a Position, and this makes it a Direction: declare spot as Vector to hold either");
        Warns("Direction way = FacingDirectionOf(EventPlayer());\nway += PositionOf(EventPlayer());", "way holds a Direction, and this makes it a Position");
        // A value of an array: the array is what to declare otherwise.
        Warns("Position[] stops = [PositionOf(EventPlayer())];\nstops[0] -= PositionOf(HostPlayer());",
            "stops[…] holds a Position, and this makes it a Direction: declare stops as Vector[] to hold either");
        Fine("""
            Position spot = PositionOf(EventPlayer());
            spot += FacingDirectionOf(EventPlayer());
            spot -= Up() * 2;
            spot *= 2;
            Direction way = FacingDirectionOf(EventPlayer());
            way *= 3;
            way += Up();
            Seconds left = 5;
            left -= 0.5;
            left -= TotalTimeElapsed();
            """);
    }

    [TestMethod("Kinds: either of two values, as cond ? a : b, a switch or an array, is their kind when they agree")]
    public void Either()
    {
        // A Position or a Direction is a Vector: it goes anywhere.
        Fine("""
            Teleport(EventPlayer(), true ? PositionOf(EventPlayer()) : FacingDirectionOf(EventPlayer()));
            ApplyImpulse(EventPlayer(), true ? PositionOf(EventPlayer()) : FacingDirectionOf(EventPlayer()), 10, Relative.ToWorld, ContraryMotion.Cancel);
            define mixed = [PositionOf(EventPlayer()), FacingDirectionOf(EventPlayer())];
            ApplyImpulse(EventPlayer(), mixed[0], 10, Relative.ToWorld, ContraryMotion.Cancel);
            define plain = [PositionOf(EventPlayer()), Vector(0, 0, 0)];
            ApplyImpulse(EventPlayer(), plain[0], 10, Relative.ToWorld, ContraryMotion.Cancel);
            SmallMessage(EventPlayer(), (true ? PositionOf(EventPlayer()) : Vector(1, 2, 3)).X);
            define either = true ? [PositionOf(EventPlayer())] : [FacingDirectionOf(EventPlayer())];
            ApplyImpulse(EventPlayer(), either[0], 10, Relative.ToWorld, ContraryMotion.Cancel);
            Teleport(EventPlayer(), either[0] + Up());
            Teleport(EventPlayer(), (true ? PositionOf(EventPlayer()) : FacingDirectionOf(EventPlayer())) + Up());
            Teleport(EventPlayer(), (RandomInteger(0, 1) switch { 0 => PositionOf(EventPlayer()), _ => FacingDirectionOf(EventPlayer()) }) + Up());
            """);
        Warns("ApplyImpulse(EventPlayer(), true ? PositionOf(EventPlayer()) : EyePosition(EventPlayer()), 10, Relative.ToWorld, ContraryMotion.Cancel);", "this is a Position");
        Warns("define places = [PositionOf(EventPlayer()), EyePosition(EventPlayer())];\nApplyImpulse(EventPlayer(), places[1], 10, Relative.ToWorld, ContraryMotion.Cancel);", "this is a Position");
        Warns("""
            ApplyImpulse(EventPlayer(), RandomInteger(0, 1) switch { 0 => PositionOf(EventPlayer()), _ => EyePosition(EventPlayer()) },
                10, Relative.ToWorld, ContraryMotion.Cancel);
            """, "this is a Position");
        Fine("""
            ApplyImpulse(EventPlayer(), RandomInteger(0, 1) switch { 0 => PositionOf(EventPlayer()), _ => FacingDirectionOf(EventPlayer()) },
                10, Relative.ToWorld, ContraryMotion.Cancel);
            """);
    }

    [TestMethod("Kinds: either of two kinds is their Vector or Number, and messages name it so")]
    public void EitherByName()
    {
        void Named(string value, string name) => Compile("rule: \"Kinds\" Event.OngoingPlayer\n{\n    Kill(" + value + ", null);\n}")
            .AssertSearchError($"Cannot convert type '{name}' to 'Player | Player[]'");
        Named("true ? PositionOf(EventPlayer()) : FacingDirectionOf(EventPlayer())", "Vector");
        Named("RandomInteger(0, 1) switch { 0 => PositionOf(EventPlayer()), _ => FacingDirectionOf(EventPlayer()) }", "Vector");
        Named("true ? [PositionOf(EventPlayer())] : [FacingDirectionOf(EventPlayer())]", "Vector[]");
        Named("true ? TotalTimeElapsed() : DistanceBetween(EventPlayer(), Vector(0, 0, 0))", "Number");
        Named("true ? PositionOf(EventPlayer()) : EyePosition(EventPlayer())", "Position");
    }

    [TestMethod("Kinds: of two overloads otherwise alike, the one taking the value's kind is called")]
    public void Overloads()
    {
        var result = Compile("""
            void Go(Position place) 'Go to a place' { Teleport(EventPlayer(), place); }
            void Go(Direction way) 'Go a way' { ApplyImpulse(EventPlayer(), way, 10, Relative.ToWorld, ContraryMotion.Cancel); }
            rule: "Kinds" Event.OngoingPlayer
            {
                Go(FacingDirectionOf(EventPlayer()));
            }
            """).AssertOk().AssertNoWarnings();
        // Both are written out as subroutines; the rule gives its value to the Direction one's way.
        result.AssertText("Global.way = Facing Direction Of(Event Player);").AssertNoText("Global.place = ");
    }

    [TestMethod("Kinds: a lambda's parameter can be written plain or as its kind")]
    public void Lambdas()
    {
        Fine("""
            define places = [PositionOf(EventPlayer()), EyePosition(EventPlayer())];
            define heights = places.Map((Vector place) => place.Y);
            define same = places.Map((Position place) => place.Y);
            define groups = [[PositionOf(EventPlayer())]];
            define counts = groups.Map((Vector[] group) => CountOf(group));
            """);
        Warns("define places = [PositionOf(EventPlayer()), EyePosition(EventPlayer())];\ndefine heights = places.Map((Direction way) => way.Y);",
            "way holds a Direction, and this is a Position");
    }

    [TestMethod("Kinds: a project's own names win: a global Seconds, a player variable Position, an enum Direction")]
    public void OwnNames()
    {
        var result = Compile("""
            globalvar Number Seconds = 5;
            playervar Vector Position;
            enum Direction { North, South }
            struct Meters { public Number Value; }
            rule: "Kinds" Event.OngoingPlayer
            {
                Seconds = Seconds + 1;
                Position = PositionOf(EventPlayer());
                SmallMessage(EventPlayer(), Position.X);
                Direction where = Direction.South;
                Meters far = { Value: 5 };
                Wait(far.Value);
                Degrees turn = HorizontalFacingAngleOf(EventPlayer());
                Teleport(EventPlayer(), Position);
            }
            """).AssertOk().AssertNoWarnings();
        result.AssertText("Small Message(Event Player, X Component Of(Event Player.Position));");
        result.AssertText("Event Player.where = 1;");
    }

    [TestMethod("Kinds: a unit can be a lobby setting or packed, as a Number can")]
    public void SettingsAndPacked()
    {
        Compile("""
            @Setting("Game", min: 1, max: 60) globalvar Seconds roundTime = 30;
            @Packed(0, 60) globalvar Seconds left = 10;
            @Packed(0, 100) globalvar Meters reach = 5;
            rule: "Kinds" Event.OngoingPlayer
            {
                Wait(roundTime);
                left = 20;
                Damage(PlayersWithinRadius(EventPlayer(), reach), null, 1);
            }
            """).AssertOk().AssertNoWarnings()
            .AssertText("Workshop Setting Integer(Custom String(\"Game\"), Custom String(\"Round Time\"), 30, 1, 60, 0)");
        Compile("@Packed(0, 60) globalvar Seconds late = 100;\nrule: \"Kinds\" { late = 5; }")
            .AssertSearchError("late holds whole numbers from 0 to 60 (@Packed): 100 doesn't fit");
    }

    [TestMethod("Kinds: a generic class's value of another kind warns, as Box<Direction> where a Box<Position> goes")]
    public void GenericKinds()
    {
        var result = Compile("""
            class Box<T>
            {
                public T Value;
            }
            struct Pair<T>
            {
                public T Value;
            }
            rule: "Kinds" Event.OngoingPlayer
            {
                Box<Position> box = new Box<Direction>();
                Pair<Direction> ways = { Value: FacingDirectionOf(EventPlayer()) };
                Pair<Position> places = ways;
            }
            """).AssertOk();
        AssertWarning(result, "box holds a Box<Position>, and this is a Box<Direction>: give it values of the kinds it holds");
        AssertWarning(result, "places holds a Pair<Position>, and this is a Pair<Direction>: give it values of the kinds it holds");
        Assert.AreEqual(2, Warnings(result).Length, string.Join(" | ", Warnings(result)));
    }

    [TestMethod("Kinds: List<Position> and List<Vector> share one copy of a generic class's code")]
    public void GenericsShareCode()
    {
        string Program(string first, string second) => $$"""
            class Box<T>
            {
                public T Value;
                public virtual T Get() { return Value; }
            }
            rule: "Kinds" Event.OngoingPlayer
            {
                Box<{{first}}> one = new Box<{{first}}>();
                Box<{{second}}> two = new Box<{{second}}>();
                Teleport(EventPlayer(), one.Get() + two.Get());
            }
            """;
        var plain = Compile(Program("Vector", "Vector")).AssertOk();
        var kinds = Compile(Program("Position", "Vector")).AssertOk();
        Assert.AreEqual(plain.Code, kinds.Code);

        // A subroutine of a generic class is made for each type it is given: a kind makes no new one.
        string Subroutine(string first, string second) => $$"""
            class Box<T>
            {
                public T Value;
                public T Get() 'Get value' { return Value; }
            }
            rule: "Kinds" Event.OngoingPlayer
            {
                Box<{{first}}> one = new Box<{{first}}>();
                Box<{{second}}> two = new Box<{{second}}>();
                Teleport(EventPlayer(), one.Get() + two.Get());
            }
            """;
        var plainSubroutine = Compile(Subroutine("Vector", "Vector")).AssertOk().AssertNoWarnings();
        var kindsSubroutine = Compile(Subroutine("Position", "Vector")).AssertOk().AssertNoWarnings();
        Assert.AreEqual(plainSubroutine.Code, kindsSubroutine.Code);
        Assert.AreEqual(1, kindsSubroutine.Rules.Count(rule => rule.Name == "Get value"), kindsSubroutine.Code);
    }

    [TestMethod("Kinds: a pipe of types takes a value one of its parts takes as it is")]
    public void Pipes()
    {
        const string declarations = """
            void Go(Position | Direction place) { }
            void Visit(Player | Position target) { }
            void Look(Player | Vector at) { }
            """;
        Fine("""
            Go(PositionOf(EventPlayer()));
            Go(FacingDirectionOf(EventPlayer()));
            Go(Vector(0, 0, 0));
            Visit(EventPlayer());
            Visit(PositionOf(EventPlayer()));
            Look(FacingDirectionOf(EventPlayer()));
            """, declarations);
        Warns("Visit(FacingDirectionOf(EventPlayer()));",
            "Visit's target takes a Position, and this is a Direction: the place a distance that way is place + direction * distance, or write <Vector> before it to give it as it is",
            declarations);
    }

    [TestMethod("Kinds: -direction is a Direction, no longer a Number (upstream: -FacingDirectionOf(player) couldn't be given as a vector)")]
    public void NegatedVector()
    {
        Compile("""
            rule: "Kinds" Event.OngoingPlayer
            {
                ApplyImpulse(EventPlayer(), -FacingDirectionOf(EventPlayer()), 10, Relative.ToWorld, ContraryMotion.Cancel);
                Vector back = -Forward();
                Vector away = -Vector(0, 0, 1);
            }
            """).AssertOk().AssertNoWarnings()
            .AssertText("Apply Impulse(Event Player, Facing Direction Of(Event Player) * -1, 10, To World, Cancel Contrary Motion);");
    }

    [TestMethod("Kinds: a member read through a variable named like a type with no static members (upstream: a crash)")]
    public void VariableNamedLikeAType()
    {
        Compile("""
            class Thing
            {
                public Vector Number = Vector(1, 2, 3);
                public Number Height() { return Number.Y; }
            }
            playervar Vector Position;
            rule: "Kinds" Event.OngoingPlayer
            {
                Thing thing = new Thing();
                SmallMessage(EventPlayer(), thing.Height());
                SmallMessage(EventPlayer(), Position.Z);
            }
            """).AssertOk().AssertNoWarnings()
            .AssertText("Small Message(Event Player, Z Component Of(Event Player.Position));");
    }
}
