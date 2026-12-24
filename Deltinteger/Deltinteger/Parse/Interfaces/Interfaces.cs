#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Functions.Builder;
using Deltin.Deltinteger.Parse.Functions.Builder.User;
using Deltin.Deltinteger.Parse.Vanilla;
using Deltin.Deltinteger.Parse.Workshop;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse.Interfaces;

/// <summary>
/// An interface: <c>interface Damageable { void TakeDamage(Number amount); Number Health(); }</c>. Classes that say
/// they implement it (<c>class Zombie : Enemy, Damageable</c>) must have each of its methods, public and with a body,
/// written in the class or inherited. A variable whose type is the interface holds an object of any of those classes,
/// and calling one of its methods runs the method of the object's class.
///
/// The compiler knows every class: a call compiles to a switch on the object's class, like a virtual method's, with
/// each implementation's actions in its case (a subroutine implementation is called). Nothing about interfaces exists
/// while the game runs, and a method no class implements compiles to nothing. An interface method given a subroutine
/// name compiles that switch once, as a subroutine.
///
/// An interface can include others (<c>interface Boss : Damageable</c>): their methods are its methods, and a class that
/// implements it implements them too.
/// </summary>
public class InterfaceProvider : IGetMeta, IDeclarationKey
{
    public string Name { get; }
    public InterfaceContext Context { get; }
    public ScriptFile Script { get; }
    public LanguageServer.Location DefinedAt { get; }
    public ParsedMetaComment? MetaComment { get; }
    public InterfaceType Type { get; }
    /// <summary>The interfaces it includes, as written.</summary>
    public List<InterfaceProvider> Bases { get; } = new();
    /// <summary>Its own methods, in order.</summary>
    public List<InterfaceMethod> Methods { get; } = new();
    /// <summary>The classes that say they implement it (or an interface that includes it), by name, for the hover.</summary>
    public List<string> Implementers { get; } = new();

    readonly ParseInfo _parseInfo;
    readonly Scope _rootScope;

    public InterfaceProvider(ParseInfo parseInfo, Scope rootScope, InterfaceContext context)
    {
        _parseInfo = parseInfo;
        _rootScope = rootScope;
        Context = context;
        Script = parseInfo.Script;
        Name = context.Identifier.GetText();
        var nameRange = context.Identifier.Range;
        DefinedAt = new(parseInfo.Script.Uri, nameRange);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);
        Type = new InterfaceType(this);

        // The name is a type: variables, parameters and arrays can have it.
        if (SemanticsHelper.Conflicts(rootScope, new(Name), parseInfo.TranslateInfo) == ScopeConflict.NoConflict)
            rootScope.AddType(new GenericCodeTypeInitializer(Type));
        else
            parseInfo.Error($"The definition '{Name}' already exists in the current scope", nameRange);

        // Editor support: colors, rename and go to definition. The hover waits for the classes (InterfacesComponent).
        parseInfo.Script.AddToken(context.InterfaceToken.Range, SemanticTokenType.Keyword);
        parseInfo.Script.AddToken(nameRange, SemanticTokenType.Interface, TokenModifier.Declaration);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(nameRange, true));

        parseInfo.TranslateInfo.StagedInitiation.On(this);
    }

    /// <summary>Reads the interfaces it includes and its methods, once every type is declared.</summary>
    public void GetMeta()
    {
        foreach (var baseContext in Context.Inheriting)
        {
            var type = TypeFromContext.GetCodeTypeFromContext(_parseInfo, _rootScope, baseContext);
            if (type is null)
                continue;
            var nameRange = baseContext.GenericToken?.GetRange(baseContext.Range) ?? baseContext.Range;
            type.Call(_parseInfo, nameRange);

            if (type is not InterfaceType baseInterface)
                _parseInfo.Error($"'{type.GetName()}' is not an interface: an interface can include only interfaces", nameRange);
            else if (baseInterface.Provider == this)
                _parseInfo.Error($"{Name} can't include itself", nameRange);
            else if (Bases.Contains(baseInterface.Provider))
                _parseInfo.Error($"{Name} already includes {baseInterface.Name}", nameRange);
            else
                Bases.Add(baseInterface.Provider);
        }

        foreach (var methodContext in Context.Methods)
        {
            if (methodContext.Identifier is null)
                continue;
            var method = new InterfaceMethod(_parseInfo, this, _rootScope, methodContext);
            if (Methods.Any(other => other.Name == method.Name && SameParameterTypes(other.ParameterTypes, method.ParameterTypes)))
                _parseInfo.Error($"{Name} already has a method {method.Name} with these parameters", methodContext.Identifier.Range);
            else
                Methods.Add(method);
        }
    }

    static bool SameParameterTypes(CodeType[] first, CodeType[] second) =>
        first.Length == second.Length && first.Zip(second).All(pair => pair.First is not null && pair.Second is not null && pair.First.Is(pair.Second));

    /// <summary>Every interface it includes, directly or through another, without itself. Safe with circles.</summary>
    public List<InterfaceProvider> AllBases()
    {
        var found = new List<InterfaceProvider>();
        var pending = new Stack<InterfaceProvider>(Bases);
        while (pending.Count > 0)
        {
            var next = pending.Pop();
            if (next == this || found.Contains(next))
                continue;
            found.Add(next);
            foreach (var deeper in next.Bases)
                pending.Push(deeper);
        }
        return found;
    }

    /// <summary>Whether it includes itself through other interfaces (A : B, B : A).</summary>
    public bool IsCircular()
    {
        var visited = new HashSet<InterfaceProvider>();
        var pending = new Stack<InterfaceProvider>(Bases);
        while (pending.Count > 0)
        {
            var next = pending.Pop();
            if (next == this)
                return true;
            if (visited.Add(next))
                foreach (var deeper in next.Bases)
                    pending.Push(deeper);
        }
        return false;
    }

    /// <summary>Whether it is <paramref name="other"/> or includes it: a value of this type is also an <paramref name="other"/>.</summary>
    public bool Includes(InterfaceProvider other) => other == this || AllBases().Contains(other);

    /// <summary>Its methods, then the methods of the interfaces it includes. A method with the same name and
    /// parameter types as one before it is the same method to a class, and is left out.</summary>
    public List<InterfaceMethod> AllMethods()
    {
        var methods = new List<InterfaceMethod>();
        foreach (var method in Methods.Concat(AllBases().SelectMany(baseInterface => baseInterface.Methods)))
            if (!methods.Any(other => other.Name == method.Name && SameParameterTypes(other.ParameterTypes, method.ParameterTypes)))
                methods.Add(method);
        return methods;
    }

    /// <summary>Once the classes are known: hovers that list the classes that implement it.</summary>
    public void AddHovers()
    {
        Script.AddHover(Context.Identifier.Range, GetLabel(_parseInfo.TranslateInfo, LabelInfo.Hover));
        foreach (var method in Methods)
            Script.AddHover(method.Context.Identifier.Range, method.GetLabel(_parseInfo.TranslateInfo, LabelInfo.Hover));
    }

    public string ImplementersSummary() => Implementers.Count == 0
        ? "No class implements it yet: calling its methods does nothing."
        : "Implemented by " + string.Join(", ", Implementers) + ".";

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo)
    {
        var builder = new MarkupBuilder().StartCodeLine().Add("interface " + Name);
        if (Bases.Count > 0)
            builder.Add(" : " + string.Join(", ", Bases.Select(baseInterface => baseInterface.Name)));
        builder.EndCodeLine();
        if (labelInfo.IncludeDocumentation)
        {
            if (MetaComment is not null)
                builder.NewSection().Add(MetaComment.Description);
            builder.NewSection().Add(ImplementersSummary());
        }
        return builder;
    }

    public CompletionItem GetCompletion() => new()
    {
        Label = Name,
        Kind = CompletionItemKind.Interface,
        Documentation = MetaComment is null ? null : Extras.GetMarkupContent(MetaComment.Description)
    };
}

/// <summary>The type of a value that holds an object of a class implementing the interface. It has the interface's
/// methods, and no variables: the classes hold those.</summary>
public class InterfaceType : CodeType
{
    public InterfaceProvider Provider { get; }
    readonly Scope _objectScope;
    readonly Scope _staticScope;

    public InterfaceType(InterfaceProvider provider) : base(provider.Name)
    {
        Provider = provider;
        CanBeDeleted = true;
        Kind = TypeKind.Class;
        TokenType = SemanticTokenType.Interface;
        AsReferenceResetSettability = true;
        Description = provider.MetaComment?.Description;
        _objectScope = new Scope("interface " + Name);
        _staticScope = new Scope("interface " + Name);
    }

    /// <summary>Puts its methods, and those of the interfaces it includes, in the scope of its values; and All, Count
    /// and Where in the scope of its name (EntityQueries.cs).</summary>
    public void AddMethodsToScope(ITypeSupplier supplier)
    {
        foreach (var method in Provider.AllMethods())
            _objectScope.AddNativeMethod(method.Instance);
        EntityQueries.AddTo(_staticScope, this, supplier);
    }

    public override Scope GetObjectScope() => _objectScope;
    public override Scope ReturningScope() => _staticScope;
    public override CompletionItem GetCompletion() => Provider.GetCompletion();

    public override void Call(ParseInfo parseInfo, DocRange callRange)
    {
        base.Call(parseInfo, callRange);
        parseInfo.Script.AddToken(callRange, SemanticTokenType.Interface);
        parseInfo.Script.AddHover(callRange, Provider.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));
        parseInfo.Script.AddDefinitionLink(callRange, Provider.DefinedAt);
        parseInfo.Script.Elements.AddDeclarationCall(Provider, new DeclarationCall(callRange, false));
    }

    /// <summary>Whether a value of <paramref name="type"/> is one of this: an interface that includes it, or a class
    /// that says it implements it. (A class whose parent implements it is found by the caller, which follows
    /// Extends: see <see cref="CodeTypeHelpers.DoesTypeImplement"/>.)</summary>
    public bool IsImplementedBy(CodeType type) => type switch
    {
        InterfaceType other => other.Provider.Includes(Provider),
        ClassType classType => classType.Provider is DefinedClassInitializer initializer &&
            initializer.Interfaces.Any(implemented => implemented.Type.Provider.Includes(Provider)),
        _ => false
    };

    /// <summary>For <see cref="CodeTypeHelpers.DoesTypeImplement"/>: whether <paramref name="baseType"/> is an
    /// interface that <paramref name="otherType"/> implements itself.</summary>
    public static bool Implements(CodeType baseType, CodeType otherType) => baseType is InterfaceType interfaceType && interfaceType.IsImplementedBy(otherType);

    /// <summary>Deleting an object through the interface: it can be of any class that implements it, so the class
    /// variables of the largest of them are cleared.</summary>
    public override void Delete(ActionSet actionSet, Element reference)
    {
        var classInitializer = actionSet.ToWorkshop.ClassInitializer;
        int count = classInitializer.Relations
            .Where(relation => InterfaceImplementation.ClassImplements(relation.Instance, Provider))
            .Select(relation => relation.GetTotalStackLength())
            .DefaultIfEmpty(0)
            .Max();

        for (int i = 0; i < count; i++)
            classInitializer.ObjectVariableFromIndex(i).Set(actionSet, value: 0, index: reference);
    }
}

/// <summary>A method of an interface: <c>void TakeDamage(Number amount);</c>. Calling it on a value runs the
/// method of the same name and parameters of the value's class.</summary>
public class InterfaceMethod : IApplyBlock, IDeclarationKey
{
    public string Name { get; }
    public InterfaceProvider Interface { get; }
    public InterfaceMethodContext Context { get; }
    public LanguageServer.Location DefinedAt { get; }
    public DocRange NameRange { get; }
    public ParsedMetaComment? MetaComment { get; }
    /// <summary>Null for void.</summary>
    public CodeType? ReturnType { get; }
    public ParameterProvider[] ParameterProviders { get; }
    public CodeType[] ParameterTypes { get; }

    public bool IsSubroutine { get; }
    public string? SubroutineName { get; }
    public bool SubroutineDefaultGlobal { get; }
    public VanillaSubroutine? TargetVanillaSubroutine { get; }

    /// <summary>What calling it calls: each implementation. Used to find recursion and restricted values.</summary>
    public CallInfo CallInfo { get; }
    public IRecursiveCallHandler RecursiveHandler { get; }
    public InterfaceMethodInstance Instance { get; }
    /// <summary>The class methods that can run when it is called, found once every class is known.</summary>
    public List<DefinedMethodProvider> Implementations { get; } = new();

    public InterfaceMethod(ParseInfo parseInfo, InterfaceProvider interfaceProvider, Scope rootScope, InterfaceMethodContext context)
    {
        Interface = interfaceProvider;
        Context = context;
        Name = context.Identifier.GetText();
        NameRange = context.Identifier.Range;
        DefinedAt = new(parseInfo.Script.Uri, NameRange);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);

        // The subroutine, written like a method's.
        IsSubroutine = context.Subroutine?.Name is not null;
        if (IsSubroutine)
        {
            SubroutineName = context.Subroutine!.Name.Text.RemoveQuotes();
            SubroutineDefaultGlobal = context.PlayerVar is null;

            if (context.Subroutine.Target is not null)
            {
                var targetName = context.Subroutine.Target.Text.RemoveQuotes();
                TargetVanillaSubroutine = parseInfo.ScopedVanillaVariables?.GetSubroutine(targetName);
                if (TargetVanillaSubroutine is null)
                    parseInfo.Error($"No workshop subroutine named '{targetName}' is in the current scope", context.Subroutine.Target.Range);
            }
        }

        // The return type and parameters, like a method's.
        var scope = rootScope.Child(true);
        if (!context.Type.IsVoid)
            ReturnType = TypeFromContext.GetCodeTypeFromContext(parseInfo, scope, context.Type);
        ParameterProviders = ParameterProvider.GetParameterProviders(parseInfo, scope, context.Parameters, IsSubroutine, SubroutineDefaultGlobal, MetaComment, ExtensionMethods.InInterface);
        ParameterTypes = ParameterProviders.Select(parameter => parameter.Type).ToArray();

        // A subroutine is compiled once, so it can be called again while it runs (as with methods).
        RecursiveHandler = new RecursiveCallHandler(this, recursionAllowed: IsSubroutine, typeName: "interface method");
        CallInfo = new CallInfo(RecursiveHandler, parseInfo.Script);
        // The call chooses the class's method with actions, so it can't be part of a condition.
        CallInfo.AddRestrictedCall(new RestrictedCall(RestrictedCallType.Action, parseInfo.GetLocation(NameRange), "Calling an interface's method generates actions"));

        Instance = new InterfaceMethodInstance(this);

        // Editor support: colors, rename and go to definition. The hover waits for the classes.
        parseInfo.Script.AddToken(NameRange, SemanticTokenType.Function, TokenModifier.Declaration);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(NameRange, true));
    }

    /// <summary>Notes that <paramref name="implementation"/> runs when this is called on an object of some class:
    /// the call reaches it (recursion, restricted values) and renaming either renames both.</summary>
    public void AddImplementation(DeltinScript deltinScript, DefinedMethodProvider implementation)
    {
        if (Implementations.Contains(implementation))
            return;
        Implementations.Add(implementation);
        CallInfo.Call(implementation.CallInfo.Function, NameRange);
        deltinScript.GetComponent<SymbolLinkComponent>().Join(implementation.OverrideRoot, this);
    }

    public string Signature() => (ReturnType?.GetName() ?? "void") + " " + Name + "(" +
        string.Join(", ", ParameterProviders.Select(parameter => (parameter.Attributes.Ref ? "ref " : parameter.Attributes.In ? "in " : "") + parameter.Type?.GetName() + " " + parameter.Name)) + ")";

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo)
    {
        // In messages ("the interface method 'Damageable.TakeDamage(Number)' calls ..."): with the interface's name.
        if (!labelInfo.IncludeParameterNames)
            return new MarkupBuilder().StartCodeLine()
                .Add(Interface.Name + "." + Name + "(" + string.Join(", ", ParameterProviders.Select(parameter => parameter.Type?.GetName() ?? "?")) + ")")
                .EndCodeLine();

        var builder = labelInfo.MakeFunctionLabel(deltinScript, ReturnType, Name, ParameterProviders, new AnonymousType[0], MetaComment);
        if (labelInfo.IncludeDocumentation)
            builder.NewSection().Add("A method of " + Interface.Name + ". " + Interface.ImplementersSummary());
        return builder;
    }
}

/// <summary>An interface's method as it is called, on a value of the interface's type: <c>target.TakeDamage(5)</c>.</summary>
public class InterfaceMethodInstance : IMethod
{
    public InterfaceMethod Provider { get; }
    public string Name => Provider.Name;
    public CodeParameter[] Parameters { get; }
    public IVariableInstance[] ParameterVars { get; }
    public MethodAttributes Attributes { get; } = new();
    public ICodeTypeSolver? CodeType => Provider.ReturnType;
    public bool WholeContext => true;
    public LanguageServer.Location DefinedAt => Provider.DefinedAt;
    public AccessLevel AccessLevel => AccessLevel.Public;
    public MarkupBuilder? Documentation => Provider.MetaComment?.Description;
    public IMethodExtensions MethodInfo { get; } = new MethodInfo();
    /// <summary>As with methods, a subroutine's restricted values are warnings: the rule that calls it decides.</summary>
    public bool RestrictedValuesAreFatal => !Provider.IsSubroutine;

    public InterfaceMethodInstance(InterfaceMethod provider)
    {
        Provider = provider;
        Parameters = new CodeParameter[provider.ParameterProviders.Length];
        ParameterVars = new IVariableInstance[Parameters.Length];
        for (int i = 0; i < Parameters.Length; i++)
        {
            var parameterInstance = provider.ParameterProviders[i].GetInstance(InstanceAnonymousTypeLinker.Empty);
            Parameters[i] = parameterInstance.Parameter;
            ParameterVars[i] = parameterInstance.Variable;
        }

        Attributes.ContainingType = provider.Interface.Type;
        Attributes.CallInfo = provider.CallInfo;
        Attributes.GetRestrictedCallTypes = provider.CallInfo;
        Attributes.Parallelable = provider.IsSubroutine; // 'async' needs a subroutine.
    }

    public IWorkshopTree? Parse(ActionSet actionSet, MethodCall methodCall)
    {
        var controller = new InterfaceFunctionController(actionSet.ToWorkshop, Provider);

        // No class that is used implements it: nothing runs, and a value is null.
        if (controller.Options.Count == 0)
            return Provider.ReturnType is null ? null : Element.Null();

        return WorkshopFunctionBuilder.Call(actionSet, methodCall, controller);
    }

    public object? Call(ParseInfo parseInfo, DocRange callRange)
    {
        // Editor: rename, references and go to definition.
        parseInfo.Script.Elements.AddDeclarationCall(Provider, new DeclarationCall(callRange, false));
        parseInfo.Script.AddDefinitionLink(callRange, Provider.DefinedAt);

        // The call reaches every implementation (recursion and restricted value checks).
        parseInfo.CurrentCallInfo?.Call(Provider.RecursiveHandler, callRange);
        return null;
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => Provider.GetLabel(deltinScript, labelInfo);
}

/// <summary>A class method that runs for some classes when an interface's method is called, and the class IDs of
/// those classes (the classes that have it as their implementation).</summary>
class InterfaceOption
{
    public DefinedMethodInstance Method { get; }
    /// <summary>The class the method is in: the class itself, or the parent it inherits the method from.</summary>
    public ClassType ContainingType { get; }
    public WorkshopInitializedCombo ContainingCombo { get; }
    public List<int> ClassIds { get; } = new();
    /// <summary>A subroutine is called as it is (Call Subroutine); any other method's actions go in the switch.</summary>
    public bool IsCalled => Method.Provider.IsSubroutine;

    public InterfaceOption(DefinedMethodInstance method, ClassType containingType, WorkshopInitializedCombo containingCombo)
    {
        Method = method;
        ContainingType = containingType;
        ContainingCombo = containingCombo;
    }

    /// <summary>The options of an interface method, in the order of the classes: one for each class method that
    /// runs, with every class that runs it.</summary>
    public static List<InterfaceOption> Collect(ToWorkshop toWorkshop, InterfaceMethod method)
    {
        var options = new List<InterfaceOption>();
        foreach (var relation in toWorkshop.ClassInitializer.Relations)
        {
            if (!InterfaceImplementation.ClassImplements(relation.Instance, method.Interface))
                continue;

            var (implementation, containingType) = InterfaceImplementation.Find(toWorkshop.DeltinScript, relation.Instance, method);
            // An abstract method: its class is never made, and the classes that extend it have their own (ClassModifiers.cs).
            if (implementation is null || containingType is null || implementation.Provider.IsAbstract)
                continue;

            var combo = toWorkshop.ClassInitializer.ComboFromClassType(containingType);
            var option = options.FirstOrDefault(option => option.Method.Provider == implementation.Provider && option.ContainingCombo == combo);
            if (option is null)
                options.Add(option = new InterfaceOption(implementation, containingType, combo));
            if (!option.ClassIds.Contains(relation.Combo.ID))
                option.ClassIds.Add(relation.Combo.ID);
        }
        return options;
    }

    /// <summary>Runs the method on the object being called, with the interface method's parameters.</summary>
    public void Build(ActionSet actionSet, InterfaceMethod interfaceMethod)
    {
        if (IsCalled)
        {
            // Its parameters are the interface method's (values already worked out, so nothing is repeated).
            var values = interfaceMethod.Instance.ParameterVars
                .Select(parameter => actionSet.IndexAssigner.Get(parameter.Provider).GetVariable())
                .ToArray();
            var call = new MethodCall(values);
            if (interfaceMethod.ReturnType is not null)
                call.ProvidedReturnHandler = actionSet.ReturnHandler;
            Method.Parse(actionSet, call);
            return;
        }

        // Its actions, with the class's variables and its parameters (linked to the interface method's, see
        // InterfaceFunctionController.CreateParameterHandler). 'return' skips to the end of the call.
        var optionSet = actionSet.ContainVariableAssigner().MergeTypeLinker(Method.InstanceInfo);
        ContainingType.AddObjectVariablesToAssigner(optionSet.ToWorkshop, new(optionSet.CurrentObject), optionSet.IndexAssigner);
        optionSet.CompileStatement(Method.Provider.Block);
    }
}

/// <summary>Compiles a call to an interface's method: its parameters are set once, then a switch on the object's class
/// runs that class's method. Inline, or as the method's subroutine when it has a subroutine name.</summary>
class InterfaceFunctionController : IWorkshopFunctionController
{
    public WorkshopFunctionControllerAttributes Attributes { get; } = new() { IsInstance = true };
    public IReadOnlyList<InterfaceOption> Options => _options;

    readonly ToWorkshop _toWorkshop;
    readonly InterfaceMethod _method;
    readonly List<InterfaceOption> _options;

    public InterfaceFunctionController(ToWorkshop toWorkshop, InterfaceMethod method)
    {
        _toWorkshop = toWorkshop;
        _method = method;
        _options = InterfaceOption.Collect(toWorkshop, method);
    }

    // Several cases (or a subroutine, or several returns) keep the value in a variable; one return is used as it is.
    bool IsMultiplePaths() => _method.ReturnType is not null &&
        (_options.Count > 1 || _method.IsSubroutine || _options.Any(option => !option.IsCalled && option.Method.Provider.MultiplePaths));

    public ReturnHandler GetReturnHandler(ActionSet actionSet) => new(
        actionSet,
        _method.ReturnType?
            .GetGettableAssigner(new AssigningAttributes("returnValue_" + _method.Name, actionSet.IsGlobal, false))
            .GetValue(new GettableAssignerValueInfo(actionSet)
            {
                SetInitialValue = SetInitialValue.DoNotSet,
                Inline = !IsMultiplePaths()
            }),
        IsMultiplePaths());

    // The parameters are the interface method's; the implementations whose actions are in the switch read them.
    public IParameterHandler CreateParameterHandler(ActionSet actionSet, WorkshopParameter[]? providedParameters) => new UserFunctionParameterHandler(
        actionSet,
        _method.Instance.Parameters,
        _method.Instance.ParameterVars,
        providedParameters,
        new[] { _method.Instance.ParameterVars }.Concat(_options.Where(option => !option.IsCalled).Select(option => option.Method.ParameterVars)));

    public SubroutineCatalogItem? GetSubroutine()
    {
        if (!_method.IsSubroutine)
            return null;

        Subroutine? targetSubroutine = null;
        if (_method.TargetVanillaSubroutine is not null)
            targetSubroutine = _toWorkshop.LinkableVanillaVariables.GetSubroutine(_method.TargetVanillaSubroutine.Value.Name);

        return _toWorkshop.SubroutineCatalog.GetSubroutine(_method, () => new(new SubroutineBuilder(_toWorkshop.DeltinScript, new()
        {
            Controller = this,
            ElementName = _method.Name,
            RuleName = _method.SubroutineName,
            ObjectStackName = _method.Name + "Object",
            VariableGlobalDefault = _method.SubroutineDefaultGlobal,
            ContainingType = _method.Interface.Type,
            TargetSubroutine = targetSubroutine,
            GenerateObjectStackStrategy = GenerateObjectStackStrategy.OneRegister
        })));
    }

    public object StackIdentifier() => _method;

    public void Build(ActionSet actionSet)
    {
        if (_options.Count == 0)
            return;

        // One class method: no switch.
        if (_options.Count == 1)
        {
            _options[0].Build(actionSet, _method);
            return;
        }

        // A case for each class method, with the IDs of the classes that run it.
        var selector = new SwitchBuilder(actionSet);
        for (int i = 0; i < _options.Count; i++)
        {
            foreach (var classId in _options[i].ClassIds)
                selector.NextCase(Element.Num(classId));

            int before = actionSet.ActionCount;
            _options[i].Build(actionSet, _method);

            // A method with no actions would fall into the next case: end its case.
            if (actionSet.ActionCount == before && i < _options.Count - 1)
                selector.AddBreak(null);
        }

        var classData = actionSet.DeltinScript.GetComponent<ClassData>();
        selector.Finish(Element.ValueInArray(classData.ClassIndexes.GetVariable(), classData.GetPointer((Element)actionSet.CurrentObject)));
    }
}

/// <summary>A class's interface that it says it implements, with where it says so.</summary>
public record ImplementedInterface(InterfaceType Type, DocRange Range);

/// <summary>Finds which class method implements an interface's method, and what is wrong when none does.</summary>
public static class InterfaceImplementation
{
    /// <summary>Whether a class, or a class it extends, implements <paramref name="interfaceProvider"/>.</summary>
    public static bool ClassImplements(ClassType classType, InterfaceProvider interfaceProvider)
    {
        for (CodeType? current = classType; current is ClassType currentClass; current = currentClass.Extends)
            if (interfaceProvider.Type.IsImplementedBy(currentClass))
                return true;
        return false;
    }

    /// <summary>Every interface a class implements: those it names, those its parents name, and those they include.</summary>
    public static List<InterfaceProvider> AllInterfaces(ClassType classType)
    {
        var found = new List<InterfaceProvider>();
        for (CodeType? current = classType; current is ClassType currentClass; current = currentClass.Extends)
            if (currentClass.Provider is DefinedClassInitializer initializer)
                foreach (var implemented in initializer.Interfaces)
                    foreach (var provider in implemented.Type.Provider.AllBases().Prepend(implemented.Type.Provider))
                        if (!found.Contains(provider))
                            found.Add(provider);
        return found;
    }

    /// <summary>A class, then the class it extends, and so on. Each is set up first: a class fills in its members the
    /// first time they are needed, and its Elements alone don't ask for them.</summary>
    static IEnumerable<ClassType> ClassChain(ClassType classType)
    {
        for (var current = classType; current is not null; current = current.Extends as ClassType)
        {
            current.GetObjectScope();
            yield return current;
        }
    }

    /// <summary>The method of a class (written in it, or inherited) with the interface method's name and parameters,
    /// and the class it is written in. The class's own methods come before its parents'.</summary>
    public static (DefinedMethodInstance? Method, ClassType? ContainingType) Find(DeltinScript deltinScript, ClassType classType, InterfaceMethod method)
    {
        foreach (var currentClass in ClassChain(classType))
            foreach (var element in currentClass.Elements.ScopeableElements)
                if (element.Scopeable is DefinedMethodInstance candidate && candidate.Name == method.Name && ParametersMatch(deltinScript, candidate, method))
                    return (candidate, currentClass);
        return (null, null);
    }

    /// <summary>Same number of parameters, of the same types, with the same ref and in.</summary>
    static bool ParametersMatch(DeltinScript deltinScript, DefinedMethodInstance candidate, InterfaceMethod method)
    {
        var interfaceParameters = method.Instance.Parameters;
        if (candidate.Parameters.Length != interfaceParameters.Length)
            return false;
        for (int i = 0; i < interfaceParameters.Length; i++)
        {
            var candidateType = candidate.Parameters[i].GetCodeType(deltinScript);
            var interfaceType = interfaceParameters[i].GetCodeType(deltinScript);
            if (candidateType is null || interfaceType is null || !candidateType.Is(interfaceType))
                return false;
            if (candidate.Parameters[i].Attributes.Ref != interfaceParameters[i].Attributes.Ref ||
                candidate.Parameters[i].Attributes.In != interfaceParameters[i].Attributes.In)
                return false;
        }
        return true;
    }

    /// <summary>Why <paramref name="classType"/> doesn't implement <paramref name="method"/>, or null when it does.</summary>
    public static string? Problem(DeltinScript deltinScript, ClassType classType, InterfaceMethod method)
    {
        string interfaceName = method.Interface.Name;
        var (found, containingType) = Find(deltinScript, classType, method);
        if (found is null || containingType is null)
        {
            // The name, with other parameters.
            foreach (var currentClass in ClassChain(classType))
                foreach (var element in currentClass.Elements.ScopeableElements)
                    if (element.Scopeable is DefinedMethodInstance sameName && sameName.Name == method.Name)
                        return $"{classType.Name} doesn't implement {interfaceName}.{method.Name}: {interfaceName} has {method.Signature()}, and {currentClass.Name}.{method.Name} takes other parameters";
            return $"{classType.Name} doesn't implement {interfaceName}.{method.Name}: add the method {method.Signature()} {{ ... }} to {classType.Name}";
        }

        string where = containingType.Name + "." + method.Name;
        if (found.Provider.Static)
            return $"{where} implements {interfaceName}.{method.Name}, so it can't be static";
        if (found.Provider.AccessLevel != AccessLevel.Public)
            return $"{where} implements {interfaceName}.{method.Name}, so it must be public";
        // An abstract method: the classes that extend its class give the body, and one that doesn't is told so by the
        // abstract check (ClassModifiers.cs).
        if (found.Provider.IsAbstract)
            return null;
        if (found.Provider.Context.Block is null)
            return $"{where} implements {interfaceName}.{method.Name}, so it needs a body {{ ... }}, not a macro's value";

        var foundType = found.CodeType?.GetCodeType(deltinScript);
        if (method.ReturnType is null && foundType is not null)
            return $"{where} returns {foundType.GetName()}, but {interfaceName}.{method.Name} is void";
        if (method.ReturnType is not null && foundType is null)
            return $"{where} is void, but {interfaceName}.{method.Name} returns {method.ReturnType.GetName()}";
        if (method.ReturnType is not null && foundType is not null && !foundType.Implements(method.ReturnType))
            return $"{where} returns {foundType.GetName()}, but {interfaceName}.{method.Name} returns {method.ReturnType.GetName()}";
        return null;
    }
}

/// <summary>The interfaces of a script. Once every class is known, checks that each class has the methods of the
/// interfaces it implements, and links them for calls and rename.</summary>
public class InterfacesComponent : IComponent
{
    readonly List<InterfaceProvider> _interfaces = new();
    DeltinScript? _deltinScript;
    bool _checksQueued;

    public IReadOnlyList<InterfaceProvider> Interfaces => _interfaces;

    public void Init(DeltinScript deltinScript) => _deltinScript = deltinScript;

    /// <summary>Declares an interface (at the top of a file), with the classes: it is a type.</summary>
    public void Declare(ParseInfo parseInfo, Scope rootScope, InterfaceContext context)
    {
        if (context.Identifier is null)
            return;
        _interfaces.Add(new InterfaceProvider(parseInfo, rootScope, context));

        if (!_checksQueued)
        {
            _checksQueued = true;
            parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.PostMeta, CheckAll);
        }
    }

    void CheckAll()
    {
        foreach (var provider in _interfaces)
        {
            if (provider.IsCircular())
                provider.Script.Diagnostics.Error($"{provider.Name} includes itself through the interfaces it includes", provider.Context.Identifier.Range);
            provider.Type.AddMethodsToScope(_deltinScript!.Types);
        }

        foreach (var classInitializer in _deltinScript!.Types.DefinedTypes.OfType<DefinedClassInitializer>())
            CheckClass(classInitializer);

        foreach (var provider in _interfaces)
            provider.AddHovers();
    }

    void CheckClass(DefinedClassInitializer initializer)
    {
        if (initializer.WorkingInstance is not ClassType classType)
            return;

        // The interfaces it names: each of their methods must be in the class (or inherited).
        foreach (var implemented in initializer.Interfaces)
        {
            foreach (var included in implemented.Type.Provider.AllBases().Prepend(implemented.Type.Provider))
                if (!included.Implementers.Contains(initializer.Name))
                    included.Implementers.Add(initializer.Name);

            foreach (var method in implemented.Type.Provider.AllMethods())
            {
                var problem = InterfaceImplementation.Problem(_deltinScript!, classType, method);
                if (problem is not null)
                    initializer.Script.Diagnostics.Error(problem, implemented.Range);
            }
        }

        // Every interface it implements, named by it or by a parent: the method that runs for this class.
        foreach (var provider in InterfaceImplementation.AllInterfaces(classType))
            foreach (var method in provider.AllMethods())
                if (InterfaceImplementation.Problem(_deltinScript!, classType, method) is null &&
                    InterfaceImplementation.Find(_deltinScript!, classType, method).Method is DefinedMethodInstance { Provider.IsAbstract: false } implementation)
                    method.AddImplementation(_deltinScript!, implementation.Provider);
    }
}
