using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse
{
    class ClassVariable : VarBuilder
    {
        public ClassVariable(IScopeHandler scopeHandler, IVarContextHandler contextHandler) : base(scopeHandler, contextHandler) { }

        protected override void CheckComponents()
        {
            RejectAttributes(
                new AttributeComponentIdentifier(
                    AttributeType.GlobalVar, AttributeType.PlayerVar,
                    AttributeType.Ref, AttributeType.In, AttributeType.Persist
                ),
                new ComponentIdentifier<WorkshopIndexComponent>(),
                new ComponentIdentifier<ExtendedCollectionComponent>()
            );
            RejectVirtualIfNotMacro();
        }

        // A field can be readonly, and a const (ClassModifiers.cs) is one for the type.
        protected override bool AllowsConst => true;
        protected override bool AllowsReadonly => true;
        protected override bool ConstIsStatic => true;

        protected override void Apply()
        {
            if (!_varInfo.Static && _varInfo.Type != null && _varInfo.Type.IsConstant())
                _diagnostics.Error("Non-static variables with workshop constant types are not allowed.", _typeRange);

            _varInfo.WholeContext = true;
            _varInfo.CodeLensType = CodeLensSourceType.ClassVariable;
            _varInfo.InitialValueResolve = InitialValueResolve.OnContent;
        }
    }
}