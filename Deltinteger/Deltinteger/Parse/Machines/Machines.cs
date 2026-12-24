#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Functions.Builder;
using Deltin.Deltinteger.Parse.Sequences;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse.Machines;

/// <summary>
/// A state machine: <c>playervar machine Brain { state Idle { ... } state Chase { ... } exit { ... } }</c>. It is in one
/// state at a time, for each player (playervar) or for the whole game, running that state's actions, which can wait
/// and loop like a sequence's. Going to another state stops them, runs the exit actions of the state it leaves (the
/// <c>exit { }</c> right after it, if any) and starts the new state's actions.
///
/// Code controls it from any rule, for any player: <c>Brain.Start(player)</c> starts the first state (from the top,
/// even if it is running), <c>Brain.GoTo(player, Brain.Chase)</c> moves to Chase (nothing changes if it is in Chase
/// already), <c>Brain.Stop(player)</c> stops it, and <c>Brain.Current(player) == Brain.Chase</c> and
/// <c>Brain.IsRunning(player)</c> read it. Inside a state, <c>GoTo(Chase)</c> moves on at once (to the start of Chase,
/// even from Chase) and <c>Stop()</c> stops; the state's actions end there.
///
/// In the workshop a machine is one subroutine, started over by a rule of its own for each player whenever its state
/// changes (see <see cref="RunnerRule"/>, shared with sequences): it runs the exit actions of the state it was in,
/// then the actions of the state it is in. See <see cref="MachineWorkshop"/> for its variables.
/// </summary>
public class MachineProvider : IApplyBlock, IGetContent, IDeclarationKey
{
    public string Name { get; }
    public MachineContext Context { get; }
    public ScriptFile Script { get; }
    public LanguageServer.Location DefinedAt { get; }
    public ParsedMetaComment? MetaComment { get; }
    /// <summary>One for each player (playervar), or one for the whole game.</summary>
    public bool IsPlayer { get; }
    /// <summary>The states, in order: the first is where Start starts.</summary>
    public MachineState[] States { get; }
    public MachineType Type { get; }
    public CallInfo CallInfo { get; }
    /// <summary>Whether any code starts it (Start or GoTo). A machine nothing starts never runs: it needs no variables
    /// or rules, it is never running, and stopping it does nothing.</summary>
    public bool IsStarted { get; set; }

    readonly ParseInfo _parseInfo;
    // What a state's actions see: the states, GoTo and Stop. Exit actions see the states, and are told they can't
    // change the state.
    readonly Scope _scope;
    readonly Scope _exitScope;
    MachineWorkshop? _workshop;

    public MachineProvider(ParseInfo parseInfo, Scope rootScope, MachineContext context)
    {
        _parseInfo = parseInfo;
        Context = context;
        Script = parseInfo.Script;
        Name = context.Identifier.GetText();
        var nameRange = context.Identifier.Range;
        DefinedAt = new(parseInfo.Script.Uri, nameRange);
        IsPlayer = context.PlayerVar is not null;
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);
        CallInfo = new CallInfo(parseInfo.Script);
        Type = new MachineType(this);

        // The states, numbered from 1 in the workshop (0 is "not running").
        var states = new List<MachineState>();
        foreach (var stateContext in context.States)
        {
            // A state without a name was already reported by the parser.
            if (stateContext.Identifier is null)
                continue;
            string stateName = stateContext.Identifier.Text;
            if (states.Any(state => state.Name == stateName))
                parseInfo.Error($"{Name} already has a state named {stateName}", stateContext.Identifier.Range);
            else if (MachineType.MemberNames.Contains(stateName))
                parseInfo.Error($"A state can't be named {stateName}: {Name}.{stateName} is one of the machine's own", stateContext.Identifier.Range);
            else
                states.Add(new MachineState(this, stateContext, states.Count + 1, parseInfo));
        }
        States = states.ToArray();
        if (States.Length == 0)
            parseInfo.Error($"{Name} needs a state: state Idle {{ ... }}", nameRange);

        // Brain.Chase, Brain.Start(...) and the rest: the machine is a type, whose values are its states. The name can't
        // be taken by anything: a type, a variable, an event, a method or a workshop function.
        Type.AddMembers(parseInfo.TranslateInfo.Types);
        if (SemanticsHelper.Conflicts(rootScope, new(Name), parseInfo.TranslateInfo) == ScopeConflict.NoConflict)
            rootScope.AddType(new GenericCodeTypeInitializer(Type));
        else
            parseInfo.Error($"The definition '{Name}' already exists in the current scope", nameRange);

        // Inside the machine the states need no "Brain.", and GoTo and Stop no player.
        _scope = rootScope.Child(true);
        _exitScope = rootScope.Child(true);
        foreach (var state in States)
        {
            _scope.AddNativeVariable(state);
            _exitScope.AddNativeVariable(state);
        }
        _scope.AddNativeMethod(new MachineInnerMethod(this, MachineMethodKind.GoTo, inExit: false, parseInfo.TranslateInfo.Types));
        _scope.AddNativeMethod(new MachineInnerMethod(this, MachineMethodKind.Stop, inExit: false, parseInfo.TranslateInfo.Types));
        _exitScope.AddNativeMethod(new MachineInnerMethod(this, MachineMethodKind.GoTo, inExit: true, parseInfo.TranslateInfo.Types));
        _exitScope.AddNativeMethod(new MachineInnerMethod(this, MachineMethodKind.Stop, inExit: true, parseInfo.TranslateInfo.Types));

        // Editor support: colors, rename and go to definition. The hover waits for the content.
        parseInfo.Script.AddToken(context.MachineToken.Range, SemanticTokenType.Keyword);
        parseInfo.Script.AddToken(nameRange, SemanticTokenType.Enum, TokenModifier.Declaration);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(nameRange, true));

        parseInfo.TranslateInfo.StagedInitiation.On(this);
    }

    /// <summary>Analyzes the states' actions, once every method and type is known.</summary>
    public void GetContent()
    {
        foreach (var state in States)
        {
            if (state.Context.Block is not null)
                state.Block = new BlockAction(ContentParseInfo(), _scope, state.Context.Block);
            if (state.Context.ExitBlock is not null)
                state.ExitBlock = new BlockAction(ContentParseInfo(), _exitScope, state.Context.ExitBlock);
        }

        // It runs in a rule of its own, apart from the rule that started it: values only some events have (Attacker,
        // Healer...) can't be used, nor Event Player in a machine for the whole game.
        CallInfo.CheckRestrictedCalls(IsPlayer ? RuleEvent.OngoingPlayer : RuleEvent.OngoingGlobal);

        _parseInfo.Script.AddHover(Context.Identifier.Range, GetLabel(_parseInfo.TranslateInfo, LabelInfo.Hover));
    }

    ParseInfo ContentParseInfo() => new ParseInfo(_parseInfo.Script, _parseInfo.TranslateInfo)
        .SetCallInfo(CallInfo)
        .SetReturnType(null)
        .SetReturnTracker(new ReturnTracker());

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo)
    {
        var builder = new MarkupBuilder().StartCodeLine()
            .Add((IsPlayer ? "playervar " : "") + "machine " + Name)
            .EndCodeLine();

        if (labelInfo.IncludeDocumentation)
        {
            if (MetaComment is not null)
                builder.NewSection().Add(MetaComment.Description);
            if (States.Length > 0)
                builder.NewSection().Add("States: " + string.Join(", ", States.Select(state => state.Name)) + ". " + (IsPlayer
                    ? $"{Name}.Start(player) starts {States[0].Name} for a player, {Name}.GoTo(player, {Name}.{States[^1].Name}) moves to a state, {Name}.Stop(player) stops it, and {Name}.Current(player) is the state it is in."
                    : $"{Name}.Start() starts {States[0].Name}, {Name}.GoTo({Name}.{States[^1].Name}) moves to a state, {Name}.Stop() stops it, and {Name}.Current() is the state it is in."));
        }
        return builder;
    }

    public CompletionItem GetCompletion() => new()
    {
        Label = Name,
        Kind = CompletionItemKind.Enum,
        Detail = GetLabel(_parseInfo.TranslateInfo, LabelInfo.SignatureOverload).ToString(false),
        Documentation = MetaComment is null ? null : Extras.GetMarkupContent(MetaComment.Description)
    };

    MachineWorkshop Workshop(ActionSet actionSet)
    {
        if (_workshop is null || _workshop.ToWorkshop != actionSet.ToWorkshop)
            _workshop = new MachineWorkshop(this, actionSet);
        return _workshop;
    }

    /// <summary>Compiles Start, GoTo, Stop, Current or IsRunning, called on the machine (Brain.GoTo). Values are the
    /// call's parameter values: the player first, for a playervar machine.</summary>
    internal IWorkshopTree? Compile(ActionSet actionSet, MachineMethodKind kind, IWorkshopTree[] values)
    {
        // Nothing starts it: it never runs, and needs no variables or rules.
        if (!IsStarted)
            return kind switch
            {
                MachineMethodKind.Current => Element.Num(0),
                MachineMethodKind.IsRunning => Element.False(),
                _ => null
            };

        var workshop = Workshop(actionSet);
        var target = IsPlayer ? (Element)values[0] : null;
        switch (kind)
        {
            case MachineMethodKind.Current:
                return workshop.State.Get(target);
            case MachineMethodKind.IsRunning:
                return Element.Compare(workshop.State.Get(target), Operator.NotEqual, Element.Num(0));
        }

        // The rule that changes the state does the rest.
        workshop.Subroutine();

        // The player is worked out again by each of the two actions: a random one would differ between them, so keep it.
        if (target is not null && SequenceProvider.UsesRandom(target))
        {
            var stored = actionSet.VarCollection.Assign("_" + Name + "Target", actionSet.IsGlobal, true);
            actionSet.AddAction(stored.SetVariable(target));
            target = stored.Get();
        }

        switch (kind)
        {
            case MachineMethodKind.Start:
                workshop.Request(actionSet, Element.Num(1), MachineWorkshop.StartOver, target);
                break;
            case MachineMethodKind.GoTo:
                workshop.Request(actionSet, (Element)values[IsPlayer ? 1 : 0], MachineWorkshop.Change, target);
                break;
            case MachineMethodKind.Stop:
                workshop.Request(actionSet, Element.Num(0), MachineWorkshop.Change, target);
                break;
        }
        return null;
    }

    /// <summary>Compiles GoTo or Stop inside a state: the change, then the end of the state's actions.</summary>
    internal void CompileInner(ActionSet actionSet, MachineMethodKind kind, IWorkshopTree[] values)
    {
        var workshop = Workshop(actionSet);
        if (kind == MachineMethodKind.GoTo)
            // Always a change, even to the state it is in: that state starts over.
            workshop.Request(actionSet, (Element)values[0], MachineWorkshop.StartOver, null);
        else
            workshop.Request(actionSet, Element.Num(0), MachineWorkshop.Change, null);
        actionSet.ReturnHandler.Return(actionSet);
    }
}

/// <summary>A machine's state, and the value that stands for it: <c>Brain.Chase</c>, or <c>Chase</c> inside the
/// machine. In the workshop it is a number, 1 for the first state.</summary>
public class MachineState : IVariable, IVariableInstance
{
    public string Name { get; }
    /// <summary>The state's number in the workshop, from 1.</summary>
    public int Number { get; }
    public MachineProvider Machine { get; }
    public MachineStateContext Context { get; }
    public LanguageServer.Location DefinedAt { get; }
    public MarkupBuilder Documentation { get; }
    public ParsedMetaComment? MetaComment { get; }
    public BlockAction? Block { get; set; }
    public BlockAction? ExitBlock { get; set; }

    public MachineState(MachineProvider machine, MachineStateContext context, int number, ParseInfo parseInfo)
    {
        Machine = machine;
        Context = context;
        Number = number;
        Name = context.Identifier.Text;
        DefinedAt = new(parseInfo.Script.Uri, context.Identifier.Range);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);
        Documentation = MetaComment is null ? new() : new MarkupBuilder(MetaComment.Description);
        // Not the default assigner: like a workshop enum value, it compiles through ToWorkshop, to the number.
        Attributes = new VariableInstanceAttributes() { UseDefaultVariableAssigner = false, CanBeSet = false, CanBeIndexed = false, ContainingType = machine.Type };

        parseInfo.Script.AddToken(context.StateToken.Range, SemanticTokenType.Keyword);
        parseInfo.Script.AddToken(context.Identifier.Range, SemanticTokenType.EnumMember, TokenModifier.Declaration);
        if (context.ExitToken is not null)
            parseInfo.Script.AddToken(context.ExitToken.Range, SemanticTokenType.Keyword);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(context.Identifier.Range, true));
        parseInfo.Script.AddHover(context.Identifier.Range, Label());
    }

    MarkupBuilder Label()
    {
        var builder = new MarkupBuilder().StartCodeLine().Add("state " + Machine.Name + "." + Name).EndCodeLine();
        if (MetaComment is not null)
            builder.NewSection().Add(MetaComment.Description);
        return builder;
    }

    // As a variable: one that can't be set, whose value is the state's number.
    public VariableType VariableType => VariableType.ElementReference;
    public IVariable Provider => this;
    public IVariableInstanceAttributes Attributes { get; }
    public ICodeTypeSolver CodeType => Machine.Type;
    public bool WholeContext => true;
    public AccessLevel AccessLevel => AccessLevel.Public;

    public IVariableInstance GetInstance(CodeType definedIn, InstanceAnonymousTypeLinker genericsLinker) => this;
    public IVariableInstance GetDefaultInstance(CodeType definedIn) => this;

    public IScopeable AddInstance(IScopeAppender scopeHandler, InstanceAnonymousTypeLinker genericsLinker)
    {
        scopeHandler.AddStaticBasedScope(this);
        return this;
    }

    public IGettableAssigner GetAssigner(GetVariablesAssigner getAssigner = default) => new DataTypeAssigner(new AssigningAttributes()
    {
        Name = Name,
        VariableType = VariableType.ElementReference,
        StoreType = StoreType.None,
        DefaultValue = IVariableDefault.FromWorkshopValue(Element.Num(Number))
    });

    IWorkshopTree IVariableInstance.ToWorkshop(ActionSet actionSet) => Element.Num(Number);

    void IVariableInstance.Call(ParseInfo parseInfo, DocRange callRange)
    {
        parseInfo.Script.AddToken(callRange, SemanticTokenType.EnumMember);
        parseInfo.Script.AddHover(callRange, Label());
        parseInfo.Script.AddDefinitionLink(callRange, DefinedAt);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(callRange, false));
    }

    MarkupBuilder IVariableInstance.GetLabel(DeltinScript deltinScript, LabelInfo labelInfo, MarkupBuilder documentation) => Label();

    CompletionItem IScopeable.GetCompletion(DeltinScript deltinScript) => new()
    {
        Label = Name,
        Kind = CompletionItemKind.EnumMember,
        Detail = "state " + Machine.Name + "." + Name,
        Documentation = MetaComment is null ? null : Extras.GetMarkupContent(MetaComment.Description)
    };
}

/// <summary>
/// What a machine becomes in the workshop: its variables, its subroutine and the rule that runs it. Made the first time
/// code that uses the machine is compiled. Three variables, one each per player for a playervar machine:
/// <list type="bullet">
/// <item>State: the state it is in, or is about to go to (1 for the first state), 0 when it isn't running. Start, GoTo
/// and Stop set it, and Current reads it.</item>
/// <item>Entered: the state whose actions run, which the subroutine sets when it starts them. Its exit actions are the
/// ones to run when the machine leaves it.</item>
/// <item>Pending: a change waiting for the rule. 1: GoTo or Stop, which change nothing if State is still Entered. 2:
/// Start, or GoTo inside a state, which start the state over even then. Taking one makes it negative.</item>
/// </list>
/// The rule waits until Pending is positive, takes it, and restarts the subroutine unless nothing changed. The
/// subroutine runs the exit actions of Entered, sets Entered to State and runs that state's actions.
/// </summary>
class MachineWorkshop
{
    public const double Change = 1, StartOver = 2;

    public Workshop.ToWorkshop ToWorkshop { get; }
    public IndexReference State { get; }
    public IndexReference Entered { get; }
    public IndexReference Pending { get; }

    readonly MachineProvider _provider;
    bool _ruleAdded;

    public MachineWorkshop(MachineProvider provider, ActionSet actionSet)
    {
        _provider = provider;
        ToWorkshop = actionSet.ToWorkshop;
        State = actionSet.VarCollection.Assign(provider.Name + "State", !provider.IsPlayer, false);
        Entered = actionSet.VarCollection.Assign(provider.Name + "Entered", !provider.IsPlayer, false);
        Pending = actionSet.VarCollection.Assign(provider.Name + "Pending", !provider.IsPlayer, false);
    }

    /// <summary>Asks for a change: to a state (0 stops), for the target player or players (null: Event Player, or the
    /// game's machine). GoTo and Stop keep a start-over that is already waiting.</summary>
    public void Request(ActionSet actionSet, Element state, double pending, Element? target)
    {
        actionSet.AddAction(State.SetVariable(state, target));
        actionSet.AddAction(pending == StartOver
            ? Pending.SetVariable(Element.Num(StartOver), target)
            : Pending.ModifyVariable(Operation.Max, Element.Num(Change), target));
    }

    /// <summary>The machine's subroutine, made (with the rule that runs it) the first time.</summary>
    public SubroutineCatalogItem Subroutine()
    {
        var item = ToWorkshop.SubroutineCatalog.GetSubroutine(_provider, () => new(new SubroutineBuilder(ToWorkshop.DeltinScript, new()
        {
            Controller = new MachineController(_provider, this),
            ElementName = _provider.Name,
            RuleName = "Machine: " + _provider.Name,
            ObjectStackName = _provider.Name + "Stack",
            VariableGlobalDefault = !_provider.IsPlayer
        })));

        // Once, even when a state changes the machine (its actions are compiled while the subroutine is made).
        if (!_ruleAdded)
        {
            _ruleAdded = true;
            RunnerRule.Add(
                ToWorkshop.DeltinScript,
                "Machine: " + _provider.Name + " (state changes)",
                _provider.IsPlayer,
                requested: Element.Compare(Pending.Get(), Operator.GreaterThan, Element.Num(0)),
                notRequested: Element.Compare(Pending.Get(), Operator.LessThanOrEqual, Element.Num(0)),
                take: [
                    .. Pending.ModifyVariable(Operation.Multiply, Element.Num(-1)),
                    // A GoTo or Stop that changes nothing: the state's actions go on.
                    Element.SkipIf(Element.And(
                        Element.Compare(Pending.Get(), Operator.Equal, Element.Num(-Change)),
                        Element.Compare(State.Get(), Operator.Equal, Entered.Get())), Element.Num(1))
                ],
                item.Subroutine);
        }
        return item;
    }
}

/// <summary>Builds a machine's subroutine: the exit actions of the state it leaves, then the actions of the state it is
/// in now.</summary>
class MachineController : IWorkshopFunctionController
{
    public WorkshopFunctionControllerAttributes Attributes { get; } = new();

    readonly MachineProvider _provider;
    readonly MachineWorkshop _workshop;

    public MachineController(MachineProvider provider, MachineWorkshop workshop)
    {
        _provider = provider;
        _workshop = workshop;
    }

    public ReturnHandler GetReturnHandler(ActionSet actionSet) => new(actionSet, null, false);

    public IParameterHandler CreateParameterHandler(ActionSet actionSet, WorkshopParameter[]? providedParameters) => new NoParameters();

    public SubroutineCatalogItem? GetSubroutine() => null;

    public object StackIdentifier() => _provider;

    public void Build(ActionSet actionSet)
    {
        var state = _workshop.State;
        var entered = _workshop.Entered;

        // Leave the state it was in: its exit actions, if it has some. Each clears Entered first, so a change that
        // comes while they wait (and restarts this) doesn't run them twice. 'return' ends them early.
        foreach (var leaving in _provider.States.Where(machineState => machineState.ExitBlock is not null))
        {
            actionSet.AddAction(Element.If(Element.Compare(entered.Get(), Operator.Equal, Element.Num(leaving.Number))));
            actionSet.AddAction(entered.SetVariable(Element.Num(0)));
            var exitReturn = new ReturnHandler(actionSet, null, false);
            actionSet.New(exitReturn).CompileStatement(leaving.ExitBlock);
            actionSet.AddAction(Element.End());
            exitReturn.ApplyReturnSkips();
        }

        // Enter the state it is in now (none, once stopped). 'return', GoTo and Stop end its actions.
        actionSet.AddAction(entered.SetVariable(state.Get()));
        if (_provider.States.Length == 0)
            return;
        var returnHandler = new ReturnHandler(actionSet, null, false);
        foreach (var entering in _provider.States)
        {
            var isEntering = Element.Compare(state.Get(), Operator.Equal, Element.Num(entering.Number));
            actionSet.AddAction(entering.Number == 1 ? Element.If(isEntering) : Element.ElseIf(isEntering));
            if (entering.Block is not null)
                actionSet.New(returnHandler).CompileStatement(entering.Block);
        }
        actionSet.AddAction(Element.End());
        returnHandler.ApplyReturnSkips();
    }

    class NoParameters : IParameterHandler
    {
        public void Set(ActionSet actionSet, IWorkshopTree[] parameterValues) { }
        public void Push(ActionSet actionSet, IWorkshopTree[] parameterValues) { }
        public void Pop(ActionSet actionSet) { }
        public void AddParametersToAssigner(VarIndexAssigner assigner) { }
    }
}

/// <summary>A machine as a type: its name, whose values are its states (Brain.Chase), with the static members Start,
/// GoTo, Stop, Current and IsRunning.</summary>
public class MachineType : CodeType
{
    /// <summary>The members a state can't be named after.</summary>
    public static readonly string[] MemberNames = Enum.GetNames<MachineMethodKind>();

    public MachineProvider Provider { get; }
    readonly Scope _staticScope;

    public MachineType(MachineProvider provider) : base(provider.Name)
    {
        Provider = provider;
        TokenType = SemanticTokenType.Enum;
        _staticScope = new Scope("machine " + Name);
    }

    /// <summary>Adds the states and the methods, once the states are known.</summary>
    public void AddMembers(ITypeSupplier types)
    {
        foreach (var state in Provider.States)
            _staticScope.AddNativeVariable(state);
        foreach (var kind in Enum.GetValues<MachineMethodKind>())
            _staticScope.AddNativeMethod(new MachineMethod(Provider, kind, types));
    }

    public override Scope ReturningScope() => _staticScope;

    public override CompletionItem GetCompletion() => Provider.GetCompletion();

    public override void Call(ParseInfo parseInfo, DocRange callRange)
    {
        parseInfo.Script.AddToken(callRange, SemanticTokenType.Enum);
        parseInfo.Script.AddHover(callRange, Provider.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));
        parseInfo.Script.AddDefinitionLink(callRange, Provider.DefinedAt);
        parseInfo.Script.Elements.AddDeclarationCall(Provider, new DeclarationCall(callRange, false));
    }
}

public enum MachineMethodKind { Start, GoTo, Stop, Current, IsRunning }

/// <summary>Start, GoTo, Stop, Current or IsRunning of a machine, called on it: <c>Brain.GoTo(player, Brain.Chase)</c>.</summary>
class MachineMethod : IMethod
{
    public string Name { get; }
    public CodeParameter[] Parameters { get; }
    public ICodeTypeSolver? CodeType { get; }
    public MethodAttributes Attributes { get; } = new();
    public IMethodExtensions MethodInfo { get; } = new MethodInfo();
    public bool WholeContext => true;
    public LanguageServer.Location DefinedAt => _provider.DefinedAt;
    public AccessLevel AccessLevel => AccessLevel.Public;
    public MarkupBuilder Documentation { get; }

    readonly MachineProvider _provider;
    readonly MachineMethodKind _kind;

    public MachineMethod(MachineProvider provider, MachineMethodKind kind, ITypeSupplier types)
    {
        _provider = provider;
        _kind = kind;
        Name = kind.ToString();
        bool isAction = kind is MachineMethodKind.Start or MachineMethodKind.GoTo or MachineMethodKind.Stop;

        // A playervar machine's members first take the player: Start, GoTo and Stop also take an array of players.
        var parameters = new List<CodeParameter>();
        if (provider.IsPlayer)
            parameters.Add(new CodeParameter("player",
                new MarkupBuilder().Add(kind switch
                {
                    MachineMethodKind.Start => "The player, or players, to start it for.",
                    MachineMethodKind.GoTo => "The player, or players, whose machine changes state.",
                    MachineMethodKind.Stop => "The player, or players, to stop it for.",
                    _ => "The player to check."
                }),
                isAction ? types.Players() : types.Player()));
        if (kind == MachineMethodKind.GoTo)
            parameters.Add(new CodeParameter("state", new MarkupBuilder().Add($"The state to go to: {provider.Name}.Name."), provider.Type));
        Parameters = parameters.ToArray();
        CodeType = kind switch
        {
            MachineMethodKind.Current => provider.Type,
            MachineMethodKind.IsRunning => types.Boolean(),
            _ => null
        };

        string forWhom = provider.IsPlayer ? " for the player" : "";
        string first = provider.States.Length > 0 ? provider.States[0].Name : "its first state";
        Documentation = new MarkupBuilder().Add(kind switch
        {
            MachineMethodKind.Start => $"Starts {provider.Name}{forWhom} in {first}. If it is running, it starts over: the state it is in stops, and its exit actions run.",
            MachineMethodKind.GoTo => $"Moves {provider.Name}{forWhom} to the state: the state it is in stops, its exit actions run, and the new state's actions start. Nothing changes if it is in that state already. If it isn't running, it starts in that state.",
            MachineMethodKind.Stop => $"Stops {provider.Name}{forWhom}: the state it is in stops, and its exit actions run.",
            MachineMethodKind.Current => $"The state {provider.Name} is in{forWhom} (the one it is about to go to, right after a GoTo). Compare it with a state: {provider.Name}.Current(…) == {provider.Name}.{(provider.States.Length > 0 ? provider.States[0].Name : "State")}. Not a state while it isn't running.",
            _ => $"True while {provider.Name} runs{forWhom}: from Start or GoTo until Stop."
        });

        // Start, GoTo and Stop are actions: not for conditions.
        if (isAction)
        {
            Attributes.CallInfo = new CallInfo(new RecursiveCallHandler(provider, recursionAllowed: true, typeName: "machine"), provider.Script);
            Attributes.CallInfo.AddRestrictedCall(new RestrictedCall(RestrictedCallType.Action, provider.DefinedAt, "Changing a machine's state is an action"));
            Attributes.GetRestrictedCallTypes = Attributes.CallInfo;
        }
    }

    public IWorkshopTree? Parse(ActionSet actionSet, MethodCall methodCall) => _provider.Compile(actionSet, _kind, methodCall.ParameterValues);

    public object? Call(ParseInfo parseInfo, DocRange callRange)
    {
        // A start only a test makes doesn't count (Tests.cs).
        if ((_kind is MachineMethodKind.Start or MachineMethodKind.GoTo) && parseInfo.TranslateInfo.CountsUses)
            _provider.IsStarted = true;
        return null;
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => IMethod.DefaultLabel(deltinScript, labelInfo, this);
    public CompletionItem GetCompletion(DeltinScript deltinScript) => IMethod.GetFunctionCompletion(deltinScript, this);
}

/// <summary>GoTo(state) or Stop() inside a machine's state, for the machine and player it runs for. The state's actions
/// end there. In exit actions they are an error: the machine is already leaving.</summary>
class MachineInnerMethod : IMethod
{
    public string Name { get; }
    public CodeParameter[] Parameters { get; }
    public ICodeTypeSolver? CodeType => null;
    public MethodAttributes Attributes { get; } = new();
    public IMethodExtensions MethodInfo { get; } = new MethodInfo();
    public bool WholeContext => true;
    public LanguageServer.Location DefinedAt => _provider.DefinedAt;
    public AccessLevel AccessLevel => AccessLevel.Public;
    public MarkupBuilder Documentation { get; }

    readonly MachineProvider _provider;
    readonly MachineMethodKind _kind;
    readonly bool _inExit;

    public MachineInnerMethod(MachineProvider provider, MachineMethodKind kind, bool inExit, ITypeSupplier types)
    {
        _provider = provider;
        _kind = kind;
        _inExit = inExit;
        Name = kind.ToString();
        Parameters = kind == MachineMethodKind.GoTo
            ? [new CodeParameter("state", new MarkupBuilder().Add("The state to go to."), provider.Type)]
            : [];
        Documentation = new MarkupBuilder().Add(kind == MachineMethodKind.GoTo
            ? $"Moves {provider.Name} to the state now: this state's actions end here, its exit actions run, and the new state's actions start. Going to the state it is in starts it over."
            : $"Stops {provider.Name}: this state's actions end here, and its exit actions run.");

        Attributes.CallInfo = new CallInfo(new RecursiveCallHandler(provider, recursionAllowed: true, typeName: "machine"), provider.Script);
        Attributes.CallInfo.AddRestrictedCall(new RestrictedCall(RestrictedCallType.Action, provider.DefinedAt, "Changing a machine's state is an action"));
        Attributes.GetRestrictedCallTypes = Attributes.CallInfo;
    }

    public IWorkshopTree? Parse(ActionSet actionSet, MethodCall methodCall)
    {
        _provider.CompileInner(actionSet, _kind, methodCall.ParameterValues);
        return null;
    }

    public object? Call(ParseInfo parseInfo, DocRange callRange)
    {
        if (_inExit)
            parseInfo.Error($"Exit actions can't change the state: they run while {_provider.Name} leaves it", callRange);
        return null;
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => IMethod.DefaultLabel(deltinScript, labelInfo, this);
    public CompletionItem GetCompletion(DeltinScript deltinScript) => IMethod.GetFunctionCompletion(deltinScript, this);
}

/// <summary>The machines of a script, by name.</summary>
public class MachinesComponent : IComponent
{
    readonly Dictionary<string, MachineProvider> _machines = new();
    readonly Dictionary<MachineContext, MachineProvider> _bySyntax = new();

    public IEnumerable<MachineProvider> Machines => _machines.Values;

    public void Init(DeltinScript deltinScript) { }

    public MachineProvider? Get(string name) => _machines.GetValueOrDefault(name);

    /// <summary>Declares a machine (at the top of a file), with the classes and enums: a variable's type can be a
    /// machine, to hold one of its states.</summary>
    public void Declare(ParseInfo parseInfo, Scope rootScope, MachineContext context)
    {
        var provider = new MachineProvider(parseInfo, rootScope, context);
        _machines.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider);
        _bySyntax[context] = provider;
    }

    /// <summary>Once variables and methods are declared: the machine's name can't be one of theirs. (Types were checked
    /// when it was declared.)</summary>
    public void CheckName(ParseInfo parseInfo, Scope rootScope, MachineContext context)
    {
        if (!_bySyntax.TryGetValue(context, out var provider))
            return;
        // Another namespace's names don't conflict (Namespaces.cs).
        bool passedLayer = false;
        for (var scope = rootScope; scope is not null; scope = scope.Parent)
        {
            if (!(scope.NamespaceLayer && passedLayer) && (scope.HasVariableNamed(provider.Name) || scope.MethodsNamed(provider.Name).Length > 0))
            {
                parseInfo.Error($"The definition '{provider.Name}' already exists in the current scope", context.Identifier.Range);
                return;
            }
            passedLayer |= scope.NamespaceLayer;
            if (scope.CatchConflict)
                return;
        }
    }
}
