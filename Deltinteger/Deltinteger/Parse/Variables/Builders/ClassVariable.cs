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
                    AttributeType.GlobalVar, AttributeType.PlayerVar, AttributeType.TeamVar,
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
        // An object's field can be owned: delete destroys what it holds (Destructors.cs). A struct's field can't: a struct
        // is a value, which nothing deletes (structs make their fields with this builder too).
        protected override bool AllowsOwned => _scopeHandler is DefinedClassInitializer;

        protected override void Apply()
        {
            if (!_varInfo.Static && _varInfo.Type != null && _varInfo.Type.IsConstant())
                _diagnostics.Error("Non-static variables with workshop constant types are not allowed.", _typeRange);

            // An owned field holds one entity (Destructors.cs).
            if (_varInfo.Owned && _varInfo.Type is ArrayType)
                _diagnostics.Error(Destructors.OwnedArray, _typeRange);

            _varInfo.WholeContext = true;
            _varInfo.CodeLensType = CodeLensSourceType.ClassVariable;
            _varInfo.InitialValueResolve = InitialValueResolve.OnContent;
        }
    }
}