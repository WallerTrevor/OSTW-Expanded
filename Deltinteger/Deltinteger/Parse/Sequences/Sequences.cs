#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Functions.Builder;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse.Sequences;

/// <summary>
/// A sequence: actions that run over time once started, such as a burn that damages a player every half second.
/// <c>playervar sequence Burn(Number damage) { ... }</c> runs one at a time for each player; without playervar (or with
/// globalvar) one runs for the whole game. Code controls it with <c>Burn.Start(player, 5)</c>, <c>Burn.Stop(player)</c>
/// and <c>Burn.IsRunning(player)</c>, from any rule, for any player.
///
/// In the workshop a sequence is a subroutine, run by a rule of its own for each player (or once, for the game), which
/// waits for a request and then starts the subroutine with Start Rule (Restart Rule). Start and Stop only set the
/// sequence's state variable (and Start its parameters), so they work for any player from anywhere. Stopping restarts
/// the subroutine, which then ends at once: a running sequence can't be stopped any other way, and this way its waits
/// stay plain waits. See <see cref="SequenceWorkshop"/> for the state values.
/// </summary>
public class SequenceProvider : IApplyBlock, IGetContent, IDeclarationKey
{
    public string Name { get; }
    public SequenceContext Context { get; }
    public ScriptFile Script { get; }
    public LanguageServer.Location DefinedAt { get; }
    public ParsedMetaComment? MetaComment { get; }
    /// <summary>One for each player (playervar), or one for the whole game.</summary>
    public bool IsPlayer { get; }
    public ParameterProvider[] ParameterProviders { get; }
    public CodeParameter[] Parameters { get; }
    public IVariableInstance[] ParameterVars { get; }
    public CallInfo CallInfo { get; }
    public BlockAction? Block { get; private set; }
    public SequenceType Type { get; }
    /// <summary>Whether any code starts it. A sequence nothing starts never runs: stopping it does nothing, and it is
    /// never running.</summary>
    public bool IsStarted { get; set; }

    readonly ParseInfo _parseInfo;
    readonly Scope _scope;
    SequenceWorkshop? _workshop;

    public SequenceProvider(ParseInfo parseInfo, Scope rootScope, SequenceContext context)
    {
        _parseInfo = parseInfo;
        Context = context;
        Script = parseInfo.Script;
        Name = context.Identifier.GetText();
        var nameRange = context.Identifier.Range;
        DefinedAt = new(parseInfo.Script.Uri, nameRange);
        IsPlayer = context.PlayerVar is not null;

        // The parameters: kept in variables of the sequence's own (player variables for a playervar sequence), since
        // the sequence reads them long after the code that started it moved on.
        _scope = rootScope.Child(true);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);
        ParameterProviders = ParameterProvider.GetParameterProviders(parseInfo, _scope, context.Parameters, true, !IsPlayer, MetaComment, ExtensionMethods.InSequence);
        Parameters = new CodeParameter[ParameterProviders.Length];
        ParameterVars = new IVariableInstance[ParameterProviders.Length];
        for (int i = 0; i < Parameters.Length; i++)
        {
            var parameterInstance = ParameterProviders[i].GetInstance(InstanceAnonymousTypeLinker.Empty);
            Parameters[i] = parameterInstance.Parameter;
            ParameterVars[i] = parameterInstance.Variable;
        }

        CallInfo = new CallInfo(parseInfo.Script);

        // Burn.Start(...), Burn.Stop(...) and Burn.IsRunning(...): the sequence is a type with those static members.
        // The name can't be taken by anything: a type, a variable, an event, a method or a workshop function.
        Type = new SequenceType(this, parseInfo.TranslateInfo.Types);
        if (SemanticsHelper.Conflicts(rootScope, new(Name), parseInfo.TranslateInfo) == ScopeConflict.NoConflict)
            rootScope.AddType(new GenericCodeTypeInitializer(Type));
        else
            parseInfo.Error($"The definition '{Name}' already exists in the current scope", nameRange);

        // Editor support: colors, rename and go to definition. The hover waits for the parameters' types.
        parseInfo.Script.AddToken(context.SequenceToken.Range, SemanticTokenType.Keyword);
        parseInfo.Script.AddToken(nameRange, SemanticTokenType.Type, TokenModifier.Declaration);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(nameRange, true));

        parseInfo.TranslateInfo.StagedInitiation.On(this);
    }

    /// <summary>Analyzes the sequence's actions, once every method and type is known.</summary>
    public void GetContent()
    {
        var parseInfo = new ParseInfo(_parseInfo.Script, _parseInfo.TranslateInfo)
            .SetCallInfo(CallInfo)
            .SetReturnType(null)
            .SetReturnTracker(new ReturnTracker());
        if (Context.Block is not null)
            Block = new BlockAction(parseInfo, _scope, Context.Block);

        // It runs in a rule of its own, apart from the rule that started it: values only some events have (Attacker,
        // Healer...) can't be used, nor Event Player in a sequence for the whole game.
        CallInfo.CheckRestrictedCalls(IsPlayer ? RuleEvent.OngoingPlayer : RuleEvent.OngoingGlobal);

        _parseInfo.Script.AddHover(Context.Identifier.Range, GetLabel(_parseInfo.TranslateInfo, LabelInfo.Hover));
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo)
    {
        var builder = new MarkupBuilder().StartCodeLine()
            .Add((IsPlayer ? "playervar " : "") + "sequence " + Name + "(" + string.Join(", ", ParameterProviders.Select(parameter => parameter.GetLabel(deltinScript, labelInfo.AnonymousLabelInfo))) + ")")
            .EndCodeLine();

        if (labelInfo.IncludeDocumentation)
        {
            if (MetaComment is not null)
                builder.NewSection().Add(MetaComment.Description);
            builder.NewSection().Add(IsPlayer
                ? $"Runs one at a time for each player. {Name}.Start(player, …) starts it (over, if it is running), {Name}.Stop(player) stops it, {Name}.IsRunning(player) says whether it runs."
                : $"Runs one at a time for the whole game. {Name}.Start(…) starts it (over, if it is running), {Name}.Stop() stops it, {Name}.IsRunning() says whether it runs.");
        }
        return builder;
    }

    public CompletionItem GetCompletion() => new()
    {
        Label = Name,
        Kind = CompletionItemKind.Module,
        Detail = GetLabel(_parseInfo.TranslateInfo, LabelInfo.SignatureOverload).ToString(false),
        Documentation = MetaComment is null ? null : Extras.GetMarkupContent(MetaComment.Description)
    };

    SequenceWorkshop Workshop(ActionSet actionSet)
    {
        if (_workshop is null || _workshop.ToWorkshop != actionSet.ToWorkshop)
            _workshop = new SequenceWorkshop(this, actionSet);
        return _workshop;
    }

    /// <summary>Compiles Start, Stop or IsRunning. Values are the call's parameter values: the player first, for a
    /// playervar sequence.</summary>
    internal IWorkshopTree? Compile(ActionSet actionSet, SequenceMethodKind kind, IWorkshopTree[] values)
    {
        // Nothing starts it: it never runs, and needs no variables or rules.
        if (!IsStarted)
            return kind == SequenceMethodKind.IsRunning ? Element.False() : null;

        var workshop = Workshop(actionSet);
        var target = IsPlayer ? (Element)values[0] : null;
        switch (kind)
        {
            case SequenceMethodKind.Start:
                {
                    var subroutine = workshop.Subroutine();
                    var arguments = values.Skip(IsPlayer ? 1 : 0).ToArray();

                    // The player is worked out again by each action: a random one would differ between them, so keep it.
                    if (target is not null && arguments.Length > 0 && UsesRandom(target))
                    {
                        var stored = actionSet.VarCollection.Assign("_" + Name + "Target", actionSet.IsGlobal, true);
                        actionSet.AddAction(stored.SetVariable(target));
                        target = stored.Get();
                    }

                    ((SequenceParameterHandler)subroutine.ParameterHandler).SetFor(actionSet, arguments, target);
                    actionSet.AddAction(workshop.State.SetVariable(Element.Num(SequenceWorkshop.StartRequested), target));
                    return null;
                }

            case SequenceMethodKind.Stop:
                // The rule that runs the sequence does the stopping.
                workshop.Subroutine();
                actionSet.AddAction(workshop.State.SetVariable(Element.Num(SequenceWorkshop.StopRequested), target));
                return null;

            default:
                // Running, or about to be: the odd states.
                return Element.Compare(Element.Modulo(workshop.State.Get(target), Element.Num(2)), Operator.Equal, Element.Num(1));
        }
    }

    internal static bool UsesRandom(IWorkshopTree value) => value is Element element
        && ((element.Function?.Name?.StartsWith("Random") ?? false) || (element.ParameterValues?.Any(UsesRandom) ?? false));
}

/// <summary>
/// What a sequence becomes in the workshop: its state variable, its subroutine and the rule that starts and stops it.
/// Made the first time code that uses the sequence is compiled.
///
/// The state, one per player for a playervar sequence. Odd states are running, or about to be (IsRunning is
/// "state is odd"); 4 and 5 are requests the rule has not taken yet, and taking one takes 2 off:
/// <list type="bullet">
/// <item>0: not running.</item>
/// <item>1: running.</item>
/// <item>2: stopping (a stop was taken: the subroutine is restarted, and ends at once).</item>
/// <item>3: starting (a start was taken: the subroutine is (re)started).</item>
/// <item>4: Stop was called.</item>
/// <item>5: Start was called.</item>
/// </list>
/// The subroutine begins by turning 2 into 0 (and ending) and 3 into 1. When it finishes it sets 0, but only if the
/// state is still 1: a Start or Stop that came while it ran is left for the rule to take.
/// </summary>
class SequenceWorkshop
{
    public const double Idle = 0, Running = 1, StopRequested = 4, StartRequested = 5;

    public Workshop.ToWorkshop ToWorkshop { get; }
    public IndexReference State { get; }

    readonly SequenceProvider _provider;
    bool _ruleAdded;

    public SequenceWorkshop(SequenceProvider provider, ActionSet actionSet)
    {
        _provider = provider;
        ToWorkshop = actionSet.ToWorkshop;
        State = actionSet.VarCollection.Assign(provider.Name + "State", !provider.IsPlayer, false);
    }

    /// <summary>The sequence's subroutine, made (with the rule that runs it) the first time.</summary>
    public SubroutineCatalogItem Subroutine()
    {
        var item = ToWorkshop.SubroutineCatalog.GetSubroutine(_provider, () => new(new SubroutineBuilder(ToWorkshop.DeltinScript, new()
        {
            Controller = new SequenceController(_provider, this),
            ElementName = _provider.Name,
            RuleName = "Sequence: " + _provider.Name,
            ObjectStackName = _provider.Name + "Stack",
            VariableGlobalDefault = !_provider.IsPlayer
        })));

        // Once, even when the sequence starts itself (its actions are compiled while the subroutine is made).
        if (!_ruleAdded)
        {
            _ruleAdded = true;
            AddStartAndStopRule(item.Subroutine);
        }
        return item;
    }

    /// <summary>The rule that takes Start and Stop requests, for each player (or once, for the game): it waits for one,
    /// takes it, and restarts the subroutine. It never ends, so it needs no condition to notice a request.</summary>
    void AddStartAndStopRule(Subroutine subroutine) => RunnerRule.Add(
        ToWorkshop.DeltinScript,
        "Sequence: " + _provider.Name + " (start and stop)",
        _provider.IsPlayer,
        requested: Element.Compare(State.Get(), Operator.GreaterThanOrEqual, Element.Num(StopRequested)),
        notRequested: Element.Compare(State.Get(), Operator.LessThan, Element.Num(StopRequested)),
        take: State.ModifyVariable(Operation.Subtract, Element.Num(2)),
        subroutine);
}

/// <summary>
/// The rule that runs a subroutine of a sequence or a machine when asked, for each player (or once, for the game):
/// <c>Wait Until(requested, 9999); Loop If(not requested); take the request; Start Rule(subroutine, Restart Rule); Loop</c>.
/// Code anywhere asks by setting a variable, so it works for any player from any rule; Restart Rule is the only way to
/// stop a subroutine that is waiting. Taking the request (changing the variable) before Start Rule keeps the rule from
/// taking it again before the subroutine has run, however soon Start Rule runs it. The rule never ends, so it needs no
/// condition to notice a request, and it doesn't rely on conditions being edge-triggered.
/// </summary>
static class RunnerRule
{
    public static void Add(DeltinScript deltinScript, string name, bool isPlayer, Element requested, Element notRequested, Element[] take, Subroutine subroutine)
    {
        var rule = new TranslateRule(deltinScript, name, isPlayer ? RuleEvent.OngoingPlayer : RuleEvent.OngoingGlobal);
        var actions = rule.ActionSet;
        actions.AddAction(Element.Part("Wait Until", requested, Element.Num(9999)));
        // The wait gives up after 9999 seconds: then there is no request to take, so wait again.
        actions.AddAction(Element.Part("Loop If", notRequested));
        actions.AddAction(take);
        actions.AddAction(Element.StartRule(subroutine, true));
        actions.AddAction(Element.Part("Loop"));
        deltinScript.WorkshopRules.Add(deltinScript.GetRule(rule.GetRule()));
    }
}

/// <summary>Builds a sequence's subroutine: its actions, between taking the request and going back to not running.</summary>
class SequenceController : IWorkshopFunctionController
{
    public WorkshopFunctionControllerAttributes Attributes { get; } = new();

    readonly SequenceProvider _provider;
    readonly SequenceWorkshop _workshop;

    public SequenceController(SequenceProvider provider, SequenceWorkshop workshop)
    {
        _provider = provider;
        _workshop = workshop;
    }

    public ReturnHandler GetReturnHandler(ActionSet actionSet) => new(actionSet, null, false);

    public IParameterHandler CreateParameterHandler(ActionSet actionSet, WorkshopParameter[]? providedParameters) => new SequenceParameterHandler(actionSet, _provider.ParameterVars);

    public SubroutineCatalogItem? GetSubroutine() => null;

    public object StackIdentifier() => _provider;

    public void Build(ActionSet actionSet)
    {
        var state = _workshop.State;

        // A stop (2) ends here, as not running; a start (3) runs.
        actionSet.AddAction(state.SetVariable(Element.Modulo(state.Get(), Element.Num(2))));
        actionSet.AddAction(Element.AbortIf(Element.Compare(state.Get(), Operator.Equal, Element.Num(SequenceWorkshop.Idle))));

        // 'return' ends the sequence early.
        if (_provider.Block is not null)
        {
            var returnHandler = new ReturnHandler(actionSet, null, false);
            actionSet.New(returnHandler).CompileStatement(_provider.Block);
            returnHandler.ApplyReturnSkips();
        }

        // Finished: not running, unless a Start or Stop came meanwhile.
        actionSet.AddAction(state.SetVariable(Element.TernaryConditional(
            Element.Compare(state.Get(), Operator.Equal, Element.Num(SequenceWorkshop.Running)),
            Element.Num(SequenceWorkshop.Idle),
            state.Get())));
    }
}

/// <summary>A sequence's parameters: variables of its own, which Start sets for the player it starts it for.</summary>
class SequenceParameterHandler : IParameterHandler
{
    readonly IVariableInstance[] _variables;
    readonly IGettable[] _gettables;

    public SequenceParameterHandler(ActionSet actionSet, IVariableInstance[] variables)
    {
        _variables = variables;
        _gettables = variables.Select(variable => variable
            .GetAssigner(new(actionSet))
            .GetValue(new GettableAssignerValueInfo(actionSet) { SetInitialValue = SetInitialValue.DoNotSet }))
            .ToArray();
    }

    /// <summary>Sets the parameters for a player (or players), or the game's for a sequence without playervar.</summary>
    public void SetFor(ActionSet actionSet, IWorkshopTree[] values, Element? target)
    {
        for (int i = 0; i < _gettables.Length && i < values.Length; i++)
            _gettables[i].Set(actionSet, values[i], target, null);
    }

    public void Set(ActionSet actionSet, IWorkshopTree[] parameterValues) => SetFor(actionSet, parameterValues, null);
    public void Push(ActionSet actionSet, IWorkshopTree[] parameterValues) => throw new System.NotSupportedException("A sequence's parameters are not a stack");
    public void Pop(ActionSet actionSet) { }

    public void AddParametersToAssigner(VarIndexAssigner assigner)
    {
        for (int i = 0; i < _gettables.Length; i++)
            assigner.Add(_variables[i].Provider, _gettables[i]);
    }
}

/// <summary>A sequence as a type: its name, with the static members Start, Stop and IsRunning.</summary>
public class SequenceType : CodeType
{
    public SequenceProvider Provider { get; }
    readonly Scope _staticScope;

    public SequenceType(SequenceProvider provider, ITypeSupplier types) : base(provider.Name)
    {
        Provider = provider;
        TokenType = SemanticTokenType.Type;
        _staticScope = new Scope("sequence " + Name);
        _staticScope.AddNativeMethod(new SequenceMethod(provider, SequenceMethodKind.Start, types));
        _staticScope.AddNativeMethod(new SequenceMethod(provider, SequenceMethodKind.Stop, types));
        _staticScope.AddNativeMethod(new SequenceMethod(provider, SequenceMethodKind.IsRunning, types));
    }

    public override Scope ReturningScope() => _staticScope;

    public override CompletionItem GetCompletion() => Provider.GetCompletion();

    public override void Call(ParseInfo parseInfo, DocRange callRange)
    {
        parseInfo.Script.AddToken(callRange, SemanticTokenType.Type);
        parseInfo.Script.AddHover(callRange, Provider.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));
        parseInfo.Script.AddDefinitionLink(callRange, Provider.DefinedAt);
        parseInfo.Script.Elements.AddDeclarationCall(Provider, new DeclarationCall(callRange, false));
    }
}

enum SequenceMethodKind { Start, Stop, IsRunning }

/// <summary>Start, Stop or IsRunning of a sequence.</summary>
class SequenceMethod : IMethod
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

    readonly SequenceProvider _provider;
    readonly SequenceMethodKind _kind;

    public SequenceMethod(SequenceProvider provider, SequenceMethodKind kind, ITypeSupplier types)
    {
        _provider = provider;
        _kind = kind;
        Name = kind.ToString();

        // A playervar sequence's members first take the player: Start and Stop also take an array of players.
        var player = !provider.IsPlayer ? new CodeParameter[0] : new[] {
            new CodeParameter("player",
                new MarkupBuilder().Add(kind == SequenceMethodKind.IsRunning ? "The player to check." : "The player, or players, to " + (kind == SequenceMethodKind.Start ? "start it for." : "stop it for.")),
                kind == SequenceMethodKind.IsRunning ? types.Player() : types.Players())
        };
        Parameters = kind == SequenceMethodKind.Start ? player.Concat(provider.Parameters).ToArray() : player;
        CodeType = kind == SequenceMethodKind.IsRunning ? types.Boolean() : null;

        string forWhom = provider.IsPlayer ? " for the player" : "";
        Documentation = new MarkupBuilder().Add(kind switch
        {
            SequenceMethodKind.Start => $"Starts {provider.Name}{forWhom}, with these values. If it is already running, it starts over.",
            SequenceMethodKind.Stop => $"Stops {provider.Name}{forWhom}, if it is running.",
            _ => $"True while {provider.Name} runs{forWhom}: from Start until it finishes or is stopped."
        });

        // Start and Stop are actions: not for conditions.
        if (kind != SequenceMethodKind.IsRunning)
        {
            Attributes.CallInfo = new CallInfo(new RecursiveCallHandler(provider, recursionAllowed: true, typeName: "sequence"), provider.Script);
            Attributes.CallInfo.AddRestrictedCall(new RestrictedCall(RestrictedCallType.Action, provider.DefinedAt, "Starting or stopping a sequence is an action"));
            Attributes.GetRestrictedCallTypes = Attributes.CallInfo;
        }
    }

    public IWorkshopTree? Parse(ActionSet actionSet, MethodCall methodCall) => _provider.Compile(actionSet, _kind, methodCall.ParameterValues);

    public object? Call(ParseInfo parseInfo, DocRange callRange)
    {
        // A start only a test makes doesn't count (Tests.cs).
        if (_kind == SequenceMethodKind.Start && parseInfo.TranslateInfo.CountsUses)
            _provider.IsStarted = true;
        return null;
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => IMethod.DefaultLabel(deltinScript, labelInfo, this);
    public CompletionItem GetCompletion(DeltinScript deltinScript) => IMethod.GetFunctionCompletion(deltinScript, this);
}

/// <summary>The sequences of a script, by name.</summary>
public class SequencesComponent : IComponent
{
    readonly Dictionary<string, SequenceProvider> _sequences = new();

    public IEnumerable<SequenceProvider> Sequences => _sequences.Values;

    public void Init(DeltinScript deltinScript) { }

    public SequenceProvider? Get(string name) => _sequences.GetValueOrDefault(name);

    /// <summary>Declares a sequence (at the top of a file).</summary>
    public void Declare(ParseInfo parseInfo, Scope rootScope, SequenceContext context)
    {
        var provider = new SequenceProvider(parseInfo, rootScope, context);
        _sequences.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider);
    }
}
