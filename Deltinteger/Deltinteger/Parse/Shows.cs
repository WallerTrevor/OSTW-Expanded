#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// Shows (backlog #23): <c>show Name [for each player] [while (condition)] { create actions }</c>. What the create
/// actions make (effects, beams, icons, HUD texts, in-world texts, progress bars) is there while the condition holds,
/// always without one, once for the game or once for each player. The compiler keeps the ids: nobody writes Last
/// Created Entity, a destroy action, or the rules that do them.
///
/// Each show is a rule "Show: Name" (Ongoing - Global, or Ongoing - Each Player for each player), whose condition is
/// the show's:
///   - The create actions. For the game with no condition, that is all: nothing ever destroys what they make.
///   - With a condition, the ids are kept, then come Wait Until(Not(condition), 9999), the destroy actions and Loop If
///     Condition Is True: what goes away comes back when the condition holds again (while (IsAlive(EventPlayer()))
///     makes it go when the player dies and come back when they respawn). A timeout only destroys and makes it again.
///   - For the game, each id is kept in a global variable of its own (Name; NameIcon, NameText... with several).
///     For each player, each is an array (Name), beside an array of whose they are (NameOwners): one place for each
///     player who has it, so the destroy finds theirs (Index Of Array Value(NameOwners, Event Player)). Initial
///     Global sets those arrays to Empty Array first: appending to a variable never set (0) would give [0, ...].
///   - For each player, even with no condition, "Show: a player left" (Player Left Match) destroys what belongs to
///     players who no longer exist (Entity Exists) and drops them from the arrays, for every show in one rule. Players
///     who join get theirs from the Ongoing - Each Player rule.
/// </summary>
public static class Shows
{
    /// <summary>What a show can make: each create action, with how its id is kept apart from others in the same show
    /// (ShieldRingIcon, ShieldRingText...) and its destroy action.</summary>
    public static readonly IReadOnlyDictionary<string, (string Suffix, Destructors.OwnedKind Kind)> Creates = new Dictionary<string, (string, Destructors.OwnedKind)>
    {
        ["Create Effect"] = ("Effect", Destructors.Effect),
        ["Create Beam Effect"] = ("Beam", Destructors.Effect),
        ["Create Projectile Effect"] = ("Projectile", Destructors.Effect),
        ["Create Icon"] = ("Icon", Destructors.Icon),
        ["Create HUD Text"] = ("Hud", Destructors.HudText),
        ["Create In-World Text"] = ("Text", Destructors.InWorldText),
        ["Create Progress Bar HUD Text"] = ("Bar", Destructors.ProgressBarHudText),
        ["Create Progress Bar In-World Text"] = ("BarText", Destructors.ProgressBarInWorldText),
    };

    public const string OnlyCreates = "A show holds create actions only: CreateEffect, CreateBeamEffect, CreateProjectileEffect, CreateIcon, CreateHudText, CreateInWorldText, CreateProgressBarHudText or CreateProgressBarInWorldText. They are made while it shows and destroyed when it stops";
    public static string Empty(string name) => $"{name} shows nothing: add a create action, such as CreateEffect or CreateHudText";
    public static string Taken(string name) => $"There is already a show named {name}";
    public const string ConditionActions = "A show's condition is checked as the game runs, so it can't run actions";
    public const string Joiners = "Players who join after it is made won't see it: its Visible To is worked out once, when it is made. Reevaluate Visible To too: a reevaluation that starts with VisibleTo";

    /// <summary>Values for everyone, or every player of a kind: players who join later are in them only if they are
    /// worked out again.</summary>
    static readonly HashSet<string> everyone = ["AllPlayers", "AllLivingPlayers", "AllDeadPlayers", "AllPlayersOnObjective", "AllPlayersNotOnObjective"];

    /// <summary>The value written for a parameter of a call: by its place, or by its name (<c>Reevaluation: ...</c>).
    /// Null when it is left out.</summary>
    static IParseExpression? Written(FunctionExpression call, CodeParameter[] parameters, int index)
    {
        for (int i = 0; i < call.Parameters.Count; i++)
        {
            var parameter = call.Parameters[i];
            if (parameter.PickyParameter is { } picky)
            {
                if (string.Equals(picky.Text, parameters[index].Name, StringComparison.OrdinalIgnoreCase))
                    return parameter.Expression;
            }
            else if (i == index)
                return parameter.Expression;
        }
        return null;
    }

    /// <summary>
    /// Warns when what a show makes is seen by everyone (or all of some players), but its reevaluation leaves Visible To
    /// out: Visible To is worked out once, and players who join later never see it. Left out, the reevaluation is the
    /// workshop's default, which has Visible To in it.
    /// </summary>
    public static void CheckJoiners(ParseInfo parseInfo, FunctionExpression call, ElementList function)
    {
        int reevaluationIndex = Array.FindIndex(function.Parameters, parameter => parameter.Name == "Reevaluation");
        if (reevaluationIndex == -1 || Written(call, function.Parameters, reevaluationIndex) is not BinaryOperatorExpression reevaluation ||
            !reevaluation.IsDotExpression() || reevaluation.Right is not Identifier member || member.Token.Text.StartsWith("VisibleTo"))
            return;

        // Left out, Visible To is All Players.
        var visibleTo = Written(call, function.Parameters, 0);
        if (visibleTo is null || visibleTo is FunctionExpression { Target: Identifier { Token.Text: var name } } && everyone.Contains(name))
            parseInfo.Warning(Joiners, reevaluation.Range);
    }
}

/// <summary>A create action in a show, with where its id is kept.</summary>
public record ShowCreate(CallMethodAction Call, string Action, string Suffix, Destructors.OwnedKind Kind);

public class ShowProvider : IGetContent, IDeclarationKey
{
    public string Name { get; }
    public ShowContext Context { get; }
    public ScriptFile Script { get; }
    public LanguageServer.Location DefinedAt { get; }
    public ParsedMetaComment? MetaComment { get; }
    /// <summary>Whether it is made for each player, not once for the game.</summary>
    public bool ForEachPlayer => Context.ForToken is not null;
    public RuleEvent RuleEvent => ForEachPlayer ? RuleEvent.OngoingPlayer : RuleEvent.OngoingGlobal;
    /// <summary>While what it shows, or null for always.</summary>
    public IExpression? Condition { get; private set; }
    /// <summary>Its create actions. Statements that aren't one are errors, and left out.</summary>
    public List<ShowCreate> Creates { get; } = [];
    public CallInfo CallInfo { get; }

    readonly ParseInfo _parseInfo;
    readonly Scope _scope;

    public ShowProvider(ParseInfo parseInfo, Scope rootScope, ShowContext context)
    {
        _parseInfo = parseInfo;
        _scope = rootScope.Child(true);
        Context = context;
        Script = parseInfo.Script;
        Name = context.Identifier.GetText();
        DefinedAt = new(parseInfo.Script.Uri, context.Identifier.Range);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);
        CallInfo = new CallInfo(parseInfo.Script);

        // Editor support: colors, rename and go to definition. The hover waits for the content.
        parseInfo.Script.AddToken(context.ShowToken.Range, SemanticTokenType.Keyword);
        foreach (var word in new[] { context.EachToken, context.PlayerToken })
            if (word is not null)
                parseInfo.Script.AddToken(word.Range, SemanticTokenType.Keyword);
        parseInfo.Script.AddToken(context.Identifier.Range, SemanticTokenType.Type, TokenModifier.Declaration);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(context.Identifier.Range, true));

        parseInfo.TranslateInfo.StagedInitiation.On(this);
    }

    /// <summary>Analyzes the condition and the create actions, once every method and type is known.</summary>
    public void GetContent()
    {
        var parseInfo = new ParseInfo(_parseInfo.Script, _parseInfo.TranslateInfo).SetCallInfo(CallInfo);

        // The condition: a value the workshop checks as the game runs, as a rule's condition is.
        if (Context.Condition is not null)
        {
            var restrictedCalls = IRestrictedCallHandler.New(restrictedCall =>
            {
                if (restrictedCall.CallType == RestrictedCallType.Action)
                    parseInfo.Error(Shows.ConditionActions, restrictedCall.CallRange.range);
                else
                    CallInfo.AddRestrictedCall(restrictedCall);
            });
            Condition = parseInfo.SetRestrictedCallHandler(restrictedCalls).GetExpression(_scope, Context.Condition);
            if (!CodeTypeHelpers.IsCompatibleWithAny(Condition.Type()))
                parseInfo.Error("The value of a condition cannot be a constant or parallel value", Context.Condition.Range);
        }

        // The create actions.
        if (Context.Block is not null)
        {
            var block = new BlockAction(parseInfo.SetReturnType(null).SetReturnTracker(new ReturnTracker()), _scope, Context.Block);
            for (int i = 0; i < block.Statements.Length && i < Context.Block.Statements.Count; i++)
            {
                if (block.Statements[i] is CallMethodAction { Extension: null, CallingMethod: ElementList element } call &&
                    Shows.Creates.TryGetValue(element.WorkshopFunction.Name, out var create))
                {
                    Creates.Add(new(call, element.WorkshopFunction.Name, create.Suffix, create.Kind));
                    if (Context.Block.Statements[i] is FunctionExpression written)
                        Shows.CheckJoiners(parseInfo, written, element);
                }
                else
                    parseInfo.Error(Shows.OnlyCreates, Context.Block.Statements[i].Range);
            }
            if (Context.Block.Statements.Count == 0)
                parseInfo.Warning(Shows.Empty(Name), Context.Identifier.Range);
        }

        // Its rule is the game's, or each player's: values only some events have can't be used.
        CallInfo.CheckRestrictedCalls(RuleEvent);

        _parseInfo.Script.AddHover(Context.Identifier.Range, GetLabel(_parseInfo.TranslateInfo, LabelInfo.Hover));
    }

    /// <summary>How long it lasts, in words, for the hover.</summary>
    public string Lifetime() => (ForEachPlayer, Condition is not null) switch
    {
        (false, false) => "Made once, when the game starts.",
        (false, true) => "Made when the condition holds, destroyed when it stops holding, and made again when it holds again.",
        (true, false) => "Made for each player when they join, players who join later too, and destroyed when they leave.",
        (true, true) => "Made for each player while the condition holds for them (players who join later too): destroyed when it stops holding or they leave, and made again when it holds again.",
    };

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo)
    {
        var builder = new MarkupBuilder().StartCodeLine()
            .Add("show " + Name + (ForEachPlayer ? " for each player" : "") + (Context.Condition is null ? "" : " while (" + Context.Condition + ")"))
            .EndCodeLine();

        if (labelInfo.IncludeDocumentation)
        {
            if (MetaComment is not null)
                builder.NewSection().Add(MetaComment.Description);
            var made = string.Join(", ", Creates.Select(create => create.Kind.Article));
            builder.NewSection().Add(Lifetime() + (made.Length == 0 ? "" : " It makes " + made + (ForEachPlayer ? " for each player." : ".")));
        }
        return builder;
    }

    /// <summary>The ids it keeps, once it is compiled: an array each for each player (with Owners beside them), a
    /// variable each for the game with a condition, none for the game without one.</summary>
    internal IndexReference[] Ids { get; private set; } = [];
    internal IndexReference? Owners { get; private set; }

    /// <summary>Its rule (see the top of this file). None when it makes nothing.</summary>
    public void ToWorkshop(Workshop.ToWorkshop toWorkshop)
    {
        if (Creates.Count == 0) return;
        var deltinScript = toWorkshop.DeltinScript;
        var variables = deltinScript.VarCollection;
        var rule = new TranslateRule(deltinScript, "Show: " + Name, RuleEvent);
        var actionSet = rule.ActionSet.ContainVariableAssigner();

        // The condition: the rule's, and the wait's.
        Element? condition = null;
        if (Condition is not null)
        {
            condition = (Element)Condition.Parse(actionSet);
            rule.Conditions.Add(condition is { Function.Name: "Compare" }
                ? new Condition((Element)condition.ParameterValues[0], ((OperatorElement)condition.ParameterValues[1]).Operator, (Element)condition.ParameterValues[2])
                : new Condition(condition, Operator.Equal, Element.True()));
        }

        // Where the ids go: nowhere when nothing destroys them.
        bool kept = ForEachPlayer || condition is not null;
        if (kept)
        {
            var taken = new Dictionary<string, int>();
            Ids = Creates.Select(create =>
            {
                if (Creates.Count == 1) return variables.Assign(Name, true, false);
                taken[create.Suffix] = taken.GetValueOrDefault(create.Suffix) + 1;
                return variables.Assign(Name + create.Suffix + (taken[create.Suffix] == 1 ? "" : taken[create.Suffix].ToString()), true, false);
            }).ToArray();
            if (ForEachPlayer)
            {
                Owners = variables.Assign(Name + "Owners", true, false);
                // The arrays start empty: appending to a variable never set (0) would give [0, ...].
                foreach (var array in Ids.Append(Owners))
                    deltinScript.InitialGlobal.ActionSet.AddAction(array.SetVariable(Element.EmptyArray()));
            }
        }

        // Make them, and keep the ids.
        for (int i = 0; i < Creates.Count; i++)
        {
            var id = Creates[i].Call.Parse(actionSet);
            if (!kept) continue;
            actionSet.AddAction(ForEachPlayer
                ? Ids[i].ModifyVariable(Operation.AppendToArray, id)
                : Ids[i].SetVariable((Element)id));
        }
        if (Owners is not null)
            actionSet.AddAction(Owners.ModifyVariable(Operation.AppendToArray, Element.EventPlayer()));

        // Wait for the condition to stop holding, destroy them, and start again if it holds again.
        if (condition is not null)
        {
            actionSet.AddAction(Element.Part("Wait Until", Element.Not(condition), Element.Num(9999)));
            for (int i = 0; i < Creates.Count; i++)
            {
                if (Owners is null)
                {
                    actionSet.AddAction(Element.Part(Creates[i].Kind.Destroy, Ids[i].Get()));
                    continue;
                }
                var place = Element.IndexOfArrayValue(Owners.Get(), Element.EventPlayer());
                actionSet.AddAction(Element.Part(Creates[i].Kind.Destroy, Element.ValueInArray(Ids[i].Get(), place)));
                actionSet.AddAction(Ids[i].ModifyVariable(Operation.RemoveFromArrayByIndex, place));
            }
            if (Owners is not null)
                actionSet.AddAction(Owners.ModifyVariable(Operation.RemoveFromArrayByValue, Element.EventPlayer()));
            actionSet.AddAction(Element.LoopIfConditionIsTrue());
        }

        deltinScript.WorkshopRules.Add(deltinScript.GetRule(rule.GetRule()));
    }

    /// <summary>In "Show: a player left": destroys what belongs to players who no longer exist, and drops them.</summary>
    internal void CleanUp(ActionSet actionSet, IndexReference index)
    {
        if (Owners is null) return;
        var loop = new ForBuilder(actionSet, index, Element.CountOf(Owners.Get()));
        loop.Init();
        actionSet.AddAction(Element.If(Element.Not(Element.Part("Entity Exists", Element.ValueInArray(Owners.Get(), index.Get())))));
        for (int i = 0; i < Creates.Count; i++)
            actionSet.AddAction(Element.Part(Creates[i].Kind.Destroy, Element.ValueInArray(Ids[i].Get(), index.Get())));
        actionSet.AddAction(Element.End());
        loop.End();
        for (int i = 0; i < Creates.Count; i++)
            actionSet.AddAction(Ids[i].SetVariable(Element.Filter(Ids[i].Get(), Element.Part("Entity Exists", Element.ValueInArray(Owners.Get(), Element.ArrayIndex())))));
        actionSet.AddAction(Owners.SetVariable(Element.Filter(Owners.Get(), Element.Part("Entity Exists", Element.ArrayElement()))));
    }
}

/// <summary>The shows of a script, by whole name.</summary>
public class ShowsComponent : IComponent
{
    readonly Dictionary<string, ShowProvider> _shows = new();

    public IEnumerable<ShowProvider> All => _shows.Values;

    public void Init(DeltinScript deltinScript) { }

    /// <summary>Declares a show (at the top of a file, or in a namespace).</summary>
    public void Declare(ParseInfo parseInfo, Scope rootScope, ShowContext context)
    {
        var provider = new ShowProvider(parseInfo, rootScope, context);
        if (!_shows.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider))
            parseInfo.Error(Shows.Taken(provider.Name), context.Identifier.Range);
    }

    /// <summary>The shows' rules, in the order they are declared, and "Show: a player left" when any is for each
    /// player.</summary>
    public void ToWorkshop(Workshop.ToWorkshop toWorkshop)
    {
        foreach (var show in _shows.Values)
            show.ToWorkshop(toWorkshop);

        var forEachPlayer = _shows.Values.Where(show => show.Owners is not null).ToArray();
        if (forEachPlayer.Length == 0) return;
        var deltinScript = toWorkshop.DeltinScript;
        var rule = new TranslateRule(deltinScript, "Show: a player left", RuleEvent.OnPlayerLeave);
        var actionSet = rule.ActionSet.ContainVariableAssigner();
        var index = deltinScript.VarCollection.Assign("ShowLeftIndex", true, false);
        foreach (var show in forEachPlayer)
            show.CleanUp(actionSet, index);
        deltinScript.WorkshopRules.Add(deltinScript.GetRule(rule.GetRule()));
    }
}
