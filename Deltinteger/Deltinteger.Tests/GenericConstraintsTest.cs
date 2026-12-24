using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Constraints on type parameters (Parse/GenericConstraints.cs): <c>class Pool&lt;T&gt; where T : Damageable</c>, and
/// after a method's parameters. A T value has the constraint's methods (a class's variables too), a type given for T
/// must implement it, and a call compiles to the method of the class T is where it is used: in a Pool&lt;Zombie&gt;,
/// Zombie's own, as written by hand. Only T as the interface itself gets the interface's switch.
/// </summary>
[TestClass]
public class GenericConstraintsTest
{
    static int Count(string code, string text) => Regex.Matches(code, Regex.Escape(text)).Count;

    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    const string Outputs = """
    globalvar Number outA;
    globalvar Number outB;
    globalvar Number outC;
    globalvar Number outD;

    """;

    const string Damageable = """
    interface Damageable
    {
        void TakeDamage(Number amount);
    }
    class Zombie : Damageable
    {
        public Number Health = 100;
        public void TakeDamage(Number amount) { Health -= amount; }
    }
    class Turret : Damageable
    {
        public Number Armor = 50;
        public void TakeDamage(Number amount) { Armor -= amount * 2; }
    }
    class Pool<T> where T : Damageable
    {
        public T[] Items = [];
        public void HitAll(Number amount)
        {
            foreach (T item in Items)
                item.TakeDamage(amount);
        }
    }

    """;

    [TestMethod("Constraints: a T value calls the interface's method; in a Pool<Zombie> it is Zombie's, with no switch, as written by hand")]
    public void Calls()
    {
        var result = Compile(Outputs + Damageable + """
        void HitEach<T>(T[] targets, Number amount) where T : Damageable
        {
            foreach (T target in targets)
                target.TakeDamage(amount);
        }
        globalvar Pool<Zombie> pool;
        globalvar Zombie first;
        globalvar Zombie second;
        rule: "Calls"
        {
            first = new Zombie();
            second = new Zombie();
            pool = new Pool<Zombie>();
            pool.Items = [first, second];
            pool.HitAll(5);
            HitEach([first], 10);
            HitEach<Zombie>([second], 20);
            outA = first.Health;
            outB = second.Health;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 85)
            .AssertVariable("outB", 75);
        // Zombie's method, as zombie.TakeDamage(5) would be: no switch on the object's class.
        result.AssertNoText("Skip(");
    }

    [TestMethod("Constraints: T as the interface itself runs each object's own class's method (the interface's switch)")]
    public void TheInterfaceItself()
    {
        var result = Compile(Outputs + Damageable + """
        globalvar Pool<Damageable> mixed;
        globalvar Pool<Zombie> zombies;
        globalvar Zombie zombie;
        globalvar Turret turret;
        rule: "Mixed"
        {
            zombie = new Zombie();
            turret = new Turret();
            mixed = new Pool<Damageable>();
            mixed.Items = [zombie, turret];
            mixed.HitAll(5);
            zombies = new Pool<Zombie>();
            zombies.Items = [zombie];
            zombies.HitAll(1);
            outA = zombie.Health;
            outB = turret.Armor;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 94)
            .AssertVariable("outB", 40);
        // One switch: the Pool<Damageable>'s. The Pool<Zombie>'s call is Zombie's method.
        Assert.AreEqual(1, Count(result.Code, "Skip(Array("), result.Code);
    }

    [TestMethod("Constraints: a class constraint gives its variables (settable) and methods; a virtual one reaches the override")]
    public void ClassConstraint()
    {
        var result = Compile(Outputs + """
        class Enemy
        {
            public Number Health = 100;
            public virtual void Hurt(Number amount) { Health -= amount; }
        }
        class Zombie : Enemy { }
        class Runner : Zombie
        {
            public override void Hurt(Number amount) { Health -= amount * 2; }
        }
        class Horde<T> where T : Enemy
        {
            public T[] Members = [];
            public void Weaken()
            {
                foreach (T member in Members)
                {
                    member.Health -= 1;
                    member.Hurt(3);
                }
            }
        }
        Number HealthOf<T>(T target) where T : Enemy: target.Health;
        // Band's T is given to Horde's: Horde's member.Health is reached through both.
        class Band<T> where T : Enemy
        {
            public Horde<T> Inner;
            public void Weaken() { Inner.Weaken(); }
        }
        globalvar Horde<Zombie> horde;
        globalvar Band<Runner> band;
        globalvar Zombie walker;
        globalvar Runner runner;
        rule: "Horde"
        {
            walker = new Zombie();
            runner = new Runner();
            horde = new Horde<Zombie>();
            horde.Members = [walker, runner];
            horde.Weaken();
            outA = walker.Health;
            outB = runner.Health;
            outC = HealthOf(runner);
            band = new Band<Runner>();
            band.Inner = new Horde<Runner>();
            band.Inner.Members = [runner];
            band.Weaken();
            outD = runner.Health;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 96)
            .AssertVariable("outB", 93)
            .AssertVariable("outC", 93)
            .AssertVariable("outD", 86);
    }

    [TestMethod("Constraints: a T value is a Damageable: assigned to one, given to a Damageable parameter, returned as one")]
    public void AsTheConstraint()
    {
        var result = Compile(Outputs + Damageable + """
        class Squad<T> where T : Damageable
        {
            public T[] Members = [];
            public Damageable Leader(): Members[0];
            public void StrikeLeader() { Strike(Members[0]); }
        }
        void Strike(Damageable target) { target.TakeDamage(7); }
        globalvar Squad<Zombie> squad;
        globalvar Zombie zombie;
        globalvar Damageable chosen;
        rule: "Squad"
        {
            zombie = new Zombie();
            squad = new Squad<Zombie>();
            squad.Members = [zombie];
            squad.StrikeLeader();
            chosen = squad.Leader();
            chosen.TakeDamage(1);
            outA = zombie.Health;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick().AssertVariable("outA", 92);
    }

    [TestMethod("Constraints: on structs, records and macros, through another type parameter, and before the type is declared")]
    public void Elsewhere()
    {
        var result = Compile(Outputs + Damageable + """
        struct Slot<T> where T : Damageable
        {
            public T Item;
            public void Hit() { Item.TakeDamage(3); }
        }
        record Pair<T>(T Left, T Right) where T : Damageable
        {
            public void HitBoth() { Left.TakeDamage(1); Right.TakeDamage(2); }
        }
        // Outer's T is given to Pool's: it needs the same constraint, and has it.
        class Outer<T> where T : Damageable
        {
            public Pool<T> Inner;
            public void HitInner() { Inner.HitAll(4); }
        }
        // Later is declared after its use here: its where clause is read before the type given for T is checked.
        class Holder
        {
            public Later<Zombie> Kept;
        }
        class Later<T> where T : Damageable { }
        // Zombie implements Damageable: TakeDamage is one method here, Zombie's.
        class Kennel<T> where T : Zombie, Damageable
        {
            public T Pet;
            public void Hit() { Pet.TakeDamage(10); }
        }
        // Both include Damageable: its TakeDamage is one method here.
        interface Boss : Damageable { }
        interface Minion : Damageable { }
        class Brute : Boss, Minion
        {
            public Number Health = 100;
            public void TakeDamage(Number amount) { Health -= amount; }
        }
        class Squad<T> where T : Boss, Minion
        {
            public T Leader;
            public void Hit() { Leader.TakeDamage(20); }
        }
        globalvar Kennel<Zombie> kennel;
        globalvar Squad<Brute> squad;
        globalvar Brute brute;
        globalvar Slot<Zombie> slot;
        globalvar Pair<Turret> pair;
        globalvar Outer<Zombie> outer;
        globalvar Zombie zombie;
        globalvar Turret leftTurret;
        globalvar Turret rightTurret;
        rule: "Elsewhere"
        {
            zombie = new Zombie();
            leftTurret = new Turret();
            rightTurret = new Turret();
            slot = {Item: zombie};
            slot.Hit();
            pair = new Pair<Turret>(leftTurret, rightTurret);
            pair.HitBoth();
            outer = new Outer<Zombie>();
            outer.Inner = new Pool<Zombie>();
            outer.Inner.Items = [zombie];
            outer.HitInner();
            kennel = new Kennel<Zombie>();
            kennel.Pet = zombie;
            kennel.Hit();
            brute = new Brute();
            squad = new Squad<Brute>();
            squad.Leader = brute;
            squad.Hit();
            outA = zombie.Health;
            outB = leftTurret.Armor;
            outC = rightTurret.Armor;
            outD = brute.Health;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
            .AssertVariable("outA", 83)
            .AssertVariable("outB", 48)
            .AssertVariable("outC", 46)
            .AssertVariable("outD", 80);
    }

    [TestMethod("Constraints: what a where clause can name, and a type given for T that doesn't fit, each with its message")]
    public void Mistakes()
    {
        var messages = Messages(Compile(Outputs + """
        interface Damageable
        {
            void TakeDamage(Number amount);
        }
        interface Healable
        {
            void Heal(Number amount);
        }
        class Enemy
        {
            public Number Health = 100;
        }
        class Zombie : Enemy, Damageable
        {
            public void TakeDamage(Number amount) { Health -= amount; }
        }
        class Turret : Damageable
        {
            public void TakeDamage(Number amount) { }
        }
        class Pool<T> where T : Damageable { }
        class Healers<T> where T : Damageable, Healable { }
        class Horde<T> where T : Enemy { }
        void HitEach<T>(T[] targets) where T : Damageable { }
        class Wrong<T> where Other : Damageable { }
        class Plain where T : Damageable { }
        class Twice<T> where T : Damageable where T : Healable { }
        class NotAType<T> where T : Number { }
        class TwoClasses<T> where T : Enemy, Turret { }
        class Same<T> where T : Damageable, Damageable { }
        class Outer<T> { public Pool<T> Inner; }
        class NumberPool : Pool<Number> { }
        // Before Later's where clause is read: still checked.
        class Early { public Later<Number> Kept; }
        class Later<T> where T : Damageable { }
        class Unconstrained<T>
        {
            public T Item;
            public T[] Items;
            public T[] All(): Items;
            public void Use() { Item.TakeDamage(1); All()[0].TakeDamage(2); }
        }
        globalvar Pool<Number> numbers;
        globalvar Healers<Zombie> healers;
        globalvar Horde<Turret> turrets;
        globalvar Number[] values;
        rule: "Mistakes"
        {
            numbers = new Pool<Number>();
            HitEach(values);
            HitEach<Number>(values);
        }
        """));
        string[] expected =
        [
            "Wrong has no type parameter called Other: it has T",
            "Plain has no type parameters, so it can't have a where clause",
            "T already has a where clause: put all of its types in one, as in where T : Damageable, Healable",
            "Number can't be a constraint: a constraint is an interface or a class",
            "T can have one class as a constraint, and it has Enemy: a value can't be of two classes",
            "T already has Damageable as a constraint",
            "Number can't be Pool's T: T must implement Damageable (where T : Damageable)",
            "Zombie can't be Healers' T: T must implement Healable (where T : Damageable, Healable)",
            "Turret can't be Horde's T: T must be Enemy or a class that extends it (where T : Enemy)",
            "T can't be Pool's T: T must implement Damageable, so Outer's T needs the same constraint (where T : Damageable)",
            "Number can't be HitEach's T: T must implement Damageable (where T : Damageable)",
            "Number can't be Later's T: T must implement Damageable (where T : Damageable)",
            "The variable TakeDamage does not exist in the player variables (T has no methods: a type parameter gets them from a constraint, as in where T : Damageable).",
        ];
        foreach (var message in expected)
            CollectionAssert.Contains(messages, message, string.Join("\n", messages));
        // Pool<Number> as a variable's type, in new and as what a class extends; HitEach inferred and given.
        Assert.AreEqual(3, messages.Count(message => message == "Number can't be Pool's T: T must implement Damageable (where T : Damageable)"), string.Join("\n", messages));
        Assert.AreEqual(2, messages.Count(message => message == "Number can't be HitEach's T: T must implement Damageable (where T : Damageable)"), string.Join("\n", messages));
        // A T value, and one from an array a method gives, each say how T gets methods.
        Assert.AreEqual(2, messages.Count(message => message.EndsWith("(T has no methods: a type parameter gets them from a constraint, as in where T : Damageable).")), string.Join("\n", messages));
    }

    [TestMethod("Constraints: 'where' is still a name for variables, parameters and methods")]
    public void WhereIsAName()
    {
        Compile(Outputs + """
        globalvar Number where;
        Number Twice(Number where): where * 2;
        Number where2(Number value): value + 1;
        struct Box
        {
            public Number where;
        }
        globalvar Box box;
        rule: "Names"
        {
            where = Twice(3);
            box = {where: where2(4)};
            outA = box.where;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
            .AssertVariable("where", 6)
            .AssertVariable("outA", 5);
    }

    [TestMethod("Constraints: hovers say the constraint, 'where' is a keyword, and the types in a where clause are uses")]
    public void Editor()
    {
        string code = Damageable + """
        void HitEach<T>(T[] targets) where T : Damageable
        {
            foreach (T target in targets)
                target.TakeDamage(1);
        }
        globalvar Zombie[] zombies;
        rule: "Use"
        {
            HitEach(zombies);
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        int Line(string text) => Array.FindIndex(lines, line => line.Contains(text));
        string HoverAt(int line, int character) =>
            file.GetHoverRanges().Last(range => range.Range.IsInside(new DocPos(line, character))).Content.ToString(false);

        // T where it is used says its constraint; the method's hover has its where clause (a call's has the types it
        // is called with instead: void HitEach(Zombie[] targets)).
        int body = Line("foreach (T target");
        StringAssert.Contains(HoverAt(body, lines[body].IndexOf("T target")), "T : Damageable");
        int declaration = Line("void HitEach<T>");
        StringAssert.Contains(HoverAt(declaration, lines[declaration].IndexOf("HitEach")), "void HitEach<T>(T[] targets) where T : Damageable");

        // 'where' is a keyword.
        Assert.IsTrue(file.GetSemanticTokens().Any(token => token.Range.Start.Line == declaration && token.Range.Start.Character == lines[declaration].IndexOf("where")
            && token.TokenType == "keyword"), "'where' is not a keyword");

        // The interface named in the where clause is a use of it (find uses, rename); T there is a use of T.
        var interfaceKey = file.Elements.KeyFromPosition(new DocPos(Line("interface Damageable"), lines[Line("interface Damageable")].IndexOf("Damageable"))).key;
        Assert.IsNotNull(interfaceKey);
        var interfaceUses = script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(interfaceKey).Select(link => (link.Location.range.Start.Line, link.Location.range.Start.Character)).ToArray();
        CollectionAssert.Contains(interfaceUses, (declaration, lines[declaration].IndexOf("Damageable")));
        var typeParameterKey = file.Elements.KeyFromPosition(new DocPos(declaration, lines[declaration].IndexOf("<T>") + 1)).key;
        Assert.IsNotNull(typeParameterKey);
        var typeParameterUses = script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(typeParameterKey).Select(link => (link.Location.range.Start.Line, link.Location.range.Start.Character)).ToArray();
        CollectionAssert.Contains(typeParameterUses, (declaration, lines[declaration].IndexOf("T :")));
    }
}
