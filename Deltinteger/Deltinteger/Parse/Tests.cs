#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.LanguageServer;
using Newtonsoft.Json.Linq;
using Command = OmniSharp.Extensions.LanguageServer.Protocol.Models.Command;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// Tests (backlog #29): <c>test "Double works" { assert(Double(4) == 8); }</c>, or <c>test "Burns" for 2 players { ... }</c>.
/// When the project compiles without errors, each test runs in the fork's emulator (Emulator/), with the project's rules,
/// and an assert that fails is an error on it, with the values it had. Tests are never part of the workshop code:
///   - The build that makes the workshop code analyzes test blocks (for their errors, hovers and rename) but doesn't
///     compile them. They are analyzed last, and the uses they make don't count there (DeltinScript.CountsUses): a
///     sequence only a test starts isn't compiled, just as without the test.
///   - A second build, the test build (TranslateSettings.TestBuild), compiles the project with each test as a rule
///     "Test: name" (Ongoing - Global), after the project's rules. Each test runs on its own, in a new emulation of that
///     build without the other tests' rules, with the players it asks for, from the first tick until its rule ends
///     (passed), an assert fails, its own actions can't run, or it runs past 300 seconds of game time.
///   - assert(condition, message) in the test build: for a comparison, both sides are kept first (TestValues =
///     Array(left, right)), then If(Not(Compare(TestValues[0], op, TestValues[1]))) sets TestFailed = Array(which
///     assert, message, the two values), unless an assert failed before it, and a test's own Aborts the test. Any other
///     condition is checked as it is. The game's asserts (Asserts.cs) are checked too: one that fails, fails the test
///     running it, and the test ends at the end of the tick.
///   - The emulation leaves out actions that only act on the game world (Teleport, Set Status...), and a project rule
///     that uses something the emulator can't work out stops on its own: both are told in the test's hover and the
///     editor, not as problems. A test whose own actions can't run is a warning; a failed assert, a test that never
///     finishes and a loop that never waits are errors.
/// Tests in a package's files (packages the build uses) are neither analyzed nor run: they are the package's own.
/// </summary>
public static class Tests
{
    /// <summary>The game time a test can run for.</summary>
    public const double MaxSeconds = 300;
    /// <summary>The actions a test's emulation can run, with every rule's counted.</summary>
    public const long MaxActions = 2_000_000;
    /// <summary>A test's players at most: the workshop's.</summary>
    public const int MaxPlayers = 12;

    public static string Taken(string name) => $"There is already a test named \"{name}\"";
    public const string NoName = "Give the test a name: test \"What it checks\" { ... }";
    public static string BadPlayers(string count) => $"A test has from 1 to {MaxPlayers} players, not {count}: write nothing for one with none";

    /// <summary>Text ending as a sentence does: with a period, unless it ends with one, ! or ?.</summary>
    internal static string Sentence(string? text) =>
        string.IsNullOrEmpty(text) ? "" : text.EndsWith('.') || text.EndsWith('!') || text.EndsWith('?') ? text : text + ".";

    /// <summary>The name of a player of a test's game: Player 1 is the host.</summary>
    public static string PlayerName(int index) => "Player " + (index + 1);

    /// <summary>The text of a range of a file, or null.</summary>
    internal static string? TextOf(string text, DocRange range)
    {
        int Offset(DocPos position)
        {
            int line = 0, index = 0;
            while (line < position.Line)
            {
                index = text.IndexOf('\n', index);
                if (index == -1) return -1;
                index++;
                line++;
            }
            return index + position.Character <= text.Length ? index + position.Character : -1;
        }
        int start = Offset(range.Start), end = Offset(range.End);
        return start < 0 || end < start ? null : text[start..end];
    }

    /// <summary>A value written out, whose value the message needn't tell: 8, -8 (one number to the parser), "text", true,
    /// null, (8).</summary>
    internal static bool IsLiteral(IParseExpression expression) => expression switch
    {
        NumberExpression or StringExpression or BooleanExpression or NullExpression => true,
        ExpressionGroup group => IsLiteral(group.Expression),
        _ => false
    };

    /// <summary>Code as one line, for a message: a condition written over lines has them joined by a space.</summary>
    internal static string OneLine(string text) =>
        text.Contains('\n') ? string.Join(" ", text.Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0)) : text;
}

/// <summary>How a test went.</summary>
public enum TestStatus
{
    /// <summary>Not run: the project has errors, or the compile only analyzed it.</summary>
    NotRun,
    Passed,
    /// <summary>An assert failed, or its own actions ran a loop that never waits.</summary>
    Failed,
    /// <summary>It ran past the time a test can.</summary>
    DidNotFinish,
    /// <summary>Its own actions used something the emulator can't work out or run.</summary>
    CouldNotRun
}

/// <summary>
/// What a test did: how it went and why (Message, null when it passed), where an assert failed, the ticks and game time it
/// ran, how long running it took, the project's rules that stopped in the emulator and the world actions left out (its
/// notes), and what it logged.
/// </summary>
public record TestResult(TestStatus Status, string? Message)
{
    public AssertInfo? FailedAssert { get; init; }
    public int Ticks { get; init; }
    public double Seconds => Ticks * EmulateScript.TickSeconds;
    public long Milliseconds { get; init; }
    public IReadOnlyList<string> Stopped { get; init; } = [];
    public IReadOnlyList<string> LeftOut { get; init; } = [];
    public IReadOnlyList<string> Log { get; init; } = [];

    /// <summary>A few words for the code lens and the editor's outline.</summary>
    public string Short => Status switch
    {
        TestStatus.Passed => "Passed",
        TestStatus.Failed => "Failed",
        TestStatus.DidNotFinish => "Didn't finish",
        TestStatus.CouldNotRun => "Couldn't run",
        _ => "Not run"
    };

    /// <summary>The game time it ran, in words, as the editor says it: "1.02 seconds of game time (64 ticks)".</summary>
    public string Time => $"{Math.Round(Seconds, 2)} {(Math.Round(Seconds, 2) == 1 ? "second" : "seconds")} of game time ({Ticks:N0} {(Ticks == 1 ? "tick" : "ticks")})";
}

/// <summary>The code lens above a test: how it went when the project last compiled.</summary>
public class TestCodeLens(DocRange range) : CodeLensRange(CodeLensSourceType.None, range)
{
    public TestResult? Result { get; set; }

    public override Command GetCommand() => new()
    {
        Name = null,
        Title = Result is null ? "Test" : Result.Status switch
        {
            TestStatus.Passed => "Passed: " + Result.Time,
            TestStatus.NotRun => "Not run: " + Result.Message,
            _ => Result.Short
        },
        Arguments = new JArray()
    };
}

public class TestProvider
{
    public string Name { get; }
    public TestContext Context { get; }
    public ScriptFile Script { get; }
    public LanguageServer.Location DefinedAt { get; }
    public ParsedMetaComment? MetaComment { get; }
    /// <summary>The players in its game: 0 for none.</summary>
    public int Players { get; }
    public IStatement? Block { get; private set; }
    /// <summary>Its asserts, in the order they are written.</summary>
    public List<AssertInfo> Asserts { get; } = [];
    /// <summary>In the test build, its rule.</summary>
    public Rule? Rule { get; private set; }
    /// <summary>How it went, once the tests ran (or didn't).</summary>
    public TestResult? Result { get; private set; }

    readonly TestCodeLens _lens;

    public TestProvider(ParseInfo parseInfo, Scope rootScope, TestContext context)
    {
        Context = context;
        Script = parseInfo.Script;
        Name = context.Name.Text.RemoveQuotes();
        DefinedAt = new(parseInfo.Script.Uri, context.Name.Range);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);

        parseInfo.Script.AddToken(context.TestToken.Range, SemanticTokenType.Keyword);
        if (context.PlayersToken is not null)
            parseInfo.Script.AddToken(context.PlayersToken.Range, SemanticTokenType.Keyword);
        if (Name.Trim().Length == 0)
            parseInfo.Error(Tests.NoName, context.Name.Range);

        // Its players: 'for 2 players'.
        if (context.PlayerCount is not null)
        {
            if (int.TryParse(context.PlayerCount.Text, out int players) && players >= 1 && players <= Tests.MaxPlayers)
                Players = players;
            else
                parseInfo.Error(Tests.BadPlayers(context.PlayerCount.Text), context.PlayerCount.Range);
        }

        // Its actions: a rule's, for the game, whose asserts are the test's (Asserts.cs). assert is the built-in here even
        // in a project with an assert of its own, which would pass the test whatever it checks: a variable in the
        // test's scope comes before every function with its name (Scope.GetAllVariables).
        var scope = rootScope.Child();
        scope.AddNativeVariable(parseInfo.TranslateInfo.GetComponent<AssertsComponent>().Group);
        var callInfo = new CallInfo(parseInfo.Script);
        if (context.Block is not null)
            Block = parseInfo.SetCallInfo(callInfo).SetTest(this).GetStatement(scope, context.Block);
        callInfo.CheckRestrictedCalls(RuleEvent.OngoingGlobal);

        _lens = new TestCodeLens(context.TestToken.Range);
        parseInfo.Script.AddCodeLensRange(_lens);
    }

    internal AssertInfo Add(AssertInfo info)
    {
        Asserts.Add(info);
        return info;
    }

    /// <summary>In the test build: its rule, "Test: name", for the game.</summary>
    internal void ToWorkshop(Workshop.ToWorkshop toWorkshop)
    {
        var deltinScript = toWorkshop.DeltinScript;
        var rule = new TranslateRule(deltinScript, "Test: " + Name, RuleEvent.OngoingGlobal);
        if (Block is not null)
            rule.ActionSet.New(new RuleReturnHandler(rule.ActionSet)).ContainVariableAssigner().CompileStatement(Block);
        Rule = deltinScript.GetRule(rule.GetRule());
        deltinScript.WorkshopRules.Add(Rule);
    }

    /// <summary>How it went: an error on a failed assert, an error or a warning on the name otherwise, and its hover and
    /// code lens.</summary>
    internal void Report(DeltinScript script, TestResult result)
    {
        Result = result;
        _lens.Result = result;
        var at = result.FailedAssert is { } failed ? (failed.Script.Uri, failed.Range) : (Script.Uri, Context.Name.Range);
        var diagnostics = script.Diagnostics.FromUri(at.Item1);
        switch (result.Status)
        {
            case TestStatus.Failed:
            case TestStatus.DidNotFinish:
                diagnostics.Error(result.Message!, at.Item2);
                break;
            case TestStatus.CouldNotRun:
                diagnostics.Warning(result.Message!, at.Item2);
                break;
        }
        Script.AddHover(Context.Name.Range, Label());
    }

    /// <summary>The hover of its name: what it is, and how it went.</summary>
    public MarkupBuilder Label()
    {
        var builder = new MarkupBuilder().StartCodeLine()
            .Add("test \"" + Name + "\"" + (Players == 0 ? "" : $" for {Players} {(Players == 1 ? "player" : "players")}"))
            .EndCodeLine();
        if (MetaComment is not null)
            builder.NewSection().Add(MetaComment.Description);
        if (Result is null)
            return builder;
        builder.NewSection().Add(Result.Status switch
        {
            TestStatus.Passed => "Passed in " + Result.Time + ".",
            TestStatus.NotRun => "Not run: " + Tests.Sentence(Result.Message),
            // A test that didn't finish says its time already.
            TestStatus.DidNotFinish => Tests.Sentence(Result.Message),
            _ => Tests.Sentence(Result.Message) + (Result.Ticks > 0 ? " After " + Result.Time + "." : "")
        });
        if (Result.Stopped.Count > 0)
            builder.NewSection().Add(string.Join(" ", Result.Stopped));
        if (Result.LeftOut.Count > 0)
            builder.NewSection().Add("Left out in the emulator, which has no game world: " + string.Join(", ", Result.LeftOut) + ".");
        return builder;
    }
}

/// <summary>The tests of a script, in the order they are written.</summary>
public class TestsComponent : IComponent
{
    readonly List<TestProvider> _tests = [];
    readonly List<AssertInfo?> _compiled = [];
    IndexReference? _failed, _values;

    public IReadOnlyList<TestProvider> All => _tests;
    /// <summary>How long running the tests took (the test build and the emulations), once they ran.</summary>
    public long Milliseconds { get; private set; }

    public void Init(DeltinScript deltinScript) { }

    /// <summary>Analyzes the tests of every file, after everything else. In the build that makes the workshop code, the
    /// uses they make don't count (DeltinScript.CountsUses).</summary>
    public void Collect(DeltinScript deltinScript)
    {
        deltinScript.AnalyzingTests = true;
        try
        {
            var names = new HashSet<string>();
            foreach (var script in deltinScript.Importer.ScriptFiles)
            {
                // A package's tests are its own.
                if (deltinScript.PackageUse.Packages?.PackageOf(script.Uri.LocalPath) is not null)
                    continue;
                foreach (var item in script.Context.RootItems)
                    item.Match(test: context =>
                    {
                        var parseInfo = new ParseInfo(script, deltinScript);
                        var test = new TestProvider(parseInfo, deltinScript.Namespaces.ScopeFor(script, item.Namespace), context);
                        if (!names.Add(test.Name))
                            parseInfo.Error(Tests.Taken(test.Name), context.Name.Range);
                        _tests.Add(test);
                    });
            }
        }
        finally
        {
            deltinScript.AnalyzingTests = false;
        }
    }

    /// <summary>In the test build: each test's rule.</summary>
    public void ToWorkshop(Workshop.ToWorkshop toWorkshop)
    {
        foreach (var test in _tests)
            test.ToWorkshop(toWorkshop);
    }

    /// <summary>An assert, in the test build (see the top of this file): a test's own, or one in the game's code (Asserts.cs),
    /// which fails the test running it but doesn't end its rule. The first that fails in a tick is the one told, with the
    /// values it had: a later one would take the place of both.</summary>
    internal void CompileAssert(ActionSet actionSet, AssertInfo? info, Element condition, IWorkshopTree message)
    {
        var variables = actionSet.DeltinScript.VarCollection;
        _failed ??= variables.Assign("TestFailed", true, false);
        _compiled.Add(info);
        int number = _compiled.Count;

        var check = condition;
        IWorkshopTree[] kept = [];
        if (info?.Operator is not null && condition is { Function.Name: "Compare" })
        {
            _values ??= variables.Assign("TestValues", true, false);
            actionSet.AddAction(_values.SetVariable(Element.CreateArray(condition.ParameterValues[0], condition.ParameterValues[2])));
            var left = Element.ValueInArray(_values.Get(), Element.Num(0));
            var right = Element.ValueInArray(_values.Get(), Element.Num(1));
            check = Element.Compare(left, ((OperatorElement)condition.ParameterValues[1]).Operator, right);
            kept = [left, right];
            info.ValuesKept = true;
        }
        actionSet.AddAction(Element.If(Element.Not(check)));
        actionSet.AddAction(Element.If(Element.Compare(Element.CountOf(_failed.Get()), Operator.Equal, Element.Num(0))));
        actionSet.AddAction(_failed.SetVariable(Element.CreateArray([Element.Num(number), message, .. kept])));
        actionSet.AddAction(Element.End());
        if (info?.Test is not null)
            actionSet.AddAction(Element.Part("Abort"));
        actionSet.AddAction(Element.End());
    }

    /// <summary>After the build that makes the workshop code: compiles the test build and runs each test in it (see the top
    /// of this file). Nothing is run for a build that only analyzes, measures a package or is the test build.</summary>
    public void Run(TranslateSettings settings, DeltinScript script)
    {
        if (_tests.Count == 0 || script.TestBuild || settings.MeasuringPackage)
            return;
        if (settings.AnalyzeOnly)
        {
            NotRun(script, "the compile only analyzed the code");
            return;
        }
        if (script.WorkshopCode is null || script.Diagnostics.ContainsErrors())
        {
            NotRun(script, "the project has errors, and tests run once it has none");
            return;
        }
        if (script.WorkshopCode.StartsWith("An exception was thrown while translating to workshop."))
        {
            NotRun(script, "the compiler crashed");
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        try
        {
            var buildDiagnostics = new Diagnostics();
            DeltinScript build;
            try
            {
                build = new DeltinScript(new TranslateSettings(settings.EntryPoint, buildDiagnostics, script.Files)
                {
                    SourcedSettings = settings.SourcedSettings,
                    OutputLanguage = settings.OutputLanguage,
                    AdditionalRules = settings.AdditionalRules,
                    Packages = script.PackageUse.Packages,
                    TestBuild = true
                });
            }
            catch (Exception exception)
            {
                CouldNotBuild(script, "the build with the tests crashed: " + exception.Message);
                return;
            }

            // The test build is the project's, which has no errors, with the tests' rules: an error there is the tests'.
            foreach (var file in buildDiagnostics.GetPublishDiagnostics())
                foreach (var diagnostic in file.Diagnostics)
                    if (diagnostic.Severity == OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity.Error)
                    {
                        CouldNotBuild(script, $"the build with the tests has an error: {diagnostic.Message} ({System.IO.Path.GetFileName(file.Uri.ToUri().LocalPath)}, line {diagnostic.Range.Start.Line + 1})");
                        return;
                    }
            var built = build.IsComponent<TestsComponent>(out var buildTests) ? buildTests._tests : [];
            if (build.WorkshopCode is null || build.WorkshopCode.StartsWith("An exception was thrown while translating to workshop.") ||
                built.Count != _tests.Count || built.Any(test => test.Rule is null))
            {
                CouldNotBuild(script, "the build with the tests crashed");
                return;
            }

            var testRules = built.Select(test => test.Rule!).ToHashSet();
            for (int i = 0; i < _tests.Count; i++)
                _tests[i].Report(script, buildTests!.RunOne(build, built[i], testRules));
        }
        finally
        {
            Milliseconds = stopwatch.ElapsedMilliseconds;
        }
    }

    void NotRun(DeltinScript script, string why)
    {
        foreach (var test in _tests)
            test.Report(script, new TestResult(TestStatus.NotRun, why));
    }

    void CouldNotBuild(DeltinScript script, string why)
    {
        foreach (var test in _tests)
            test.Report(script, new TestResult(TestStatus.CouldNotRun, $"Test \"{test.Name}\" couldn't run: {why}"));
    }

    /// <summary>Runs a test of this (the test) build in a new emulation: the project's rules and its own.</summary>
    TestResult RunOne(DeltinScript build, TestProvider test, HashSet<Rule> testRules)
    {
        var stopwatch = Stopwatch.StartNew();
        var log = new List<string>();
        var rules = build.WorkshopRules.Where(rule => rule == test.Rule || !testRules.Contains(rule)).ToList();
        var emulation = new EmulateScript(rules, IEmulateLogger.New(text =>
        {
            if (log.Count < 100) log.Add(text);
        }), new EmulateOptions { ForTests = true });
        for (int i = 0; i < test.Players; i++)
            emulation.AddPlayer(Tests.PlayerName(i), i == 0);

        string? failedName = _failed?.WorkshopVariable.Name;
        int limit = EmulateScript.TicksIn(Tests.MaxSeconds);
        while (true)
        {
            emulation.TickOne();
            TestResult Result(TestStatus status, string? message, AssertInfo? at = null) => new(status, message)
            {
                FailedAssert = at,
                Ticks = emulation.Ticks,
                Milliseconds = stopwatch.ElapsedMilliseconds,
                Stopped = emulation.Stopped.Where(stop => stop.Rule != test.Rule).Select(Describe).Distinct().ToList(),
                LeftOut = emulation.LeftOut.ToList(),
                Log = log
            };

            // An assert failed: which, and what with.
            if (failedName is not null && emulation.GetGlobalVariableValue(failedName) is { } failure && failure.CountOf() > 0)
            {
                int number = (int)failure.ValueInArray(0).AsNumber();
                var info = number >= 1 && number <= _compiled.Count ? _compiled[number - 1] : null;
                string? message = failure.ValueInArray(1).Text;
                bool kept = failure.CountOf() >= 4;
                return Result(TestStatus.Failed, info?.Failure(test.Name, message, kept ? failure.ValueInArray(2) : null, kept ? failure.ValueInArray(3) : null)
                    ?? $"Test \"{test.Name}\" failed" + (message is null ? "" : ": " + message), info);
            }

            // Its own actions failed: something the emulator can't do, or a loop that never waits.
            if (emulation.Stopped.FirstOrDefault(stop => stop.Rule == test.Rule) is RuleStop own)
                return own.Limit
                    ? Result(TestStatus.Failed, $"Test \"{test.Name}\" failed: {own.Reason}{Where(own)}")
                    : Result(TestStatus.CouldNotRun, $"Test \"{test.Name}\" couldn't run in the emulator: {own.Reason}{Where(own)}");

            if (!emulation.IsRunning(test.Rule!))
                return Result(TestStatus.Passed, null);
            if (emulation.Ticks >= limit)
                return Result(TestStatus.DidNotFinish, $"Test \"{test.Name}\" didn't finish: it was still running after {Tests.MaxSeconds} seconds of game time, which is as long as a test can run");
            if (emulation.ActionsRun > Tests.MaxActions)
                return Result(TestStatus.DidNotFinish, $"Test \"{test.Name}\" didn't finish: its game ran more than {Tests.MaxActions:N0} actions, which is as many as a test can");
        }
    }

    /// <summary>Where a rule failed, when it was a subroutine it called or its conditions.</summary>
    static string Where(RuleStop stop) =>
        stop.InConditions ? " (in its conditions)" : stop.Subroutine is { } subroutine ? $" (in the subroutine {subroutine.Subroutine ?? subroutine.Name})" : "";

    /// <summary>A project rule that stopped, for the test's notes.</summary>
    static string Describe(RuleStop stop) =>
        $"{(stop.Rule.RuleEvent == RuleEvent.Subroutine ? "The subroutine " + stop.Rule.Subroutine : "Rule \"" + stop.Rule.Name + "\"")}" +
        $"{(stop.Player is null ? "" : " for " + stop.Player.Describe())} stopped in the emulator: {stop.Reason}{Where(stop)}.";
}
