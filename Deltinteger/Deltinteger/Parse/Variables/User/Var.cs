using System;
using System.Linq;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Parse.Variables.Build;
using Deltin.Deltinteger.Parse.Variables.VanillaLink;

namespace Deltin.Deltinteger.Parse
{
    public class Var : IVariable, IElementProvider, IDeclarationKey
    {
        private readonly ParseInfo _parseInfo;

        // IScopeable
        public string Name { get; }
        public AccessLevel AccessLevel { get; }
        public Location DefinedAt { get; }
        public bool WholeContext { get; }

        // Attributes
        public CodeType CodeType { get; private set; }
        public VariableType VariableType { get; private set; }
        public StoreType StoreType { get; private set; }
        public bool InExtendedCollection { get; }
        public bool Ref { get; }
        public int ID { get; }
        public bool Static { get; }
        public bool Recursive { get; }
        public Lambda.IBridgeInvocable BridgeInvocable { get; }
        public bool RequiresCapture { get; }
        public bool IsMacro { get; }
        /// <summary>A property: a macro of its get's value (see Properties.cs).</summary>
        public bool IsProperty { get; }
        /// <summary>A property with a set: assigning it runs PropertySetter.</summary>
        public bool HasSetter { get; }
        /// <summary>A property's set as a method, once it is made (Properties.MakeSetter). Null when the set could not
        /// be made (an error says why).</summary>
        public DefinedMethodProvider PropertySetter { get; set; }
        /// <summary>Code assigns the variable somewhere, or gives it to a ref parameter (VariableResolve).</summary>
        public bool IsAssigned { get; set; }
        /// <summary>A record's value: it can't be assigned (Records.cs).</summary>
        public bool ReadOnly { get; }
        /// <summary>Declared readonly (ClassModifiers.cs).</summary>
        public bool Readonly { get; }
        /// <summary>Declared const (ClassModifiers.cs).</summary>
        public bool IsConst { get; }
        /// <summary>Declared owned (Destructors.cs): delete destroys the entity it holds.</summary>
        public bool Owned { get; }
        /// <summary>Declared teamvar: a value for each team, kept in a global variable (TeamVariables.cs).</summary>
        public bool IsTeamVariable { get; }
        /// <summary>What an owned field holds, learned from the create actions that set it (Destructors.cs); null until
        /// one does.</summary>
        public Destructors.OwnedKind OwnedKind { get; set; }
        /// <summary>Declared with '?': its values may be null, and are checked before they are used (NullSafety.cs).</summary>
        public bool Nullable { get; }
        /// <summary>Its tags (Tags.cs): @Setting makes its value a lobby setting, @Hud shows it, @Inspect logs its assignments.</summary>
        public TagComponent[] Tags { get; }
        /// <summary>@Inspect: each assignment logs the variable to the Workshop Inspector (Tags.cs).</summary>
        public bool Inspect { get; set; }
        /// <summary>@Packed: kept in a few bits of a workshop variable shared with other packed variables (Packing.cs).
        /// Known when the variable is made; what it holds (Packing) once its tags are worked out.</summary>
        public bool IsPacked { get; }
        /// <summary>A packed variable's values and bits, or null until worked out (or after an error says why it can't be
        /// packed).</summary>
        public PackedRange Packing { get; set; }
        /// <summary>@Compressed: its array written out is kept as text and decompressed at the start of the game
        /// (Compression.cs).</summary>
        public bool IsCompressed { get; }
        public bool Virtual { get; }
        public bool Override { get; }
        public bool Persist { get; }
        private readonly SemanticTokenType _tokenType;
        private readonly TokenModifier[] _tokenModifiers;
        private readonly bool _handleRestrictedCalls;
        private readonly bool _inferType;
        private readonly VariableTypeHandler _variableTypeHandler;
        public MarkupBuilder Documentation { get; }
        public VariableLinkExpressionCollection LinkTargetVanilla { get; }

        /// <summary>The scope the variable and initial value will use.</summary>
        private readonly Scope _operationalScope;
        /// <summary>Determines when the initial value should be resolved.</summary>
        private readonly InitialValueResolve _initialValueResolve;
        /// <summary>Stores the context of the initial value.</summary>
        private readonly IParseExpression _initialValueContext;

        public CallInfo CallInfo { get; }

        /// <summary>The resulting intial value. This will be null if there is no initial value.
        /// If _initialValueResolve is Instant, this will be set when the Var object is created.
        /// If it is ApplyBlock, this will be set when SetupBlock runs.</summary>
        public IVariableDefault InitialValue { get; private set; }

        public IExpression InitialValueExpression { get; private set; }

        public ValueSolveSource ValueReady { get; } = new ValueSolveSource();

        public IRecursiveCallHandler RecursiveCallHandler { get; }

        public Var(VarInfo varInfo)
        {
            Name = varInfo.Name;
            DefinedAt = varInfo.DefinedAt;
            _parseInfo = varInfo.ParseInfo;
            AccessLevel = varInfo.AccessLevel;
            WholeContext = varInfo.WholeContext;
            CodeType = varInfo.Type;
            InExtendedCollection = varInfo.InExtendedCollection;
            Ref = varInfo.Ref;
            ID = varInfo.ID;
            Static = varInfo.Static;
            Recursive = varInfo.Recursive;
            BridgeInvocable = varInfo.BridgeInvocable;
            RequiresCapture = varInfo.RequiresCapture;
            IsMacro = varInfo.IsMacro;
            IsProperty = varInfo.IsProperty;
            HasSetter = varInfo.HasSetter;
            ReadOnly = varInfo.ReadOnly;
            Readonly = varInfo.Readonly;
            IsConst = varInfo.IsConst;
            Owned = varInfo.Owned;
            IsTeamVariable = varInfo.IsTeamVariable;
            Nullable = varInfo.Nullable;
            Tags = varInfo.Tags.ToArray();
            IsPacked = Tags.Any(tag => tag.Kind == TagKind.Packed);
            IsCompressed = Tags.Any(tag => tag.Kind == TagKind.Compressed);
            Virtual = varInfo.Virtual;
            Override = varInfo.Override;
            Persist = varInfo.Persist;
            _tokenType = varInfo.TokenType;
            _tokenModifiers = varInfo.TokenModifiers.ToArray();
            _handleRestrictedCalls = varInfo.HandleRestrictedCalls;
            _inferType = varInfo.InferType;
            Documentation = varInfo.Documentation;
            LinkTargetVanilla = varInfo.LinkTargetVanilla;
            _initialValueContext = varInfo.InitialValueContext;
            _initialValueResolve = varInfo.InitialValueResolve;
            _operationalScope = varInfo.Scope;

            bool doRecursiveCheck = _parseInfo.CurrentCallInfo is null && IsMacro;
            if (doRecursiveCheck)
            {
                RecursiveCallHandler = new VariableRecursiveCallHandler(this);
                CallInfo = new CallInfo(RecursiveCallHandler, _parseInfo.Script);
                _parseInfo.TranslateInfo.GetComponent<RecursionCheckComponent>().AddCheck(CallInfo);
            }

            if (_initialValueContext is not null)
                InitialValue = IVariableDefault.Create(actionSet => InitialValueExpression.Parse(actionSet));

            _variableTypeHandler = varInfo.VariableTypeHandler;
            if (!_inferType)
                AddScriptData();

            // An owned field that no create action sets is warned about (Destructors.cs).
            if (Owned)
                _parseInfo.TranslateInfo.GetComponent<OwnedFields>().Add(this, _parseInfo.Script.Diagnostics);

            // Only values that can be null and be checked can be declared with '?'.
            if (Nullable && CodeType is not null && !NullSafety.CanBeNull(CodeType) && DefinedAt is not null)
                _parseInfo.Error($"Only a Player, a class or an interface can be marked ? (may be null): a {CodeType.GetName()} can't be checked", DefinedAt.range);

            if (ID != -1)
            {
                if (VariableType == VariableType.Global)
                    _parseInfo.TranslateInfo.VarCollection.Reserve(ID, true, _parseInfo.Script.Diagnostics, DefinedAt.range);
                else if (VariableType == VariableType.Player)
                    _parseInfo.TranslateInfo.VarCollection.Reserve(ID, false, _parseInfo.Script.Diagnostics, DefinedAt.range);
            }

            // Get the initial value.
            if (_initialValueResolve == InitialValueResolve.Instant)
                GetInitialValue();
            else
                _parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.Content, GetInitialValue);

            if (DefinedAt != null)
            {
                _parseInfo.Script.AddCodeLensRange(new ReferenceCodeLensRange(this, _parseInfo, varInfo.CodeLensType, DefinedAt.range));
                _parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(DefinedAt.range, true));

                if (varInfo.NotifyContextOfGeneratedActions && !IsMacro)
                    _parseInfo.NotifyCreatesAction(DefinedAt);
            }
        }

        private void GetInitialValue()
        {
            // Get the initial value.
            if (_initialValueContext != null)
            {
                ParseInfo parseInfo = this._parseInfo;

                // Store the initial value's restricted calls.
                RestrictedCallList restrictedCalls = null;
                if (_handleRestrictedCalls)
                    restrictedCalls = [];

                // The parseInfo used to get the variable's value.
                ParseInfo initialValueParseInfo = parseInfo.SetIsUsedAsValue(true);

                // If the variable type is known, set the expected type.
                if (CodeType != null)
                    initialValueParseInfo = initialValueParseInfo.SetExpectType(CodeType);

                // A static variable is one for its type: its value is given no object (this in it crashed the compiler).
                if (Static && parseInfo.TypeInitializer is { } owner)
                    initialValueParseInfo = initialValueParseInfo.SetNoThis($"{Name} is static, so its value has no 'this': there is one {owner.Name}.{Name}, not one for each of its {(owner is DefinedStructInitializer ? "values" : "objects")}");

                // Create CallInfo if it does not already exist in the current context.
                if (parseInfo.CurrentCallInfo is null && CallInfo is not null)
                    initialValueParseInfo = initialValueParseInfo.SetCallInfo(CallInfo);

                // Create a new restricted call handler so that various systems may be notified about restricted calls in the initial value.
                initialValueParseInfo = initialValueParseInfo.SetRestrictedCallHandler(IRestrictedCallHandler.New(restrictedCall =>
                {
                    // This is used for top-level globalvar/playervar variables to ensure that the value is compatible
                    // with the 'Initial Global' and 'Initial Player' generated rules.
                    if (_handleRestrictedCalls)
                        restrictedCalls.Add(restrictedCall);

                    // Notify our CallInfo about the restricted call so that it may be propogated by the variable's callers.
                    CallInfo?.AddRestrictedCall(restrictedCall);

                    // Notify any outer entity interested in this variable's restricted calls,
                    // i.e. parameters that need to know if a restricted call is used in the variable's initial value.
                    parseInfo.RestrictedCallHandler?.AddRestrictedCall(restrictedCall);
                }));

                // Parse the initial value.
                InitialValueExpression = initialValueParseInfo.GetExpression(_operationalScope, _initialValueContext);

                // Get the inferred type.
                if (_inferType)
                {
                    CodeType = InitialValueExpression.Type();
                    _variableTypeHandler.SetType(CodeType);
                    AddScriptData();
                }

                // If the initial value's type is constant, make sure the constant type's implements the variable's type.
                var initialValueType = InitialValueExpression?.Type();
                if (initialValueType != null && initialValueType.IsConstant() && !initialValueType.Implements(CodeType))
                    parseInfo.Script.Diagnostics.Error($"The type '{initialValueType.Name}' cannot be stored.", _initialValueContext.Range);

                // If the variable's type is constant, make sure the value's type matches. Then its kind: a Direction
                // as a Position's starting value is a warning (Kinds.cs).
                else if (SemanticsHelper.ExpectValueType(parseInfo, InitialValueExpression, CodeType, _initialValueContext.Range) && !_inferType)
                    Kinds.CheckVariable(parseInfo, Name, CodeType, InitialValueExpression.Type(), _initialValueContext.Range);

                // Check restricted calls. A starting value is set by actions, so it can make an object.
                if (_handleRestrictedCalls)
                    foreach (RestrictedCall call in restrictedCalls)
                        // If the variable type is global, or the variable type is player and the restricted call type is not player...
                        if (!call.MakesObject && (VariableType == VariableType.Global ||
                            (VariableType == VariableType.Player && call.CallType != RestrictedCallType.EventPlayer)))
                            // ... then add the error.
                            call.AddDiagnostic(parseInfo.Script.Diagnostics);

                // A const's value is known when the code compiles (ClassModifiers.cs).
                if (IsConst && ClassModifiers.ConstValueProblem(Name, InitialValueExpression, CodeType) is string constProblem)
                    parseInfo.Script.Diagnostics.Error(constProblem, _initialValueContext.Range);

                // An owned field's starting value: what it holds (Destructors.cs).
                if (Owned)
                    Destructors.OnOwnedValue(parseInfo, this, InitialValueExpression, AssignmentOperator.Equal, _initialValueContext.Range);
            }

            else if (_inferType && CodeType == null)
            {
                CodeType = _parseInfo.Types.Any();
                _variableTypeHandler.SetType(CodeType);
                AddScriptData();
            }

            // Tags (Tags.cs). With @Setting the value is a lobby setting, whose default is the value given.
            if (Tags.Length > 0 && TagRules.Resolve(_parseInfo, _operationalScope, this, Tags, _initialValueContext?.Range) is IExpression setting)
            {
                InitialValueExpression = setting;
                InitialValue ??= IVariableDefault.Create(actionSet => InitialValueExpression.Parse(actionSet));
            }

            ValueReady.Set();
        }

        private void AddScriptData()
        {
            VariableType = _variableTypeHandler.GetVariableType();
            StoreType = _variableTypeHandler.GetStoreType();

            if (DefinedAt != null)
            {
                _parseInfo.Script.AddToken(DefinedAt.range, _tokenType, _tokenModifiers);
                _parseInfo.Script.AddHover(DefinedAt.range, GetLabel());
            }
        }

        public MarkupBuilder GetLabel()
        {
            // A team variable says what it is and where its values are (TeamVariables.cs).
            if (IsTeamVariable)
                return TeamVariables.Label(CodeType, Name, Documentation);

            string typeName = "define";
            if (CodeType != null) typeName = CodeType.GetName();

            var builder = new MarkupBuilder().StartCodeLine().Add(typeName + " " + Name).EndCodeLine();

            if (Documentation != null)
                builder.NewSection().Add(Documentation);

            // Packed: where its bits are and what each use costs are on @Packed's hover (Packing.cs).
            if (IsPacked)
                builder.NewSection().Add(PackedVariables.LabelNote);
            // Compressed: decompressed at the start; its size and costs are on @Compressed's hover (Compression.cs).
            if (IsCompressed)
                builder.NewSection().Add(CompressedVariables.LabelNote);

            return builder;
        }

        public override string ToString()
        {
            string name = "[" + Name;

            if (CodeType != null) name += ", Type:" + CodeType.Name;
            name += ", Access:" + AccessLevel.ToString();
            name += ", Store:" + StoreType.ToString();
            name += "]";
            return name;
        }

        public IVariableInstance GetDefaultInstance(CodeType definedIn) => new VariableInstance(this, InstanceAnonymousTypeLinker.Empty, definedIn);
        public IScopeable AddInstance(IScopeAppender scopeHandler, InstanceAnonymousTypeLinker genericsLinker)
        {
            var instance = new VariableInstance(this, genericsLinker, scopeHandler.DefinedIn());
            scopeHandler.Add(instance, Static);
            return instance;
        }
        public void AddDefaultInstance(IScopeAppender scopeHandler) => scopeHandler.Add(GetDefaultInstance(scopeHandler.DefinedIn()), Static);
        public IVariableInstance GetInstance(CodeType definedIn, InstanceAnonymousTypeLinker genericsLinker) => new VariableInstance(this, genericsLinker, definedIn);

        // Used to ensure we do not create infinite loops with inline variables.
        class VariableRecursiveCallHandler(Var var) : IRecursiveCallHandler
        {
            public CallInfo CallInfo => var.CallInfo;
            public string TypeName => "variable";
            public bool CanBeRecursivelyCalled() => false;
            public bool IsEqualTo(IRecursiveCallHandler calling) => ReferenceEquals(calling, this);
            public string GetLabel(DeltinScript deltinScript) => var.GetLabel();
        }
    }

    public enum VariableType
    {
        // Dynamic variables are either global or player, depending on the rule it is defined in.
        Dynamic,
        // Global variable.
        Global,
        // Player variable.
        Player,
        // The variable references an element.
        ElementReference
    }

    public enum StoreType
    {
        None,
        FullVariable,
        Indexed
    }

    public enum InitialValueResolve
    {
        Instant,
        OnContent
    }
}