using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;

namespace Deltinteger.Tests;

/// <summary>
/// Namespaces (Parse/Namespaces.cs): <c>namespace Shapes { ... }</c> or <c>namespace Shapes;</c> keeps names apart,
/// reached as <c>Shapes.Draw()</c> or, in a file with <c>using Shapes;</c>, as <c>Draw()</c>. The bundled library is in
/// the namespace Library: a project's own names come before it, and it can't see a project's.
/// </summary>
[TestClass]
public class NamespacesTest
{
    const string ImportLibrary = """import "!OSTW library/library.ostw";""" + "\n";

    static void AssertNoMessage(CompileResult result, string text) =>
        Assert.IsFalse(result.Diagnostics.Enumerate().Any(diagnostic => diagnostic.message.Contains(text)), $"Unexpected message with '{text}'");

    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    [TestMethod("Namespaces: a namespace's names are reached with its name before them")]
    public void QualifiedNames()
    {
        Compile("""
        globalvar Number log;
        globalvar Number area;
        globalvar Number hue;
        globalvar Number made;
        globalvar Shapes.Circle ring;

        namespace Shapes
        {
            struct Circle { public Number Radius; }
            class Box
            {
                public Circle Inner;
                public constructor(Number radius) { Inner = { Radius: radius }; }
            }
            Number Area(Circle circle): circle.Radius * circle.Radius * 3;
            globalvar Number count;
            enum Hue { Red, Blue }
        }

        rule: "Use"
        {
            ring = { Radius: 2 };
            area = Shapes.Area(ring);
            Shapes.count = 5;
            Shapes.count++;
            log = Shapes.count;
            hue = Shapes.Hue.Blue == Shapes.Hue.Red ? 1 : 2;
            Shapes.Circle inner = new Shapes.Box(4).Inner;
            made = inner.Radius;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
        .AssertVariable("area", 12)
        .AssertVariable("log", 6)
        .AssertVariable("hue", 2)
        .AssertVariable("made", 4);
    }

    [TestMethod("Namespaces: using brings a namespace's names into the file, and its name still works")]
    public void Using()
    {
        Compile("""
        using Shapes;

        globalvar Number area;
        globalvar Number again;
        globalvar Circle ring;

        namespace Shapes
        {
            struct Circle { public Number Radius; }
            Number Area(Circle circle): circle.Radius * circle.Radius * 3;
            globalvar Number count;
        }

        rule: "Use"
        {
            ring = { Radius: 1 };
            count = 4;
            area = Area(ring) + count;
            again = Shapes.Area(ring) + Shapes.count;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
        .AssertVariable("area", 7)
        .AssertVariable("again", 7);
    }

    [TestMethod("Namespaces: namespaces in namespaces, dotted names, and the namespaces around code see in")]
    public void Nested()
    {
        Compile("""
        using Shapes.Round;

        globalvar Number log;
        globalvar Number again;
        globalvar Number dotted;

        namespace Shapes
        {
            globalvar Number count;
            namespace Round
            {
                struct Dot { public Number Size; }
                // count is Shapes's: the namespace around this one.
                Number Size(Dot dot): dot.Size + count;
            }
        }
        namespace Shapes.Square
        {
            Number Side(): Round.Size({ Size: 1 }) * 10;
        }

        rule: "Use"
        {
            Shapes.count = 2;
            Dot dot = { Size: 3 };
            log = Size(dot);
            again = Shapes.Round.Size(dot);
            dotted = Shapes.Square.Side();
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
        .AssertVariable("log", 5)
        .AssertVariable("again", 5)
        .AssertVariable("dotted", 30);
    }

    [TestMethod("Namespaces: 'namespace Name;' puts the rest of the file in it")]
    [DeploymentItem(@"Assets/Namespaces/NamespacesImported.ostw")]
    public void FileScoped()
    {
        Compile("""
        import "NamespacesImported.ostw";
        using Imported;

        globalvar Number log;
        globalvar Number again;

        rule: "Use"
        {
            Wait(0.016);
            Point point = { X: 5 };
            log = Plus(point.X);
            again = Imported.total;
        }
        """).AssertOk().AssertNoWarnings().Emulate().RunFor(0.1)
        .AssertVariable("log", 105)
        .AssertVariable("again", 100);
    }

    [TestMethod("Namespaces: the same name in two namespaces and the top level is three things; the nearest is meant")]
    public void SameNames()
    {
        Compile("""
        globalvar Number top;
        globalvar Number first;
        globalvar Number second;
        globalvar Number inside;

        globalvar Number count;
        Number Value(): 1;
        struct Thing { public Number Top; }

        namespace Alpha
        {
            globalvar Number count;
            Number Value(): 2;
            struct Thing { public Number Alpha; }
            // Alpha's own count and Value.
            Number Inside(): Value() * 10 + count;
        }
        namespace Beta
        {
            globalvar Number count;
            Number Value(): 3;
            struct Thing { public Number Beta; }
        }

        rule: "Use"
        {
            count = 7;
            Alpha.count = 8;
            Beta.count = 9;
            Thing thing = { Top: 1 };
            Alpha.Thing alpha = { Alpha: 2 };
            Beta.Thing beta = { Beta: 3 };
            top = Value() + count + thing.Top;
            first = Alpha.Value() + Alpha.count + alpha.Alpha;
            second = Beta.Value() + Beta.count + beta.Beta;
            inside = Alpha.Inside();
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
        .AssertVariable("top", 9)
        .AssertVariable("first", 12)
        .AssertVariable("second", 15)
        .AssertVariable("inside", 28);
    }

    [TestMethod("Namespaces: a project's own Set, Clamp, Timer and pfHop win over the library's, which stay as Library's")]
    public void LibraryClashes()
    {
        var result = Compile(ImportLibrary + """
        globalvar Number clamped;
        globalvar Number libraryClamped;
        globalvar Number moved;
        globalvar Number size;
        globalvar Number count;
        globalvar Number left;
        globalvar Number hop;

        struct Set<single T> { public T[] Things; }
        struct Timer { public Number Left; }
        globalvar Number pfHop;
        Number Clamp(Number value, Number low, Number high): 99;

        globalvar Set<Number> mine;
        globalvar Library.Set<Number> theirs;
        globalvar Timer timer;

        rule: "Use"
        {
            clamped = Clamp(5, 0, 3);
            libraryClamped = Library.Clamp(5, 0, 3);
            // The library's code keeps its own Clamp.
            moved = MovedTowards(0, 10, 2);
            mine = { Things: [4, 5] };
            size = CountOf(mine.Things);
            theirs.Add(6);
            count = theirs.Count;
            timer = { Left: 3 };
            left = timer.Left;
            pfHop = 8;
            hop = pfHop;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick()
        .AssertVariable("clamped", 99)
        .AssertVariable("libraryClamped", 3)
        .AssertVariable("moved", 2)
        .AssertVariable("size", 2)
        .AssertVariable("count", 1)
        .AssertVariable("left", 3)
        .AssertVariable("hop", 8);
    }

    [TestMethod("Namespaces: the library's names are still there without Library., and its own Set by type arguments")]
    public void LibraryAsBefore()
    {
        Compile(ImportLibrary + """
        globalvar Number clamped;
        globalvar Number count;
        globalvar Number size;

        struct Set { public Number Size; }
        globalvar Set<Number> seen;
        globalvar Set mine;

        rule: "Use"
        {
            clamped = Clamp(5, 0, 3);
            seen.Add(1);
            seen.Add(2);
            count = seen.Count;
            mine = { Size: 4 };
            size = mine.Size;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
        .AssertVariable("clamped", 3)
        .AssertVariable("count", 2)
        .AssertVariable("size", 4);
    }

    [TestMethod("Namespaces: a variable at the top level hides a using's or the library's of the same name, without 'ambiguous'")]
    public void VariablesHidden()
    {
        Compile("""
        using Alpha;
        globalvar Number log;
        globalvar Number count;
        namespace Alpha { globalvar Number count; }
        rule: "Use"
        {
            count = 8;
            Alpha.count = 3;
            log = count;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
        .AssertVariable("log", 8);

        // Before a dot too, where two would be "ambiguous".
        Compile("""
        using Alpha;
        globalvar Number log;
        struct Spot { public Number X; }
        globalvar Spot here;
        namespace Alpha { globalvar Spot here; }
        rule: "Use"
        {
            here = { X: 4 };
            Alpha.here = { X: 9 };
            log = here.X;
        }
        """).AssertOk().AssertNoWarnings().EmulateTick()
        .AssertVariable("log", 4);

        // The library's pathfinding adds variables of its own: pfHop.
        Compile("""
        import "!OSTW library/pathfinding/pathfinding.ostw";
        globalvar Number log;
        globalvar Number pfHop;
        rule: "Use"
        {
            pfHop = 8;
            log = pfHop;
        }
        """).AssertOk();
    }

    [TestMethod("Namespaces: two usings with a name: the first one's is meant, with a warning on the later using")]
    public void UsingsSharingNames()
    {
        var result = Compile("""
        using Alpha;
        using Beta;
        using Alpha;

        globalvar Number log;
        globalvar Number other;

        namespace Alpha { Number Shared(): 1; struct Thing { public Number X; } Number OnlyAlpha(): 5; }
        namespace Beta { Number Shared(): 2; struct Thing { public Number Y; } Number Shared(Number value): value; }

        rule: "Use"
        {
            Thing thing = { X: 10 };
            log = Shared() + thing.X;
            other = Beta.Shared() + Shared(20);
        }
        """).AssertOk();
        result.AssertSearchError("Thing and Shared are in both Alpha and Beta: here they mean Alpha's (its using comes first). Write Beta.Thing for the other");
        Assert.AreEqual(1, Messages(result).Count(message => message.Contains("are in both")), string.Join(" | ", Messages(result)));
        result.EmulateTick()
        .AssertVariable("log", 11)
        .AssertVariable("other", 22);
    }

    [TestMethod("Namespaces: errors")]
    public void Errors()
    {
        void Error(string code, string message) => Compile(code).AssertSearchError(message);

        Error("using Nowhere;", "There's no namespace called Nowhere");
        Error("namespace Shapes { } using Shapes.Round;", "There's no namespace called Round in Shapes");
        Error("namespace Shapes { } globalvar Shapes.Circle ring;", "There's no type called Circle in Shapes");
        Error("globalvar Nowhere.Circle ring;", "There's no namespace called Nowhere");
        Error("namespace Shapes { globalvar Number count; } rule: \"R\" { define value = Shapes; }", "Shapes is a namespace: write Shapes. and then one of its names");
        Error("namespace Shapes { namespace Round { } } rule: \"R\" { define value = Shapes.Round; }", "Shapes.Round is a namespace: write Shapes.Round. and then one of its names");
        Error("namespace Shapes { globalvar Number count; } rule: \"R\" { define value = Shapes.Nope; }", "There's nothing called Nope in Shapes");
        Error("namespace Library { }", "Library is the bundled OSTW library's namespace: pick another name");
        Error("rule: \"R\" { define value = Library.Clamp(1, 2, 3); }", "There's no namespace called Library: the bundled library's names are there once it is imported");
        Error("using Library;", "There's no namespace called Library: the bundled library's names are there once it is imported");
        Compile(ImportLibrary + "using Library; rule: \"R\" { define value = Clamp(1, 2, 3); }").AssertOk();
        // After a namespace's name only its own namespaces: Library is not one of Shapes's.
        Error(ImportLibrary + "namespace Shapes { } rule: \"R\" { define value = Shapes.Library.Clamp(1, 2, 3); }", "There's nothing called Library in Shapes");
        Error("namespace Shapes { import \"Other.ostw\"; }", "Put imports at the top of the file, outside namespace blocks");
        Error("namespace Shapes { using Shapes; }", "Put using at the top of the file, outside namespace blocks");
        Error("globalvar Number count; namespace Shapes;", "Put 'namespace Name;' before the file's other code (only imports and usings can come first)");
        Error("namespace Shapes; namespace Round;", "A file can have only one 'namespace Name;'");
        Error("namespace Shapes { namespace Round; }", "'namespace Name;' is for a whole file: inside a namespace block, write namespace Name { ... }");
        // Without its using, a namespace's names are not there.
        Error("namespace Shapes { Number Area(): 1; } rule: \"R\" { define value = Area(); }", "The variable Area does not exist");
        // A using doesn't bring the namespaces in its namespace: Round is still Shapes.Round.
        Error("using Shapes; namespace Shapes { namespace Round { Number Size(): 1; } } rule: \"R\" { define value = Round.Size(); }", "No variable or type by the name of 'Round' exists");
        Compile("using Shapes; namespace Shapes { namespace Round { Number Size(): 1; } } rule: \"R\" { define value = Shapes.Round.Size(); }").AssertOk();
        // A listener's event, in a namespace the listener can't see without its name.
        Error("namespace Game { event Scored(); } on Scored { }", "No event named 'Scored' here: Game.Scored is in another namespace (put the listener in it, or add using Game;)");

        // Names in two namespaces don't conflict; in one they still do.
        Compile("void Same() { } namespace Alpha { void Same() { } } namespace Beta { void Same() { } }").AssertOk();
        Error("namespace Alpha { void Same() { } } namespace Alpha { void Same() { } }", "The current scope already contains a definition 'Same' with the same name and parameter types");
    }

    [TestMethod("Namespaces: a namespace named like a type, variable or function around it warns: its name before a dot reads that")]
    public void NamesThatHideANamespace()
    {
        Compile("""
        struct Shape { public Number Size; }
        namespace Shape { Number Area(): 1; }
        """).AssertOk().AssertSearchError("Shape is also the name of a type here, so Shape.Something reads that type: pick another name for the namespace");
        Compile("""
        Number Shape(): 1;
        namespace Shape { Number Area(): 1; }
        """).AssertOk().AssertSearchError("Shape is also the name of a function here, so Shape.Something reads that function: pick another name for the namespace");
        // The variable is the one meant: a namespace's name is read only when nothing else has it.
        var result = Compile("""
        globalvar Number log;
        globalvar Number Shape;
        namespace Shape { globalvar Number Size; }
        rule: "Use"
        {
            Shape = 3;
            log = Shape;
        }
        """).AssertOk();
        result.AssertSearchError("Shape is also the name of a variable here, so Shape.Something reads that variable: pick another name for the namespace");
        result.EmulateTick().AssertVariable("log", 3);
    }

    [TestMethod("Namespaces: events, sequences, machines, interfaces, records, properties and extension methods in a namespace")]
    public void Features()
    {
        Compile("""
        using Game;

        globalvar Number log;
        globalvar Number heard;
        globalvar Number area;
        globalvar Number kills;
        globalvar Number doubled;
        globalvar Number lives;
        globalvar Number picked;
        globalvar Number booted;

        on Scored { heard += points; }

        namespace Game
        {
            event Scored(Number points);
            on Scored { heard += points * 10; }

            globalvar sequence Boot() { booted = 1; }

            interface IShape { Number Area(); }
            class Square : IShape
            {
                Number Side;
                public constructor(Number side) { Side = side; }
                public Number Area() { return Side * Side; }
            }

            record Stats(Number Kills, Number Deaths);

            Number Doubled(this Number value): value * 2;

            globalvar Number lifeCount;
            Number Lives
            {
                get: lifeCount;
                set { lifeCount = value; }
            }

            enum Mode { Easy, Hard }
            Number Pick(Mode mode): mode switch { Mode.Easy => 1, Mode.Hard => 2 };
        }

        rule: "Use"
        {
            Scored(1);
            Game.Scored(2);
            Boot.Start();
            IShape shape = new Square(3);
            area = shape.Area();
            Stats stats = new Stats(4, 0);
            kills = stats.Kills;
            doubled = (5).Doubled();
            Game.Lives = 6;
            lives = Lives;
            picked = Pick(Game.Mode.Hard);
        }
        """).AssertOk().AssertNoWarnings().Emulate().RunFor(0.1)
        .AssertVariable("heard", 33)
        .AssertVariable("area", 9)
        .AssertVariable("kills", 4)
        .AssertVariable("doubled", 10)
        .AssertVariable("lives", 6)
        .AssertVariable("picked", 2)
        .AssertVariable("booted", 1);
    }

    [TestMethod("Namespaces: two namespaces' sequences, machines and events of the same name are each their own")]
    public void SameNamedFeatures()
    {
        string code = """
        globalvar Number first;
        globalvar Number second;
        globalvar Number firstState;
        globalvar Number secondState;
        // A machine's name can be a top-level variable's too: Alpha.Phase is Alpha's.
        globalvar Number Phase;

        namespace Alpha
        {
            globalvar sequence Boot() { first += 1; }
            globalvar machine Phase { state Only { firstState = 1; } }
            event Ping();
            on Ping { first += 10; }
        }
        namespace Beta
        {
            globalvar sequence Boot() { second += 2; }
            globalvar machine Phase { state Only { secondState = 2; } }
            event Ping();
            on Ping { second += 20; }
        }

        rule: "Use"
        {
            Alpha.Boot.Start();
            Beta.Boot.Start();
            Alpha.Phase.Start();
            Beta.Phase.Start();
            Alpha.Ping();
            Beta.Ping();
            Phase = 5;
        }
        """;
        Compile(code).AssertOk().AssertNoWarnings().Emulate().RunFor(0.1)
        .AssertVariable("first", 11)
        .AssertVariable("second", 22)
        .AssertVariable("firstState", 1)
        .AssertVariable("secondState", 2)
        .AssertVariable("Phase", 5);

        // Each is listed (the editor's lists come from these), not only the first of a name.
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        Assert.AreEqual(2, script.GetComponent<Deltin.Deltinteger.Parse.Sequences.SequencesComponent>().Sequences.Count(sequence => sequence.Name == "Boot"));
        Assert.AreEqual(2, script.GetComponent<Deltin.Deltinteger.Parse.Machines.MachinesComponent>().Machines.Count(machine => machine.Name == "Phase"));
        Assert.AreEqual(2, script.GetComponent<Deltin.Deltinteger.Parse.Events.EventsComponent>().Events.Count(found => found.Name == "Ping"));
    }

    [TestMethod("Namespaces: 'namespace' and 'using' still work as names")]
    public void WordsStillNames()
    {
        Compile("""
        globalvar Number using;
        globalvar Number log;

        Number Twice(Number namespace): namespace * 2;

        rule: "Use"
        {
            using = 4;
            log = Twice(using);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("log", 8);
    }

    [TestMethod("Namespaces: what the editor is told: each item's namespace, every namespace, and where one is used")]
    public void ForTheEditor()
    {
        string code = ImportLibrary + """
        using Shapes;
        globalvar Number log;
        event Started();
        namespace Shapes
        {
            event Moved(Number amount);
            namespace Round { event Rolled(); }
        }
        rule: "Use"
        {
            Shapes.Moved(1);
            Shapes.Round.Rolled();
            Moved(2);
            Started();
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var namespaces = script.Namespaces;
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        object Event(string name) => file.Context.RootItems.Select(item => item.Syntax).OfType<Deltin.Deltinteger.Compiler.SyntaxTree.EventContext>()
            .First(eventContext => eventContext.Identifier?.Text == name);

        // Each item's namespace, as code outside it writes it before the item's name.
        Assert.AreEqual("Shapes", namespaces.EditorNamespace(Event("Moved")));
        Assert.AreEqual("Shapes.Round", namespaces.EditorNamespace(Event("Rolled")));
        Assert.IsNull(namespaces.EditorNamespace(Event("Started")));
        Assert.IsFalse(namespaces.InLibrary(Event("Started")));
        // The library's own items are written by their names alone.
        var libraryItem = script.Importer.ScriptFiles.Where(script => NamespacesComponent.IsLibraryFile(script.Uri))
            .SelectMany(script => script.Context.RootItems).Select(item => item.Syntax)
            .First(syntax => syntax is not null and not Deltin.Deltinteger.Compiler.SyntaxTree.Import)!;
        Assert.IsNull(namespaces.EditorNamespace(libraryItem));
        Assert.IsTrue(namespaces.InLibrary(libraryItem));

        var all = namespaces.AllNamespaces().ToArray();
        CollectionAssert.AreEquivalent(new[] { "Shapes", "Shapes.Round", "Library" }, all.Select(found => found.Name).ToArray());
        Assert.IsTrue(all.Single(found => found.Name == "Library").Library);
        Assert.IsFalse(all.Single(found => found.Name == "Shapes").Library);

        // Where Shapes is declared and used: what renaming it changes.
        var lines = code.Split('\n');
        int line = Array.FindIndex(lines, text => text.Contains("namespace Shapes"));
        var key = file.Elements.KeyFromPosition(new DocPos(line, lines[line].IndexOf("Shapes") + 1)).key;
        Assert.IsInstanceOfType(key, typeof(NamespaceInfo));
        var links = script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key);
        Assert.AreEqual(4, links.Count, "the namespace line, the using, Shapes.Moved and Shapes.Round");
        Assert.AreEqual(1, links.Count(link => link.IsDeclaration));
    }

    [TestMethod("Namespaces: completion offers the namespaces' names, and after a namespace's dot its names")]
    public void Completion()
    {
        string code = ImportLibrary + """
        globalvar Number log;
        namespace Shapes
        {
            globalvar Number count;
            Number Area(): 1;
            struct Circle { public Number Radius; }
            namespace Round { Number Size(): 2; }
        }
        rule: "Use"
        {
            log = Shapes.Area();
            log = Shapes.Round.Size();
        }
        """;
        TestUtils.Setup();
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code) { AnalyzeOnly = true });
        var file = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!;
        var lines = code.Split('\n');
        string[] CompletionAt(string text, int offset)
        {
            int line = Array.FindIndex(lines, line => line.Contains(text));
            var position = new DocPos(line, lines[line].IndexOf(text) + offset);
            return file.GetCompletionRanges().Where(range => range.Range.IsInside(position)).OrderBy(range => range.Range)
                .First().GetCompletion(position, true).Select(item => item.Label).ToArray();
        }

        var afterShapes = CompletionAt("Shapes.Area", "Shapes.".Length);
        foreach (var name in new[] { "count", "Area", "Circle", "Round" })
            CollectionAssert.Contains(afterShapes, name, string.Join(", ", afterShapes));
        CollectionAssert.DoesNotContain(afterShapes, "log", string.Join(", ", afterShapes));
        CollectionAssert.DoesNotContain(afterShapes, "Library", string.Join(", ", afterShapes));

        var afterRound = CompletionAt("Shapes.Round.Size", "Shapes.Round.".Length);
        CollectionAssert.Contains(afterRound, "Size", string.Join(", ", afterRound));
        CollectionAssert.DoesNotContain(afterRound, "Area", string.Join(", ", afterRound));

        var start = CompletionAt("log = Shapes.Area", "log = ".Length);
        CollectionAssert.Contains(start, "Shapes", string.Join(", ", start.Take(40)));
        CollectionAssert.Contains(start, "Library", string.Join(", ", start.Take(40)));
        CollectionAssert.Contains(start, "Clamp", string.Join(", ", start.Take(40)));
    }
}
