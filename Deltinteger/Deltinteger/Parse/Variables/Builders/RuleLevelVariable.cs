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
            // Syntax error if both the globalvar and playervar attributes are missing.
            if (!ComponentCollection.IsComponent<MacroComponent>() &&
                !ComponentCollection.IsAttribute(AttributeType.GlobalVar) &&
                !ComponentCollection.IsAttribute(AttributeType.PlayerVar))
                _diagnostics.Error("Expected the globalvar/playervar attribute.", _nameRange);

            RejectVirtualIfNotMacro();

            // A property has no tags; a macro has no variable to show or log, but can be a lobby setting (Tags.cs).
            if (ComponentCollection.IsComponent<Properties.PropertyComponent>())
                RejectAttributes(new TagIdentifier(TagKind.Setting, TagKind.Hud, TagKind.Inspect));
            else if (ComponentCollection.IsComponent<MacroComponent>())
                RejectAttributes(new TagIdentifier(TagKind.Hud, TagKind.Inspect));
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