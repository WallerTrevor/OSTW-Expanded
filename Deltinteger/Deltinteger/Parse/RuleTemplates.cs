#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Parse.Variables.Build;
using Deltin.Deltinteger.Parse.Destructure;
using Deltin.Deltinteger.Parse.Tuples;
using Deltin.Deltinteger.Parse.Types;

namespace Deltin.Deltinteger.Parse;

/*
Rule templates (backlog #26): a rule written once and made into a rule for each value of a list as the code compiles.

    rule: "Buy {hero}" for (hero, spot, price) in [
        (Hero.Ana, Vector(10, 0, 5), 500),
        (Hero.Mercy, Vector(-4, 0, 12), 750)
    ]
    Event.OngoingPlayer
    if (IsButtonHeld(EventPlayer(), Button.Interact))
    if (DistanceBetween(EventPlayer(), spot) < 2)
    if (HeroOf(EventPlayer()) != hero)
    {
        ...
    }

makes the rules "Buy Ana" and "Buy Mercy". Each is the rule you'd write by hand: a name reads its value as a macro does,
so the value is written in wherever the name is used and nothing is kept in a variable. for hero in [...] gives each
value one name; for (hero, spot, price) in [...] takes each value apart, as foreach does (Destructuring.cs).

The list is worked out as the code compiles, so it is written out: [Hero.Ana, Hero.Mercy], or a macro holding one
(Hero[] Heroes: [Hero.Ana, Hero.Mercy];). A variable's list is only known when the game runs.

Each rule's name is the template's with {hero} replaced by that rule's value: an enum member gives its name (Ana,
Primary Fire), a number or a text as written, true or false. Any other value (a vector, a call) gives its place in the
list, from 1. A name with no {…} gets the first value's words after it: rule: "Buy" for hero in [...] makes "Buy Ana"
and "Buy Mercy", so no two rules share a name.

Team.team and Player.hero take each rule's team or player from a name whose values are written as a team (Team.Team1),
a hero (Hero.Ana) or a slot's number from 0 to 11. Like a Team or Player written out, they make the rules player rules
(Ongoing - Each Player) when no Event is written. Event and the rest are the same for every rule made.

Everything is checked once, on the template: the code lens counts what all its rules cost ("2 rules, 6 actions, ...").
*/

/// <summary>The rule templates of the compiled files, for the editor (UiCompile).</summary>
public class RuleTemplates : IComponent
{
    readonly List<RuleTemplate> _templates = new();
    public IReadOnlyList<RuleTemplate> All => _templates;
    public void Init(DeltinScript deltinScript) { }
    public void Add(RuleTemplate template) => _templates.Add(template);
}

/// <summary>A rule template's list and names, checked once. Each rule made binds the names to one value (<see cref="Bind"/>).</summary>
public class RuleTemplate
{
    public const string WrittenOut = "A rule template makes its rules as the code compiles, so its list is written out: [Hero.Ana, Hero.Mercy], or a macro holding one, as in Hero[] Heroes: [Hero.Ana, Hero.Mercy];";
    public const string InClass = "A rule template goes at the top of a file: a class's rule runs for its objects instead (rule for self, rule every 0.25)";
    public const string Empty = "The list is empty, so this template makes no rules";

    readonly ParseInfo _parseInfo;
    readonly RuleTemplateSyntax _syntax;
    readonly IExpression _list;
    readonly string _ruleName;
    /// <summary>The one name each value is given, or null when they are taken apart (<see cref="_pattern"/>).</summary>
    readonly Var? _name;
    readonly Pattern? _pattern;
    readonly List<Entry> _entries = new();
    RuleSettings? _settings;
    bool _resolved;

    /// <summary>Where the names are: the rule's conditions and actions are read in it.</summary>
    public Scope Scope { get; }
    /// <summary>The names, in order: hero, spot, price ('_' skips a value and names nothing).</summary>
    public IReadOnlyList<Var> Names { get; }
    /// <summary>The list's values, a rule for each; empty when the list isn't written out.</summary>
    public IReadOnlyList<Entry> Entries => _entries;
    /// <summary>Where the rule's 'rule' is written: the editor finds the template's rules by it.</summary>
    public Location RuleAt { get; }
    /// <summary>The macro whose value is the list (Hero[] Heroes: [...]), or null when it is written in the rule.</summary>
    public string? Macro { get; private set; }

    public RuleTemplate(ParseInfo parseInfo, Scope scope, RuleContext rule)
    {
        var syntax = rule.Template;
        var nameRange = rule.NameToken?.Range;
        _parseInfo = parseInfo;
        _syntax = syntax;
        _ruleName = rule.Name ?? "";
        RuleAt = parseInfo.Script.GetLocation(rule.RuleToken.Range);
        parseInfo.TranslateInfo.GetComponent<RuleTemplates>().Add(this);

        // The list first, in the rule's file: it can't read the names. Like a condition, it can't run actions.
        var callInfo = parseInfo.CurrentCallInfo;
        var listParseInfo = parseInfo.SetIsUsedAsValue(true).SetRestrictedCallHandler(IRestrictedCallHandler.New(restrictedCall =>
        {
            if (restrictedCall.CallType == RestrictedCallType.Action)
                restrictedCall.AddDiagnostic(parseInfo.Script.Diagnostics);
            else
                callInfo?.AddRestrictedCall(restrictedCall);
        }));
        _list = listParseInfo.GetExpression(scope, syntax.List);

        // Then the names, typed from the list's values.
        Scope = scope.Child();
        CodeType? valueType = null;
        var listType = _list.Type();
        if (listType is ArrayType { ArrayOfType: var ofType })
            valueType = ofType;
        else if (listType is not null && !CodeTypeHelpers.IsUnknown(listType) && !MissingVariable.Is(_list))
            parseInfo.Error($"A rule template makes a rule for each value of a list: {listType.GetName()} isn't one", syntax.List.Range);

        if (syntax.Pattern is not null)
        {
            _pattern = new Pattern(parseInfo, Scope, syntax.Pattern, namesOnly: true, inForeach: true, NameDocumentation());
            _pattern.Bind(parseInfo, valueType, null, syntax.List.Range);
            Names = _pattern.NewTargets().Select(target => target.Variable!).ToArray();
        }
        else
        {
            _name = new ForeachPartVariable(Scope, new NameHandler(parseInfo, syntax.Name), valueType ?? parseInfo.TranslateInfo.Types.Any()).GetVar();
            Names = [_name];
        }

        // {hero} in the name reads a name: it is a use of it, so its hover is the name's, Go to definition goes to where
        // the template gives it, and renaming hero renames it there too. One that isn't a name is kept as written.
        if (nameRange is not null)
            foreach (Match placeholder in Placeholder.Matches(_ruleName))
            {
                var named = Names.FirstOrDefault(name => name.Name == placeholder.Groups[1].Value);
                if (named is not null)
                {
                    if (InName(nameRange, placeholder.Groups[1]) is DocRange use)
                        named.GetDefaultInstance(null).Call(parseInfo, use);
                }
                else
                    parseInfo.Warning($"{placeholder.Value} isn't one of the template's names ({string.Join(", ", Names.Select(name => name.Name))}): the rules' names keep it as it is written", InName(nameRange, placeholder) ?? nameRange);
            }

        // The values, once the list is known: a macro's when its value is.
        Resolve(_list, written =>
        {
            if (written is CreateArrayAction array)
            {
                // A macro's list is written somewhere else: what is wrong with a value is shown on the list's name.
                bool here = ReferenceEquals(written, _list);
                if (!here)
                    Macro = MacroName(_list);
                for (int i = 0; i < array.Values.Length; i++)
                    _entries.Add(new Entry(array.Values[i], here ? array.ValueRanges[i] : syntax.List.Range, i + 1));
                if (array.Values.Length == 0)
                    parseInfo.Warning(Empty, syntax.List.Range);
            }
            else if (written is not null && !MissingVariable.Is(_list) && listType is ArrayType)
                parseInfo.Error(WrittenOut, syntax.List.Range);

            foreach (var entry in _entries)
            {
                entry.Parts = PartsOf(entry.Value);
                entry.Name = RuleName(entry);
            }
            _resolved = true;
            if (_settings is { } settings)
                ReadSettings(settings);
        });
    }

    /// <summary>The names a template's head gives, before they are made: the rule's settings may read them (Team.team).</summary>
    public static string[] NamesOf(RuleTemplateSyntax? syntax) => syntax switch
    {
        null => [],
        { Pattern: { } pattern } => NamesOf(pattern).ToArray(),
        { Name: { } name } => [name.Text],
        _ => []
    };

    static IEnumerable<string> NamesOf(DestructuringPattern pattern) => pattern.Elements.SelectMany(element =>
        element.Nested is not null ? NamesOf(element.Nested) :
        element.Name is not null && !element.IsSkip ? [element.Name.Text] : Enumerable.Empty<string>());

    /// <summary>Each rule's Team and Player when a name gives them (Team.team, Player.hero): its values must say which.</summary>
    public void ReadSettings(RuleSettings settings)
    {
        _settings = settings;
        if (!_resolved)
            return;

        foreach (var entry in _entries)
        {
            if (settings.TeamFromName?.Value?.Text is string teamName)
            {
                var member = Member(entry, teamName);
                if (member?.Enum.Name == "Team")
                    entry.Team = member.ToEnum<Team>();
                else
                    _parseInfo.Error($"Team.{teamName} gives each rule the team its {teamName} is: write it as Team.Team1, Team.Team2 or Team.All", entry.Range);
            }
            if (settings.PlayerFromName?.Value?.Text is string playerName)
            {
                var part = Part(entry, playerName);
                var member = Member(entry, playerName);
                // A hero (Player.Ana), or a slot's number (Player.Slot3): the filters are Slot0 to Slot11, so any other
                // number (12, -1, 1.5) is none.
                string? code = member?.Enum.Name == "Hero" ? member.CodeName() :
                    part is NumberAction number ? "Slot" + number.Value.ToString(CultureInfo.InvariantCulture) : null;
                if (code is not null && Enum.TryParse<PlayerSelector>(code, out var selector))
                    entry.Player = selector;
                // A hero newer than the rule filters this compiler knows.
                else if (member?.Enum.Name == "Hero")
                    _parseInfo.Error($"A rule's Player can't be {member.Name} yet: this compiler's list of players has no such hero", entry.Range);
                else
                    _parseInfo.Error($"Player.{playerName} gives each rule the player its {playerName} is: write it as a hero (Hero.Ana) or a slot's number from 0 to 11", entry.Range);
            }
        }
    }

    /// <summary>Gives the names this rule's value, in a rule being made (TranslateRule): each use of a name reads it.</summary>
    public void Bind(ActionSet actionSet, Entry entry)
    {
        var value = entry.Value.Parse(actionSet);
        if (_pattern is not null)
            _pattern.AddForeachValues(actionSet, value);
        else
            actionSet.IndexAssigner.Add(_name!, value);
    }

    /// <summary>Each name's part of a value, as written: the value itself for one name, a tuple's values for several.</summary>
    IExpression?[] PartsOf(IExpression value)
    {
        if (_pattern is null)
            return [value];
        var parts = new List<IExpression?>();
        Collect(_syntax.Pattern!, value, parts);
        return parts.ToArray();
    }

    static void Collect(DestructuringPattern pattern, IExpression? value, List<IExpression?> parts)
    {
        // A tuple's values as written, or a record's, given to new in the order it declares them.
        IExpression?[]? values = null;
        Resolve(value, written => values = written switch
        {
            TupleAction tuple => tuple.Values,
            CreateObjectAction creation when creation.Type() is DefinedStructInstance { Provider.IsRecord: true } => creation.Arguments,
            _ => null
        });
        for (int i = 0; i < pattern.Elements.Count; i++)
        {
            var element = pattern.Elements[i];
            var part = values is not null && values.Length == pattern.Elements.Count ? values[i] : null;
            if (element.Nested is not null)
                Collect(element.Nested, part, parts);
            else if (element.Name is not null && !element.IsSkip)
                parts.Add(part);
        }
    }

    IExpression? Part(Entry entry, string name)
    {
        int index = Names.Select(variable => variable.Name).ToList().IndexOf(name);
        return index >= 0 && index < entry.Parts.Length ? Resolved(entry.Parts[index]) : null;
    }

    ElementEnumMember? Member(Entry entry, string name) => Part(entry, name) is CallVariableAction { Calling: EnumValuePair pair } ? pair.Member : null;

    /// <summary>The rule's name: the template's, its {name}s replaced by the rule's values' words, or the first value's
    /// words after it when it has none.</summary>
    string RuleName(Entry entry)
    {
        string WordsOf(int index) => (index < entry.Parts.Length ? Words(Resolved(entry.Parts[index])) : null) ?? entry.Position.ToString(CultureInfo.InvariantCulture);

        if (!Placeholder.IsMatch(_ruleName))
            return _ruleName.Length == 0 ? WordsOf(0) : _ruleName + " " + WordsOf(0);

        return Placeholder.Replace(_ruleName, placeholder =>
        {
            int index = Names.Select(variable => variable.Name).ToList().IndexOf(placeholder.Groups[1].Value);
            return index < 0 ? placeholder.Value : WordsOf(index);
        });
    }

    /// <summary>What a value is called in a rule's name: an enum member's name, a number or a text as written, True or
    /// False; null for anything else.</summary>
    public static string? Words(IExpression? value) => value switch
    {
        CallVariableAction { Calling: EnumValuePair pair } => pair.Member.Name,
        CallVariableAction call when call.Type() is EnumType => call.Calling.Name,
        NumberAction number => number.Value.ToString(CultureInfo.InvariantCulture),
        StringAction { FormatParameters.Length: 0 } text => text.Value,
        BoolAction boolean => boolean.Value ? "True" : "False",
        _ => null
    };

    /// <summary>The name of the macro a list reads (Shop.Prices reads Prices).</summary>
    static string? MacroName(IExpression? list) => list switch
    {
        ExpressionTree tree => MacroName(tree.Result),
        CallVariableAction { Calling: VariableInstance { Var: { IsMacro: true } macro } } => macro.Name,
        _ => null
    };

    /// <summary>The value written: what an enum member's dots or a macro stand for.</summary>
    static IExpression? Resolved(IExpression? value)
    {
        IExpression? result = null;
        Resolve(value, written => result = written);
        return result;
    }

    /// <summary>Calls <paramref name="then"/> with the value written, through dots (Hero.Ana) and macros, once known.</summary>
    static void Resolve(IExpression? value, Action<IExpression?> then, int depth = 0)
    {
        switch (value)
        {
            case ExpressionTree tree when depth < 32:
                Resolve(tree.Result, then, depth + 1);
                break;
            case CallVariableAction { Calling: VariableInstance { Var: { IsMacro: true } macro } } when depth < 32:
                macro.ValueReady.OnReady(() => Resolve(macro.InitialValueExpression, then, depth + 1));
                break;
            default:
                then(value);
                break;
        }
    }

    static readonly Regex Placeholder = new(@"\{([A-Za-z_][A-Za-z0-9_]*)\}");

    /// <summary>Where a part of the rule's name is written: the name is its token's text without the quotes, on one
    /// line (null if the token isn't).</summary>
    static DocRange? InName(DocRange nameRange, Capture part)
    {
        if (nameRange.Start.Line != nameRange.End.Line)
            return null;
        int start = nameRange.Start.Character + 1 + part.Index;
        return new DocRange(new DocPos(nameRange.Start.Line, start), new DocPos(nameRange.Start.Line, start + part.Length));
    }

    /// <summary>A value of the list: a rule is made for it.</summary>
    public class Entry(IExpression value, DocRange range, int position)
    {
        public IExpression Value { get; } = value;
        /// <summary>Where it is written, or the list's name when a macro holds it.</summary>
        public DocRange Range { get; } = range;
        /// <summary>Its place in the list, from 1.</summary>
        public int Position { get; } = position;
        /// <summary>Each name's part of it as written, in the order of <see cref="Names"/>, or null when not written out.</summary>
        public IExpression?[] Parts { get; set; } = [];
        /// <summary>The name of the rule made for it.</summary>
        public string Name { get; set; } = "";
        /// <summary>The rule's Team and Player, when a name gives them.</summary>
        public Team? Team { get; set; }
        public PlayerSelector? Player { get; set; }
    }

    /// <summary>What a name's hover says.</summary>
    static MarkupBuilder NameDocumentation() => new MarkupBuilder().Add("A value of the template's list: each rule made has its own, written in where this name is used.");

    /// <summary>A name the head gives (for hero in ...).</summary>
    sealed class NameHandler(ParseInfo parseInfo, Token name) : IVarContextHandler
    {
        public ParseInfo ParseInfo { get; } = parseInfo;
        public Location GetDefineLocation() => ParseInfo.Script.GetLocation(name.Range);
        public string GetName() => name.Text;
        public DocRange GetNameRange() => name.Range;
        public void GetComponents(VariableComponentCollection componentCollection, VariableSetKind variableSetKind) { }
        public IParseType? GetCodeType() => null;
        public DocRange? GetTypeRange() => null;
        public MarkupBuilder Documentation() => NameDocumentation();
    }
}
