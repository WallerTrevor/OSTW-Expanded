#nullable enable
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Types;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse;

// Tags: a word with @ before a globalvar, a playervar or a macro outside classes, that does a common workshop job for it.
//
//   @Setting("Zombies", "Starting wave", min: 1, max: 50) globalvar Number startWave = 1;
//
// makes the value a lobby setting whose default is the value given: Workshop Setting Integer(Custom String("Zombies"),
// Custom String("Starting wave"), 1, 1, 50, 0), set in the Initial Global rule as any first value is. A Number is
// Workshop Setting Integer, or Workshop Setting Real when one of its numbers is written with a point (1.0); a Boolean is
// a toggle, a Hero a choice of hero, and one of the project's enums a choice of its members (the setting gives the
// chosen member's place, which is the member itself for an enum numbered 0, 1, 2...). On a macro there is no variable:
// each use is the setting. The name defaults to the variable's, in words (startWave: "Start Wave"), and settings are
// sorted in the order they are declared, unless order: says otherwise.
//
//   @Hud("Wave") globalvar Number wave;
//
// shows the value on the screen, "Wave: 3": one HUD text made in the Initial Global rule, reevaluated so it keeps up.
// For a player variable each player sees their own (Local Player). location: is Left (the default), Top or Right.
//
//   @Inspect playervar Number gold;
//
// logs each assignment in the code (=, +=, ++...) to the Workshop Inspector: "wave = 3", "trey.gold = 5".
//
//   @Packed playervar Boolean hasKey;   @Packed(0, 15) playervar Number level;
//
// keeps the value in a few bits of a workshop variable it shares with other packed variables (Packing.cs).
//
//   @Compressed globalvar Vector[] spawns = [Vector(12.5, 0, -40.25), ...];
//
// keeps an array written out as text, decompressed into the variable at the start of the game (Compression.cs).

/// <summary>The tags there are.</summary>
public enum TagKind
{
    Setting,
    Hud,
    Inspect,
    Packed,
    Compressed
}

/// <summary>A tag before a declaration (@Setting, @Hud or @Inspect), as a component of the variable.</summary>
public class TagComponent(TagKind kind, TagSyntax syntax) : IVariableComponent
{
    public TagKind Kind => kind;
    public TagSyntax Syntax => syntax;
    public DocRange Range => syntax.Range;
    public bool WasRejected { get; set; }

    public string RejectMessage() => kind switch
    {
        TagKind.Setting => "@Setting goes on a globalvar, a playervar or a macro outside classes",
        TagKind.Packed => PackedVariables.Place,
        TagKind.Compressed => CompressedVariables.Place,
        _ => $"@{kind} goes on a globalvar or a playervar"
    };

    public bool CheckConflicts(VariableComponentCollection componentCollection) => true;
    public void Validate(VariableComponentCollection componentCollection) { }
    public void Apply(VarInfo varInfo) => varInfo.Tags.Add(this);

    /// <summary>A component for each tag. A tag there is no such tag as, or one given twice, is an error.</summary>
    public static void AddAll(ParseInfo parseInfo, List<TagSyntax> tags, VariableComponentCollection components)
    {
        var given = new HashSet<TagKind>();
        foreach (var tag in tags)
        {
            if (tag.Name is null)
                continue;
            string name = tag.Name.Text;
            TagKind? kind = name switch
            {
                "Setting" => TagKind.Setting,
                "Hud" => TagKind.Hud,
                "Inspect" => TagKind.Inspect,
                "Packed" => TagKind.Packed,
                "Compressed" => TagKind.Compressed,
                _ => null
            };

            if (kind is null)
            {
                string? meant = new[] { "Setting", "Hud", "Inspect", "Packed", "Compressed" }.FirstOrDefault(known => string.Equals(known, name, System.StringComparison.OrdinalIgnoreCase));
                parseInfo.Error(meant is not null
                    ? $"There is no tag @{name}: did you mean @{meant}?"
                    : $"There is no tag @{name}: the tags are @Setting, @Hud, @Inspect, @Packed and @Compressed", tag.Name.Range);
            }
            else if (!given.Add(kind.Value))
                parseInfo.Error($"@{name} is given twice", tag.Range);
            else
                components.AddComponent(new TagComponent(kind.Value, tag));

            // A known tag reads as a keyword, and says what it does on hover.
            if (kind is not null)
            {
                var range = tag.At.Range.Start + tag.Name.Range.End;
                parseInfo.Script.AddToken(range, SemanticTokenType.Keyword);
                parseInfo.Script.AddHover(range, Documentation(kind.Value));
            }
        }
    }

    static MarkupBuilder Documentation(TagKind kind) => kind switch
    {
        TagKind.Setting => new MarkupBuilder().StartCodeLine().Add("@Setting(category, name, min: …, max: …, order: …)").EndCodeLine().NewSection()
            .Add("Makes the value a lobby setting, which the host can change in the lobby's Workshop settings; the value given is its default. "
                + "A Number is a whole-number setting, or a real-number one when one of its numbers is written with a point (1.0); a Boolean is a toggle, "
                + "a Hero a choice of hero, and one of your enums a choice of its members. The name defaults to the variable's, in words."),
        TagKind.Hud => new MarkupBuilder().StartCodeLine().Add("@Hud(label, location: Left | Top | Right)").EndCodeLine().NewSection()
            .Add("Shows the value on the screen (\"Wave: 3\"), in a HUD text made in the Initial Global rule and reevaluated, so it keeps up. "
                + "For a player variable, each player sees their own."),
        TagKind.Packed => PackedVariables.Documentation(),
        TagKind.Compressed => CompressedVariables.Documentation(),
        _ => new MarkupBuilder().StartCodeLine().Add("@Inspect").EndCodeLine().NewSection()
            .Add("Logs each assignment in the code (=, +=, ++...) to the Workshop Inspector, as \"wave = 3\".")
    };
}

/// <summary>Matches the tag components of the kinds given.</summary>
class TagIdentifier(params TagKind[] kinds) : IComponentIdentifier
{
    public bool IsMatch(IVariableComponent component) => component is TagComponent tag && kinds.Contains(tag.Kind);
}

/// <summary>What the tags do, worked out once the variable's value is known (Var.GetInitialValue).</summary>
static class TagRules
{
    /// <summary>Works out the variable's tags. Gives the lobby setting to use as its value, or null.</summary>
    public static IExpression? Resolve(ParseInfo parseInfo, Scope scope, Var var, IEnumerable<TagComponent> tags, DocRange? valueRange)
    {
        IExpression? setting = null;
        TagComponent? packed = null, compressed = null;
        var tagged = parseInfo.TranslateInfo.GetComponent<TaggedVariables>();
        foreach (var tag in tags)
            switch (tag.Kind)
            {
                case TagKind.Setting:
                    setting = Setting(parseInfo, scope, var, tag, tagged, valueRange);
                    break;

                case TagKind.Hud:
                {
                    var values = new TagValues(parseInfo, scope, tag, 1, ["location"], "it takes a label, as in @Hud(\"Wave\"), then location: Left, Top or Right");
                    if (!CanShow(parseInfo, var, tag))
                        break;
                    string label = values.Text(0, "label", "\"Wave\"") ?? Words(var.Name);
                    tagged.AddHud(var, label, values.Location("location") ?? "Left");
                    break;
                }

                case TagKind.Inspect:
                    _ = new TagValues(parseInfo, scope, tag, 0, [], "it takes no values");
                    var.Inspect = CanShow(parseInfo, var, tag);
                    break;

                case TagKind.Packed:
                    packed = tag;
                    break;

                case TagKind.Compressed:
                    compressed = tag;
                    break;
            }
        // Packing.cs: the bits it needs, from its type (and the range given for a Number), once a lobby setting it
        // starts as is known.
        if (packed is not null)
            PackedVariables.Resolve(parseInfo, scope, var, packed, setting as SettingAction, valueRange);
        // Compression.cs: the array written out, kept as text. A lobby setting or packed bits are one value, not an array.
        if (compressed is not null)
            CompressedVariables.Resolve(parseInfo, scope, var, compressed,
                tags.Any(tag => tag.Kind == TagKind.Setting) ? "Setting" : packed is not null ? "Packed" : null, valueRange);
        return setting;
    }

    /// <summary>The lobby setting a @Setting variable starts as (or a macro is), or null after an error.</summary>
    static IExpression? Setting(ParseInfo parseInfo, Scope scope, Var var, TagComponent tag, TaggedVariables tagged, DocRange? valueRange)
    {
        var values = new TagValues(parseInfo, scope, tag, 2, ["min", "max", "order"],
            "it takes a category and a name, as in @Setting(\"Zombies\", \"Starting wave\"), then min:, max: and order:");
        if (values.InOrder == 0)
        {
            parseInfo.Error("@Setting needs the category of the lobby's settings to put it in, as in @Setting(\"Zombies\")", tag.Range);
            return null;
        }
        string? category = values.Text(0, "category", "\"Zombies\"");
        string? name = values.InOrder > 1 ? values.Text(1, "name", "\"Starting wave\"") : Words(var.Name);
        var orderValue = values.Number("order");
        if (category is null || name is null || (values.Has("order") && orderValue is null))
            return null;

        // Settings are sorted in the order they are declared, unless order: says otherwise.
        int place = tagged.NextSettingPlace(category);
        double order = orderValue?.Value ?? place;

        var type = var.CodeType;
        var given = Unwrap(var.InitialValueExpression);
        var errorRange = valueRange ?? tag.Range;
        Element Text(string text) => Element.CustomString(text);

        if (Kinds.IsNumber(type))
        {
            var min = values.Number("min");
            var max = values.Number("max");
            if ((values.Has("min") && min is null) || (values.Has("max") && max is null))
                return null;
            if (given is not null and not NumberAction)
            {
                parseInfo.Error("A setting's default is a number written out, as in = 10: the lobby makes the setting before the game starts", errorRange);
                return null;
            }
            var number = given as NumberAction;
            double value = number?.Value ?? 0, low = min?.Value ?? 0, high = max?.Value ?? 100;
            if (low > high)
            {
                parseInfo.Error($"max: {high} is below min: {low}", values.NameRange("max") ?? tag.Range);
                return null;
            }
            if (value < low || value > high)
            {
                string limit = value < low ? $"below min: {low}" : $"above max: {high}";
                parseInfo.Error(number is null ? $"Without a value, the setting's default is 0, which is {limit}: give one, as in = {(value < low ? low : high)}"
                    : value < low ? $"The default, {value}, is {limit}" + (min is null ? $": give a lower min, as in min: {value}" : "")
                    : $"The default, {value}, is {limit}" + (max is null ? $": give a higher max, as in max: {value}" : ""), errorRange);
                return null;
            }
            // A number written with a point (1.0, 0.5) makes the setting a real number; whole numbers make it whole.
            bool real = number?.HasDecimalPoint == true || min?.HasDecimalPoint == true || max?.HasDecimalPoint == true;
            return new SettingAction(type, _ => Element.Part(real ? "Workshop Setting Real" : "Workshop Setting Integer",
                Text(category), Text(name), Element.Num(value), Element.Num(low), Element.Num(high), Element.Num(order)))
            { Low = low, High = high, Real = real };
        }

        // Only a number has a min and a max.
        foreach (var limit in new[] { "min", "max" })
            if (values.NameRange(limit) is DocRange limitRange)
            {
                parseInfo.Error($"{limit}: is for a Number setting: a {type?.GetName()} has none", limitRange);
                return null;
            }

        if (type is BooleanType)
        {
            if (given is not null and not BoolAction)
            {
                parseInfo.Error("A setting's default is true or false written out: the lobby makes the setting before the game starts", errorRange);
                return null;
            }
            bool on = (given as BoolAction)?.Value ?? false;
            return new SettingAction(type, _ => Element.Part("Workshop Setting Toggle", Text(category), Text(name), (Element)on, Element.Num(order)));
        }

        if (type is ValueGroupType { EnumData.Name: "Hero" })
        {
            if (given is CallVariableAction { Calling: EnumValuePair { Member.Enum.Name: "Hero" } hero })
            {
                return new SettingAction(type, _ => Element.Part("Workshop Setting Hero", Text(category), Text(name), hero.Member, Element.Num(order)));
            }
            parseInfo.Error(given is null
                ? "A Hero setting needs a default hero, as in = Hero.Ana"
                : "A setting's default is a hero written out, as in = Hero.Ana: the lobby makes the setting before the game starts", errorRange);
            return null;
        }

        if (SwitchCoverage.EnumOf(type) is EnumType enumType && enumType.EnumMembers.Length > 0)
        {
            int index = given is null ? 0 : SwitchCoverage.MemberIndex(given, enumType);
            if (index < 0)
            {
                parseInfo.Error($"A setting's default is one of {enumType.GetName()}'s members written out, as in = {enumType.GetName()}.{enumType.EnumMembers[0].Name}", errorRange);
                return null;
            }
            var options = enumType.EnumMembers.Select(member => Words(member.Name)).ToArray();
            return new SettingAction(type, actionSet =>
            {
                var choice = Element.Part("Workshop Setting Combo", Text(category), Text(name), Element.Num(index),
                    Element.CreateArray(options.Select(option => (IWorkshopTree)Text(option)).ToArray()), Element.Num(order));

                // The setting gives the chosen member's place: the member itself, unless the enum says other values.
                var keys = enumType.EnumMembers.Select(member => member.GetKey(actionSet)).ToArray();
                bool numbered = keys.Select((key, place) => key is NumberElement number && number.Value == place).All(same => same);
                return numbered ? choice : Element.ValueInArray(Element.CreateArray(keys), choice);
            });
        }

        parseInfo.Error($"@Setting makes a lobby setting of a Number, a Boolean, a Hero or one of your enums: a {type?.GetName() ?? "value of no type"} can't be one", tag.Range);
        return null;
    }

    /// <summary>@Hud and @Inspect show one value: not a struct, which is kept in several variables.</summary>
    static bool CanShow(ParseInfo parseInfo, Var var, TagComponent tag)
    {
        if (var.CodeType is null || !SemanticsHelper.RecursivelyGetGenerics(var.CodeType).Any(type => type.Attributes.IsStruct || type is EnumType { EnumKind: EnumKind.Parallel }))
            return true;
        parseInfo.Error($"@{tag.Kind} shows one value, and a {var.CodeType.GetName()} is kept as several", tag.Range);
        return false;
    }

    /// <summary>The value a tree ends with (Hero.Ana), or the value.</summary>
    static IExpression? Unwrap(IExpression? value) => value is ExpressionTree { Completed: true } tree ? tree.Result : value;

    /// <summary>A name in words, as lobby settings and HUD texts read: startWave is "Start Wave", maxHP "Max HP".</summary>
    public static string Words(string name)
    {
        var words = new StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            char letter = name[i];
            if (letter == '_')
            {
                words.Append(' ');
                continue;
            }
            bool startsWord = i > 0 && char.IsUpper(letter) && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]) && char.IsUpper(name[i - 1])));
            if (startsWord)
                words.Append(' ');
            words.Append(words.Length == 0 || words[^1] == ' ' ? char.ToUpper(letter) : letter);
        }
        return string.Join(' ', words.ToString().Split(' ', System.StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>@Inspect: after an assignment, logs the variable to the Workshop Inspector ("gold = 5", "trey.gold = 5").</summary>
    public static void LogAssignment(ActionSet actionSet, VariableResolve resolve, VariableElements elements)
    {
        if (resolve.SetVariable?.Calling is not VariableInstance { Var: { Inspect: true } var })
            return;

        var variable = actionSet.IndexAssigner[var];
        if (var.VariableType == VariableType.Player)
        {
            var player = elements.Target ?? Element.EventPlayer();
            actionSet.AddAction(Element.Part("Log To Inspector", Element.CustomString("{0}." + var.Name + " = {1}", player, variable.GetVariable(player))));
        }
        else
            actionSet.AddAction(Element.Part("Log To Inspector", Element.CustomString(var.Name + " = {0}", variable.GetVariable())));
    }
}

/// <summary>A tag's values: those given in order, then those given by name (min: 1). Each is parsed when it is read.</summary>
sealed class TagValues
{
    readonly ParseInfo _parseInfo;
    readonly Scope _scope;
    readonly TagComponent _tag;
    readonly List<IParseExpression> _inOrder = [];
    readonly Dictionary<string, (Token Name, IParseExpression Value)> _named = [];

    public TagValues(ParseInfo parseInfo, Scope scope, TagComponent tag, int inOrder, string[] names, string usage)
    {
        _parseInfo = parseInfo;
        _scope = scope;
        _tag = tag;
        foreach (var value in tag.Syntax.Values ?? [])
        {
            if (value.Expression is null)
                continue;
            if (value.PickyParameter is Token name)
            {
                if (!names.Contains(name.Text))
                    parseInfo.Error(names.Length == 0 ? $"@{tag.Kind} takes no values" : $"@{tag.Kind} has no value named {name.Text}: {usage}", name.Range);
                else if (!_named.TryAdd(name.Text, (name, value.Expression)))
                    parseInfo.Error($"{name.Text}: is given twice", name.Range);
            }
            else if (_named.Count > 0)
                parseInfo.Error("The values given in order come before those given by name", value.Expression.Range);
            else if (_inOrder.Count == inOrder)
                parseInfo.Error(inOrder == 0 ? $"@{tag.Kind} takes no values" : $"@{tag.Kind} takes {inOrder} value{(inOrder == 1 ? "" : "s")} in order: {usage}", value.Expression.Range);
            else
                _inOrder.Add(value.Expression);
        }
    }

    /// <summary>How many values are given in order.</summary>
    public int InOrder => _inOrder.Count;

    public bool Has(string name) => _named.ContainsKey(name);

    public DocRange? NameRange(string name) => _named.TryGetValue(name, out var given) ? given.Name.Range : null;

    /// <summary>The string written out at that place, or null when there is none (or an error says it isn't one).</summary>
    public string? Text(int place, string what, string example)
    {
        if (place >= _inOrder.Count)
            return null;
        var value = _parseInfo.GetExpression(_scope, _inOrder[place]);
        if (value is StringAction { Localized: false } text && (text.FormatParameters is null || text.FormatParameters.Length == 0))
            return text.Value;
        _parseInfo.Error($"@{_tag.Kind}'s {what} is a string written out, as in {example}", _inOrder[place].Range);
        return null;
    }

    /// <summary>The number written out at that place, or null when there is none (or an error says it isn't one).</summary>
    public NumberAction? NumberAt(int place, string what, string example)
    {
        if (place >= _inOrder.Count)
            return null;
        if (_parseInfo.GetExpression(_scope, _inOrder[place]) is NumberAction number)
            return number;
        _parseInfo.Error($"@{_tag.Kind}'s {what} is a number written out, as in {example}", _inOrder[place].Range);
        return null;
    }

    /// <summary>Where the value given in order at that place is written.</summary>
    public DocRange RangeAt(int place) => _inOrder[place].Range;

    /// <summary>The number written out for the name, or null when there is none (or an error says it isn't one).</summary>
    public NumberAction? Number(string name)
    {
        if (!_named.TryGetValue(name, out var given))
            return null;
        if (_parseInfo.GetExpression(_scope, given.Value) is NumberAction number)
            return number;
        _parseInfo.Error($"{name}: is a number written out, as in {name}: 10", given.Value.Range);
        return null;
    }

    /// <summary>A place on the screen: Left, Top or Right, alone or as Location.Top.</summary>
    public string? Location(string name)
    {
        if (!_named.TryGetValue(name, out var given))
            return null;
        if (given.Value is Identifier { Token.Text: "Left" or "Top" or "Right" } word && word.Index.Count == 0)
            return word.Token.Text;
        var value = _parseInfo.GetExpression(_scope, given.Value);
        if ((value is ExpressionTree { Completed: true } tree ? tree.Result : value) is CallVariableAction { Calling: EnumValuePair { Member.Enum.Name: "Location" } place })
            return place.Member.Name;
        _parseInfo.Error($"{name}: is Left, Top or Right", given.Value.Range);
        return null;
    }
}

/// <summary>A lobby setting, in place of a @Setting variable's value.</summary>
sealed class SettingAction(CodeType type, System.Func<ActionSet, IWorkshopTree> make) : IExpression
{
    /// <summary>A Number setting's lowest and highest values (Packing.cs checks they fit).</summary>
    public double? Low { get; init; }
    public double? High { get; init; }
    /// <summary>A Number setting with fractions (Workshop Setting Real).</summary>
    public bool Real { get; init; }
    public CodeType Type() => type;
    public IWorkshopTree Parse(ActionSet actionSet) => make(actionSet);
}

/// <summary>The project's tagged variables: how many settings each category has so far, and the HUD texts to make.</summary>
class TaggedVariables : IComponent
{
    readonly Dictionary<string, int> _settingsIn = [];
    readonly Dictionary<string, int> _hudsAt = [];
    readonly List<(Var Var, string Label, string Location, int Order)> _huds = [];

    public void Init(DeltinScript deltinScript) { }

    /// <summary>The setting's place in its category: 0 for the first declared, 1 for the next...</summary>
    public int NextSettingPlace(string category)
    {
        _settingsIn.TryGetValue(category, out int count);
        _settingsIn[category] = count + 1;
        return count;
    }

    public void AddHud(Var var, string label, string location)
    {
        _hudsAt.TryGetValue(location, out int count);
        _hudsAt[location] = count + 1;
        _huds.Add((var, label, location, count));
    }

    /// <summary>Makes each @Hud text in the Initial Global rule, once the variables have their places.</summary>
    public void CreateHuds(DeltinScript deltinScript)
    {
        foreach (var hud in _huds)
        {
            var variable = deltinScript.DefaultIndexAssigner[hud.Var];
            var value = hud.Var.VariableType == VariableType.Player ? variable.GetVariable(Element.Part("Local Player")) : variable.GetVariable();
            // A packed Boolean reads as 1 or 0 (Packing.cs): shown as True or False.
            if (hud.Var.IsPacked && hud.Var.CodeType is BooleanType)
                value = Element.Compare(value, Operator.Equal, Element.Num(1));
            deltinScript.InitialGlobal.ActionSet.AddAction(Element.Hud(
                text: Element.CustomString(hud.Label + ": {0}", value),
                location: hud.Location,
                sortOrder: hud.Order));
        }
    }
}
