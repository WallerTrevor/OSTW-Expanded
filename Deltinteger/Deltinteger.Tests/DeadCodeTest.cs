using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Parse;
using DeltinScript = Deltin.Deltinteger.Parse.DeltinScript;
using Diagnostics = Deltin.Deltinteger.Parse.Diagnostics;

namespace Deltinteger.Tests;

/// <summary>
/// Dead code (Parse/DeadCode.cs, ds.toml's remove_dead_code, on with optimize_output): what can never make a difference to
/// the game is left out of the workshop code. Sets of variables never used; reads of variables never set (0); ifs, whiles
/// and skips whose tests always come out the same; rules that never run; subroutines nothing calls. Each project here is
/// also run in the emulator with dead code left in and left out: what the game shows is the same.
/// </summary>
[TestClass]
public class DeadCodeTest
{
    static (DeltinScript Script, Diagnostics Diagnostics) Build(string text, bool deadCode = true, bool optimize = true, bool reset = false, string[]? symbols = null, bool comments = false)
    {
        TestUtils.Setup();
        var diagnostics = new Diagnostics();
        var script = new DeltinScript(new(diagnostics, text)
        {
            SourcedSettings = new(null, new()
            {
                CompileMiscellaneousComments = comments,
                CStyleWorkshopOutput = true,
                OptimizeOutput = optimize,
                RemoveDeadCode = deadCode,
                ResetNonpersistent = reset,
                Symbols = symbols?.ToList()
            })
        });
        return (script, diagnostics);
    }

    static DeltinScript Ok(string text, bool deadCode = true, bool optimize = true, bool reset = false, string[]? symbols = null, bool comments = false)
    {
        var (script, diagnostics) = Build(text, deadCode, optimize, reset, symbols, comments);
        var problems = diagnostics.Enumerate().Where(diagnostic => diagnostic.severity <= Diagnostic.Warning).Select(diagnostic => diagnostic.message).ToArray();
        Assert.AreEqual(0, problems.Length, "Unexpected problems: " + string.Join(" | ", problems));
        return script;
    }

    static CompileResult Result(DeltinScript script) => new(script.WorkshopCode, new Diagnostics(), script.WorkshopRules);

    /// <summary>What the game shows (its messages), with dead code left out and left in: they are the same.</summary>
    static string SameLog(string text, int ticks = 1, params string[] players)
    {
        string with = Result(Ok(text)).Emulate(null, players).Tick(ticks).Log;
        string without = Result(Ok(text, deadCode: false)).Emulate(null, players).Tick(ticks).Log;
        Assert.AreEqual(without, with, "What the game shows is the same with dead code left out");
        return with;
    }

    /// <summary>The lines are in the code one after another, whatever their indents.</summary>
    static void HasLines(string code, params string[] lines)
    {
        var trimmed = code.Split('\n').Select(line => line.Trim()).ToArray();
        for (int start = 0; start + lines.Length <= trimmed.Length; start++)
            if (lines.Select((line, index) => trimmed[start + index] == line).All(same => same))
                return;
        Assert.Fail("The code doesn't have these lines together:\n" + string.Join("\n", lines) + "\n\nThe code:\n" + code);
    }

    static void Has(string code, string text) => Assert.IsTrue(code.Contains(text), $"The code doesn't have \"{text}\":\n{code}");
    static void HasNot(string code, string text) => Assert.IsFalse(code.Contains(text), $"The code has \"{text}\":\n{code}");

    static Rule RuleNamed(DeltinScript script, string name) => script.WorkshopRules.Single(rule => rule.Name == name);

    /// <summary>The code a range covers.</summary>
    static string TextAt(string code, DocRange range)
    {
        var lines = code.Split('\n');
        if (range.Start.Line == range.End.Line)
            return lines[range.Start.Line][range.Start.Character..range.End.Character];
        return lines[range.Start.Line][range.Start.Character..] + "\n" +
            string.Join("\n", lines[(range.Start.Line + 1)..range.End.Line]) + (range.End.Line - range.Start.Line > 1 ? "\n" : "") +
            lines[range.End.Line][..range.End.Character];
    }

    static string[] Found(DeltinScript script, string text, string kind) =>
        script.DeadCode.Findings().Where(finding => finding.Kind == kind).Select(finding => TextAt(text, finding.Location.range)).ToArray();

    // ~ Variables ~

    [TestMethod("Dead code: a variable set but never used: its sets go, and so do the values only they read; it isn't declared")]
    public void SetButNeverUsed()
    {
        const string code = """
            globalvar Number shown;
            globalvar Number source;
            globalvar Number unused;
            playervar Number playerUnused;
            rule: "Go"
            {
                source = 4;
                unused = source + 1;
                shown = 7;
                SmallMessage(AllPlayers(), shown);
            }
            rule: "Player" Event.OngoingPlayer
            {
                EventPlayer().playerUnused = 3;
                SmallMessage(AllPlayers(), 2);
            }
            """;
        var script = Ok(code);
        HasLines(script.WorkshopCode, "Global.shown = 7;", "Small Message(All Players(All Teams), Global.shown);");
        HasLines(script.WorkshopCode, "global:", "0: shown", "}");
        HasNot(script.WorkshopCode, "source");
        HasNot(script.WorkshopCode, "unused");
        HasNot(script.WorkshopCode, "playerUnused");
        Assert.AreEqual(1, RuleNamed(script, "Player").Actions.Length, "Only the message is left");
        CollectionAssert.AreEqual(new[] { "playerUnused", "source", "unused" }, script.DeadCode.NeverUsed);
        // The editor names them where they are declared.
        CollectionAssert.AreEquivalent(new[] { "source", "unused", "playerUnused" }, Found(script, code, "unused"));
        Assert.AreEqual("72", SameLog(code, 1, TestUtils.HostName));
    }

    [TestMethod("Dead code: what a used variable's value reads is used, however far back it goes")]
    public void UsedFarBack()
    {
        const string code = """
            globalvar Number first;
            globalvar Number second;
            globalvar Number third;
            rule: "Chain" { third = 6; second = third + 1; first = second + 1; SmallMessage(AllPlayers(), first); }
            """;
        var script = Ok(code);
        HasLines(script.WorkshopCode, "Global.third = 6;", "Global.second = Global.third + 1;", "Global.first = Global.second + 1;");
        Assert.AreEqual(0, script.DeadCode.NeverUsed.Count);
        Assert.AreEqual("8", SameLog(code));
    }

    [TestMethod("Dead code: a variable never set, or set only to 0, reads 0: its reads become 0, worked out with what they are in")]
    public void NeverSetReadsZero()
    {
        const string code = """
            globalvar Number never;
            globalvar Number total;
            globalvar Number zeroed;
            playervar Number playerNever;
            rule: "Go"
            {
                total = never + 5;
                SmallMessage(AllPlayers(), total);
                zeroed = 0;
                SmallMessage(AllPlayers(), zeroed);
            }
            rule: "Player" Event.OngoingPlayer { SmallMessage(AllPlayers(), EventPlayer().playerNever); }
            """;
        var script = Ok(code);
        HasLines(script.WorkshopCode,
            "Global.total = 5;",
            "Small Message(All Players(All Teams), Global.total);",
            "Small Message(All Players(All Teams), 0);");
        HasNot(script.WorkshopCode, "never");
        HasNot(script.WorkshopCode, "zeroed");
        HasNot(script.WorkshopCode, "playerNever");
        CollectionAssert.AreEqual(new[] { "never", "playerNever", "zeroed" }, script.DeadCode.NeverSet);
        CollectionAssert.AreEquivalent(new[] { "never", "zeroed", "playerNever" }, Found(script, code, "unset"));
        Assert.AreEqual("500", SameLog(code, 1, TestUtils.HostName));

        // Stopping a chase keeps the value a variable has: one only ever stopped is still 0. (The emulator doesn't chase.)
        var stopped = Ok("globalvar Number held;\nrule: \"Go\" { StopChasingVariable(held); SmallMessage(AllPlayers(), held); }");
        HasLines(stopped.WorkshopCode, "Small Message(All Players(All Teams), 0);");
        HasNot(stopped.WorkshopCode, "held");
    }

    [TestMethod("Dead code: an object's value never read: its sets go, and the object is still made")]
    public void ObjectValues()
    {
        const string code = """
            class Turret { public Number heat; public Number range; }
            globalvar Turret turret;
            rule: "Go"
            {
                turret = new Turret();
                turret.heat = 5;
                turret.range = 9;
                SmallMessage(AllPlayers(), turret.range);
            }
            """;
        var script = Ok(code);
        var rule = RuleNamed(script, "Go");
        var without = RuleNamed(Ok(code, deadCode: false), "Go");
        Assert.AreEqual(without.Actions.Length - 1, rule.Actions.Length, "Only heat's set goes");
        Has(script.WorkshopCode, "_classIndexes");
        Assert.AreEqual("9", SameLog(code));
    }

    // ~ Tests worked out ~

    [TestMethod("Dead code: an if keeps the parts that can run: none before one always true, and none after it")]
    public void IfParts()
    {
        const string code = """
            globalvar Number mode;
            globalvar Number other;
            globalvar Boolean unknown;
            rule: "Set"
            {
                mode = 2;
                for (Number step = 0; step < 3; step++)
                {
                    other = step + 2;
                    unknown = step == 1;
                    if (mode == 5) { SmallMessage(AllPlayers(), 1); } else { SmallMessage(AllPlayers(), 2); }
                    if (mode == 5) { SmallMessage(AllPlayers(), 3); } else if (mode == other) { SmallMessage(AllPlayers(), 4); } else { SmallMessage(AllPlayers(), 5); }
                    if (unknown) { SmallMessage(AllPlayers(), 6); } else if (mode < 10) { SmallMessage(AllPlayers(), 7); } else { SmallMessage(AllPlayers(), 8); }
                    if (mode < 10) { SmallMessage(AllPlayers(), 9); } else { SmallMessage(AllPlayers(), 10); }
                    if (mode == 5) { SmallMessage(AllPlayers(), 11); }
                    if (unknown) { SmallMessage(AllPlayers(), 12); } else if (mode == 5) { SmallMessage(AllPlayers(), 13); }
                    mode = 3;
                }
            }
            """;
        var script = Ok(code);
        HasLines(script.WorkshopCode,
            "Global.mode = 2;",
            "Global.step = 0;",
            "While(Global.step < 3);",
            "Global.other = Global.step + 2;",
            "Global.unknown = Global.step == 1;",
            // An if never true, with an else: the else's actions, without a test.
            "Small Message(All Players(All Teams), 2);",
            // The first part left tests with If.
            "If(Global.mode == Global.other);",
            "Small Message(All Players(All Teams), 4);",
            "Else;",
            "Small Message(All Players(All Teams), 5);",
            "End;",
            // An else if always true is the else; what came after it goes.
            "If(Global.unknown);",
            "Small Message(All Players(All Teams), 6);",
            "Else;",
            "Small Message(All Players(All Teams), 7);",
            "End;",
            // An if always true: its actions, without a test.
            "Small Message(All Players(All Teams), 9);",
            // An if never true without an else goes; an else if never true goes.
            "If(Global.unknown);",
            "Small Message(All Players(All Teams), 12);",
            "End;",
            "Global.mode = 3;",
            "Global.step += 1;",
            "End;");
        Assert.AreEqual(6, script.DeadCode.Branches);
        // The editor greys out the parts that never run.
        CollectionAssert.AreEquivalent(new[]
        {
            "if (mode == 5) { SmallMessage(AllPlayers(), 1); }",
            "if (mode == 5) { SmallMessage(AllPlayers(), 3); }",
            "else { SmallMessage(AllPlayers(), 8); }",
            "else { SmallMessage(AllPlayers(), 10); }",
            "if (mode == 5) { SmallMessage(AllPlayers(), 11); }",
            "else if (mode == 5) { SmallMessage(AllPlayers(), 13); }",
        }, Found(script, code, "branch"));
        Assert.AreEqual("24792469122579", SameLog(code));
    }

    [TestMethod("Dead code: a part of an if worked out in a later pass is told where it is written, and each part that never runs counts")]
    public void IfPartsLater()
    {
        const string code = """
            globalvar Number mode;
            globalvar Number other;
            rule: "Set" { mode = 2; if (mode == 5) { other = 3; } }
            rule: "Pick" { if (mode == 5) { SmallMessage(AllPlayers(), 1); } else if (other == 3) { SmallMessage(AllPlayers(), 2); } else { SmallMessage(AllPlayers(), 3); } }
            """;
        var script = Ok(code);
        // The first pass leaves out "mode == 5" and the set of other in it; the next finds other == 3 never true too.
        CollectionAssert.AreEqual(new[] { "Small Message" }, RuleNamed(script, "Pick").Actions.Select(action => action.Function.Name).ToArray());
        CollectionAssert.AreEquivalent(new[]
        {
            "if (mode == 5) { other = 3; }",
            "if (mode == 5) { SmallMessage(AllPlayers(), 1); }",
            "else if (other == 3) { SmallMessage(AllPlayers(), 2); }",
        }, Found(script, code, "branch"));
        Assert.AreEqual(3, script.DeadCode.Branches);
        Assert.AreEqual("3", SameLog(code));

        // Two parts of one if that never run count as two.
        var two = Ok("globalvar Number mode;\nrule: \"Set\" { mode = 2; }\nrule: \"Pick\" { if (mode == 5) { SmallMessage(AllPlayers(), 1); } else if (mode == 6) { SmallMessage(AllPlayers(), 2); } else { SmallMessage(AllPlayers(), 3); } }");
        Assert.AreEqual(2, two.DeadCode.Branches);
    }

    [TestMethod("Dead code: a part of an if is told as never running only when it never runs anywhere it is compiled")]
    public void IfPartsEverywhere()
    {
        const string code = """
            globalvar Number shown;
            void Show(Number mode) { if (mode == 1) { shown = 1; } else { shown = 2; } SmallMessage(AllPlayers(), shown); }
            rule: "One" { Show(1); }
            rule: "Two" { Show(2); }
            """;
        var script = Ok(code);
        // The first call gives its value through a variable, which may be 0 or 1: its copy keeps both parts. The second's
        // 2 is written in: its copy keeps the else's actions.
        Assert.IsTrue(RuleNamed(script, "One").Actions.Any(action => action.Function.Name == "If"));
        Assert.IsFalse(RuleNamed(script, "Two").Actions.Any(action => action.Function.Name == "If"));
        HasLines(script.WorkshopCode, "Global.shown = 2;", "Small Message(All Players(All Teams), Global.shown);");
        Assert.AreEqual(0, Found(script, code, "branch").Length, "Each part runs somewhere");
        Assert.AreEqual("12", SameLog(code));
    }

    [TestMethod("Dead code: a Boolean and a number are compared only where the game can't differ: 1 == True and False == 0 are worked out, 2 == True and False < 1 aren't")]
    public void ComparedAsTheWorkshopDoes()
    {
        const string code = """
            globalvar define counted;
            globalvar define flag;
            globalvar define both;
            globalvar define door;
            globalvar define two;
            globalvar define shut;
            rule: "Set" { counted = 1; flag = false; door = false; two = 2; shut = false; for (Number step = 0; step < 2; step++) { both = step; } }
            rule: "One is True" if (counted == true) { SmallMessage(AllPlayers(), 1); }
            rule: "False is 0" if (flag == 0) { SmallMessage(AllPlayers(), 2); }
            rule: "Any" if (both != true) { SmallMessage(AllPlayers(), 3); }
            rule: "Door" if (door == 1) { SmallMessage(AllPlayers(), 4); }
            rule: "Two is True" if (two == true) { SmallMessage(AllPlayers(), 5); }
            rule: "Either" { if (flag || both == 1) { SmallMessage(AllPlayers(), 6); } }
            rule: "Picked" { SmallMessage(AllPlayers(), flag ? 7 : 8); }
            rule: "Compared" { SmallMessage(AllPlayers(), door == 1); }
            rule: "Written" if (2 == true) { SmallMessage(AllPlayers(), 9); }
            rule: "Ordered" if (shut < 1) { SmallMessage(AllPlayers(), 10); }
            """;
        var script = Ok(code);
        // counted may be 0 or 1: 1 == True, so the test stays.
        HasLines(script.WorkshopCode, "Global.counted == True;");
        // flag is 0 or False: always == 0.
        Assert.AreEqual(0, RuleNamed(script, "False is 0").Conditions.Length);
        HasLines(script.WorkshopCode, "Global.both != True;");
        // door is only ever False: never 1, as in zombies' door message.
        Assert.IsFalse(script.WorkshopRules.Any(rule => rule.Name == "Door"));
        // two may be 0 or 2. The game may compare 2 with True as a number (1), or by whether it is true: left to it.
        HasLines(script.WorkshopCode, "Global.two == True;");
        HasLines(script.WorkshopCode, "2 == True;");
        // An order of a Boolean is left to the game too.
        Assert.AreEqual(1, RuleNamed(script, "Ordered").Conditions.Length);
        // In a test False || x is x; a test worked out picks its value; a comparison in a value is worked out too.
        HasLines(script.WorkshopCode, "If(Global.both == 1);");
        HasLines(script.WorkshopCode, "Small Message(All Players(All Teams), 8);");
        HasLines(script.WorkshopCode, "Small Message(All Players(All Teams), False);");
        CollectionAssert.AreEqual(new[] { "Door" }, script.DeadCode.NeverRun);
        CollectionAssert.AreEquivalent(new[] { "door", "flag" }, script.DeadCode.NeverUsed);
        Assert.AreEqual("12568False910", SameLog(code));
    }

    [TestMethod("Dead code: each comparison is worked out at its edges: <, <=, >, >=, == and != of a variable that is 0 or 2")]
    public void Comparisons()
    {
        const string code = """
            globalvar Number mode;
            rule: "Set" { mode = 2; }
            rule: "Less" if (mode < 2) { SmallMessage(AllPlayers(), 1); }
            rule: "Less or equal" if (mode <= 2) { SmallMessage(AllPlayers(), 2); }
            rule: "Greater" if (mode > 0) { SmallMessage(AllPlayers(), 3); }
            rule: "Greater or equal" if (mode >= 0) { SmallMessage(AllPlayers(), 4); }
            rule: "Not two" if (mode != 2) { SmallMessage(AllPlayers(), 5); }
            rule: "Below" if (mode < 0) { SmallMessage(AllPlayers(), 6); }
            rule: "At most zero" if (mode <= 0) { SmallMessage(AllPlayers(), 7); }
            rule: "Above" if (mode > 2) { SmallMessage(AllPlayers(), 8); }
            rule: "At least two" if (mode >= 2) { SmallMessage(AllPlayers(), 9); }
            rule: "Not three" if (mode != 3) { SmallMessage(AllPlayers(), 10); }
            """;
        var script = Ok(code);
        // Sometimes true: the condition stays.
        foreach (var name in new[] { "Less", "Greater", "Not two", "At most zero", "At least two" })
            Assert.AreEqual(1, RuleNamed(script, name).Conditions.Length, name);
        // Always true: the condition goes.
        foreach (var name in new[] { "Less or equal", "Greater or equal", "Not three" })
            Assert.AreEqual(0, RuleNamed(script, name).Conditions.Length, name);
        // Never true: the rule never runs.
        CollectionAssert.AreEquivalent(new[] { "Below", "Above" }, script.DeadCode.NeverRun);
        Assert.AreEqual("234910", SameLog(code));
    }

    [TestMethod("Dead code: !, && and || of tests are worked out; a variable alone as a test only when all its values agree; False || x as a value stays")]
    public void NotAndOr()
    {
        const string code = """
            globalvar define flag;
            globalvar define both;
            globalvar define opened;
            rule: "Set" { flag = false; for (Number step = 0; step < 2; step++) { both = step; } }
            rule: "Not" { if (!flag) { SmallMessage(AllPlayers(), 1); } }
            rule: "And" { if (flag && both == 1) { SmallMessage(AllPlayers(), 2); } }
            rule: "Before" { if (opened) { SmallMessage(AllPlayers(), 3); } }
            rule: "Open" { opened = 1; }
            rule: "After" { if (opened) { SmallMessage(AllPlayers(), 4); } }
            rule: "As a value" { SmallMessage(AllPlayers(), flag || both); }
            """;
        var script = Ok(code);
        // flag is only ever 0 or False: !flag is always true, and flag && x never is, whatever x is.
        CollectionAssert.AreEqual(new[] { "Small Message" }, RuleNamed(script, "Not").Actions.Select(action => action.Function.Name).ToArray());
        Assert.IsFalse(script.WorkshopRules.Any(rule => rule.Name == "And"));
        CollectionAssert.AreEqual(new[] { "And" }, script.DeadCode.NothingLeft);
        // opened is 0, then 1: alone as a test it is sometimes true, so both ifs stay.
        HasLines(script.WorkshopCode, "If(Global.opened);", "Small Message(All Players(All Teams), 3);");
        HasLines(script.WorkshopCode, "If(Global.opened);", "Small Message(All Players(All Teams), 4);");
        // As a value False || x is True or False, which x may not be: it stays.
        HasLines(script.WorkshopCode, "Small Message(All Players(All Teams), False || Global.both);");
        Assert.AreEqual("14True", SameLog(code));
    }

    [TestMethod("Dead code: a while, Skip If, Abort If or Loop If never true goes; a skip over actions left out skips fewer")]
    public void LoopsAndSkips()
    {
        const string code = """
            globalvar Number mode;
            globalvar Number unused;
            rule: "Loops"
            {
                mode = 2;
                while (mode == 5) { SmallMessage(AllPlayers(), 1); Wait(); }
                SkipIf(mode == 5, 1);
                SmallMessage(AllPlayers(), 2);
                AbortIf(mode == 5);
                SkipIf(CountOf(AllPlayers()) > 0, 2);
                unused = 1;
                SmallMessage(AllPlayers(), 3);
                SmallMessage(AllPlayers(), 4);
                LoopIf(mode == 5);
            }
            """;
        var script = Ok(code);
        HasLines(script.WorkshopCode,
            "actions",
            "{",
            "Small Message(All Players(All Teams), 2);",
            "Skip If(Count Of(All Players(All Teams)) > 0, 1);",
            "Small Message(All Players(All Teams), 3);",
            "Small Message(All Players(All Teams), 4);",
            "}");
        Assert.AreEqual(4, script.DeadCode.Branches);
        Assert.AreEqual("234", SameLog(code));
        Assert.AreEqual("24", SameLog(code, 1, TestUtils.HostName));
    }

    [TestMethod("Dead code: an if a skip lands inside stays, as the skip runs what it lands on; one a skip lands on, or just after, or only skips inside of, goes")]
    public void SkipsLandingInside()
    {
        const string code = """
            globalvar Number mode;
            rule: "Set" { mode = 2; }
            rule: "Into"
            {
                SkipIf(CountOf(AllPlayers()) == 0, 2);
                if (mode == 5) { SmallMessage(AllPlayers(), 1); SmallMessage(AllPlayers(), 2); }
                SmallMessage(AllPlayers(), 3);
            }
            rule: "Onto"
            {
                SkipIf(CountOf(AllPlayers()) == 0, 1);
                SmallMessage(AllPlayers(), 4);
                if (mode == 5) { SmallMessage(AllPlayers(), 5); }
                SkipIf(CountOf(AllPlayers()) == 0, 2);
                if (mode == 5) { SmallMessage(AllPlayers(), 6); }
                SmallMessage(AllPlayers(), 7);
            }
            rule: "Within"
            {
                if (mode == 5) { SkipIf(CountOf(AllPlayers()) == 0, 1); SmallMessage(AllPlayers(), 8); SmallMessage(AllPlayers(), 9); }
                SmallMessage(AllPlayers(), 10);
            }
            """;
        var script = Ok(code);
        // With no players the skip lands on the 2 inside the if: it shows.
        HasLines(script.WorkshopCode,
            "Skip If(Count Of(All Players(All Teams)) == 0, 2);",
            "If(False);",
            "Small Message(All Players(All Teams), 1);",
            "Small Message(All Players(All Teams), 2);",
            "End;",
            "Small Message(All Players(All Teams), 3);");
        // One skip lands on the first if, the other on the second's End: both ifs go, and the second skip with them.
        HasLines(script.WorkshopCode,
            "Skip If(Count Of(All Players(All Teams)) == 0, 1);",
            "Small Message(All Players(All Teams), 4);",
            "Small Message(All Players(All Teams), 7);",
            "}");
        Assert.AreEqual(1, RuleNamed(script, "Within").Actions.Length);
        Assert.AreEqual(3, script.DeadCode.Branches);
        Assert.AreEqual("23710", SameLog(code));
        Assert.AreEqual("34710", SameLog(code, 1, TestUtils.HostName));
    }

    [TestMethod("Dead code: a switch's skips count the actions left: each case still starts where it did")]
    public void SwitchCounts()
    {
        const string code = """
            globalvar Number unused;
            globalvar Number shownValue;
            rule: "Switch"
            {
                for (Number pick = 0; pick < 3; pick++)
                {
                    switch (pick)
                    {
                        case 0: unused = 1; shownValue = 10; break;
                        case 1: shownValue = 20; unused = 2; break;
                        default: shownValue = 30; break;
                    }
                    SmallMessage(AllPlayers(), shownValue);
                }
            }
            """;
        var script = Ok(code);
        HasLines(script.WorkshopCode,
            "Skip(Array(4, 0, 2)[Index Of Array Value(Array(0, 1), Global.pick) + 1]);",
            "Global.shownValue = 10;",
            "Skip(3);",
            "Global.shownValue = 20;",
            "Skip(1);",
            "Global.shownValue = 30;",
            "Small Message(All Players(All Teams), Global.shownValue);");
        Assert.AreEqual("102030", SameLog(code));
    }

    [TestMethod("Dead code: a rule condition always true goes, and a rule with one never true never runs")]
    public void RuleConditions()
    {
        const string code = """
            globalvar Number mode;
            rule: "Set" { mode = 2; }
            rule: "Never" if (mode == 5) { SmallMessage(AllPlayers(), 1); }
            rule: "Always" if (mode < 10) { SmallMessage(AllPlayers(), 2); }
            rule: "Sometimes" if (mode == 2) { SmallMessage(AllPlayers(), 3); }
            """;
        var script = Ok(code);
        Assert.IsFalse(script.WorkshopRules.Any(rule => rule.Name == "Never"));
        Assert.AreEqual(0, RuleNamed(script, "Always").Conditions.Length);
        HasLines(script.WorkshopCode, "conditions", "{", "Global.mode == 2;", "}");
        CollectionAssert.AreEqual(new[] { "Never" }, script.DeadCode.NeverRun);
        // Told at the rule's name, and the whole rule greyed out.
        var finding = script.DeadCode.Findings().Single(finding => finding.Kind == "never runs");
        Assert.AreEqual("\"Never\"", TextAt(code, finding.Location.range));
        Assert.AreEqual("rule: \"Never\" if (mode == 5) { SmallMessage(AllPlayers(), 1); }", TextAt(code, finding.Whole!.range));
        Assert.AreEqual("23", SameLog(code));
    }

    // ~ Subroutines and tidying ~

    [TestMethod("Dead code: a subroutine nothing calls goes, a call of one left with nothing goes, then a rule with nothing left")]
    public void Subroutines()
    {
        const string code = """
            globalvar Number unused;
            void Helper() "Helper sub" { SmallMessage(AllPlayers(), 1); }
            void Empty() "Empty sub" { unused = 1; }
            void Used() "Used sub" { SmallMessage(AllPlayers(), 2); }
            void Ends() "Ends sub" { SmallMessage(AllPlayers(), 3); Abort(); }
            rule: "Go" { Empty(); }
            rule: "Calls" { Used(); Ends(); SmallMessage(AllPlayers(), 4); }
            """;
        var script = Ok(code);
        CollectionAssert.AreEqual(new[] { "Used sub", "Ends sub", "Calls" }, script.WorkshopRules.Select(rule => rule.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "Helper sub", "Empty sub" }, script.DeadCode.NeverCalled);
        CollectionAssert.AreEqual(new[] { "Go" }, script.DeadCode.NothingLeft);
        // The subroutines left close up.
        HasLines(script.WorkshopCode, "subroutines", "{", "0: Used", "1: Ends", "}");
        // A subroutine's Abort stays: it isn't at the end of the rule that runs it. (The emulator goes back to the rule
        // that called it.)
        HasLines(script.WorkshopCode, "Small Message(All Players(All Teams), 3);", "Abort;");
        CollectionAssert.AreEquivalent(new[] { "Helper", "Empty" }, Found(script, code, "uncalled"));
        CollectionAssert.AreEqual(new[] { "\"Go\"" }, Found(script, code, "nothing left"));
        // The editor names a subroutine by its function.
        CollectionAssert.AreEquivalent(new[] { "Helper", "Empty" }, script.DeadCode.Findings().Where(finding => finding.Kind == "uncalled").Select(finding => finding.Name).ToArray());
        Assert.AreEqual("234", SameLog(code));
    }

    [TestMethod("Dead code: tidied after: an if left with nothing, a skip of nothing, an Abort that ends a rule anyway")]
    public void Tidied()
    {
        const string code = """
            globalvar Number unused;
            globalvar Number unknown;
            rule: "Tidy"
            {
                unknown = CountOf(AllPlayers());
                if (unknown) { unused = 1; } else { unused = 2; }
                SkipIf(unknown == 2, 1);
                unused = 3;
                SmallMessage(AllPlayers(), 5);
                Abort();
            }
            """;
        var script = Ok(code);
        Assert.AreEqual(1, RuleNamed(script, "Tidy").Actions.Length, script.WorkshopCode);
        HasLines(script.WorkshopCode, "{", "Small Message(All Players(All Teams), 5);", "}");
        CollectionAssert.AreEquivalent(new[] { "unknown", "unused" }, script.DeadCode.NeverUsed);
        Assert.AreEqual("5", SameLog(code));
        Assert.AreEqual("5", SameLog(code, 1, TestUtils.HostName));

        // An if with one part left empty keeps its others; an empty part at the end goes.
        const string partly = """
            globalvar Number unused;
            globalvar Number unknown;
            rule: "Partly"
            {
                unknown = CountOf(AllPlayers());
                if (unknown == 3) { unused = 1; } else { SmallMessage(AllPlayers(), 6); }
                if (unknown == 0) { SmallMessage(AllPlayers(), 7); } else { unused = 2; }
            }
            """;
        HasLines(Ok(partly).WorkshopCode,
            "If(Global.unknown == 3);",
            "Else;",
            "Small Message(All Players(All Teams), 6);",
            "End;",
            "If(Global.unknown == 0);",
            "Small Message(All Players(All Teams), 7);",
            "End;");
        Assert.AreEqual("67", SameLog(partly));
        Assert.AreEqual("6", SameLog(partly, 1, TestUtils.HostName));
    }

    // ~ What is left as it is ~

    [TestMethod("Dead code: left as it is: a disabled rule and all it names, a set with a lobby setting and what it reads, a For loop's variable, a recursive function's rule's actions")]
    public void LeftAsItIs()
    {
        const string code = """
            globalvar Number onlyDisabled;
            globalvar Number readByDisabled;
            globalvar Number setByDisabled;
            globalvar Number speed;
            globalvar Number factor;
            globalvar Number deadInRecursive;
            globalvar Number neverSet;
            globalvar Number mode;
            globalvar Player watched;
            playervar Number score!;
            disabled rule: "Off" if (mode == 5) { onlyDisabled = 5; SmallMessage(AllPlayers(), readByDisabled + neverSet); setByDisabled = 4; SmallMessage(AllPlayers(), watched.score); }
            rule: "Set" { readByDisabled = 3; SmallMessage(AllPlayers(), setByDisabled); }
            rule: "Setting" { factor = 2; speed = WorkshopSettingInteger("Game", "Speed", 5, 0, 10) * factor; }
            recursive void CountDown(Number left) { deadInRecursive = left; if (mode == 5) { SmallMessage(AllPlayers(), 9); } if (mode == 6) { } if (left > 0) CountDown(left - 1); }
            rule: "Recursive" { CountDown(3); }
            """;
        var (script, diagnostics) = Build(code);
        Assert.IsNull(diagnostics.FindFirstError());
        // Disabled: the workshop may turn it on, and then it tests, reads and sets as written.
        HasLines(script.WorkshopCode, "Global.mode == 5;");
        HasLines(script.WorkshopCode, "Global.onlyDisabled = 5;", "Small Message(All Players(All Teams), Global.readByDisabled + Global.neverSet);", "Global.setByDisabled = 4;");
        HasLines(script.WorkshopCode, "Global.readByDisabled = 3;", "Small Message(All Players(All Teams), Global.setByDisabled);");
        // Never set, and read only there as the player of a player variable: still declared.
        Assert.IsTrue(script.WorkshopCode.Split('\n').Any(line => line.Trim().EndsWith(": watched")), "watched is declared:\n" + script.WorkshopCode);
        // The setting shows in the lobby, and what its set reads is used.
        Has(script.WorkshopCode, "Global.speed = Workshop Setting Integer(");
        Has(script.WorkshopCode, "Global.factor = 2;");
        // Its skips count with a variable: nothing in it can be taken out. Its tests are still worked out.
        Has(script.WorkshopCode, "Global.deadInRecursive = ");
        HasLines(script.WorkshopCode, "If(False);", "Small Message(All Players(All Teams), 9);", "End;");
        HasLines(script.WorkshopCode, "If(False);", "End;");
        Assert.AreEqual(0, script.DeadCode.NeverUsed.Count);
        Assert.AreEqual(0, script.DeadCode.NeverSet.Count);
        Assert.AreEqual(0, script.DeadCode.NeverRun.Count);
    }

    [TestMethod("Dead code: a rule template's rules are each worked out; the template is told as never running only when none of them runs")]
    public void Templates()
    {
        const string code = """
            globalvar Number mode;
            rule: "Set" { mode = 2; }
            rule: "Mode {wanted}" for wanted in [2, 5] if (mode == wanted) { SmallMessage(AllPlayers(), wanted); }
            rule: "None {wanted}" for wanted in [4, 5] if (mode == wanted) { SmallMessage(AllPlayers(), wanted); }
            """;
        var script = Ok(code);
        CollectionAssert.AreEqual(new[] { "Set", "Mode 2" }, script.WorkshopRules.Select(rule => rule.Name).ToArray());
        CollectionAssert.AreEquivalent(new[] { "Mode 5", "None 4", "None 5" }, script.DeadCode.NeverRun);
        // Told at the template's name, by its name as written.
        var finding = script.DeadCode.Findings().Single(finding => finding.Kind == "never runs");
        Assert.AreEqual("None {wanted}", finding.Name);
        Assert.AreEqual("\"None {wanted}\"", TextAt(code, finding.Location.range));
        Assert.AreEqual("2", SameLog(code));
    }

    [TestMethod("Dead code: a rule written with no actions stays, as a title or credits; one left with none goes")]
    public void Titles()
    {
        const string code = """
            globalvar Number unused;
            globalvar Number mode;
            rule: "Made by the Turret team" { }
            rule: "=== Game ===" if (mode == 5) { }
            rule: "Emptied" { unused = 1; }
            """;
        var script = Ok(code);
        CollectionAssert.AreEqual(new[] { "Made by the Turret team", "=== Game ===" }, script.WorkshopRules.Select(rule => rule.Name).ToArray());
        CollectionAssert.AreEqual(new[] { "Emptied" }, script.DeadCode.NothingLeft);
        Assert.AreEqual(0, script.DeadCode.NeverRun.Count, "A title's conditions are as written");
    }

    [TestMethod("Dead code: a variable is told by the first reason found: one never used, whose sets went, isn't 'always 0' where a rule that keeps its actions reads it")]
    public void FirstReason()
    {
        const string code = """
            globalvar Number source;
            globalvar Number unused;
            recursive void CountDown(Number left) { unused = source; if (left > 0) CountDown(left - 1); }
            rule: "Set" { source = 5; }
            rule: "Recursive" { CountDown(2); }
            """;
        var (script, diagnostics) = Build(code);
        Assert.IsNull(diagnostics.FindFirstError());
        // The recursive function's rule keeps its actions: unused is still set, now to 0.
        Has(script.WorkshopCode, "Global.unused = 0;");
        HasNot(script.WorkshopCode, "Global.source = 5;");
        CollectionAssert.AreEqual(new[] { "source" }, script.DeadCode.NeverUsed);
        Assert.AreEqual(0, script.DeadCode.NeverSet.Count);
        CollectionAssert.AreEqual(new[] { "source" }, Found(script, code, "unused"));
    }

    [TestMethod("Dead code: a For loop's variable is used: the loop counts with it")]
    public void ForLoops()
    {
        const string code = """
            globalvar Number[] spots = [1, 2, 3];
            globalvar Number mode;
            rule: "Set" { mode = 2; }
            rule: "Each" { foreach (Number spot in spots) { if (mode == 5) { SmallMessage(AllPlayers(), 2); } SmallMessage(AllPlayers(), 1); } }
            """;
        var script = Ok(code);
        Has(script.WorkshopCode, "For Global Variable(");
        // A loop's End isn't an if's: the if inside it is worked out.
        HasNot(script.WorkshopCode, "If(");
        Assert.AreEqual(1, script.DeadCode.Branches);
        Assert.AreEqual("111", SameLog(code));
    }

    // ~ Declarations ~

    [TestMethod("Dead code: variables nothing names aren't declared, and the others close up; places in the extended collection stay where they are")]
    public void Declarations()
    {
        const string code = """
            globalvar Number kept;
            globalvar Number dropped;
            globalvar Number alsoKept;
            globalvar Number keptPlace!;
            globalvar Number droppedPlace!;
            globalvar Number alsoKeptPlace!;
            rule: "Go"
            {
                kept = 1; dropped = 2; alsoKept = 3;
                SmallMessage(AllPlayers(), kept + alsoKept);
                keptPlace = 1; droppedPlace = 2; alsoKeptPlace = 3;
                SmallMessage(AllPlayers(), keptPlace + alsoKeptPlace);
            }
            """;
        var script = Ok(code);
        HasLines(script.WorkshopCode, "global:", "0: kept", "1: alsoKept", "2: _extendedGlobalCollection", "}");
        HasLines(script.WorkshopCode, "Global._extendedGlobalCollection[0] = 1;", "Global._extendedGlobalCollection[2] = 3;");
        CollectionAssert.AreEqual(new[] { "dropped", "droppedPlace" }, script.DeadCode.NeverUsed);
        // An extended collection's variable is told where it is declared too.
        CollectionAssert.AreEquivalent(new[] { "dropped", "droppedPlace" }, Found(script, code, "unused"));
        Assert.AreEqual("44", SameLog(code));

        // A variable given its place keeps it, and the others keep theirs.
        var placed = Ok(code.Replace("globalvar Number kept;", "globalvar Number kept 3;"));
        HasLines(placed.WorkshopCode, "global:", "3: kept", "1: alsoKept", "2: _extendedGlobalCollection", "}");

        // One given its place is declared even when it is never used.
        var placedUnused = Ok("globalvar Number shown;\nglobalvar Number unused 5;\nrule: \"Go\" { unused = 1; shown = 1; SmallMessage(AllPlayers(), shown); }");
        HasLines(placedUnused.WorkshopCode, "global:", "0: shown", "5: unused", "}");
        HasNot(placedUnused.WorkshopCode, "Global.unused");

        // An extended collection with nothing left in it isn't declared.
        var empty = Ok("globalvar Number onlyPlace!;\nglobalvar Number shown;\nrule: \"Go\" { onlyPlace = 1; shown = 1; SmallMessage(AllPlayers(), shown); }");
        HasNot(empty.WorkshopCode, "_extendedGlobalCollection");
        HasLines(empty.WorkshopCode, "global:", "0: shown", "}");

        // With comments, the list of the extended collection's variables names only those left: here one a disabled rule
        // only reads and one it only sets too.
        var commented = Ok(code + "\nglobalvar Number readOff!;\nglobalvar Number setOff!;\ndisabled rule: \"Off\" { SmallMessage(AllPlayers(), readOff); setOff = 1; }", comments: true);
        foreach (var listed in new[] { "// global [0]: keptPlace", "// global [2]: alsoKeptPlace", "// global [3]: readOff", "// global [4]: setOff" })
            Has(commented.WorkshopCode, listed);
        HasNot(commented.WorkshopCode, "droppedPlace");
    }

    // ~ Settings ~

    [TestMethod("Dead code: off with remove_dead_code = false, or optimize_output = false; not worked out for a package's measured cost")]
    public void Off()
    {
        const string code = "globalvar Number unused;\nrule: \"Go\" { unused = 1; SmallMessage(AllPlayers(), 2); }";
        var on = Ok(code);
        Assert.IsTrue(on.DeadCode.Ran);
        HasNot(on.WorkshopCode, "unused");

        var off = Ok(code, deadCode: false);
        Assert.IsFalse(off.DeadCode.Ran);
        Has(off.WorkshopCode, "Global.unused = 1;");
        Assert.AreEqual(0, off.DeadCode.Findings().Count);

        var unoptimized = Ok(code, optimize: false);
        Assert.IsFalse(unoptimized.DeadCode.Ran);
        Has(unoptimized.WorkshopCode, "Global.unused = 1;");

        // A package's cost is measured as it is written (PackageUse.cs): what a project leaves out of it is its own.
        TestUtils.Setup();
        var measuring = new DeltinScript(new(new Diagnostics(), code)
        {
            MeasuringPackage = true,
            SourcedSettings = new(null, new() { CompileMiscellaneousComments = false, CStyleWorkshopOutput = true })
        });
        Assert.IsFalse(measuring.DeadCode.Ran);
        Has(measuring.WorkshopCode, "Global.unused = 1;");
    }

    [TestMethod("Dead code: with reset_nonpersistent variables needn't start at 0: no value is worked out, but sets never used still go")]
    public void ResetNonpersistent()
    {
        const string code = """
            globalvar Number never;
            globalvar Number unused;
            globalvar Player watched;
            playervar Number score!;
            rule: "Go" { unused = 1; SmallMessage(AllPlayers(), never); if (never == 5) { SmallMessage(AllPlayers(), 3); } }
            rule: "Watched" { SmallMessage(AllPlayers(), watched.score); }
            """;
        var script = Ok(code, reset: true);
        Has(script.WorkshopCode, "Small Message(All Players(All Teams), Global.never);");
        Has(script.WorkshopCode, "If(Global.never == 5);");
        HasNot(script.WorkshopCode, "Global.unused = 1;");
        Assert.AreEqual(0, script.DeadCode.NeverSet.Count);
        // The player whose extended variable is read is declared.
        HasLines(script.WorkshopCode, "global:", "0: __loadPersist", "1: never", "2: watched", "player:");
    }

    [TestMethod("Dead code: the element counts: before and after are the workshop code's with it left in and left out")]
    public void Counts()
    {
        const string code = """
            globalvar Number unused;
            globalvar Number mode;
            rule: "Go" { unused = 1; mode = 2; if (mode == 5) { SmallMessage(AllPlayers(), 1); } SmallMessage(AllPlayers(), mode); }
            void Helper() "Helper sub" { SmallMessage(AllPlayers(), 1); }
            """;
        var on = Ok(code);
        var off = Ok(code, deadCode: false);
        Assert.AreEqual(off.ElementCount, on.DeadCode.ElementsBefore);
        Assert.AreEqual(on.ElementCount, on.DeadCode.ElementsAfter);
        Assert.AreEqual(off.ElementCount - on.ElementCount, on.DeadCode.ElementsSaved);
        Assert.IsTrue(on.DeadCode.ElementsSaved > 0);
    }

    [TestMethod("Dead code: the code lens over a rule counts what is left of it, or says it is left out")]
    public void Lenses()
    {
        TestUtils.Setup();
        string code = "globalvar Number shown;\nglobalvar Number unused;\nrule: \"Some\" { unused = 1; shown = 2; SmallMessage(AllPlayers(), shown); }\nrule: \"None\" { unused = 2; }";
        var script = new DeltinScript(new TranslateSettings(new Diagnostics(), code));
        var titles = script.ScriptFromUri(new Uri("inmemory://temp.ostw"))!.GetCodeLensRanges().OfType<ElementCountCodeLens>()
            .OrderBy(lens => lens.Range.Start.Line).Select(lens => lens.GetCommand().Title).ToArray();
        Assert.AreEqual($"2 actions, {RuleNamed(script, "Some").ElementCount()} elements", titles[0]);
        Assert.AreEqual("left out: never runs or does nothing", titles[1]);
    }

    [TestMethod("Dead code: VS Code fades what is left out, with a hint that says why; a variable always 0 is told, not faded")]
    public void Hints()
    {
        const string code = """
            globalvar Number unused;
            globalvar Number never;
            globalvar Number mode;
            rule: "Go" { unused = 1; mode = 2; if (mode == 5) { SmallMessage(AllPlayers(), 1); } SmallMessage(AllPlayers(), never + mode); }
            rule: "Never" if (mode == 5) { SmallMessage(AllPlayers(), 2); }
            void Helper() "Helper sub" { SmallMessage(AllPlayers(), 3); }
            """;
        var script = Ok(code);
        var diagnostics = new Diagnostics();
        LeftOutHints.Add(script, diagnostics);
        var lines = code.Split('\n');
        var hints = diagnostics.GetPublishDiagnostics().SelectMany(file => file.Diagnostics).Select(hint =>
        {
            Assert.AreEqual(OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity.Hint, hint.Severity);
            var range = new DocRange(new DocPos(hint.Range.Start.Line, hint.Range.Start.Character), new DocPos(hint.Range.End.Line, hint.Range.End.Character));
            bool faded = hint.Tags?.Contains(OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticTag.Unnecessary) ?? false;
            return (Text: TextAt(code, range), hint.Message, Faded: faded);
        }).OrderBy(hint => hint.Text).ToArray();
        CollectionAssert.AreEqual(new[]
        {
            ("if (mode == 5) { SmallMessage(AllPlayers(), 1); }", "Never runs: its test always comes out the same, so it is left out of the workshop code (ds.toml's remove_dead_code)", true),
            ("never", "Always 0: it is never set to anything else, so its uses are 0 in the workshop code (ds.toml's remove_dead_code)", false),
            ("rule: \"Never\" if (mode == 5) { SmallMessage(AllPlayers(), 2); }", "Never runs: a condition of it is never true, so it is left out of the workshop code (ds.toml's remove_dead_code)", true),
            ("unused", "Set but never used: its sets are left out of the workshop code (ds.toml's remove_dead_code)", true),
            ("void Helper() \"Helper sub\" { SmallMessage(AllPlayers(), 3); }", "Never called: it is left out of the workshop code (ds.toml's remove_dead_code)", true),
        }, hints.Select(hint => (hint.Text, hint.Message, hint.Faded)).ToArray(), string.Join("\n", hints));

        // Dead code left in: nothing to tell.
        var none = new Diagnostics();
        LeftOutHints.Add(Ok(code, deadCode: false), none);
        Assert.AreEqual(0, none.GetPublishDiagnostics().SelectMany(file => file.Diagnostics).Count());
    }

    // ~ With asserts and tests ~

    [TestMethod("Dead code: a build without DEBUG is the same with asserts and without, and what only they read goes; one with DEBUG keeps it")]
    public void WithAsserts()
    {
        const string project = """
            globalvar Number hp = 5;
            globalvar Number shown;
            """;
        const string withAssert = """rule: "Damage" { hp -= 10; assert(hp >= 0, "Health can't go below zero"); shown = 1; SmallMessage(AllPlayers(), shown); }""";
        const string withoutAssert = """rule: "Damage" { hp -= 10; shown = 1; SmallMessage(AllPlayers(), shown); }""";
        var release = Ok(project + withAssert);
        Assert.AreEqual(Ok(project + withoutAssert).WorkshopCode, release.WorkshopCode);
        // Only the assert reads hp.
        HasNot(release.WorkshopCode, "hp");

        var debug = Ok(project + withAssert, symbols: ["DEBUG"]);
        HasLines(debug.WorkshopCode, "Global.hp -= 10;", "If(Global.hp < 0);");
    }

    [TestMethod("Dead code: tests read what the game doesn't: the game's code is the same with them, and they still pass")]
    public void WithTests()
    {
        const string project = """
            globalvar Number counted;
            rule: "Count" { counted = 3; SmallMessage(AllPlayers(), 1); }
            """;
        var without = Ok(project);
        HasNot(without.WorkshopCode, "counted");
        var with = Ok(project + """test "Counts" { MinWait(); assert(counted == 3); }""");
        Assert.AreEqual(without.WorkshopCode, with.WorkshopCode);
        Assert.IsTrue(with.IsComponent<TestsComponent>(out var tests));
        var result = tests.All.Single().Result!;
        Assert.AreEqual(TestStatus.Passed, result.Status, result.Message);
    }
}
