using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Parse.Functions.Builder;
using Deltin.Deltinteger.Parse.Functions.Builder.User;
using Deltin.Deltinteger.Parse.Vanilla;

namespace Deltin.Deltinteger.Parse
{
    public class DefinedMethodProvider : IElementProvider, IMethodProvider, ITypeArgTrackee, IApplyBlock, IDeclarationKey, IGetContent
    {
        /// <summary>The method's name. A property's set is SetName (SetHealth): its workshop subroutine and variables are
        /// named from it. An operator's is the operator, the '+' (see WorkshopName).</summary>
        public string Name => SetterOf is null ? Context.Identifier.GetText() : "Set" + Context.Identifier.GetText();
        /// <summary>What its workshop variables are named from: its name, or an operator's struct and operator, as in
        /// Vec2Add (OperatorOverloads.cs).</summary>
        public string WorkshopName => IsOperator ? OperatorOverloads.WorkshopName(this) : Name;
        /// <summary>An operator of a struct, as in Vec2 operator +(Vec2 left, Vec2 right): ... (OperatorOverloads.cs). It is
        /// in no scope: the values on each side of the operator find it.</summary>
        public bool IsOperator => Context.OperatorWord is not null;
        public LanguageServer.Location DefinedAt => new LanguageServer.Location(_parseInfo.Script.Uri, Context.Identifier.GetRange(Context.Range));

        public FunctionContext Context { get; }
        public IDefinedTypeInitializer ContainingType { get; }

        public bool Static { get; }
        public bool IsSubroutine { get; }
        public string SubroutineName { get; }
        public AccessLevel AccessLevel { get; }
        public bool Recursive { get; }
        public bool Virtual { get; }
        /// <summary>No body: the classes that extend its class give it one, and it is virtual (ClassModifiers.cs).</summary>
        public bool IsAbstract { get; }
        /// <summary>A sealed override: the classes that extend its class can't override it again.</summary>
        public bool Sealed { get; }
        public bool Ref { get; }
        /// <summary>An extension method: its first parameter is 'this', so it is also called on a value of that
        /// parameter's type, as in EventPlayer().Heal(50) (ExtensionMethods.cs).</summary>
        public bool IsExtension { get; }
        public bool SubroutineDefaultGlobal { get; }
        public VanillaSubroutine? TargetVanillaSubroutine { get; }

        public AnonymousType[] GenericTypes { get; }
        public CodeType ReturnType { get; }
        public ParameterProvider[] ParameterProviders { get; }
        public CodeType[] ParameterTypes { get; }

        public DefinedMethodInstance OverridingFunction { get; }

        /// <summary>The property this method is the set of (Properties.cs), or null. No scope holds a set: assigning its
        /// property runs it, and the property is what code and the editor name.</summary>
        public Var SetterOf { get; }
        /// <summary>Declared "Player? Find()": what it gives back may be null (NullSafety.cs).</summary>
        public bool ReturnsNullable => Context.Type is ParseType { Nullable: not null };
        public ScriptFile Script => _parseInfo.Script;

        /// <summary>
        /// The method at the start of the chain of overrides this one belongs to: the method it overrides, the method
        /// that one overrides, and so on (this method itself when it overrides nothing). An override and the methods it
        /// overrides are one method to rename and to find the uses of, so they are all linked to this one.
        /// </summary>
        public DefinedMethodProvider OverrideRoot
        {
            get
            {
                var root = this;
                for (int depth = 0; depth < 100 && root.OverridingFunction?.Provider is DefinedMethodProvider overridden && overridden != root; depth++)
                    root = overridden;
                return root;
            }
        }

        public CallInfo CallInfo { get; }

        public BlockAction Block { get; private set; }
        public bool MultiplePaths { get; private set; }
        public IExpression SingleReturnValue { get; private set; }
        public IExpression MacroValue { get; private set; }
        public ValueSolveSource ContentReady { get; } = new ValueSolveSource();
        public ParsedMetaComment MetaComment { get; }

        ITypeArgTrackee IMethodExtensions.Tracker => this;
        int ITypeArgTrackee.GenericsCount => GenericTypes.Length;

        private readonly ParseInfo _parseInfo;
        private readonly Scope _methodScope;

        private DefinedMethodProvider(ParseInfo parseInfo, IScopeHandler scopeProvider, FunctionContext context, IDefinedTypeInitializer containingType, Var setterOf)
        {
            _parseInfo = parseInfo;
            Context = context;
            ContainingType = containingType;
            SetterOf = setterOf;

            IsSubroutine = context.Subroutine?.Name is not null;

            CallInfo = new CallInfo(new RecursiveCallHandler(this, recursionAllowed: IsSubroutine || context.Attributes.Recursive), parseInfo.Script, ContentReady);

            DocRange nameRange = context.Identifier.Range;

            // Get the attributes.
            var attributes = new GenericAttributeAppender(AttributeType.In, AttributeType.GlobalVar, AttributeType.PlayerVar);
            AttributesGetter.GetAttributes(parseInfo.Script.Diagnostics, context.Attributes, attributes);

            // Set the attributes. An operator is public and static, and none of the others (OperatorOverloads.cs says so).
            bool isOperator = IsOperator;
            Static = attributes.IsStatic || isOperator;
            Recursive = attributes.IsRecursive && !isOperator;
            IsAbstract = attributes.IsAbstract && !isOperator;
            Sealed = attributes.IsSealed && !isOperator;
            Virtual = (attributes.IsVirtual || IsAbstract) && !isOperator;
            AccessLevel = isOperator ? AccessLevel.Public : attributes.Accessor;
            Ref = attributes.Ref && !isOperator;

            // Get subroutine info.
            if (IsSubroutine)
            {
                SubroutineName = context.Subroutine.Name.Text.RemoveQuotes();
                SubroutineDefaultGlobal = !context.PlayerVar;

                if (context.Subroutine.Target)
                {
                    // Do not allow targetting a workshop subroutine if there are type arguments.
                    if (context.TypeArguments.Count != 0)
                        parseInfo.Error($"Cannot target a workshop subroutine with type arguments", context.Subroutine.Target);
                    else // Ensure that the subroutine exists.
                    {
                        var targetName = context.Subroutine.Target.Text.RemoveQuotes();

                        // Find vanilla subroutine in scope.
                        TargetVanillaSubroutine = parseInfo.ScopedVanillaVariables?.GetSubroutine(targetName);
                        if (TargetVanillaSubroutine is null)
                            parseInfo.Error($"No workshop subroutine named '{targetName}' is in the current scope", context.Subroutine.Target);
                    }
                }

                if (Ref)
                {
                    parseInfo.Error("Ref functions cannot be subroutines", nameRange);
                }
            }

            // 'ref' functions can only be defined inside of structs.
            if (Ref && !CodeTypeHelpers.IsProviderStruct(containingType))
                parseInfo.Error("Ref functions may only be defined inside structs", nameRange);

            // Recursive function that is not a subroutine.
            if (Recursive && !IsSubroutine)
            {
                // Strictly enforce instance function to be a recursive subroutine.
                if (containingType is not null)
                    parseInfo.Error("Recursive functions inside classes or structs must be a subroutine", nameRange);
                // Add warning if a recursive function is not a subroutine.
                else
                    parseInfo.Warning("Consider turning this recursive function into a subroutine", nameRange);
            }

            // Setup the scope.
            var containingScope = scopeProvider.GetScope(Static);
            containingScope.MethodContainer = true;
            _methodScope = containingScope.Child(true);

            // Get the generics.
            GenericTypes = AnonymousType.GetGenerics(parseInfo, context.TypeArguments, this);
            foreach (var type in GenericTypes)
                _methodScope.AddType(new GenericCodeTypeInitializer(type));

            // Their constraints: where T : Damageable (GenericConstraints.cs).
            GenericConstraints.Resolve(parseInfo, _methodScope, GenericTypes, context.Constraints, Name);

            // Get the type.
            if (!context.Type.IsVoid)
                ReturnType = TypeFromContext.GetCodeTypeFromContext(parseInfo, _methodScope, context.Type);
            if (ReturnsNullable && ReturnType is not null && !NullSafety.CanBeNull(ReturnType))
                parseInfo.Error($"Only a Player, a class or an interface can be marked ? (may be null): a {ReturnType.GetName()} can't be checked", ((ParseType)context.Type).Nullable);

            // Get the function description.
            MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);

            // Setup the parameters.
            ParameterProviders = ParameterProvider.GetParameterProviders(parseInfo, _methodScope, context.Parameters, IsSubroutine, SubroutineDefaultGlobal, MetaComment,
                thisRefused: isOperator ? OperatorOverloads.ThisRefused : ExtensionMethods.Refusal(Name, containingType));
            ParameterTypes = ParameterProviders.Select(p => p.Type).ToArray();
            IsExtension = ParameterProviders.Length > 0 && ParameterProviders[0].Attributes.This && !isOperator;
            if (IsExtension)
                parseInfo.TranslateInfo.GetComponent<ExtensionMethodsComponent>().Add(parseInfo, this);

            // Override
            if (attributes.IsOverride && !isOperator)
            {
                OverridingFunction = (DefinedMethodInstance)scopeProvider.GetOverridenFunction(parseInfo.TranslateInfo, new FunctionOverrideInfo(Name, ParameterTypes));
                if (OverridingFunction == null)
                    SemanticsHelper.CouldNotOverride(parseInfo, nameRange, "method");
                // A sealed override stops the classes that extend its class from overriding it again.
                else if (OverridingFunction.Provider.Sealed)
                    parseInfo.Error($"{OverridingFunction.Provider.ContainingType?.Name}.{Name} is sealed, so {containingType?.Name} can't override it", nameRange);
            }

            if (isOperator)
                OperatorOverloads.CheckDeclaration(parseInfo, this, containingType);
            else
                CheckModifiers(parseInfo, context, containingType, attributes, nameRange);

            bool aspectOfDefinitionGeneratesActions = !context.Colon && (IsSubroutine || ParameterProviders.Any(pp => !(pp.Attributes.In || pp.Attributes.Ref)));
            if (aspectOfDefinitionGeneratesActions)
                CallInfo.AddRestrictedCall(new(RestrictedCallType.Action, parseInfo.GetLocation(nameRange), "Function generates actions"));

            // Check conflicts and add to scope, with the LSP elements. A property's set has none: it is the property's. An
            // operator is in no scope: it has its own (OperatorOverloads.cs).
            if (isOperator)
                OperatorOverloads.OnDeclared(parseInfo, this);
            else if (setterOf is null)
            {
                scopeProvider.CheckConflict(parseInfo, new(Name, ParameterTypes), nameRange);
                scopeProvider.Add(GetDefaultInstance(scopeProvider.DefinedIn()), Static);

                // Add LSP elements
                // Hover
                parseInfo.Script.AddHover(nameRange, GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));
                // 'references' code lens
                parseInfo.Script.AddCodeLensRange(new ReferenceCodeLensRange(this, parseInfo, CodeLensSourceType.Function, DefinedAt.range));
                // Rename & go-to-definition. An override's name also names the method it overrides: renaming one renames both.
                if (OverrideRoot != this)
                    parseInfo.Script.Elements.AddDeclarationCall(OverrideRoot, new DeclarationCall(nameRange, false));
                parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(nameRange, true));
            }
            // todo: 'override' code lens
            // if (Attributes.IsOverrideable)
            //     parseInfo.Script.AddCodeLensRange(new ImplementsCodeLensRange(this, parseInfo.Script, CodeLensSourceType.Function, nameRange));

            // Add the CallInfo to the recursion check.
            parseInfo.TranslateInfo.GetComponent<RecursionCheckComponent>().AddCheck(CallInfo);

            // Queue content for staged initiation.
            parseInfo.TranslateInfo.StagedInitiation.On(this);
        }

        /// <summary>abstract and sealed: where they can go, and what goes with them (ClassModifiers.cs).</summary>
        void CheckModifiers(ParseInfo parseInfo, FunctionContext context, IDefinedTypeInitializer containingType, GenericAttributeAppender attributes, DocRange nameRange)
        {
            if (Sealed && !attributes.IsOverride)
                parseInfo.Error($"Only an override can be sealed: sealed stops the classes that extend {containingType?.Name ?? "its class"} from overriding it again", context.Attributes.Sealed.Range);

            if (!IsAbstract)
            {
                // Only an abstract method ends with ';' (the parser reads one so it can say so).
                if (context.Semicolon)
                    parseInfo.Error($"{Name} needs a body {{ ... }}: only an abstract method has none", nameRange);
                return;
            }

            var abstractWord = context.Attributes.Abstract.Range;
            if (containingType is not DefinedClassInitializer containingClass)
                parseInfo.Error("Only a class's methods can be abstract: an abstract method gets its body from the classes that extend its class", abstractWord);
            else if (!containingClass.IsAbstract)
                parseInfo.Error($"{Name} is abstract, so {containingClass.Name} must be too: write abstract class {containingClass.Name}", abstractWord);

            if (context.Block is not null || context.MacroValue is not null)
                parseInfo.Error($"{Name} is abstract, so it has no body: end it with ; and give the body in the classes that extend {containingType?.Name ?? "its class"}", nameRange);
            if (Static)
                parseInfo.Error($"{Name} can't be both abstract and static: a static method belongs to no object whose class could give it a body", abstractWord);
            if (attributes.IsVirtual)
                parseInfo.Error("An abstract method is already virtual: remove virtual", context.Attributes.Virtual.Range);
            if (attributes.IsOverride)
                parseInfo.Error("An override can't be abstract: it gives the method it overrides a body", abstractWord);
            if (AccessLevel == AccessLevel.Private)
                parseInfo.Error($"{Name} is abstract, so the classes that extend {containingType?.Name ?? "its class"} must see it: make it public or protected", abstractWord);

            // Once every class is known, each class that can be made must override it.
            parseInfo.TranslateInfo.GetComponent<AbstractMethodsComponent>().Add(parseInfo, this);
        }

        public void GetContent()
        {
            var parseInfo = _parseInfo
                .SetReturnType(ReturnType)
                .SetReturnNullable(ReturnsNullable)
                .SetThisType(ContainingType)
                .SetNoThis(!Static || ContainingType is null ? null : IsOperator ? OperatorOverloads.NoThis
                    : $"{Name} is static, so it has no 'this': it belongs to {ContainingType.Name}, not to one of its {(ContainingType is DefinedStructInitializer ? "values" : "objects")}")
                .SetCallInfo(CallInfo)
                .SetIsInRefFunction(Ref);

            // Ignore struct variable settability errors if this is a Ref method.
            if (Ref)
                parseInfo = parseInfo.SetContextualModifierGroup(null);

            if (Context.Block != null)
            {
                var returnTracker = new ReturnTracker();
                Block = new BlockAction(parseInfo.SetReturnTracker(returnTracker), _methodScope, Context.Block);

                MultiplePaths = returnTracker.IsMultiplePaths;

                // todo: there should be smarter return branch checking like earlier versions of ostw had,
                // this will have to do for now to prevent compiling without a return.
                if (!CodeTypeHelpers.IsVoid(ReturnType) && returnTracker.Returns.Count == 0)
                    _parseInfo.Script.Diagnostics.Error("Method must return a value", Context.Identifier);

                // If there is only one return statement, set SingleReturnValue.
                if (returnTracker.Returns.Count == 1) SingleReturnValue = returnTracker.Returns[0].ReturningValue;
            }
            else if (Context.MacroValue != null)
            {
                MacroValue = SingleReturnValue = parseInfo.SetExpectType(ReturnType).GetExpression(_methodScope, Context.MacroValue);
                parseInfo.CreateExpressionCompletion(_methodScope, Context.Colon.Range.End + Context.EndToken.Range.Start);

                if (CodeTypeHelpers.IsVoid(ReturnType))
                {
                    // An operator says so itself (OperatorOverloads.CheckDeclaration).
                    if (!IsOperator)
                        parseInfo.Error("Inline functions cannot be void", Context.Identifier);
                }
                else if (SemanticsHelper.ExpectValueType(parseInfo, MacroValue, ReturnType, Context.MacroValue.Range))
                    Kinds.CheckReturn(parseInfo, ReturnType, MacroValue.Type(), Context.MacroValue.Range);
            }

            ContentReady.Set();

            if (IsSubroutine && GenericTypes.Length == 0 && (ContainingType == null || ContainingType.WorkingInstance.Generics.Length == 0))
            {
                parseInfo.TranslateInfo.GetComponent<AutoCompileSubroutine>().AddSubroutine(this);
            }
        }

        public IMethod GetDefaultInstance(CodeType definedIn) => new DefinedMethodInstance(this, new InstanceAnonymousTypeLinker(GenericTypes, GenericTypes), definedIn ?? ContainingType?.WorkingInstance);
        public IScopeable AddInstance(IScopeAppender scopeHandler, InstanceAnonymousTypeLinker genericsLinker)
        {
            // Get the instance. An operator is in no scope: a struct finds its own (OperatorOverloads.cs).
            IMethod instance = new DefinedMethodInstance(this, genericsLinker, scopeHandler.DefinedIn());
            if (!IsOperator)
                scopeHandler.Add(instance, Static);
            return instance;
        }

        public static DefinedMethodProvider GetDefinedMethod(ParseInfo parseInfo, IScopeHandler scopeHandler, FunctionContext context, IDefinedTypeInitializer containingType, Var setterOf = null)
            => new DefinedMethodProvider(parseInfo, scopeHandler, context, containingType, setterOf);

        public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => SetterOf is not null
            ? new MarkupBuilder().Add("set " + SetterOf.Name)
            : labelInfo.MakeFunctionLabel(deltinScript, ReturnType, IsOperator ? "operator " + Name : Name, ParameterProviders, GenericTypes, MetaComment);
    }

    public class DefinedMethodInstance : IMethod
    {
        public string Name => Provider.Name;
        public MarkupBuilder Documentation { get; }
        public ICodeTypeSolver CodeType { get; }
        public IVariableInstance[] ParameterVars { get; }
        public CodeParameter[] Parameters { get; }
        public MethodAttributes Attributes { get; } = new MethodAttributes();
        public DefinedMethodProvider Provider { get; }
        public InstanceAnonymousTypeLinker InstanceInfo { get; }
        public bool WholeContext => true;
        public LanguageServer.Location DefinedAt => Provider.DefinedAt;
        public AccessLevel AccessLevel => Provider.AccessLevel;
        IMethodExtensions IMethod.MethodInfo => Provider;

        readonly CodeType definedInType;

        public DefinedMethodInstance(DefinedMethodProvider provider, InstanceAnonymousTypeLinker instanceInfo, CodeType definedIn)
        {
            Provider = provider;
            CodeType = provider.ReturnType?.GetRealType(instanceInfo);
            InstanceInfo = instanceInfo;
            definedInType = Attributes.ContainingType = definedIn;
            Attributes.Parallelable = provider.IsSubroutine;
            Attributes.Recursive = provider.Recursive;

            Parameters = new CodeParameter[provider.ParameterProviders.Length];
            ParameterVars = new IVariableInstance[Parameters.Length];
            for (int i = 0; i < Parameters.Length; i++)
            {
                var parameterInstance = provider.ParameterProviders[i].GetInstance(instanceInfo);
                ParameterVars[i] = parameterInstance.Variable;
                Parameters[i] = parameterInstance.Parameter;
            }

            Attributes.CallInfo = Provider.CallInfo;
            Attributes.GetRestrictedCallTypes = Provider.CallInfo;
            Documentation = Provider.MetaComment?.Description;
        }

        public IWorkshopTree Parse(ActionSet actionSet, MethodCall methodCall)
        {
            // Used to GetRealType on the method's type.
            var calleeThisTypeLinker = actionSet.ThisTypeLinker;

            actionSet = actionSet
                .MergeTypeLinker(methodCall.TypeArgs)
                .MergeTypeLinker(InstanceInfo);

            if (RunsAsMacro(actionSet, calleeThisTypeLinker))
                return MacroBuilder.CallMacroFunction(actionSet, this, methodCall, calleeThisTypeLinker);
            else
                return WorkshopFunctionBuilder.Call(actionSet, methodCall, new UserFunctionController(actionSet.ToWorkshop, this, actionSet.ThisTypeLinker, calleeThisTypeLinker));
        }

        /// <summary>
        /// Whether a call gives a value without actions: a macro, and a virtual macro or an abstract method (ClassModifiers.cs)
        /// whose overrides are all macros. An override with a body, or a subroutine, makes the call run as actions; a macro
        /// among them then gives its value as a return would.
        /// </summary>
        bool RunsAsMacro(ActionSet actionSet, InstanceAnonymousTypeLinker calleeThisTypeLinker)
        {
            if (Provider.Block != null || Provider.IsSubroutine)
                return false;
            if (!Provider.Virtual)
                return true;
            return new MethodClassRelations(actionSet.ToWorkshop, this, calleeThisTypeLinker).Overriders.All(overrider => overrider.Provider.Block is null);
        }

        public object Call(ParseInfo parseInfo, DocRange callRange)
        {
            // LSP. A call to an override is also a use of the method it overrides (see OverrideRoot).
            if (Provider.OverrideRoot != Provider)
                parseInfo.Script.Elements.AddDeclarationCall(Provider.OverrideRoot, new DeclarationCall(callRange, false));
            parseInfo.Script.Elements.AddDeclarationCall(Provider, new DeclarationCall(callRange, false));
            parseInfo.Script.AddDefinitionLink(callRange, Provider.DefinedAt);

            // Add method to call tracker.
            parseInfo.CurrentCallInfo?.Call(Provider.CallInfo.Function, callRange);

            // If this is a Ref function, ensure the source is a settable variable.
            if (Provider.Ref)
            {
                // Calling function from another value.
                if (parseInfo.SourceExpression is not null)
                    SourceVariableResolver.GetSourceVariableForRefFunction(parseInfo, callRange);
                // Calling function from the current this object.
                else if (!parseInfo.IsInRefFunction)
                    parseInfo.Error("Cannot call ref function in a non-ref function", callRange);
            }

            return null;
        }

        public CodeType GetContainingType(InstanceAnonymousTypeLinker typeLinker) => definedInType?.GetRealType(typeLinker);
        public bool HasContainingType() => definedInType is not null;

        public bool RestrictedValuesAreFatal => !Provider.IsSubroutine;
    }
}