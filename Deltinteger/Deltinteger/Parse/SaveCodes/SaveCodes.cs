#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Types;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse.SaveCodes;

// Save codes: the Workshop's only way to keep progress between games. A player copies down a short code when a game
// ends and types it in the next one.
//
//   playervar savecode Progress
//   {
//       level(1, 50);        // a Number: whole numbers from the lowest to the highest
//       beatBoss;            // a Boolean
//       weapon;              // one of the project's enums
//       quests[24];          // an array: its first 24 values
//       upgrades[10](0, 5);  // an array of Numbers
//   }
//
// lists variables (globalvar ones for a savecode of the game's, without playervar), in the order the code keeps them.
// Progress.Code(player) makes a player's code (7C-HJ4M), Progress.Load(player, code) checks one and, when it is right,
// sets the variables, and Progress.AskForCode(player) puts a keypad in front of the player: they aim at a key and press
// Interact, and DONE loads what they typed. Progress.IsAsking(player) is true while the keypad is open.
//
// How values become characters: SaveCodeLayout.cs. In the workshop, two subroutines do it for every save code,
// "Save codes: make" and "Save codes: check", led by a spec array: [salt, most characters, span, count, span, count...].
// Each save code adds two of its own, "Save code: Progress (code)", which gathers its values and makes the code, and
// "Save code: Progress (load)", which checks one and sets the variables. Nothing is compiled until it is used.
//
// The keypad (only when AskForCode is used): 22 in-world texts and a HUD text, made once for everyone. Each shows to the
// players asking (Global.saveCodeAskers), in front of them: Local Player positions them, from the way the player faced
// when it opened (saveCodeFacing), at Eye Position + Direction From Angles(facing + 16 - column * 8, row * 8 - 16) * 3.
// The key aimed at is worked out from where the player looks now, rounded to the nearest key: yellow on screen, and the
// key Interact presses. Opening it while Interact is held waits for a release first (saveCodeAsking is negative), so the
// press that opened it doesn't type.

/// <summary>What a save code keeps of a variable: true or false, whole numbers, or an enum's members.</summary>
public enum SaveCodeKind { Boolean, Number, Enum }

/// <summary>A variable a save code keeps, analyzed: its values go into the code as whole numbers from 0 below Span.</summary>
public sealed class SaveCodeField
{
    public required Var Var { get; init; }
    public required string Name { get; init; }
    public required SaveCodeKind Kind { get; init; }
    /// <summary>The lowest value kept: 0 for a Boolean, an enum's lowest member number.</summary>
    public required double Min { get; init; }
    public required double Max { get; init; }
    /// <summary>An array's values kept, or null for a value that isn't an array.</summary>
    public int? Length { get; init; }
    /// <summary>The enum, for an enum's members.</summary>
    public string? EnumName { get; init; }

    /// <summary>How many values it can have: a Boolean 2.</summary>
    public double Span => Max - Min + 1;
    /// <summary>The values it puts in the code: an array's length, else 1.</summary>
    public int Count => Length ?? 1;

    /// <summary>What it keeps, in words: "level: 1 to 50".</summary>
    public string Describe() => Name + (Length is int length ? "[" + length + "]" : "") + ": " + Kind switch
    {
        SaveCodeKind.Boolean => "true or false",
        SaveCodeKind.Enum => ExtensionMethods.Article(EnumName ?? "enum"),
        _ => SaveCodeLayout.Show(Min) + " to " + SaveCodeLayout.Show(Max)
    };
}

/// <summary>A save code: <c>playervar savecode Progress { level(1, 50); quests[24]; }</c> (see the top of this file).
/// Code uses it with <c>Progress.Code(player)</c>, <c>Progress.Load(player, code)</c>,
/// <c>Progress.AskForCode(player)</c> and <c>Progress.IsAsking(player)</c>.</summary>
public class SaveCodeProvider : IApplyBlock, IPostContent, IDeclarationKey
{
    public string Name { get; }
    public SaveCodeContext Context { get; }
    public ScriptFile Script { get; }
    public LanguageServer.Location DefinedAt { get; }
    public ParsedMetaComment? MetaComment { get; }
    /// <summary>Whether it keeps each player's variables (playervar savecode), not the game's.</summary>
    public bool IsPlayer { get; }
    /// <summary>Its number, from 1 in the order save codes are declared: the keypad's saveCodeAsking holds it.</summary>
    public int Id { get; }
    public SaveCodeType Type { get; }
    /// <summary>The variables it keeps, in order, once analyzed.</summary>
    public IReadOnlyList<SaveCodeField> Fields => _fields;
    /// <summary>How its values become characters, or null when an entry has an error.</summary>
    public SaveCodeLayout? Layout { get; private set; }
    /// <summary>The check's salt, from the name: another save code's codes don't fit.</summary>
    public int Salt => SaveCodeLayout.Salt(Name);
    /// <summary>For its methods' calls: they are actions.</summary>
    public CallInfo CallInfo { get; }

    /// <summary>Whether code (not only tests) makes codes, loads them or asks for them.</summary>
    public bool IsCoded { get; set; }
    public bool IsLoaded { get; set; }
    public bool IsAskedFor { get; set; }

    readonly List<SaveCodeField> _fields = [];
    readonly ParseInfo _parseInfo;
    readonly Scope _scope;

    public SaveCodeProvider(ParseInfo parseInfo, Scope rootScope, SaveCodeContext context, int id)
    {
        _parseInfo = parseInfo;
        _scope = rootScope;
        Context = context;
        Script = parseInfo.Script;
        Id = id;
        Name = context.Identifier.GetText();
        IsPlayer = context.PlayerVar is not null;
        var nameRange = context.Identifier.Range;
        DefinedAt = new(parseInfo.Script.Uri, nameRange);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);
        CallInfo = new CallInfo(parseInfo.Script);

        // Progress.Code(...), Progress.Load(...)...: the save code is a type with those static members. The name can't
        // be taken by anything: a type, a variable, an event, a method or a workshop function.
        Type = new SaveCodeType(this, parseInfo.TranslateInfo.Types);
        if (SemanticsHelper.Conflicts(rootScope, new(Name), parseInfo.TranslateInfo) == ScopeConflict.NoConflict)
            rootScope.AddType(new GenericCodeTypeInitializer(Type));
        else
            parseInfo.Error($"The definition '{Name}' already exists in the current scope", nameRange);

        // Editor support: colors, rename and go to definition. The hover waits for the variables.
        parseInfo.Script.AddToken(context.SaveCodeToken.Range, SemanticTokenType.Keyword);
        parseInfo.Script.AddToken(nameRange, SemanticTokenType.Type, TokenModifier.Declaration);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(nameRange, true));

        // The variables are analyzed once every variable's type is known.
        parseInfo.TranslateInfo.StagedInitiation.On(this);
    }

    /// <summary>Finds each entry's variable and what it keeps of it, then works out the layout.</summary>
    public void PostContent()
    {
        bool ok = true;
        var kept = new HashSet<Var>();
        foreach (var entry in Context.Entries)
        {
            if (entry.Identifier is null)
            {
                ok = false;
                continue;
            }
            var field = Resolve(entry);
            if (field is null)
                ok = false;
            else if (!kept.Add(field.Var))
            {
                _parseInfo.Error($"{field.Name} is kept already: each variable goes in a save code once", entry.Identifier.Range);
                ok = false;
            }
            else
                _fields.Add(field);
        }

        if (Context.Entries.Count == 0)
        {
            _parseInfo.Error($"A save code keeps variables: list them in the order the code keeps them, as in {(IsPlayer ? "playervar " : "")}savecode {Name} {{ level(1, 50); }}", Context.Identifier.Range);
            ok = false;
        }

        if (ok)
        {
            var layout = new SaveCodeLayout(_fields.SelectMany(field => Enumerable.Repeat(field.Span, field.Count)));
            if (layout.MostLength > SaveCodeLayout.MostCharacters)
                _parseInfo.Error($"{Name}'s codes would be up to {layout.MostLength} characters: a workshop string holds {SaveCodeLayout.MostCharacters} (with dashes). Keep fewer values, or smaller ranges", Context.Identifier.Range);
            else
            {
                Layout = layout;
                if (layout.MostLength > LongCode)
                    _parseInfo.Script.Diagnostics.Warning($"{Name}'s codes can be up to {layout.MostLength} characters: long to type on the keypad. Smaller ranges, or fewer values, make them shorter", Context.Identifier.Range);
            }
        }

        _parseInfo.Script.AddHover(Context.Identifier.Range, GetLabel(_parseInfo.TranslateInfo, LabelInfo.Hover));
    }

    /// <summary>Codes longer than this are long to type: a warning says so.</summary>
    public const int LongCode = 40;

    /// <summary>An entry's variable and what is kept of it, or null after an error.</summary>
    SaveCodeField? Resolve(SaveCodeEntry entry)
    {
        string name = entry.Identifier.Text;
        var range = entry.Identifier.Range;
        var translateInfo = _parseInfo.TranslateInfo;

        // A globalvar or playervar of the project (declared at the top of a file).
        bool RuleLevel(IVariableInstance instance) => instance.Provider is Var var && translateInfo.RulesetVariables.Contains(var);
        var instance = _scope.GetAllVariables(name, false).FirstOrDefault(RuleLevel)
            ?? translateInfo.PlayerVariableScope.GetAllVariables(name, false).FirstOrDefault(RuleLevel);
        if (instance is null)
        {
            string kind = IsPlayer ? "playervar" : "globalvar";
            _parseInfo.Error($"There is no {kind} named {name}: a save code keeps variables declared with {kind}", range);
            return null;
        }
        instance.Call(_parseInfo, range);
        var var = (Var)instance.Provider;

        if ((var.VariableType == VariableType.Player) != IsPlayer)
        {
            _parseInfo.Error(IsPlayer
                ? $"{name} is a globalvar, and {Name} keeps each player's variables: give the game's variables a save code of their own, as in savecode World {{ {name}; }}"
                : $"{name} is a playervar: keep it in a save code for each player, as in playervar savecode {Name} {{ {name}; }}", range);
            return null;
        }
        string? cannot = var.IsTeamVariable ? "is a team variable: a save code keeps a globalvar or a playervar"
            : var.IsCompressed ? "is compressed: it holds data the game starts with, not progress"
            : var.IsConst || var.Readonly || var.ReadOnly ? "can't be set, so a code can't load it"
            : null;
        if (cannot is not null)
        {
            _parseInfo.Error($"{name} {cannot}", range);
            return null;
        }

        // An array keeps the length written in [].
        var type = var.CodeType;
        var valueType = type;
        int? length = null;
        if (entry.Count is not null)
        {
            if (type is not ArrayType arrayType)
            {
                _parseInfo.Error($"{name} holds {Holds(type)}, not an array: write {name} without a length", entry.Count.Range);
                return null;
            }
            valueType = arrayType.ArrayOfType;
            if (_parseInfo.GetExpression(_scope, entry.Count) is not NumberAction count || count.Value != Math.Floor(count.Value) || count.Value < 1 || count.Value > Constants.MAX_ARRAY_LENGTH)
            {
                _parseInfo.Error($"How many of {name}'s values the code keeps: a whole number written out, from 1 to {Constants.MAX_ARRAY_LENGTH}", entry.Count.Range);
                return null;
            }
            length = (int)count.Value;
        }
        else if (type is ArrayType)
        {
            _parseInfo.Error($"{name} is an array: give how many of its values the code keeps, as in {name}[10]", range);
            return null;
        }

        if (valueType is BooleanType)
        {
            if (entry.Min is not null)
            {
                _parseInfo.Error($"{(length is null ? name : name + "'s values")} {(length is null ? "is" : "are")} true or false: give no lowest and highest values", entry.Min.Range);
                return null;
            }
            return new() { Var = var, Name = name, Kind = SaveCodeKind.Boolean, Min = 0, Max = 1, Length = length };
        }

        if (SwitchCoverage.EnumOf(valueType) is EnumType enumType)
        {
            if (entry.Min is not null)
            {
                _parseInfo.Error($"{name} holds {enumType.GetName()}'s members: give no lowest and highest values", entry.Min.Range);
                return null;
            }
            var numbers = enumType.EnumMembers.Select(member => member.Number).ToArray();
            if (numbers.Length == 0)
            {
                _parseInfo.Error($"{enumType.GetName()} has no members: there is nothing for a code to keep", range);
                return null;
            }
            if (numbers.Any(number => number is not double value || value != Math.Floor(value) || Math.Abs(value) >= SaveCodeLayout.LargestSpan)
                || numbers.Max()!.Value - numbers.Min()!.Value >= SaveCodeLayout.LargestSpan)
            {
                _parseInfo.Error($"A code keeps {enumType.GetName()} when its members are whole numbers (as they are unless they are given other values), less than 16,777,216 apart", range);
                return null;
            }
            return new() { Var = var, Name = name, Kind = SaveCodeKind.Enum, Min = numbers.Min()!.Value, Max = numbers.Max()!.Value, Length = length, EnumName = enumType.GetName() };
        }

        if (Kinds.IsNumber(valueType))
        {
            // A packed Number has a range already.
            if (entry.Min is null && length is null && var.Packing is PackedRange packed)
                return new() { Var = var, Name = name, Kind = SaveCodeKind.Number, Min = packed.Min, Max = packed.Max };
            if (entry.Min is null || entry.Max is null)
            {
                _parseInfo.Error($"Give {name}'s lowest and highest values, as in {name}{(length is null ? "" : "[" + length + "]")}(0, 100): the code keeps whole numbers from the one to the other", range);
                return null;
            }
            var low = _parseInfo.GetExpression(_scope, entry.Min) as NumberAction;
            var high = _parseInfo.GetExpression(_scope, entry.Max) as NumberAction;
            if (low is null || high is null)
            {
                _parseInfo.Error($"{name}'s lowest and highest values are numbers written out, as in {name}(0, 100)", low is null ? entry.Min.Range : entry.Max.Range);
                return null;
            }
            if (low.Value != Math.Floor(low.Value) || high.Value != Math.Floor(high.Value))
            {
                _parseInfo.Error($"The code keeps whole numbers: {(low.Value != Math.Floor(low.Value) ? low.Value : high.Value)} has a fraction", low.Value != Math.Floor(low.Value) ? entry.Min.Range : entry.Max.Range);
                return null;
            }
            if (high.Value <= low.Value)
            {
                _parseInfo.Error($"The highest value, {high.Value}, must be above the lowest, {low.Value}", entry.Max.Range);
                return null;
            }
            if (high.Value - low.Value + 1 > SaveCodeLayout.LargestSpan || Math.Abs(low.Value) > SaveCodeLayout.LargestSpan || Math.Abs(high.Value) > SaveCodeLayout.LargestSpan)
            {
                _parseInfo.Error("A workshop number holds whole numbers exactly up to 16,777,216: keep the lowest and highest values, and how many numbers are between them, within that", entry.Max.Range);
                return null;
            }
            return new() { Var = var, Name = name, Kind = SaveCodeKind.Number, Min = low.Value, Max = high.Value, Length = length };
        }

        _parseInfo.Error($"{name} holds {Holds(valueType)}: a save code keeps Booleans, whole Numbers from a lowest to a highest value, the project's enums, and arrays of them", range);
        return null;
    }

    static string Holds(CodeType? type) => type is null ? "any value" : ExtensionMethods.Article(type.GetName());

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo)
    {
        var builder = new MarkupBuilder().StartCodeLine()
            .Add((IsPlayer ? "playervar " : "") + "savecode " + Name)
            .EndCodeLine();

        if (labelInfo.IncludeDocumentation)
        {
            if (MetaComment is not null)
                builder.NewSection().Add(MetaComment.Description);
            builder.NewSection().Add(Summary());
            if (_fields.Count > 0)
                builder.NewSection().Add(string.Join("\n", _fields.Select(field => "- " + field.Describe())));
        }
        return builder;
    }

    /// <summary>What it does, in words, with its codes' lengths when they are known.</summary>
    public string Summary()
    {
        string whose = IsPlayer ? "a player's" : "the game's";
        string player = IsPlayer ? "player" : "";
        string length = Layout is null ? ""
            : $", of 2 to {Layout.MostLength} characters (with {(IsPlayer ? "a new player's" : "the starting")} values: 2)";
        return $"Keeps {whose} variables between games in a code{length}. {Name}.Code({player}) makes it; {Name}.AskForCode(player) lets "
            + $"{(IsPlayer ? "them" : "a player")} type it on a keypad, and loads it. Add variables at the end: then older codes still work. "
            + "Changing a range, or the order, makes older codes load wrong values.";
    }

    public CompletionItem GetCompletion() => new()
    {
        Label = Name,
        Kind = CompletionItemKind.Module,
        Detail = (IsPlayer ? "playervar " : "") + "savecode " + Name,
        Documentation = Extras.GetMarkupContent(Summary())
    };

    /// <summary>Compiles a method of the save code. Values are the method's values.</summary>
    internal IWorkshopTree? Compile(ActionSet actionSet, SaveCodeMethodKind kind, IWorkshopTree[] values)
    {
        // An entry with an error: there is no workshop code to make.
        if (Layout is null)
            return kind switch
            {
                SaveCodeMethodKind.Code => Element.CustomString(""),
                SaveCodeMethodKind.Load or SaveCodeMethodKind.IsAsking => Element.False(),
                _ => null
            };

        var workshop = actionSet.DeltinScript.GetComponent<SaveCodesComponent>().WorkshopFor(actionSet.ToWorkshop);
        bool takesPlayer = IsPlayer || kind is SaveCodeMethodKind.AskForCode or SaveCodeMethodKind.IsAsking;
        var player = takesPlayer ? (Element)values[0] : null;
        switch (kind)
        {
            case SaveCodeMethodKind.Code:
                return workshop.Code(actionSet, this, player);
            case SaveCodeMethodKind.Load:
                return workshop.Load(actionSet, this, player, (Element)values[takesPlayer ? 1 : 0]);
            case SaveCodeMethodKind.AskForCode:
                workshop.AskForCode(actionSet, this, player!);
                return null;
            default:
                return IsAskedFor ? workshop.IsAsking(this, player!) : Element.False();
        }
    }
}

/// <summary>A save code as a type: its name, with the static members Code, Load, AskForCode and IsAsking.</summary>
public class SaveCodeType : CodeType
{
    public SaveCodeProvider Provider { get; }
    readonly Scope _staticScope;

    public SaveCodeType(SaveCodeProvider provider, ITypeSupplier types) : base(provider.Name)
    {
        Provider = provider;
        TokenType = SemanticTokenType.Type;
        _staticScope = new Scope("savecode " + Name);
        foreach (var kind in Enum.GetValues<SaveCodeMethodKind>())
            _staticScope.AddNativeMethod(new SaveCodeMethod(provider, kind, types));
    }

    public override Scope ReturningScope() => _staticScope;

    public override CompletionItem GetCompletion() => Provider.GetCompletion();

    public override void Call(ParseInfo parseInfo, DocRange callRange)
    {
        parseInfo.Script.AddToken(callRange, SemanticTokenType.Type);
        parseInfo.Script.AddHover(callRange, Provider.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));
        parseInfo.Script.AddDefinitionLink(callRange, Provider.DefinedAt);
        parseInfo.Script.Elements.AddDeclarationCall(Provider, new DeclarationCall(callRange, false));
    }
}

public enum SaveCodeMethodKind { Code, Load, AskForCode, IsAsking }

/// <summary>Code, Load, AskForCode or IsAsking of a save code: <c>Progress.Code(EventPlayer())</c>.</summary>
class SaveCodeMethod : IMethod
{
    public string Name { get; }
    public CodeParameter[] Parameters { get; }
    public ICodeTypeSolver? CodeType { get; }
    public MethodAttributes Attributes { get; } = new();
    public IMethodExtensions MethodInfo { get; } = new MethodInfo();
    public bool WholeContext => true;
    public LanguageServer.Location DefinedAt => _provider.DefinedAt;
    public AccessLevel AccessLevel => AccessLevel.Public;
    public MarkupBuilder Documentation { get; }

    readonly SaveCodeProvider _provider;
    readonly SaveCodeMethodKind _kind;

    public SaveCodeMethod(SaveCodeProvider provider, SaveCodeMethodKind kind, ITypeSupplier types)
    {
        _provider = provider;
        _kind = kind;
        Name = kind.ToString();
        string name = provider.Name;

        // A playervar save code's members take the player; the keypad's always do: a player types the code.
        var parameters = new List<CodeParameter>();
        if (provider.IsPlayer || kind is SaveCodeMethodKind.AskForCode or SaveCodeMethodKind.IsAsking)
            parameters.Add(new CodeParameter("player", new MarkupBuilder().Add(kind switch
            {
                SaveCodeMethodKind.Code => "The player whose code to make.",
                SaveCodeMethodKind.Load => "The player whose variables the code sets.",
                SaveCodeMethodKind.AskForCode => "The player who types the code.",
                _ => "The player to check."
            }), types.Player()));
        if (kind == SaveCodeMethodKind.Load)
            parameters.Add(new CodeParameter("code", new MarkupBuilder().Add("The code, as Code made it: dashes and other characters not in codes are skipped."), types.String()));
        Parameters = parameters.ToArray();

        CodeType = kind switch
        {
            SaveCodeMethodKind.Code => types.String(),
            SaveCodeMethodKind.AskForCode => null,
            _ => types.Boolean()
        };

        string whose = provider.IsPlayer ? "the player's" : "the game's";
        Documentation = new MarkupBuilder().Add(kind switch
        {
            SaveCodeMethodKind.Code => $"Makes a code of {whose} variables that {name} keeps, as they are now, and gives it: 7C-HJ4M. "
                + $"It is kept until the next one{(provider.IsPlayer ? " for the player" : "")}, so a HUD text showing {name}.Code({(provider.IsPlayer ? "EventPlayer()" : "")}) shows the last code made. Making a code is an action.",
            SaveCodeMethodKind.Load => $"Checks a code and, when it is right, sets {whose} variables that {name} keeps from it. True when it was right. A code with a wrong character, or two swapped, is never right.",
            SaveCodeMethodKind.AskForCode => $"Puts a keypad in front of the player: they aim at a key and press Interact, BACK takes the last character away, and DONE loads the code ({name}.Load) "
                + "and closes it, or says the code is wrong. DONE with nothing typed closes it. Interact also does what your rules make it do: check IsAsking in them.",
            _ => $"True while the player has {name}'s keypad open (AskForCode): until they press DONE."
        });

        // Making, loading and asking for a code are actions: not for conditions.
        if (kind != SaveCodeMethodKind.IsAsking)
        {
            Attributes.CallInfo = new CallInfo(new RecursiveCallHandler(provider, recursionAllowed: true, typeName: "save code"), provider.Script);
            Attributes.CallInfo.AddRestrictedCall(new RestrictedCall(RestrictedCallType.Action, provider.DefinedAt, kind switch
            {
                SaveCodeMethodKind.Code => "Making a save code is an action",
                SaveCodeMethodKind.Load => "Loading a save code is an action",
                _ => "Asking for a save code is an action"
            }));
            Attributes.GetRestrictedCallTypes = Attributes.CallInfo;
        }
    }

    public IWorkshopTree? Parse(ActionSet actionSet, MethodCall methodCall) => _provider.Compile(actionSet, _kind, methodCall.ParameterValues);

    public object? Call(ParseInfo parseInfo, DocRange callRange)
    {
        // What only tests use doesn't count (Tests.cs).
        if (parseInfo.TranslateInfo.CountsUses)
            switch (_kind)
            {
                case SaveCodeMethodKind.Code: _provider.IsCoded = true; break;
                case SaveCodeMethodKind.Load: _provider.IsLoaded = true; break;
                case SaveCodeMethodKind.AskForCode: _provider.IsAskedFor = true; break;
            }
        return null;
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => IMethod.DefaultLabel(deltinScript, labelInfo, this);
    public CompletionItem GetCompletion(DeltinScript deltinScript) => IMethod.GetFunctionCompletion(deltinScript, this);
}

/// <summary>The save codes of a script, in the order they are declared.</summary>
public class SaveCodesComponent : IComponent
{
    readonly List<SaveCodeProvider> _saveCodes = [];
    SaveCodeWorkshop? _workshop;

    public IReadOnlyList<SaveCodeProvider> SaveCodes => _saveCodes;

    public void Init(DeltinScript deltinScript) { }

    /// <summary>Declares a save code (at the top of a file).</summary>
    public void Declare(ParseInfo parseInfo, Scope rootScope, SaveCodeContext context)
        => _saveCodes.Add(new SaveCodeProvider(parseInfo, rootScope, context, _saveCodes.Count + 1));

    /// <summary>What the save codes make in the workshop, for this build.</summary>
    internal SaveCodeWorkshop WorkshopFor(Workshop.ToWorkshop toWorkshop)
    {
        if (_workshop is null || _workshop.ToWorkshop != toWorkshop)
            _workshop = new SaveCodeWorkshop(toWorkshop);
        return _workshop;
    }

    /// <summary>The keypad's rules, after the other rules (Translate.cs), when a rule asks for a code.</summary>
    public void ToWorkshop(Workshop.ToWorkshop toWorkshop)
    {
        var asked = _saveCodes.Where(saveCode => saveCode.IsAskedFor && saveCode.Layout is not null).ToArray();
        if (asked.Length > 0)
            WorkshopFor(toWorkshop).AddKeypad(asked);
    }
}
