using System.Diagnostics;
using System.Text.RegularExpressions;
using Deltin.Deltinteger;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.Parse;
using Deltin.Deltinteger.Parse.Settings;

namespace Deltinteger.Tests;

static class TestUtils
{
    public const string HostName = "host";

    public static void Setup()
    {
        LoadData.LoadFromFileSystem();
    }

    public static CompileResult Compile(string text,
        bool classGenerations = false,
        ReferenceValidationType referenceValidationStrategy = ReferenceValidationType.Subroutine,
        string? variablePrefix = null,
        string[]? symbols = null,
        string[]? maps = null)
    {
        Setup();
        var d = new Diagnostics();
        var ds = new DeltinScript(new(d, text)
        {
            SourcedSettings = new(null, new()
            {
                CompileMiscellaneousComments = false,
                CStyleWorkshopOutput = true,
                OptimizeOutput = false,
                AbortOnError = true,
                TrackClassGenerations = classGenerations,
                LogDeleteReferenceZero = classGenerations,
                GlobalReferenceValidation = classGenerations,
                ReferenceValidationType = referenceValidationStrategy,
                VariablePrefix = variablePrefix,
                Symbols = symbols?.ToList(),
                Maps = maps?.ToList()
            })
        });
        return new(ds.WorkshopCode, d, ds.WorkshopRules);
    }

    public static void UnitTest(string code, params (string[] Formats, (string Variable, double Value)[] Asserts)[] variants)
    {
        foreach (var (formats, asserts) in variants)
        {
            var compile = code;
            for (int i = 0; i < formats.Length; i++)
                compile = compile.Replace($"{{{i}}}", formats[i]);

            var emulation = Compile(compile).AssertOk().EmulateTick();

            foreach (var (emulatedVariable, expectedValue) in asserts)
                emulation.AssertVariable(emulatedVariable, expectedValue);
        }
    }

    /// <summary>Sends OW code through OSTW and determines if it comes out unscathed.</summary>
    /// <param name="filename">The file name of the workshop code.</param>
    public static void AtomizeAndReconstruct(string filename)
    {
        Setup();
        string text = File.ReadAllText(filename);
        var (compiled, diagnostics, _) = Compile(text);

        Assert.IsFalse(diagnostics.ContainsErrors());

        // Remove all whitespace and trailing zeros in numbers
        // Parentheses are also ignored because ostw doesn't bother with some optional groupings
        // that code from overwatch includes. Unfortunately this means any issues with precedence
        // will not be caught by any test calling this function.
        var r = new Regex(@"\s+|\(|\)|(([0-9]+\.[0-9]*?[1-9])|([0-9]+)\.)0+(?=[^0-9]|$)", RegexOptions.Multiline);
        var textNoWs = r.Replace(text, "$2$3").ToLower();
        var compiledNoWs = r.Replace(compiled, "$2$3").ToLower();

        for (int i = 0; i < textNoWs.Length && i < compiledNoWs.Length; i++)
        {
            if (textNoWs[i] != compiledNoWs[i])
            {
                const int showRange = 30;
                Assert.Fail("Input text and compiled text are different. Change starts at {0}. Compare:\n\"{1}\"\n\"{2}\")",
                    i,
                    textNoWs[(i - showRange)..(i + showRange)],
                    compiledNoWs[(i - showRange)..(i + showRange)]);
            }
        }
        Assert.AreEqual(textNoWs.Length, compiledNoWs.Length, "Input workshop text and compiled text have different lengths");
    }
}

readonly record struct CompileResult(string Code, Diagnostics Diagnostics, List<Rule> Rules)
{
    /// <summary>Ensures that the compilation was successful and without errors.</summary>
    /// <returns>Self</returns>
    public readonly CompileResult AssertOk()
    {
        var error = Diagnostics.FindFirstError();
        Assert.IsNull(error, $"Unexpected error while compiling: {error?.message}");
        return this;
    }

    /// <summary>Tests if the provided text is within any of the diagnostics resulting from the compilation.</summary>
    /// <param name="text">The substring that is searched within every diagnostic.</param>
    /// <returns>Self</returns>
    public readonly CompileResult AssertSearchError(string text)
    {
        Assert.IsTrue(Diagnostics.Enumerate().Any(diagnostic => diagnostic.message.Contains(text)), $"Failed to find error with text '{text}'");
        return this;
    }

    /// <summary>Searches the compiled code for the provided text.</summary>
    /// <param name="text">The substring that is searched within the compiled code.</param>
    /// <returns>Self</returns>
    public readonly CompileResult AssertText(string text)
    {
        Assert.IsTrue(Code.Contains(text), $"Compiled code does not contain \"${text}\"");
        return this;
    }

    /// <summary>No warnings: the messages of any there are.</summary>
    public readonly CompileResult AssertNoWarnings()
    {
        var warnings = Diagnostics.Enumerate().Where(diagnostic => diagnostic.severity == Deltin.Deltinteger.LanguageServer.Diagnostic.Warning).Select(diagnostic => diagnostic.message).ToArray();
        Assert.AreEqual(0, warnings.Length, "Unexpected warnings: " + string.Join(" | ", warnings));
        return this;
    }

    /// <summary>The compiled code does not contain the text.</summary>
    public readonly CompileResult AssertNoText(string text)
    {
        Assert.IsFalse(Code.Contains(text), $"Compiled code contains \"{text}\"");
        return this;
    }

    /// <summary>Begins an emulation session and executes a single tick.</summary>
    /// <returns>Self</returns>
    public readonly TickEmulationResult EmulateTick(EmulateTickSettings settings = default)
    {
        var emulation = Emulate(players: settings.WithHostPlayer is true ? [TestUtils.HostName] : []);
        return emulation.Tick();
    }

    /// <summary>Begins an emulation session without running a tick: run them with Tick or RunFor.</summary>
    /// <param name="options">Choices for workshop behavior the emulator can't be sure of.</param>
    /// <param name="players">Players in the game: one named "host" is the host.</param>
    public readonly TickEmulationResult Emulate(EmulateOptions? options = null, params string[] players)
    {
        AssertOk();

        var log = new EmulationLog();
        var emulation = new EmulateScript(Rules, IEmulateLogger.New(text =>
        {
            Debug.WriteLine(text);
            if (text.Contains("[BREAK]"))
                Debugger.Break();
            log.Text += text;
        }), options);

        foreach (var player in players)
            emulation.AddPlayer(player, player == TestUtils.HostName);

        return new(emulation, log, RuleTickResult.Ok);
    }
}

readonly record struct EmulateTickSettings(bool? WithHostPlayer);

/// <summary>What the emulated rules logged.</summary>
class EmulationLog
{
    public string Text { get; set; } = string.Empty;
}

readonly record struct TickEmulationResult(EmulateScript Emulation, EmulationLog EmulationLog, RuleTickResult Result)
{
    /// <summary>What the rules logged, so far.</summary>
    public string Log => EmulationLog.Text;

    /// <summary>Runs ticks, failing if one goes wrong (such as a loop that never waits).</summary>
    public readonly TickEmulationResult Tick(int count = 1)
    {
        var result = Emulation.Tick(count);
        Assert.AreEqual(RuleTickResult.Ok, result, $"The emulation went wrong after {Emulation.Ticks} ticks");
        return this with { Result = result };
    }

    /// <summary>Runs the ticks that make up some time.</summary>
    public readonly TickEmulationResult RunFor(double seconds) => Tick(EmulateScript.TicksIn(seconds));

    /// <summary>Sets a global variable, as if a rule did between ticks.</summary>
    public readonly TickEmulationResult SetVariable(string name, EmulateValue value)
    {
        Emulation.SetGlobalVariableValue(name, value);
        return this;
    }

    /// <summary>A player joins.</summary>
    public readonly TickEmulationResult AddPlayer(string name)
    {
        Emulation.AddPlayer(name, name == TestUtils.HostName);
        return this;
    }

    /// <summary>A player leaves: their rules stop, and Player Left Match rules run for them from the next tick.</summary>
    public readonly TickEmulationResult RemovePlayer(string name)
    {
        Emulation.RemovePlayer(name);
        return this;
    }

    /// <summary>Sets a player variable, as if a rule did between ticks.</summary>
    public readonly TickEmulationResult SetPlayerVariable(string playerName, string variableName, EmulateValue value)
    {
        Emulation.SetPlayerVariableValue(playerName, variableName, value);
        return this;
    }

    /// <summary>Turns a player: Horizontal and Vertical Facing Angle Of, in degrees (vertical is positive looking down).</summary>
    public readonly TickEmulationResult SetFacing(string playerName, double horizontal, double vertical)
    {
        Emulation.SetFacing(playerName, horizontal, vertical);
        return this;
    }

    /// <summary>A player holds a button down, or lets it go (Is Button Held): by its workshop name, Interact.</summary>
    public readonly TickEmulationResult HoldButton(string playerName, string button, bool held = true)
    {
        Emulation.HoldButton(playerName, button, held);
        return this;
    }

    public readonly TickEmulationResult AssertVariable(string name, EmulateValue value)
    {
        var actual = Emulation.GetGlobalVariableValue(name);
        Assert.IsTrue(EmulateValue.AreEqual(actual, value), $"'{name}' has incorrect value. Got {actual}, expected {value}");
        return this;
    }

    public readonly TickEmulationResult AssertVariable(string name, EmulateValue[] values)
    {
        var value = EmulateValue.From(values);
        return AssertVariable(name, value);
    }

    /// <summary>A number close to a value: for times, which ticks of 0.016 seconds round.</summary>
    public readonly TickEmulationResult AssertVariableNear(string name, double value, double tolerance = 0.002)
    {
        var actual = Emulation.GetGlobalVariableValue(name);
        Assert.IsTrue(Math.Abs(actual.AsNumber() - value) <= tolerance, $"'{name}' has incorrect value. Got {actual}, expected {value} (give or take {tolerance})");
        return this;
    }

    public readonly TickEmulationResult AssertPlayerVariable(string playerName, string variableName, EmulateValue value)
    {
        var actual = Emulation.GetPlayerVariableValue(playerName, variableName);
        if (actual is null)
            Assert.Fail($"There is no player named '${playerName}' in the emulation.");

        Assert.IsTrue(EmulateValue.AreEqual(actual, value), $"'{playerName}.${variableName}' has incorrect value. Got {actual}, expected {value}");
        return this;
    }

    /// <summary>Whether a subroutine started with Start Rule runs, for a player or (without one) for the game.</summary>
    public readonly TickEmulationResult AssertSubroutineRunning(string subroutine, bool running, string? playerName = null)
    {
        Assert.AreEqual(running, Emulation.IsSubroutineRunning(subroutine, playerName),
            $"The subroutine '{subroutine}'{(playerName is null ? "" : " for " + playerName)} should {(running ? "" : "not ")}be running after {Emulation.Ticks} ticks");
        return this;
    }

    /// <summary>How many entities (effects, texts...) the rules made and did not destroy: of a kind ("Effect",
    /// "HUD Text"...), or of every kind.</summary>
    public readonly TickEmulationResult AssertEntities(int count, string? kind = null)
    {
        Assert.AreEqual(count, Emulation.Entities.Count(kind),
            $"Entities left{(kind is null ? "" : " (" + kind + ")")} after {Emulation.Ticks} ticks: [{string.Join(", ", Emulation.Entities.Describe())}]");
        return this;
    }

    public readonly TickEmulationResult AssertSearchLog(string text)
    {
        Assert.IsTrue(Log.Contains(text), $"Missing text '{text}' in output log");
        return this;
    }
}
