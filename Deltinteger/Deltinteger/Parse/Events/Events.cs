#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Functions.Builder;
using Deltin.Deltinteger.Parse.Functions.Builder.User;
using Deltin.Deltinteger.Parse.Vanilla;
using Newtonsoft.Json.Linq;
using Command = OmniSharp.Extensions.LanguageServer.Protocol.Models.Command;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse.Events;

/// <summary>
/// An event, <c>event ZombieKilled(Player killer, Vector position);</c>, and its listeners, <c>on ZombieKilled { ... }</c>.
/// The listeners are known when compiling: firing the event (calling it like a method) runs each listener's block in
/// turn, in the order the compiler reads them: files in import order, then top to bottom. Like a method, an event is
/// compiled inline wherever it is fired, or once as a subroutine when it is given a subroutine name, and its parameters
/// work the same way (<c>in</c>, <c>ref</c>, default values). Nothing keeps a list of listeners while the game runs, and
/// firing an event nobody listens to compiles to nothing.
/// </summary>
public class EventProvider : IApplyBlock, IGetContent, IDeclarationKey
{
    public string Name { get; }
    public EventContext Context { get; }
    public LanguageServer.Location DefinedAt { get; }
    public ParsedMetaComment? MetaComment { get; }
    public ParameterProvider[] ParameterProviders { get; }

    public bool IsSubroutine { get; }
    public string? SubroutineName { get; }
    public bool SubroutineDefaultGlobal { get; }
    public VanillaSubroutine? TargetVanillaSubroutine { get; }

    /// <summary>What firing the event calls: each listener. Used to find recursion and restricted values (a listener
    /// using Attacker() makes firing the event outside a damage rule an error).</summary>
    public CallInfo CallInfo { get; }
    public IRecursiveCallHandler RecursiveHandler { get; }
    /// <summary>Set once every listener has been analyzed.</summary>
    public ValueSolveSource ContentReady { get; } = new();

    public List<EventListener> Listeners { get; } = new();
    public EventInstance Instance { get; }

    readonly ParseInfo _parseInfo;
    readonly Scope _eventScope;

    public EventProvider(ParseInfo parseInfo, Scope rootScope, EventContext context)
    {
        _parseInfo = parseInfo;
        Context = context;
        Name = context.Identifier.GetText();
        var nameRange = context.Identifier.Range;
        DefinedAt = new(parseInfo.Script.Uri, nameRange);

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

        // The parameters, seen by every listener.
        _eventScope = rootScope.Child(true);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);
        ParameterProviders = ParameterProvider.GetParameterProviders(parseInfo, _eventScope, context.Parameters, IsSubroutine, SubroutineDefaultGlobal, MetaComment, ExtensionMethods.InEvent);

        RecursiveHandler = new RecursiveCallHandler(this, recursionAllowed: IsSubroutine, typeName: "event");
        CallInfo = new CallInfo(RecursiveHandler, parseInfo.Script, ContentReady);
        // Firing an event runs actions, so it can't be part of a condition.
        CallInfo.AddRestrictedCall(new RestrictedCall(RestrictedCallType.Action, parseInfo.GetLocation(nameRange), "Event generates actions"));

        // Firing the event is calling it, like a method.
        Instance = new EventInstance(this);
        rootScope.CheckConflict(parseInfo, new(Name, ParameterProviders.Select(parameter => parameter.Type).ToArray()), nameRange);
        rootScope.AddNativeMethod(Instance);

        // Editor support: colors, the references code lens, rename and go to definition. The hover waits for the
        // listeners (GetContent), so it can count them.
        parseInfo.Script.AddToken(context.EventToken.Range, SemanticTokenType.Keyword);
        parseInfo.Script.AddToken(nameRange, SemanticTokenType.Event, TokenModifier.Declaration);
        parseInfo.Script.AddCodeLensRange(new EventCodeLensRange(this, parseInfo, nameRange, listeners: true));
        parseInfo.Script.AddCodeLensRange(new EventCodeLensRange(this, parseInfo, nameRange, listeners: false));
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(nameRange, true));

        parseInfo.TranslateInfo.StagedInitiation.On(this);
    }

    /// <summary>Analyzes every listener's block, once all methods and events are known.</summary>
    public void GetContent()
    {
        foreach (var listener in Listeners)
            listener.Analyze(_eventScope);

        _parseInfo.Script.AddHover(Context.Identifier.Range, GetLabel(_parseInfo.TranslateInfo, LabelInfo.Hover));
        ContentReady.Set();
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo)
    {
        // In messages ("the event 'Loop(Number)' calls 'on Loop'"): the name and parameter types, like a method's.
        if (!labelInfo.IncludeParameterNames)
            return new MarkupBuilder().StartCodeLine()
                .Add(Name + "(" + string.Join(", ", ParameterProviders.Select(parameter => parameter.Type?.GetName() ?? "?")) + ")")
                .EndCodeLine();

        var builder = new MarkupBuilder().StartCodeLine().Add("event " + Name);
        if (labelInfo.IncludeParameterNames || labelInfo.IncludeParameterTypes)
            builder.Add("(" + string.Join(", ", ParameterProviders.Select(parameter => parameter.GetLabel(deltinScript, labelInfo.AnonymousLabelInfo))) + ")");
        builder.EndCodeLine();

        if (labelInfo.IncludeDocumentation)
        {
            if (MetaComment is not null)
                builder.NewSection().Add(MetaComment.Description);
            builder.NewSection().Add(ListenerSummary());
        }
        return builder;
    }

    public string ListenerSummary() => Listeners.Count switch
    {
        0 => "No listeners: firing it does nothing.",
        1 => "1 listener.",
        _ => Listeners.Count + " listeners, run in the order the compiler reads them."
    };

    public CompletionItem GetCompletion(DeltinScript deltinScript) => new()
    {
        Label = Name,
        Kind = CompletionItemKind.Event,
        Detail = GetLabel(deltinScript, LabelInfo.SignatureOverload).ToString(false),
        Documentation = MetaComment is null ? null : Extras.GetMarkupContent(MetaComment.Description)
    };
}

/// <summary>A listener, <c>on ZombieKilled { ... }</c>: a block its event runs every time it is fired.</summary>
public class EventListener : IApplyBlock
{
    public EventProvider Event { get; }
    public ListenerContext Context { get; }
    public ScriptFile Script { get; }
    /// <summary>The calls this listener makes. Problems found in them (recursion) are reported in its own file.</summary>
    public CallInfo CallInfo { get; }
    public IRecursiveCallHandler RecursiveHandler { get; }
    public BlockAction? Block { get; private set; }

    readonly DeltinScript _deltinScript;

    public EventListener(ParseInfo parseInfo, EventProvider eventProvider, ListenerContext context)
    {
        Event = eventProvider;
        Context = context;
        Script = parseInfo.Script;
        _deltinScript = parseInfo.TranslateInfo;

        RecursiveHandler = new RecursiveCallHandler(this, recursionAllowed: eventProvider.IsSubroutine, typeName: "listener");
        CallInfo = new CallInfo(RecursiveHandler, parseInfo.Script);
        parseInfo.TranslateInfo.GetComponent<RecursionCheckComponent>().AddCheck(CallInfo);

        // Firing the event calls this listener.
        eventProvider.CallInfo.Call(RecursiveHandler, context.EventName.Range);
    }

    public void Analyze(Scope eventScope)
    {
        // Like a void method's body: 'return' ends this listener (the event's next listener still runs).
        var parseInfo = new ParseInfo(Script, _deltinScript)
            .SetCallInfo(CallInfo)
            .SetReturnType(null)
            .SetReturnTracker(new ReturnTracker());
        Block = new BlockAction(parseInfo, eventScope, Context.Block);
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => new MarkupBuilder().StartCodeLine().Add("on " + Event.Name).EndCodeLine();
}

/// <summary>Firing an event: it is in scope as a method with the event's parameters and no value.</summary>
public class EventInstance : IMethod
{
    public EventProvider Provider { get; }
    public string Name => Provider.Name;
    public CodeParameter[] Parameters { get; }
    public IVariableInstance[] ParameterVars { get; }
    public MethodAttributes Attributes { get; } = new();
    public ICodeTypeSolver? CodeType => null;
    public bool WholeContext => true;
    public LanguageServer.Location DefinedAt => Provider.DefinedAt;
    public AccessLevel AccessLevel => AccessLevel.Public;
    public MarkupBuilder? Documentation => Provider.MetaComment?.Description;
    public IMethodExtensions MethodInfo { get; } = new MethodInfo();
    /// <summary>As with methods, a subroutine's restricted values are warnings: the rule that calls it decides.</summary>
    public bool RestrictedValuesAreFatal => !Provider.IsSubroutine;

    public EventInstance(EventProvider provider)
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

        Attributes.CallInfo = provider.CallInfo;
        Attributes.GetRestrictedCallTypes = provider.CallInfo;
        Attributes.Parallelable = provider.IsSubroutine; // 'async' needs a subroutine.
    }

    public IWorkshopTree? Parse(ActionSet actionSet, MethodCall methodCall)
    {
        // Nobody listens: store no parameters, make no subroutine.
        if (Provider.Listeners.Count == 0)
            return null;

        return WorkshopFunctionBuilder.Call(actionSet, methodCall, new EventController(actionSet.ToWorkshop, Provider));
    }

    public object? Call(ParseInfo parseInfo, DocRange callRange)
    {
        // Editor: rename, references and go to definition.
        parseInfo.Script.Elements.AddDeclarationCall(Provider, new DeclarationCall(callRange, false));
        parseInfo.Script.AddDefinitionLink(callRange, Provider.DefinedAt);

        // Firing the event calls its listeners (recursion and restricted value checks).
        parseInfo.CurrentCallInfo?.Call(Provider.RecursiveHandler, callRange);
        return null;
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => Provider.GetLabel(deltinScript, labelInfo);
    public CompletionItem GetCompletion(DeltinScript deltinScript) => Provider.GetCompletion(deltinScript);
}

/// <summary>Compiles firing an event: the parameters are set once, then each listener's block runs with its own
/// return point. Inline, or as the event's subroutine (made the first time the event is fired).</summary>
class EventController : IWorkshopFunctionController
{
    public WorkshopFunctionControllerAttributes Attributes { get; } = new();

    readonly Workshop.ToWorkshop _toWorkshop;
    readonly EventProvider _event;

    public EventController(Workshop.ToWorkshop toWorkshop, EventProvider eventProvider)
    {
        _toWorkshop = toWorkshop;
        _event = eventProvider;
    }

    // The event gives no value; its returns are the listeners' own (see Build).
    public ReturnHandler GetReturnHandler(ActionSet actionSet) => new(actionSet, null, false);

    public IParameterHandler CreateParameterHandler(ActionSet actionSet, WorkshopParameter[]? providedParameters) => new UserFunctionParameterHandler(
        actionSet,
        _event.Instance.Parameters,
        _event.Instance.ParameterVars,
        providedParameters,
        new[] { _event.Instance.ParameterVars });

    public SubroutineCatalogItem? GetSubroutine()
    {
        if (!_event.IsSubroutine)
            return null;

        Subroutine? targetSubroutine = null;
        if (_event.TargetVanillaSubroutine is not null)
            targetSubroutine = _toWorkshop.LinkableVanillaVariables.GetSubroutine(_event.TargetVanillaSubroutine.Value.Name);

        return _toWorkshop.SubroutineCatalog.GetSubroutine(_event, () => new(new SubroutineBuilder(_toWorkshop.DeltinScript, new()
        {
            Controller = this,
            ElementName = _event.Name,
            RuleName = _event.SubroutineName,
            ObjectStackName = _event.Name + "Stack",
            VariableGlobalDefault = _event.SubroutineDefaultGlobal,
            TargetSubroutine = targetSubroutine
        })));
    }

    public object StackIdentifier() => _event;

    public void Build(ActionSet actionSet)
    {
        foreach (var listener in _event.Listeners)
        {
            if (listener.Block is null)
                continue;

            // 'return' in a listener skips to the end of that listener only.
            var returnHandler = new ReturnHandler(actionSet, null, false);
            actionSet.New(returnHandler).CompileStatement(listener.Block);
            returnHandler.ApplyReturnSkips();
        }
    }
}

/// <summary>The events of a script, by name, so listeners can find theirs.</summary>
public class EventsComponent : IComponent
{
    readonly Dictionary<string, EventProvider> _events = new();
    DeltinScript? _deltinScript;

    public IEnumerable<EventProvider> Events => _events.Values;

    public void Init(DeltinScript deltinScript) => _deltinScript = deltinScript;

    /// <summary>An event by its name, with its namespace's before it (Shapes.Touched) when it is in one.</summary>
    public EventProvider? Get(string name) => _events.GetValueOrDefault(name);

    /// <summary>Declares an event (at the top of a file, or of a namespace).</summary>
    public void Declare(ParseInfo parseInfo, Scope rootScope, EventContext context)
    {
        var provider = new EventProvider(parseInfo, rootScope, context);

        // Listeners name their event, so two events can't share a name even with different parameters (in one
        // namespace: Namespaces.cs).
        if (!_events.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider))
            parseInfo.Error($"There is already an event named '{provider.Name}'", context.Identifier.Range);
    }

    /// <summary>The event a listener's name means where it is written: the nearest, as for a method's name (the
    /// listener's namespace, the namespaces around it, the file's top level, its usings, the library).</summary>
    static EventProvider? Find(Scope rootScope, string name)
    {
        for (var scope = rootScope; scope is not null; scope = scope.Parent)
            foreach (var method in scope.MethodsNamed(name))
                if (method is EventInstance instance)
                    return instance.Provider;
        return null;
    }

    /// <summary>Attaches a listener to its event. Listeners are collected after every event is declared and before
    /// any block is analyzed, so the event's analysis sees all of them.</summary>
    public void Listen(ParseInfo parseInfo, Scope rootScope, ListenerContext context)
    {
        parseInfo.Script.AddToken(context.OnToken.Range, SemanticTokenType.Keyword);

        // Complete the event's name.
        var nameEnd = context.EventName?.Range.End ?? context.OnToken.Range.End;
        parseInfo.Script.AddCompletionRange(new CompletionRange(
            parseInfo.TranslateInfo,
            Events.Select(eventProvider => eventProvider.GetCompletion(parseInfo.TranslateInfo)).ToArray(),
            context.OnToken.Range.End + nameEnd,
            CompletionRangeKind.ClearRest));

        var eventProvider = context.EventName is null ? null : Find(rootScope, context.EventName.Text);
        if (eventProvider is not null)
        {
            var nameRange = context.EventName!.Range;
            var listener = new EventListener(parseInfo, eventProvider, context);
            eventProvider.Listeners.Add(listener);

            parseInfo.Script.AddToken(nameRange, SemanticTokenType.Event);
            parseInfo.Script.AddDefinitionLink(nameRange, eventProvider.DefinedAt);
            parseInfo.Script.Elements.AddDeclarationCall(eventProvider, new DeclarationCall(nameRange, false));
            parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.Content, () =>
                parseInfo.Script.AddHover(nameRange, eventProvider.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover)));
            return;
        }

        // No such event: say so, and still check the block (with nothing to fire it, it is never compiled).
        if (context.EventName is not null)
        {
            var name = context.EventName.Text;
            bool isMethod = rootScope.MethodsNamed(name).Length != 0;
            // An event of that name in a namespace this one can't see without its name.
            var elsewhere = isMethod ? null : _events.Where(pair => pair.Value.Name == name && pair.Key.Contains('.')).Select(pair => pair.Key).FirstOrDefault();
            parseInfo.Error(isMethod
                ? $"'{name}' is a method, not an event: listeners are for events (event {name}(...);)"
                : elsewhere is not null
                    ? $"No event named '{name}' here: {elsewhere} is in another namespace (put the listener in it, or add using {elsewhere[..elsewhere.LastIndexOf('.')]};)"
                    : $"No event named '{name}'", context.EventName.Range);
        }
        parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.Content, () =>
            new BlockAction(parseInfo.SetCallInfo(new CallInfo(parseInfo.Script)).SetReturnTracker(new ReturnTracker()), rootScope, context.Block));
    }
}

/// <summary>The code lenses over an event's name: how many listeners it has, and how many places fire it. Clicking one
/// lists them.</summary>
class EventCodeLensRange : CodeLensRange
{
    readonly EventProvider _event;
    readonly ParseInfo _parseInfo;
    readonly bool _listeners;

    public EventCodeLensRange(EventProvider eventProvider, ParseInfo parseInfo, DocRange range, bool listeners) : base(CodeLensSourceType.Function, range)
    {
        _event = eventProvider;
        _parseInfo = parseInfo;
        _listeners = listeners;
    }

    public override Command GetCommand()
    {
        var listenerLocations = _event.Listeners.Select(listener => listener.Script.GetLocation(listener.Context.EventName.Range)).ToList();
        bool IsListener(LanguageServer.Location location) => listenerLocations.Any(listener => listener.uri == location.uri && listener.range.Equals(location.range));

        // Every use of the event's name that isn't its declaration: the listeners' names and the places it is fired.
        var locations = _listeners ? listenerLocations : _parseInfo.TranslateInfo.GetComponent<SymbolLinkComponent>()
            .CallsFromDeclaration(_event)
            .Where(call => !call.IsDeclaration && !IsListener(call.Location))
            .Select(call => call.Location)
            .ToList();

        return new()
        {
            Name = "ostw.showReferences",
            Title = _listeners
                ? (locations.Count == 1 ? "1 listener" : locations.Count + " listeners")
                : (locations.Count == 1 ? "fired in 1 place" : "fired in " + locations.Count + " places"),
            Arguments = new JArray {
                JToken.FromObject(_parseInfo.Script.Uri.ToString()),
                JToken.FromObject(Range.Start),
                JToken.FromObject(locations.Select(location => location.AsStringLocation()))
            }
        };
    }
}
