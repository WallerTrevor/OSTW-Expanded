#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Emulator;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Parse.Sequences;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// Asserts (backlog #30): <c>assert(hp >= 0, "Health can't go below zero");</c> in the game's own code (rules, functions,
/// methods, subroutines, sequences...), as in tests (Tests.cs).
///   - A debug build, one whose symbols have DEBUG (ds.toml's symbols, Directives.cs), checks it where it is: when the
///     condition is false, it logs "Check failed: Health can't go below zero. hp >= 0 (hp is -5) at main.ostw line 12" to
///     the Inspector and shows it to every player as a small message, and the game goes on. A comparison's sides that
///     aren't written out are read again for the message (the same tick, with no action between), except a side that
///     uses a random value, which would be another value.
///   - A release build (without DEBUG) leaves it out: nothing is compiled, not even its condition (FunctionInvokeResult),
///     and what only such asserts use doesn't count (DeltinScript.CountsUses), so the workshop code is the same as
///     without them. Its condition is still analyzed, for its errors, hovers and renames. VS Code shows it faded, as it
///     does lines an #if leaves out (LeftOutHints).
///   - The test build (Tests.cs) checks every assert: a test's own fails the test and ends it; one in the game's code fails
///     the test that runs it, and the game goes on to the end of the tick, when the test ends.
/// What a debug build's asserts cost is told: each one's elements in its hover and the editor, and all of them together.
/// assert is the project's own when it has one: the built-in is found only when the name isn't (ParseInfo.GetVariable).
/// </summary>
public class AssertsComponent : IComponent
{
    /// <summary>The symbol of a build that checks the game's asserts.</summary>
    public const string Symbol = "DEBUG";
    /// <summary>The characters a custom string holds at most.</summary>
    public const int StringLength = 128;
    public const string LeftOutHint = "Left out of this build: the game's asserts are checked in builds with DEBUG, which ds.toml's symbols set";

    DeltinScript _deltinScript = null!;
    readonly List<AssertInfo> _asserts = [];

    /// <summary>assert(condition, message): the one method every assert calls, in the game's code and in tests.</summary>
    public FuncMethod Method { get; private set; } = null!;
    /// <summary>What the name assert finds when the project has none of its own (ParseInfo.GetVariable).</summary>
    public MethodGroup Group { get; private set; } = null!;
    /// <summary>Every assert, the game's and tests', in the order they were analyzed.</summary>
    public IReadOnlyList<AssertInfo> All => _asserts;
    /// <summary>The game's asserts: those not in a test.</summary>
    public IEnumerable<AssertInfo> Game => _asserts.Where(info => info.Test is null);
    /// <summary>Whether the build has DEBUG, which checks the game's asserts.</summary>
    public bool IsDebug => _deltinScript.ParserSettings.Symbols.Contains(Symbol);
    /// <summary>Whether the game's asserts are compiled: in a debug build, and in the test build (Tests.cs).</summary>
    public bool Checked => IsDebug || _deltinScript.TestBuild;
    /// <summary>The elements the game's asserts add to this build's workshop code.</summary>
    public int Elements => Game.Sum(info => info.Elements);

    public void Init(DeltinScript deltinScript)
    {
        _deltinScript = deltinScript;
        Method = new FuncMethodBuilder()
        {
            Name = "assert",
            Documentation = "Checks that a value is true here. " +
                "In a test, a false one fails the test, with the values of a comparison's sides, and ends it. " +
                "In the game's code, builds with DEBUG (ds.toml's symbols) check it: a false one logs \"Check failed: ...\" to the Inspector " +
                "and shows it to every player, with the values of a comparison's sides, and the game goes on. Builds without DEBUG leave it out, " +
                "condition and all. Tests check it always: a false one fails the test that runs it.",
            Parameters = [
                new AssertCondition(this, deltinScript.Types),
                new CodeParameter("message", "What it checks, said when it fails.", deltinScript.Types.String(), IVariableDefault.FromWorkshopValue(Element.Null()))
            ],
            Action = Compile
        };
        Group = new MethodGroup("assert", [Method]);
    }

    internal AssertInfo Add(AssertInfo info)
    {
        _asserts.Add(info);
        info.Test?.Add(info);
        return info;
    }

    /// <summary>Whether <paramref name="method"/> is the built-in assert.</summary>
    internal static bool Is(DeltinScript deltinScript, IMethod? method) =>
        method is FuncMethod && deltinScript.IsComponent<AssertsComponent>(out var asserts) && method == asserts.Method;

    /// <summary>Whether a call of <paramref name="methods"/> is the built-in assert in the game's code of a build that leaves
    /// it out: what it uses doesn't count (MethodGroupInvokeInfo.Choose).</summary>
    internal static bool LeavesOut(ParseInfo parseInfo, IMethod[] methods) =>
        methods.Length == 1 && Is(parseInfo.TranslateInfo, methods[0]) && parseInfo.Test is null && !parseInfo.TranslateInfo.GetComponent<AssertsComponent>().Checked;

    /// <summary>Whether a call of <paramref name="method"/> compiles to nothing: the built-in assert in a build that leaves the
    /// game's out (FunctionInvokeResult.Parse). A test's asserts compile only in the test build, which checks them all.</summary>
    internal static bool LeftOut(DeltinScript deltinScript, IMethod? method) =>
        Is(deltinScript, method) && !deltinScript.GetComponent<AssertsComponent>().Checked;

    IWorkshopTree Compile(ActionSet actionSet, MethodCall call)
    {
        var info = call.AdditionalParameterData[0] as AssertInfo;
        // In the test build, a false assert fails the test (Tests.cs).
        if (_deltinScript.TestBuild)
            _deltinScript.GetComponent<TestsComponent>().CompileAssert(actionSet, info, call.Get(0), call.ParameterValues[1]);
        else
            CompileCheck(actionSet, info, call.Get(0), call.ParameterValues[1]);
        return null!;
    }

    /// <summary>A debug build's assert: If(Not(condition)), Log To Inspector(text), Small Message(All Players(All Teams),
    /// text), End. What it adds is counted for its hover and the editor.</summary>
    /// <remarks>A side is read again in the text, not kept in a variable: the If and the text run in the same tick with
    /// no action between, so it is the value the condition had, unless it is random.</remarks>
    void CompileCheck(ActionSet actionSet, AssertInfo? info, Element condition, IWorkshopTree message)
    {
        // A comparison tells its sides' values, read again: not one written out, nor a random one, which would differ.
        IWorkshopTree? left = null, right = null;
        if (info?.Operator is not null && condition is { Function.Name: "Compare" })
        {
            if (!info.LeftIsLiteral && !SequenceProvider.UsesRandom(condition.ParameterValues[0]))
                left = condition.ParameterValues[0];
            if (!info.RightIsLiteral && !SequenceProvider.UsesRandom(condition.ParameterValues[2]))
                right = condition.ParameterValues[2];
        }

        // A condition the compiler works out (Optimize.cs) needs no If: an assert that always holds adds nothing, and one
        // that never does, like assert(false, "Never here"), tells it each time it is reached.
        var fails = Element.Not(condition);
        bool? always = _deltinScript.Settings.OptimizeOutput && fails.Optimized().TryGetConstant(out bool constant) ? constant : null;
        Element[] tell = [
            Element.LogToInspector(CheckText(info, message, left, right)),
            Element.Part("Small Message", Element.Part("All Players"), CheckText(info, message, left, right))
        ];
        Element[] actions = always switch
        {
            false => [],
            true => tell,
            null => [Element.If(fails), .. tell, Element.End()]
        };
        foreach (var action in actions)
            actionSet.AddAction(action);

        if (info is not null)
        {
            info.Compiled++;
            info.Elements += actions.Sum(action => (_deltinScript.Settings.OptimizeOutput ? action.Optimized() : action).ElementCount());
        }
    }

    /// <summary>The text of a failed check: "Check failed: [message. ]condition (side is value, ...) at file line n", in
    /// custom strings of 128 characters at most, 3 values each, joined.</summary>
    internal static IWorkshopTree CheckText(AssertInfo? info, IWorkshopTree message, IWorkshopTree? left, IWorkshopTree? right)
    {
        var text = new WorkshopText();
        text.Add("Check failed: ");

        // A message written out is part of the text, a sentence; one worked out is a value. assert(false) has nothing
        // more to say: it fails wherever it is reached.
        bool reached = info?.Reached ?? false;
        string? written = message is StringElement { Localized: false } literal && literal.IndexOfLastNotNullParameter() == -1 ? (literal.Value ?? "").Trim() : null;
        if (written is { Length: > 0 })
            text.AddWritten(reached ? written : Tests.Sentence(written) + " ");
        // A message of only spaces says nothing, as one not given.
        else if (written is null && message is not Element { Function.Name: "Null" })
        {
            text.AddValue(message);
            if (!reached) text.Add(". ");
        }
        else if (reached)
            text.Add($"reached assert({info!.Condition})");

        if (!reached)
            text.Add(info?.Condition ?? "the condition");
        var sides = new List<(string Name, IWorkshopTree Value)>();
        if (left is not null && info?.Left is not null) sides.Add((info.Left, left));
        if (right is not null && info?.Right is not null) sides.Add((info.Right, right));
        for (int i = 0; i < sides.Count; i++)
        {
            text.Add(i == 0 ? " (" : ", ");
            text.Add(sides[i].Name + " is ");
            text.AddValue(sides[i].Value);
        }
        if (sides.Count > 0)
            text.Add(")");

        if (info is not null)
        {
            string file = Path.GetFileName(info.Script.Uri.LocalPath);
            text.Add($" at {(file.Length == 0 ? "" : file + " ")}line {(info.CallRange ?? info.Range).Start.Line + 1}");
        }
        return text.Build();
    }

    /// <summary>After the build: each assert's hover, saying whether the build checks it and what it costs.</summary>
    internal void Finish()
    {
        foreach (var info in _asserts)
            if (info.CallRange is not null)
                info.Script.AddHover(info.CallRange, Label(info));
    }

    MarkupBuilder Label(AssertInfo info)
    {
        var label = IMethod.DefaultLabel(_deltinScript, new LabelInfo()
        {
            IncludeDocumentation = true,
            IncludeParameterNames = true,
            IncludeParameterTypes = true,
            IncludeReturnType = true
        }, Method);
        if (info.Test is not null)
            return label;
        if (!Checked)
            return label.NewSection().Add("Left out of this build: it doesn't have DEBUG.");
        return label.NewSection().Add("Checked in this build, which has DEBUG" +
            (info.Compiled == 0 ? "." : $": {info.Elements} {(info.Elements == 1 ? "element" : "elements")}" + (info.Compiled > 1 ? $", compiled {info.Compiled} times." : ".")));
    }

    /// <summary>The ranges of the game's asserts this build leaves out, which VS Code shows faded (LeftOutHints).</summary>
    public IEnumerable<(ScriptFile Script, DocRange Range)> LeftOutRanges() => Checked ? [] :
        Game.Where(info => info.CallRange is not null).Select(info => (info.Script, info.CallRange!));
}

/// <summary>
/// An assert: where its condition is and its text, for the message when it fails. For a comparison, its sides and
/// operator, and whether each is written out (8, "text"), which the message doesn't repeat. Test is the test it is in, or
/// null for the game's code. In the test build, whether its sides' values were kept (a comparison that compiles to a
/// Compare); in a debug build, the times it was compiled (once for each call of a function it is in) and the elements
/// they added.
/// </summary>
public class AssertInfo(TestProvider? test, ScriptFile script, DocRange range, string condition)
{
    public TestProvider? Test { get; } = test;
    public ScriptFile Script { get; } = script;
    public DocRange Range { get; } = range;
    public string Condition { get; } = condition;
    /// <summary>The call's range, assert(...) whole: its hover, and where VS Code fades it when the build leaves it out.</summary>
    public DocRange? CallRange { get; set; }
    public string? Left { get; init; }
    public string? Right { get; init; }
    public string? Operator { get; init; }
    public bool LeftIsLiteral { get; init; }
    public bool RightIsLiteral { get; init; }
    public bool ValuesKept { get; set; }
    public int Compiled { get; set; }
    public int Elements { get; set; }
    /// <summary>assert(false), written out: it fails wherever it is reached, so the message tells no condition.</summary>
    public bool Reached => Condition is "false";

    /// <summary>The message when it fails in the test <paramref name="testName"/>: the assert's message, then the condition
    /// and the values of its sides.</summary>
    public string Failure(string testName, string? message, EmulateValue? left, EmulateValue? right)
    {
        string text = $"Test \"{testName}\" failed: ";
        if (Reached)
            return text + (string.IsNullOrWhiteSpace(message) ? $"it reached assert({Condition})" : message.Trim());
        if (!string.IsNullOrWhiteSpace(message))
        {
            message = message.Trim();
            text += message + (message.EndsWith('.') || message.EndsWith('!') || message.EndsWith('?') ? " " : ". ");
        }
        text += Condition + " is false";
        if (ValuesKept && left is not null && right is not null && Left is not null && Right is not null)
        {
            var sides = new List<string>();
            if (!LeftIsLiteral) sides.Add(Left + " is " + left.Describe());
            if (!RightIsLiteral) sides.Add(Right + " is " + right.Describe());
            if (sides.Count > 0) text += " (" + string.Join(", ", sides) + ")";
        }
        return text;
    }
}

/// <summary>The condition of assert(...): what is written, kept for the message when it fails.</summary>
class AssertCondition(AssertsComponent asserts, ITypeSupplier types) : CodeParameter("condition", "What should be true here. A comparison (==, !=, <, <=, >, >=) tells the values of its sides when it fails.", types.Boolean())
{
    public override object? Validate(ParseInfo parseInfo, IExpression value, DocRange valueRange, object additionalData)
    {
        base.Validate(parseInfo, value, valueRange, additionalData);
        if (valueRange is null) return null;
        string text = Tests.OneLine(Tests.TextOf(parseInfo.Script.Document.GetContent(), valueRange) ?? value.ToString() ?? "the condition");
        if (value is OperatorAction { Syntax: { } syntax } && syntax.Operator.Text is "==" or "!=" or "<" or "<=" or ">" or ">=")
        {
            string Side(IParseExpression side) => Tests.OneLine(Tests.TextOf(parseInfo.Script.Document.GetContent(), side.Range) ?? side.ToString() ?? "");
            return asserts.Add(new AssertInfo(parseInfo.Test, parseInfo.Script, valueRange, text)
            {
                Left = Side(syntax.Left),
                Right = Side(syntax.Right),
                Operator = syntax.Operator.Text,
                LeftIsLiteral = Tests.IsLiteral(syntax.Left),
                RightIsLiteral = Tests.IsLiteral(syntax.Right)
            });
        }
        return asserts.Add(new AssertInfo(parseInfo.Test, parseInfo.Script, valueRange, text));
    }
}

/// <summary>Text with values in it, as the workshop takes it: custom strings of 128 characters at most with 3 values
/// each, joined. Quotes and backslashes are escaped (\" and \\), and an escape is never split between two strings.</summary>
class WorkshopText
{
    // Each part: a character as the workshop writes it (an escape is one), or a value.
    readonly List<(string? Text, IWorkshopTree? Value)> _parts = [];

    /// <summary>Text as it reads: quotes and backslashes are escaped, and braces, which would read as {0}, are parentheses.</summary>
    public void Add(string text)
    {
        foreach (char character in text)
            _parts.Add((character switch { '"' => "\\\"", '\\' => "\\\\", '{' => "(", '}' => ")", _ => character.ToString() }, null));
    }

    /// <summary>Text already as the workshop writes it, escaped: a string written in the code.</summary>
    public void AddWritten(string text)
    {
        for (int i = 0; i < text.Length; i++)
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                _parts.Add((text.Substring(i, 2), null));
                i++;
            }
            else
                _parts.Add((text[i] switch { '{' => "(", '}' => ")", _ => text[i].ToString() }, null));
    }

    public void AddValue(IWorkshopTree value) => _parts.Add((null, value));

    public IWorkshopTree Build()
    {
        var strings = new List<IWorkshopTree>();
        var current = new StringBuilder();
        var values = new List<IWorkshopTree>();
        foreach (var (text, value) in _parts)
        {
            if (current.Length + (text?.Length ?? 3) > AssertsComponent.StringLength || (value is not null && values.Count == 3))
                Flush();
            if (value is not null)
            {
                current.Append('{').Append(values.Count).Append('}');
                values.Add(value);
            }
            else
                current.Append(text);
        }
        Flush();
        return StringElement.Join(strings.ToArray());

        void Flush()
        {
            if (current.Length == 0) return;
            strings.Add(new StringElement(current.ToString(), values.ToArray()));
            current.Clear();
            values.Clear();
        }
    }
}
