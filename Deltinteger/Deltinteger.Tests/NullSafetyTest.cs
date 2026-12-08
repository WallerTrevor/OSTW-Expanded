namespace Deltinteger.Tests;

/// <summary>
/// Null safety (Parse/NullSafety.cs): a value declared with '?' (<c>Player? target</c>) must be checked before it is used
/// as if it couldn't be null. Each such use is a warning; checks, early exits and the like make it fine; code without '?'
/// warns as it always did.
/// </summary>
[TestClass]
public class NullSafetyTest
{
    const string Declarations = """
        playervar Number score;
        playervar Player? target;
        globalvar Player? boss;
        globalvar Boolean flag;

        Player? Find(): boss;
        void Hit(Player who) { Damage(who, null, 10); }
        void Maybe(Player? who) { }

        """;

    [TestMethod("Null safety: each use of a value that may be null warns")]
    public void Warnings()
    {
        Compile(Declarations + """
        class Zombie { public Number Health; }
        globalvar Zombie? zombie;

        Player GiveBack() { return boss; }
        globalvar Player plainGlobal;
        globalvar Player? rival;

        rule: "Warns" Event.OngoingPlayer
        {
            target.score += 1;
            Teleport(target, Vector(0, 0, 0));
            Hit(target);
            Player plain = target;
            Find().score = 2;
            zombie.Health -= 1;
            plainGlobal = target;
            rival = ClosestPlayerTo(EventPlayer());
            rival.score = 3;
        }
        """).AssertOk()
            .AssertSearchError("target may be null here: check it first, as in if (target != null), or give a value for null, as in target ?? …")
            .AssertSearchError("target may be null here, and Teleport's Player can't be")
            .AssertSearchError("target may be null here, and Hit's who can't be")
            .AssertSearchError("target may be null here, and plain can't hold null: check it first, as in if (target != null), or give a value for null, as in target ?? …, or declare plain as Player?")
            .AssertSearchError("Find() may be null here: keep it in a variable declared with ? and check that")
            .AssertSearchError("target may be null here, and plainGlobal can't hold null")
            // Assigned a value that may be null: it needs a check again.
            .AssertSearchError("rival may be null here: check it first, as in if (rival != null)")
            .AssertSearchError("zombie may be null here")
            .AssertSearchError("boss may be null here, and this gives back a Player that can't be");
    }

    [TestMethod("Null safety: checks, early exits, conditions and fallbacks make it fine")]
    public void Checked()
    {
        Compile(Declarations + """
        class Zombie
        {
            public Player? Target;
            public void Chase() { if (Target != null) Teleport(EventPlayer(), PositionOf(Target)); }
        }
        globalvar Zombie zombie;

        rule: "Fine" Event.OngoingPlayer
        {
            if (target != null)
                target.score += 1;
            if (EntityExists(target))
                Teleport(target, Vector(0, 0, 0));
            if (!(target == null))
                target.score += 1;
            if (target == null)
                SmallMessage(EventPlayer(), "nothing");
            else
                target.score += 2;
            Maybe(target);
            define ok = boss != null && boss.score > 0;
            define none = boss == null || boss.score > 0;
            define value = boss != null ? boss.score : 0;
            Teleport(boss ?? HostPlayer(), Vector(0, 0, 0));
            boss!.score = 1;
            Player? copy = target;
            if (zombie.Target != null)
                zombie.Target.score = 1;
            if (target == null) return;
            Hit(target);
            target = EventPlayer();
            target.score = 4;
        }

        rule: "Abort" Event.OngoingPlayer
        {
            if (boss == null)
                Abort();
            boss.score = 1;
        }

        rule: "Condition" Event.OngoingPlayer if (boss != null)
        {
            boss.score = 5;
        }

        rule: "Ternary still parses"
        {
            define plainTernary = flag ? 1 : 2;
        }
        """).AssertOk().AssertNoWarnings();
    }

    [TestMethod("Null safety: an assignment in a branch undoes a check after it")]
    public void Branches()
    {
        Compile(Declarations + """
        rule: "Branch" Event.OngoingPlayer
        {
            if (target != null)
            {
                if (score > 1)
                    target = null;
                target.score = 1;
            }
        }
        """).AssertOk().AssertSearchError("target may be null here");

        Compile(Declarations + """
        rule: "Loop" Event.OngoingPlayer
        {
            if (target == null) return;
            while (score < 10)
            {
                score += 1;
                target = ClosestPlayerTo(EventPlayer());
            }
            target.score = 1;
        }
        """).AssertOk().AssertSearchError("target may be null here");
    }

    [TestMethod("Null safety: code without ? warns as it always did")]
    public void Legacy()
    {
        Compile("""
        playervar Number score;
        class Zombie { public Number Health; }
        globalvar Zombie zombie;

        rule: "Legacy" Event.OngoingPlayer
        {
            Player p = ClosestPlayerTo(EventPlayer());
            p.score = 1;
            p = null;
            Teleport(p, Vector(0, 0, 0));
            zombie = null;
            zombie.Health = 1;
        }
        """).AssertOk().AssertNoWarnings();
    }

    [TestMethod("Null safety: ?? is If-Then-Else, ! is nothing in the workshop")]
    public void Output()
    {
        Compile("""
        globalvar Player? boss;
        globalvar Player chosen;
        globalvar Player forced;

        rule: "Use"
        {
            chosen = boss ?? HostPlayer();
            forced = boss!;
        }
        """).AssertOk().AssertNoWarnings()
            .AssertText("Global.chosen = Global.boss != Null ? Global.boss : Host Player;")
            .AssertText("Global.forced = Global.boss;")
            .Emulate(null, TestUtils.HostName, "b").Tick()
            .AssertVariable("chosen", new Deltin.Deltinteger.Emulator.EmulateValue.Player(TestUtils.HostName));
    }

    [TestMethod("Null safety: only players, classes and interfaces can be marked ?")]
    public void Mistakes()
    {
        Compile("""
        globalvar Number? count;
        Vector? Where(): Vector(0, 0, 0);
        """)
            .AssertSearchError("Only a Player, a class or an interface can be marked ? (may be null): a Number can't be checked")
            .AssertSearchError("Only a Player, a class or an interface can be marked ? (may be null): a Vector can't be checked");
    }
}
