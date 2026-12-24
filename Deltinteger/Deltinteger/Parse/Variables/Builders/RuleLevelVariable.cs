using System;
using System.Linq;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse
{
    class RuleLevelVariable : VarBuilder
    {
        public RuleLevelVariable(Scope operationalScope, IVarContextHandler contextHandler) : base(operationalScope, contextHandler) { }

        protected override void CheckComponents()
        {
            RejectAttributes(new AttributeComponentIdentifier(AttributeType.Ref, AttributeType.In, AttributeType.Static));
            // Syntax error if the globalvar, playervar and teamvar attributes are all missing.
            if (!ComponentCollection.IsComponent<MacroComponent>() &&
                !ComponentCollection.IsAttribute(AttributeType.GlobalVar) &&
                !ComponentCollection.IsAttribute(AttributeType.PlayerVar) &&
                !ComponentCollection.IsAttribute(AttributeType.TeamVar))
                _diagnostics.Error("Expected the globalvar, playervar or teamvar attribute.", _nameRange);

            // A team variable (TeamVariables.cs) is a variable: not a macro, which has none to keep a value for each team.
            // Its tags would show or log one value: a HUD can show Team.Team1.score itself.
            if (ComponentCollection.IsAttribute(AttributeType.TeamVar))
            {
                // 'teamvar' is a word, not a keyword: shown as one here.
                foreach (var word in ComponentCollection.Components.OfType<AttributeComponent>().Where(attribute => attribute.Attribute == AttributeType.TeamVar))
                    _parseInfo.Script.AddToken(word.Range, SemanticTokenType.Keyword);
                // (A property and a const say so in their own words.)
                if (ComponentCollection.IsComponent<MacroComponent>() && !ComponentCollection.IsComponent<Properties.PropertyComponent>()
                    && !ComponentCollection.IsComponent<ConstComponent>())
                    _diagnostics.Error("A macro is a value, not a variable that keeps one for each team: remove teamvar, or the ':' and its value", _nameRange);
                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed, TagKind.Compressed));
            }

            RejectVirtualIfNotMacro();

            // A property has no tags; a macro has no variable to show, log or pack, but can be a lobby setting (Tags.cs).
            if (ComponentCollection.IsComponent<Properties.PropertyComponent>())
                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect, TagKind.Packed, TagKind.Compressed));
            else if (ComponentCollection.IsComponent<MacroComponent>())
                RejectAttributes(new TagIdentifier(TagKind.Hud, TagKind.Inspect, TagKind.Packed, TagKind.Compressed));
        }

        protected override bool AllowsTags => true;
        // A globalvar or a playervar can be readonly, and a macro const (ClassModifiers.cs).
        protected override bool AllowsConst => true;
        protected override bool AllowsReadonly => true;

        protected override void Apply()
        {
            _varInfo.WholeContext = true;
            _varInfo.AccessLevel = AccessLevel.Public; // Set the access level.
            _varInfo.InitialValueResolve = InitialValueResolve.OnContent; // Get the inital value after elements have been resolved.
            _varInfo.CodeLensType = CodeLensSourceType.RuleVariable; // Set the code lens type.
            _varInfo.HandleRestrictedCalls = true; // Handle restricted calls.
        }
    }
}