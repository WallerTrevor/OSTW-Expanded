using Deltin.Deltinteger;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.File;
using Deltin.Deltinteger.Compiler.Parse;
using Deltin.Deltinteger.Parse;
using Deltin.Deltinteger.Parse.Settings;

namespace Deltinteger.Tests;

/// <summary>
/// Builds. #if, #elif, #else and #endif lines choose the code a build compiles from its symbols (Compiler/Parse/
/// Directives.cs): before a file is lexed, its directive lines and the lines its build leaves out are blanked, so every
/// position stays put. A build for some maps (Parse/MapBuilds.cs) works out every test of the current map in the
/// output: what is for other maps is left out. Both come from ds.toml's <c>symbols</c> and <c>maps</c>.
/// </summary>
[TestClass]
public class BuildsTest
{
    static string[] Messages(CompileResult result) => result.Diagnostics.Enumerate().Select(diagnostic => diagnostic.message).ToArray();

    const string Outputs = """
    globalvar Number outA;
    globalvar Number outB;
    globalvar Number outC;

    """;

    /// <summary>A compile, with its script: for what the build left out.</summary>
    static (DeltinScript Script, CompileResult Result) Script(string text, string[]? symbols = null, string[]? maps = null)
    {
        TestUtils.Setup();
        var diagnostics = new Diagnostics();
        var script = new DeltinScript(new(diagnostics, text)
        {
            SourcedSettings = new(null, new() { CStyleWorkshopOutput = true, OptimizeOutput = false, Symbols = symbols?.ToList(), Maps = maps?.ToList() })
        });
        return (script, new(script.WorkshopCode, diagnostics, script.WorkshopRules));
    }

    const string Debug = Outputs + """
    #if DEBUG
    rule: "Debug HUD"
    {
        outC = 9;
    }
    #endif
    rule: "Play"
    {
        outA = 1;
    #if DEBUG
        outB = 10;
    #elif TESTING
        outB = 20;
    #else
        outB = 30;
    #endif
    }
    """;

    [TestMethod("Builds: #if, #elif and #else build one part, chosen by the build's symbols")]
    public void OnePart()
    {
        Compile(Debug).AssertOk().AssertNoWarnings().AssertNoText("Debug HUD")
            .EmulateTick().AssertVariable("outA", 1).AssertVariable("outB", 30).AssertVariable("outC", 0);
        Compile(Debug, symbols: ["DEBUG"]).AssertOk().AssertText("Debug HUD")
            .EmulateTick().AssertVariable("outB", 10).AssertVariable("outC", 9);
        Compile(Debug, symbols: ["TESTING"]).AssertOk().AssertNoText("Debug HUD")
            .EmulateTick().AssertVariable("outB", 20).AssertVariable("outC", 0);
        // The first part that holds is built, and only it.
        Compile(Debug, symbols: ["TESTING", "DEBUG"]).AssertOk().AssertNoText("Global.outB = 20;")
            .EmulateTick().AssertVariable("outB", 10);
        // Symbols are case-sensitive, and one no #if tests changes nothing.
        Compile(Debug, symbols: ["debug", "OTHER"]).AssertOk().AssertNoText("Debug HUD")
            .EmulateTick().AssertVariable("outB", 30);
    }

    [TestMethod("Builds: a condition tests symbols with !, &&, || and parentheses, like C#'s")]
    public void Conditions()
    {
        var cases = new (string Condition, string[] Symbols, bool Built)[]
        {
            ("A && !B", ["A"], true),
            ("A && !B", ["A", "B"], false),
            ("A || B", ["B"], true),
            ("A || B", [], false),
            ("(A || B) && C", ["B", "C"], true),
            ("(A || B) && C", ["A"], false),
            ("A || B && C", ["A"], true),
            ("!(A && B)", ["A", "B"], false),
            ("!!A", ["A"], true),
            ("true", [], true),
            ("false", ["false"], false),
            ("!false && UNKNOWN_1", [], false),
            ("A // a // comment after it is no part of it", ["A"], true),
        };
        foreach (var (condition, symbols, built) in cases)
        {
            var result = Compile(Outputs + $$"""
            rule: "Test"
            {
            #if {{condition}}
                outA = 1;
            #endif
            }
            """, symbols: symbols).AssertOk();
            result.EmulateTick().AssertVariable("outA", built ? 1 : 0);
        }
    }

    [TestMethod("Builds: an #if inside a part left out is left out, whatever it tests")]
    public void Nesting()
    {
        const string code = Outputs + """
        rule: "Test"
        {
        #if A
            outA = 1;
            #if B
                outB = 1;
            #else
                outB = 2;
            #endif
        #else
            outC = 3;
        #endif
        }
        """;
        Compile(code).AssertOk().EmulateTick().AssertVariable("outA", 0).AssertVariable("outB", 0).AssertVariable("outC", 3);
        Compile(code, symbols: ["A"]).AssertOk().EmulateTick().AssertVariable("outA", 1).AssertVariable("outB", 2).AssertVariable("outC", 0);
        Compile(code, symbols: ["A", "B"]).AssertOk().EmulateTick().AssertVariable("outB", 1);
        Compile(code, symbols: ["B"]).AssertOk().EmulateTick().AssertVariable("outB", 0).AssertVariable("outC", 3);

        // The parts' lines, as the editor shows them.
        var lines = Directives.Process(code.Replace("\r\n", "\n"), ["B"]).Lines;
        CollectionAssert.AreEqual(new[] { "If A", "If B", "Else ", "Endif ", "Else ", "Endif " },
            lines.Select(line => line.Kind + " " + line.Condition).ToArray());
        // Built: the lines after it are. Live: it is in built code. Depth: the #ifs around it.
        CollectionAssert.AreEqual(new[] { false, false, false, false, true, true }, lines.Select(line => line.Building).ToArray());
        CollectionAssert.AreEqual(new[] { true, false, false, false, true, true }, lines.Select(line => line.Live).ToArray());
        CollectionAssert.AreEqual(new[] { 0, 1, 1, 1, 0, 0 }, lines.Select(line => line.Depth).ToArray());
        // The symbols each tests, and the file's, for the editor's Build box.
        CollectionAssert.AreEqual(new[] { "A" }, lines[0].Names.ToArray());
        CollectionAssert.AreEqual(new[] { "A", "B" }, Directives.Process(code, []).Symbols.ToArray());
    }

    [TestMethod("Builds: a wrong #if line is an error that says what to write")]
    public void Errors()
    {
        var cases = new (string Line, string Message)[]
        {
            ("#if", "Give the condition a symbol to test, as in #if DEBUG"),
            ("#if DEBUG &&", "Expected a symbol at the end of the condition"),
            ("#if (A || B", "Expected ) to close the ("),
            ("#if A && +B", "'+' can't be in a condition: use symbol names, !, &&, || and parentheses"),
            ("#if A B", "Expected && or || before 'B'. A comment that starts with 'if' needs a space after the #"),
            ("#if A + B", "Expected && or || before '+ B'"),
        };
        foreach (var (line, message) in cases)
        {
            var result = Compile(Outputs + line + "\n#endif\nrule: \"x\" { outA = 1; }");
            CollectionAssert.AreEqual(new[] { message }, Messages(result), line);
            Assert.AreEqual(3, result.Diagnostics.Enumerate().Single().range.Start.Line, line);
        }

        var structure = new (string Code, string[] Messages)[]
        {
            ("#elif A\n", ["This #elif has no #if before it"]),
            ("#else\n", ["This #else has no #if before it"]),
            ("#endif\n", ["This #endif has no #if before it"]),
            ("#if A\n", ["This #if has no #endif"]),
            ("#if A\n#else\n#elif B\n#endif\n", ["#elif can't come after #else: put it before the #else"]),
            ("#if A\n#else\n#else\n#endif\n", ["This #if already has an #else"]),
            ("#if A\n#else if B\n#endif\n", ["Write #elif for another condition: #else takes none"]),
            ("#if A\n#else B\n#endif\n", ["Nothing goes after #else"]),
            ("#if A\n#endif A\n", ["Nothing goes after #endif"]),
            ("#if the player dies\n#endif\n", ["Expected && or || before 'player dies'. A comment that starts with 'if' needs a space after the #"]),
            ("#if A\n#elif the player dies\n#endif\n", ["Expected && or || before 'player dies'. A comment that starts with 'elif' needs a space after the #"]),
        };
        foreach (var (code, messages) in structure)
            CollectionAssert.AreEquivalent(messages, Messages(Compile(Outputs + code + "rule: \"x\" { outA = 1; }")), code);
    }

    [TestMethod("Builds: # if with a space, #ifdef, #if2 and an #if in a /* */ comment stay what they were")]
    public void Comments()
    {
        var result = Compile(Outputs + """
        rule: "Comments"
        {
            # if the player dies, this is a comment
            outA = 1;
            #ifdef is a comment too
            outB = 2;
            #if2 and #if_x as well
            outC = 3;
        /*
        #if DEBUG
        */
            outA += 10;
        }
        """).AssertOk().AssertNoWarnings();
        result.EmulateTick().AssertVariable("outA", 11).AssertVariable("outB", 2).AssertVariable("outC", 3);
    }

    [TestMethod("Builds: left-out lines keep their place, and can hold anything")]
    public void Positions()
    {
        // Lines that don't parse, in a part the build leaves out.
        Compile(Outputs + """
        #if NOT_YET
        rule: "Unfinished" { this is not code {{{
        #endif
        rule: "Done" { outA = 1; }
        """).AssertOk().EmulateTick().AssertVariable("outA", 1);

        // A problem after a left-out part is on its own line.
        var result = Compile(Outputs + """
        #if DEBUG
        rule: "Debug" { outA = 1; }
        #endif
        rule: "Broken" { outB = missingName; }
        """);
        var problem = result.Diagnostics.Enumerate().Single(diagnostic => diagnostic.message.Contains("missingName"));
        Assert.AreEqual(6, problem.range.Start.Line);
        Assert.AreEqual(24, problem.range.Start.Character);

        // The text the lexer reads: directive and left-out lines blanked, line breaks kept.
        string text = "a\r\n#if X\r\nb\r\n#endif\r\nc";
        var processed = Directives.Process(text, []);
        Assert.AreEqual("a\r\n     \r\n \r\n      \r\nc", processed.Text);
        Assert.AreEqual(new DocRange(new(2, 0), new(2, 1)), processed.LeftOut.Single());
        // A part left out to the end of the file.
        Assert.AreEqual(new DocRange(new(1, 0), new(1, 1)), Directives.Process("#if X\nb", []).LeftOut.Single());
    }

    [TestMethod("Builds: a document is parsed again for another build only when it has #if lines")]
    public void Documents()
    {
        var debug = ParserSettings.ForSymbols(["DEBUG"]);
        Assert.AreEqual(debug, ParserSettings.ForSymbols(["DEBUG", "DEBUG"]));
        Assert.AreSame(ParserSettings.Default, ParserSettings.ForSymbols(null));

        var plain = new Document(new Uri("inmemory://plain.ostw"), "rule: \"x\" {}");
        var before = plain.ParseResult;
        Assert.IsNull(before!.Directives);
        plain.ParseFor(debug);
        Assert.AreSame(before, plain.ParseResult, "A file without #if lines is the same in every build");

        const string text = "#if DEBUG\nrule: \"Debug\" {}\n#endif\nrule: \"Play\" {}";
        var document = new Document(new Uri("inmemory://debug.ostw"), text);
        Assert.AreEqual(1, document.ParseResult!.Syntax.RootItems.Count);
        Assert.IsFalse(document.ParseResult.Directives!.Lines[0].Building);
        document.ParseFor(debug);
        Assert.AreEqual(2, document.ParseResult.Syntax.RootItems.Count);
        Assert.IsTrue(document.ParseResult.Directives!.Lines[0].Building);
        var parsed = document.ParseResult;
        document.ParseFor(debug);
        Assert.AreSame(parsed, document.ParseResult, "The same build: not parsed again");

        // Typing in a file with #if lines parses it whole: left-out lines have no tokens to update from.
        document.Update(new DocumentUpdateRange(new DocRange(new(3, 7), new(3, 7)), "Day", 0), debug);
        Assert.AreEqual(0, document.ParseResult.ParserErrors.Count);
        Assert.AreEqual(2, document.ParseResult.Syntax.RootItems.Count);
        // And one that gets its first #if line is parsed whole too.
        var growing = new Document(new Uri("inmemory://growing.ostw"), "rule: \"Play\" {}\nrule: \"Debug\" {}\n");
        growing.Update(new DocumentUpdateRange(new DocRange(new(1, 0), new(1, 0)), "#if DEBUG\n", 0), ParserSettings.Default);
        growing.Update(new DocumentUpdateRange(new DocRange(new(3, 0), new(3, 0)), "#endif\n", 0), ParserSettings.Default);
        Assert.AreEqual(1, growing.ParseResult!.Syntax.RootItems.Count);
        Assert.AreEqual(0, growing.ParseResult.ParserErrors.Count);

        // An edit that gives a file its first #if lines parses it as a fresh parse of the text does, whatever the edit
        // leaves out: the lines after it too.
        const string three = "rule: \"A\" {}\nrule: \"B\" {}\nrule: \"C\" {}\n";
        foreach (var (start, end, inserted, symbols, items) in new (DocPos, DocPos, string, string[], int)[]
        {
            (new(1, 0), new(1, 0), "#if false\n", [], 1),
            (new(1, 0), new(1, 0), "#if DEBUG\n", ["DEBUG"], 3),
            (new(0, 0), new(0, 0), "#if !DEBUG\n", ["DEBUG"], 0),
            // Line 1, rule B, put between #if false and #endif.
            (new(1, 0), new(1, 12), "#if false\nrule: \"B\" {}\n#endif", [], 2),
            (new(2, 0), new(2, 0), "#else\n", [], 3),
        })
        {
            var settings = ParserSettings.ForSymbols(symbols);
            var edited = new Document(new Uri("inmemory://edited.ostw"), "");
            edited.Update(three, settings);
            edited.Update(new DocumentUpdateRange(new DocRange(start, end), inserted, end.Character - start.Character), settings);
            string editedText = edited.ParseResult!.Content.Text;
            StringAssert.Contains(editedText, inserted);
            var fresh = new Document(new Uri("inmemory://fresh.ostw"), "");
            fresh.Update(editedText, settings);
            string what = inserted.Replace("\n", "\\n");
            Assert.AreEqual(items, edited.ParseResult.Syntax.RootItems.Count, what);
            Assert.AreEqual(items, fresh.ParseResult!.Syntax.RootItems.Count, what);
            CollectionAssert.AreEqual(fresh.ParseResult.ParserErrors.Select(error => error.Message() + " " + error.Range).ToArray(),
                edited.ParseResult.ParserErrors.Select(error => error.Message() + " " + error.Range).ToArray(), what);
            static string[] TokensOf(DocumentParseResult parse) =>
                Enumerable.Range(0, parse.Tokens.Count).Select(index => parse.Tokens[index].Text + " " + parse.Tokens[index].Range).ToArray();
            CollectionAssert.AreEqual(TokensOf(fresh.ParseResult), TokensOf(edited.ParseResult), what);
        }
    }

    [TestMethod("Builds: VS Code fades the lines a build leaves out, with a hint that says why")]
    public void Hints()
    {
        const string text = Outputs + "rule: \"Play\" { outA = 1; }\n#if DEBUG\nrule: \"Debug\" { outB = 1; }\n#endif\n";
        var (script, result) = Script(text);
        result.AssertOk();
        var diagnostics = new Diagnostics();
        Deltin.Deltinteger.LanguageServer.LeftOutHints.Add(script, diagnostics);
        var published = diagnostics.GetPublishDiagnostics().SelectMany(file => file.Diagnostics).ToArray();
        Assert.AreEqual(1, published.Length);
        Assert.AreEqual(Deltin.Deltinteger.LanguageServer.LeftOutHints.Message, published[0].Message);
        Assert.AreEqual(OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity.Hint, published[0].Severity);
        CollectionAssert.AreEqual(new[] { OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticTag.Unnecessary }, published[0].Tags!.ToArray());
        // The left-out line: the Debug rule (the #if and #endif lines are the build's own, not left out).
        Assert.AreEqual((5, 5), (published[0].Range.Start.Line, published[0].Range.End.Line));

        // A build with DEBUG leaves nothing out.
        var (debug, _) = Script(text, symbols: ["DEBUG"]);
        var none = new Diagnostics();
        Deltin.Deltinteger.LanguageServer.LeftOutHints.Add(debug, none);
        Assert.AreEqual(0, none.GetPublishDiagnostics().SelectMany(file => file.Diagnostics).Count());
    }

    [TestMethod("Builds: imported files are built with the build's symbols, and an import can be under an #if")]
    public void Imports()
    {
        var folder = Directory.CreateTempSubdirectory("ostw-builds-");
        try
        {
            string main = Path.Combine(folder.FullName, "main.ostw");
            File.WriteAllText(main, Outputs + """
            import "shared.ostw";
            #if DEBUG
            import "debug.ostw";
            #endif
            rule: "Main" { outC = 1; }
            """);
            File.WriteAllText(Path.Combine(folder.FullName, "shared.ostw"), """
            rule: "Shared"
            {
            #if DEBUG
                outA = 2;
            #else
                outA = 1;
            #endif
            }
            """);
            File.WriteAllText(Path.Combine(folder.FullName, "debug.ostw"), """rule: "Debug only" { outB = 5; }""");

            CompileResult Build(string[]? symbols)
            {
                TestUtils.Setup();
                var settings = new TranslateSettings(new Uri(main))
                {
                    SourcedSettings = new(null, new() { CStyleWorkshopOutput = true, OptimizeOutput = false, Symbols = symbols?.ToList() })
                };
                var script = new DeltinScript(settings);
                return new(script.WorkshopCode, settings.Diagnostics, script.WorkshopRules);
            }
            Build(null).AssertOk().AssertNoText("Debug only").EmulateTick().AssertVariable("outA", 1).AssertVariable("outB", 0);
            Build(["DEBUG"]).AssertOk().AssertText("Debug only").EmulateTick().AssertVariable("outA", 2).AssertVariable("outB", 5);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [TestMethod("Builds: ds.toml's symbols and maps")]
    public void Settings()
    {
        var model = Tomlyn.Toml.ToModel<DsTomlSettings>("symbols = [\"DEBUG\", \"TESTING\"]\nmaps = [\"Hanamura\"]\n");
        CollectionAssert.AreEqual(new[] { "DEBUG", "TESTING" }, model.Symbols);
        CollectionAssert.AreEqual(new[] { "Hanamura" }, model.Maps);
        var none = Tomlyn.Toml.ToModel<DsTomlSettings>("");
        Assert.IsNull(none.Symbols);
        Assert.IsNull(none.Maps);
        // Offered while typing in ds.toml, with what they do.
        var completions = DsTomlSettings.SettingsCompletionList.Select(item => item.Label).ToArray();
        CollectionAssert.IsSubsetOf(new[] { "symbols", "maps" }, completions);
    }

    const string Maps = Outputs + """
    globalvar Number other;
    rule: "Setup"
    {
        outA = CurrentMap() switch { Map.Hanamura => 1, Map.Ilios => 2, _ => 3 };
        if (CurrentMap() == Map.Ilios) { other = 10; }
        else if (CurrentMap() == Map.Hanamura) { other = 20; }
        else { other = 30; }
        if (CurrentMap() == Map.Hanamura || Map.Hanamura_Winter == CurrentMap()) { other += 5; }
        outB = Map.Ilios != CurrentMap() ? 7 : 8;
    }
    rule: "Ilios only"
    if (CurrentMap() == Map.Ilios)
    if (outA > 0)
    {
        outC = 99;
    }
    rule: "Hanamura only"
    if (CurrentMap() == Map.Hanamura)
    {
        outC = 98;
    }
    rule: "Not Hanamura"
    disabled if (CurrentMap() == Map.Hanamura)
    if (CurrentMap() != Map.Hanamura)
    {
        outC += 1000;
    }
    rule: "Switched off"
    if (false)
    {
        outC = 5;
    }
    """;

    [TestMethod("Map builds: every test of the current map is worked out, and what is for other maps left out")]
    public void OneMap()
    {
        var (script, result) = Script(Maps, maps: ["Hanamura"]);
        result.AssertOk().AssertNoWarnings()
            .AssertText("Global.outA = 1;")
            .AssertText("Global.other = 20;")
            .AssertText("Global.other += 5;")
            .AssertText("Global.outB = 7;")
            .AssertNoText("Global.other = 10;")
            .AssertNoText("Global.other = 30;")
            .AssertNoText("If(")
            .AssertNoText("Ilios only")
            .AssertNoText("Not Hanamura");
        CollectionAssert.AreEqual(new[] { "Ilios only", "Not Hanamura" }, script.MapBuild.LeftOutRules);
        // A test that holds is no condition: the rule runs on the map.
        Assert.AreEqual(0, result.Rules.Single(rule => rule.Name == "Hanamura only").Conditions.Length);
        result.EmulateTick().AssertVariable("outA", 1).AssertVariable("other", 25).AssertVariable("outB", 7).AssertVariable("outC", 98);

        var (ilios, iliosResult) = Script(Maps, maps: ["ilios"]);
        iliosResult.AssertOk().AssertText("Global.outA = 2;").AssertText("Global.other = 10;").AssertNoText("Global.other += 5;").AssertText("Global.outB = 8;");
        CollectionAssert.AreEqual(new[] { "Hanamura only" }, ilios.MapBuild.LeftOutRules);
        // The map's test goes; the rule's other conditions stay, and a disabled one is kept as it is.
        Assert.AreEqual(1, iliosResult.Rules.Single(rule => rule.Name == "Ilios only").Conditions.Length);
        var notHanamura = iliosResult.Rules.Single(rule => rule.Name == "Not Hanamura");
        Assert.AreEqual(1, notHanamura.Conditions.Length);
        Assert.IsTrue(notHanamura.Conditions[0].Disabled);
        iliosResult.EmulateTick().AssertVariable("outC", 1099);

        // What no map test decides is the game's, even when it is written true or false.
        Assert.AreEqual(1, result.Rules.Single(rule => rule.Name == "Switched off").Conditions.Length);
        // A class's rule for a player variable's object has its conditions as they are written (not as Compare(x, ==,
        // True)): one written false stays too.
        var (drones, dronesResult) = Script(Outputs + """
            playervar Drone drone;
            class Drone
            {
                rule: "Drone off" for drone
                if (false)
                {
                    outA = 1;
                }
            }
            rule: "Make" Event.OngoingPlayer { drone = new Drone(); }
            """, maps: ["Hanamura"]);
        dronesResult.AssertOk();
        Assert.AreEqual(0, drones.MapBuild.LeftOutRules.Count);
        Assert.AreEqual(2, dronesResult.Rules.Single(rule => rule.Name == "Drone: Drone off").Conditions.Length);
        Script(Outputs + "rule: \"Always\" { if (true) { outA = 1; } }", maps: ["Hanamura"]).Result.AssertOk().AssertText("If(True);");

        // The map as a value stays: the workshop still says which it is.
        Script(Outputs + "rule: \"Shown\" { SmallMessage(AllPlayers(), CurrentMap()); }", maps: ["Hanamura"]).Result.AssertOk()
            .AssertText("Small Message(All Players(All Teams), Current Map);");

        // A map no test names: the switch's default, the If's else.
        Script(Maps, maps: ["Kings_Row"]).Result.AssertOk().AssertText("Global.outA = 3;").AssertText("Global.other = 30;");
    }

    [TestMethod("Map builds: a build for several maps keeps the tests that tell them apart")]
    public void SeveralMaps()
    {
        var (script, result) = Script(Maps, maps: ["Hanamura", "Hanamura (Winter)"]);
        result.AssertOk()
            .AssertText("Global.outA = Current Map == Map(Hanamura) ? 1 : 3;")
            .AssertText("If(Current Map == Map(Hanamura));")
            .AssertText("Else;")
            .AssertNoText("Global.other = 10;")
            // Both are Hanamura or its winter version: no test left.
            .AssertNoText("||")
            .AssertText("Global.other += 5;")
            .AssertText("Global.outB = 7;");
        CollectionAssert.AreEqual(new[] { "Ilios only" }, script.MapBuild.LeftOutRules);

        // What every map of the build answers the same way is worked out; what they differ on stays.
        const string combined = Outputs + """
        globalvar Number outD;
        globalvar Number outE;
        globalvar Number outF;
        globalvar Number outG;
        globalvar Number outH;
        rule: "Combined"
        {
            outA = CurrentMap() == Map.Hanamura && CurrentMap() == Map.Ilios ? 1 : 2;
            outB = ArrayContains([Map.Hanamura, Map.Busan], CurrentMap()) || CurrentMap() == Map.Ilios ? 3 : 4;
            outC = !(CurrentMap() == Map.Hanamura) ? 5 : 6;
            outD = ArrayContains([Map.Hanamura, Map.Busan], CurrentMap()) ? 5 : 6;
            outE = CurrentMap() == Map.Ilios && outA > 0 ? 7 : 8;
            outF = CurrentMap() != Map.Hanamura || CurrentMap() == Map.Hanamura ? 9 : 10;
            outG = !(CurrentMap() == Map.Hanamura) || CurrentMap() == Map.Hanamura ? 11 : 12;
            outH = CurrentMap() == Map.Hanamura || outA > 0 ? 13 : 14;
        }
        """;
        Script(combined, maps: ["Hanamura", "Ilios"]).Result.AssertOk()
            .AssertText("Global.outA = 2;")
            .AssertText("Global.outB = 3;")
            .AssertNoText("Global.outC = 5;")
            .AssertNoText("Global.outC = 6;")
            .AssertNoText("Global.outD = 5;")
            .AssertText("Global.outF = 9;")
            .AssertText("Global.outG = 11;");
        Script(combined, maps: ["Hanamura"]).Result.AssertOk()
            .AssertText("Global.outA = 2;")
            .AssertText("Global.outB = 3;")
            .AssertText("Global.outC = 6;")
            .AssertText("Global.outD = 5;")
            // A side the build decides decides && and || alone.
            .AssertText("Global.outE = 8;")
            .AssertText("Global.outH = 13;");

        // A part every map runs, after one that only some do: the Else of the If.
        Script(Outputs + """
        rule: "Chain"
        {
            if (CurrentMap() == Map.Hanamura) { outA = 1; }
            else if (CurrentMap() == Map.Hanamura || CurrentMap() == Map.Hanamura_Winter) { outA = 2; }
            else { outA = 3; }
        }
        """, maps: ["Hanamura", "Hanamura (Winter)"]).Result.AssertOk()
            .AssertText("If(Current Map == Map(Hanamura));")
            .AssertText("Else;")
            .AssertText("End;")
            .AssertNoText("Else If(")
            .AssertNoText("Global.outA = 3;");
    }

    [TestMethod("Map builds: every map, the default, changes nothing")]
    public void EveryMap()
    {
        var (script, result) = Script(Maps);
        result.AssertOk().AssertText("Ilios only").AssertText("Current Map == Map(Ilios)");
        Assert.IsTrue(script.MapBuild.ForAllMaps);
        Assert.AreEqual(0, script.MapBuild.LeftOutRules.Count);
        Assert.AreEqual(result.Code, Script(Maps, maps: []).Result.Code);
    }

    [TestMethod("Map builds: Array Contains, Index Of Array Value and a list of maps")]
    public void Lists()
    {
        const string code = Outputs + """
        globalvar Number outD;
        globalvar Number outE;
        globalvar Number outF;
        rule: "Lists"
        {
            outA = ArrayContains([Map.Hanamura, Map.Ilios], CurrentMap()) ? 1 : 0;
            outB = IndexOfArrayValue([Map.Hanamura, Map.Ilios], CurrentMap());
            outC = [5, 6][IndexOfArrayValue([Map.Hanamura, Map.Ilios], CurrentMap())];
            // Past the array's end: the game's 0, not worked out.
            outD = [5][IndexOfArrayValue([Map.Hanamura, Map.Ilios], CurrentMap())];
            outE = IndexOfArrayValue([Map.Hanamura, Map.Ilios], CurrentMap()) >= 1 ? 1 : 0;
            outF = (CurrentMap() == Map.Ilios) == true ? 1 : 0;
        }
        """;
        Script(code, maps: ["Ilios"]).Result.AssertOk()
            .AssertText("Global.outA = 1;").AssertText("Global.outB = 1;").AssertText("Global.outC = 6;")
            .AssertNoText("Global.outD = 5;").AssertText("Global.outE = 1;").AssertText("Global.outF = 1;")
            .EmulateTick().AssertVariable("outA", 1).AssertVariable("outB", 1).AssertVariable("outC", 6).AssertVariable("outD", 0);
        Script(code, maps: ["Kings_Row"]).Result.AssertOk()
            .AssertText("Global.outA = 0;").AssertText("Global.outB = -1;");
    }

    [TestMethod("Map builds: maps are named as OSTW or the workshop writes them; an unknown one is an error")]
    public void MapNames()
    {
        foreach (var name in new[] { "King's Row", "kings row", "Kings_Row", "KINGS-ROW" })
            Script(Maps, maps: [name]).Result.AssertOk().AssertText("Global.outA = 3;");
        const string code = Outputs + "rule: \"x\" { outA = CurrentMap() == Map.Esperanca ? 1 : 2; }";
        foreach (var name in new[] { "Esperança", "esperanca" })
            Script(code, maps: [name]).Result.AssertOk().AssertText("Global.outA = 1;");
        // Accents don't count, even one the map's name doesn't have.
        Assert.AreEqual("Ilios", MapBuild.FindMap("Ílios")?.CodeName());
        Assert.AreEqual("Chateau_Guillard", MapBuild.FindMap("chateau guillard")?.CodeName());

        var unknown = Script(Maps, maps: ["Hanamra"]).Result;
        CollectionAssert.AreEqual(new[] { "'Hanamra' isn't a map: the build's maps are written as OSTW writes them, like Hanamura or Kings_Row" }, Messages(unknown));
        var two = Script(Maps, maps: ["Hanamra", "Ilios", "Nowhere"]).Result;
        CollectionAssert.AreEqual(new[] { "'Hanamra', 'Nowhere' aren't maps: the build's maps are written as OSTW writes them, like Hanamura or Kings_Row" }, Messages(two));
    }

    [TestMethod("Map builds: the library's map data keeps only the built map's")]
    public void Library()
    {
        const string code = """
        import "!OSTW library/library.ostw";
        globalvar Vector center;
        globalvar String name;
        rule: "Map data"
        {
            center = CurrentMapCenter();
            name = CurrentMapName();
        }
        """;
        var every = Compile(code).AssertOk();
        var one = Script(code, maps: ["Hanamura"]).Result.AssertOk()
            .AssertText("Global.name = Custom String(\"Hanamura\");")
            .AssertNoText("Ilios");
        Assert.IsTrue(one.Code.Length * 10 < every.Code.Length, $"{one.Code.Length} chars, against {every.Code.Length} for every map");
    }
}
