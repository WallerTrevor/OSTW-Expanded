using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse
{
    public class RuleAction
    {
        public string Name { get; }
        public bool Disabled { get; }
        public ConditionAction[] Conditions { get; }
        public IStatement Block { get; }

        public RuleEvent EventType { get; private set; }
        public Team Team { get; private set; }
        public PlayerSelector Player { get; private set; }
        public ElementCountCodeLens ElementCountLens { get; }
        /// <summary>A rule template's list and names (RuleTemplates.cs): a rule is made for each value. Null for a rule.</summary>
        public RuleTemplate Template { get; }
        /// <summary>Where the rule is in the code, for what the editor shows about it (DeadCode.cs).</summary>
        public RuleOrigin Origin { get; }
        RuleSettings _settings;

        public double Priority;

        public RuleAction(ParseInfo parseInfo, Scope scope, RuleContext ruleContext)
        {
            Name = ruleContext.Name;
            Disabled = ruleContext.Disabled != null;
            DocRange ruleInfoRange = ruleContext.RuleToken?.Range;
            if ((ruleContext.NameToken?.Range ?? ruleInfoRange) is DocRange nameRange && ruleContext.Range is not null)
                Origin = new RuleOrigin(parseInfo.Script.Uri, nameRange, ruleContext.Range, Name);

            // A template's names may give each rule its Team or Player (RuleTemplates.cs), so they are known first.
            GetRuleSettings(parseInfo, scope, ruleContext, RuleTemplate.NamesOf(ruleContext.Template));

            // 'for' and 'every' are a class's rules' (ObjectRules.cs).
            if ((ruleContext.ForToken ?? ruleContext.EveryToken) is { } classOnly)
                parseInfo.Error(ObjectRules.OnlyInClass, classOnly.Range);

            // Store restricted calls
            CallInfo callInfo = new CallInfo(parseInfo.Script);

            // A rule template: its list, then its names, which the conditions and the actions read.
            if (ruleContext.Template is not null)
            {
                Template = new RuleTemplate(parseInfo.SetCallInfo(callInfo), scope, ruleContext);
                scope = Template.Scope;
            }

            // Get the conditions.
            Conditions = new ConditionAction[ruleContext.Conditions.Count];
            for (int i = 0; i < Conditions.Length; i++)
            {
                // Make sure both left and right parentheses exists.
                if (ruleContext.Conditions[i].LeftParen && ruleContext.Conditions[i].RightParen)
                    parseInfo.CreateExpressionCompletion(
                        scope,
                        ruleContext.Conditions[i].LeftParen.Range + ruleContext.Conditions[i].RightParen.Range
                    );

                // Watch for expressions that create actions.
                var conditionRestrictedCallHandler = IRestrictedCallHandler.New(restrictedCall =>
                {
                    if (restrictedCall.CallType == RestrictedCallType.Action)
                        restrictedCall.AddDiagnostic(parseInfo.Script.Diagnostics);
                    else
                        callInfo.AddRestrictedCall(restrictedCall);
                });

                // Get the condition value.
                var conditionExpression = parseInfo.SetCallInfo(callInfo)
                    .SetRestrictedCallHandler(conditionRestrictedCallHandler)
                    .GetExpression(scope, ruleContext.Conditions[i].Expression);

                // Ensure the conditions is a compatible type.
                if (!CodeTypeHelpers.IsCompatibleWithAny(conditionExpression.Type()))
                    parseInfo.Error("The value of a condition cannot be a constant or parallel value", ruleContext.Conditions[i].Expression.Range);

                Conditions[i] = new ConditionAction(
                    conditionExpression,
                    ruleContext.Conditions[i].Comment,
                    ruleContext.Conditions[i].Disabled
                );
            }

            // Get the block: it knows what the conditions check (NullSafety.cs).
            var ruleFlow = new NullFlow(Conditions.SelectMany(condition => NullSafety.Checks(condition.Expression).WhenTrue));
            Block = parseInfo.SetCallInfo(callInfo).SetNullFlow(ruleFlow).GetStatement(scope, ruleContext.Statement);

            // Check restricted calls.
            callInfo.CheckRestrictedCalls(EventType);

            // Each rule's Team and Player, when a name gives them.
            Template?.ReadSettings(_settings);

            // Get the rule order priority.
            if (ruleContext.Order != null)
                Priority = ruleContext.Order.Value;

            if (ruleInfoRange is not null)
            {
                ElementCountLens = new ElementCountCodeLens(ruleInfoRange);
                parseInfo.Script.AddCodeLensRange(ElementCountLens);
            }
        }

        private void GetRuleSettings(ParseInfo parseInfo, Scope scope, RuleContext ruleContext, string[] templateNames)
        {
            var settings = ReadSettings(parseInfo, ruleContext.Settings, templateNames);
            _settings = settings;
            EventType = settings.EventType;
            Team = settings.Team;
            Player = settings.Player;
        }

        /// <summary>A rule's settings: Event.OnDeath, Team.Team1, Player.Slot0, each with its completion and errors. A
        /// class's rules have them too (ObjectRules.cs). A rule template's names (<paramref name="templateNames"/>) may
        /// give each rule its Team or Player: Team.team (RuleTemplates.cs).</summary>
        public static RuleSettings ReadSettings(ParseInfo parseInfo, List<RuleSetting> ruleSettings, string[] templateNames = null)
        {
            RuleEvent EventType = RuleEvent.OngoingGlobal;
            Team Team = Team.All;
            PlayerSelector Player = PlayerSelector.All;
            RuleSetting teamContext = null, playerContext = null, teamFromName = null, playerFromName = null;
            bool setEventType = false, setTeam = false, setPlayer = false;

            foreach (var setting in ruleSettings)
            {
                // Add completion.
                switch (setting.Setting.Text)
                {
                    case "Event": AddCompletion(parseInfo, setting.Dot, setting.Value, EventItems); break;
                    case "Team": AddCompletion(parseInfo, setting.Dot, setting.Value, TeamItems); break;
                    case "Player": AddCompletion(parseInfo, setting.Dot, setting.Value, PlayerItems); break;
                }

                // Get the value.
                if (setting.Value != null)
                {
                    var alreadySet = new Diagnostic("The " + setting.Setting.Text + " rule setting was already set.", setting.Range, Diagnostic.Error);
                    string name = setting.Value.Text;
                    DocRange range = setting.Value.Range;

                    switch (setting.Setting.Text)
                    {
                        case "Event":
                            if (setEventType) parseInfo.Script.Diagnostics.AddDiagnostic(alreadySet);
                            EventType = GetMember<RuleEvent>("Event", name, parseInfo.Script.Diagnostics, range);
                            setEventType = true;
                            break;

                        case "Team":
                            if (setTeam) parseInfo.Script.Diagnostics.AddDiagnostic(alreadySet);
                            if (templateNames?.Contains(name) == true)
                                teamFromName = setting;
                            else
                                Team = GetMember<Team>("Team", name, parseInfo.Script.Diagnostics, range);
                            setTeam = true;
                            teamContext = setting;
                            break;

                        case "Player":
                            if (setPlayer) parseInfo.Script.Diagnostics.AddDiagnostic(alreadySet);
                            if (templateNames?.Contains(name) == true)
                                playerFromName = setting;
                            else
                                Player = GetMember<PlayerSelector>("Player", name, parseInfo.Script.Diagnostics, range);
                            setPlayer = true;
                            playerContext = setting;
                            break;

                        default:
                            parseInfo.Script.Diagnostics.Error("Expected an enumerator of type 'Event', 'Team', or 'Player'.", setting.Setting.Range);
                            break;
                    }
                }
            }

            // Set the event type to player if the event type was not set and player or team was changed. A template's
            // name may give each rule a team or a player, so its rules are player rules.
            if (!setEventType && ((setPlayer && (Player != PlayerSelector.All || playerFromName is not null)) || (setTeam && (Team != Team.All || teamFromName is not null))))
                EventType = RuleEvent.OngoingPlayer;

            if (setEventType && EventType == RuleEvent.OngoingGlobal)
            {
                // Syntax error if the event type is global and the team type is not default.
                if (Team != Team.All || teamFromName is not null)
                    parseInfo.Script.Diagnostics.Error("Can't change rule Team type with an event type of Ongoing Global.", teamContext.Range);
                // Syntax error if the event type is global and the player type is not default.
                if (Player != PlayerSelector.All || playerFromName is not null)
                    parseInfo.Script.Diagnostics.Error("Can't change rule Player type with an event type of Ongoing Global.", playerContext.Range);
            }

            return new(EventType, Team, Player, setEventType || setTeam || setPlayer) { TeamFromName = teamFromName, PlayerFromName = playerFromName };
        }

        private static T GetMember<T>(string groupName, string name, FileDiagnostics diagnostics, DocRange range) where T : Enum
        {
            var elementEnum = ElementRoot.Instance.GetEnum(groupName);

            foreach (var m in elementEnum.Members)
                if (name == m.CodeName())
                    return m.ToEnum<T>();

            diagnostics.Error("Invalid " + groupName + " value.", range);
            return default(T);
        }

        /// <summary>Adds the completion for a rule setting.</summary>
        private static void AddCompletion(ParseInfo parseInfo, Token dot, Token value, CompletionItem[] items)
        {
            // Do nothing if there is no dot.
            if (dot == null || parseInfo.Script.IsTokenLast(dot)) return;

            // Add the completion.
            parseInfo.Script.AddCompletionRange(new CompletionRange(
                parseInfo.TranslateInfo,
                items,
                // Use the start of the next token if the value token is null.
                dot.Range.End + (value != null ? value.Range.End : parseInfo.Script.NextToken(dot).Range.Start),
                CompletionRangeKind.ClearRest
            ));
        }

        private static readonly CompletionItem[] EventItems = GetItems(ElementRoot.Instance.GetEnum("Event"));
        private static readonly CompletionItem[] TeamItems = GetItems(ElementRoot.Instance.GetEnum("Team"));
        private static readonly CompletionItem[] PlayerItems = GetItems(ElementRoot.Instance.GetEnum("Player"));

        private static CompletionItem[] GetItems(ElementEnum elementEnum) => elementEnum.Members.Select(m => new CompletionItem()
        {
            Label = m.CodeName(),
            Detail = m.CodeName(),
            Kind = CompletionItemKind.Constant
        }).ToArray();
    }

    public class ConditionAction
    {
        public IExpression Expression { get; }
        public MetaComment Comment { get; }
        public bool Disabled { get; }

        public ConditionAction(IExpression expression, MetaComment comment, bool disabled)
        {
            Expression = expression;
            Comment = comment;
            Disabled = disabled;
        }
    }

    /// <summary>A rule's Event, Team and Player, and whether any of them was written.</summary>
    public readonly record struct RuleSettings(RuleEvent EventType, Team Team, PlayerSelector Player, bool AnySet)
    {
        /// <summary>Team.team and Player.hero in a rule template (RuleTemplates.cs): each rule's comes from a name.</summary>
        public RuleSetting TeamFromName { get; init; }
        public RuleSetting PlayerFromName { get; init; }
    }
}
