#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse.WorkSpread;

// Work spread over ticks: loops and work queues that wait now and then, so a lot of work doesn't all happen in one
// server tick (0.016 seconds) and push the server load up.
//
//   foreach (Player player in AllPlayers()) 4 per tick { ... }
//
// does 4 players, waits a tick, does 4 more, and so on; "1 every 0.5" waits half a second instead. A count worked out as
// the game runs (CountOf(AllPlayers()) / 3) is rounded up and made at least 1. The wait goes at the top of each pass
// but the first, as If(passes > 0 && passes % 4 == 0) Wait(0.016, Ignore Condition) End: the first 4 run at once,
// nothing waits after the last, and continue doesn't skip it. A foreach counts its passes with its own index, and so
// does a "for (i = 0; n; 1)" loop with its variable; other for loops and while loops get a variable that counts them.
//
//   workqueue Reward(Player player, Vector at) 2 per tick { ... }
//
// is work any rule can add, Reward.Add(EventPlayer(), spot), done 2 at a time, a tick apart, first added first, by a
// rule of its own. Reward.Count is how much waits; Reward.Clear() drops it. Each value waits in an array of its own
// (RewardPlayer, RewardAt), added at the end with Set Global Variable At Index (an array value, or null, takes one
// place, as Append To Array wouldn't promise), and the rule takes the first of each:
//
//   rule("Work queue: Reward") Ongoing Global, Count Of(Global.RewardPlayer) > 0
//       For Global Variable(RewardBatch, 0, 2, 1)          (none for 1 at a time)
//           Abort If Condition Is False                      (nothing left)
//           player = First Of(RewardPlayer); Remove From Array By Index(RewardPlayer, 0); the same for at
//           the actions
//       End
//       Wait(0.016, Ignore Condition)
//       Loop If Condition Is True
//
// The rule ends only when nothing waits, so adding work starts it again. A queue without values counts what waits.

/// <summary>A loop's or a work queue's pace, analyzed: how many go between waits, and how long each wait is.</summary>
public class Pace
{
    /// <summary>How many go between waits.</summary>
    public IExpression Count { get; }
    /// <summary>The seconds each wait lasts, or null for a tick.</summary>
    public IExpression? Seconds { get; }

    Pace(IExpression count, IExpression? seconds)
    {
        Count = count;
        Seconds = seconds;
    }

    /// <summary>The pace written after a loop's head or a work queue's values, or null when there is none.</summary>
    public static Pace? Get(ParseInfo parseInfo, Scope scope, LoopPace? syntax)
    {
        if (syntax is null) return null;
        foreach (var word in new[] { syntax.PerToken, syntax.TickToken, syntax.EveryToken })
            if (word is not null)
                parseInfo.Script.AddToken(word.Range, SemanticTokenType.Keyword);

        var number = parseInfo.TranslateInfo.Types.Number();
        var valueInfo = parseInfo.SetIsUsedAsValue(true).SetExpectType(number);
        var count = valueInfo.GetExpression(scope, syntax.Count);
        if (SemanticsHelper.ExpectValueType(parseInfo, count, number, syntax.Count.Range) && count is NumberAction written && (written.Value < 1 || written.Value != Math.Floor(written.Value)))
            parseInfo.Error("How many go between waits: a whole number, 1 or more", syntax.Count.Range);

        IExpression? seconds = null;
        if (syntax.Seconds is not null)
        {
            seconds = valueInfo.GetExpression(scope, syntax.Seconds);
            if (SemanticsHelper.ExpectValueType(parseInfo, seconds, number, syntax.Seconds.Range) && seconds is NumberAction time && time.Value <= 0)
                parseInfo.Error("Each wait lasts the seconds given, more than 0: 0.016 is a tick, as 'per tick' waits", syntax.Seconds.Range);
        }
        return new Pace(count, seconds);
    }

    /// <summary>The count when it is written as a number, else null.</summary>
    public double? WrittenCount => Count is NumberAction number ? number.Value : null;

    /// <summary>How many go in a batch, in the workshop. A count worked out as the game runs may be a fraction, or less
    /// than 1: it is rounded up and made at least 1, so a loop still waits after whole batches (passes % 2.5 is
    /// rarely 0) and a work queue's batch takes something (a batch of 0 would take nothing, forever).</summary>
    public IWorkshopTree CountValue(ActionSet actionSet)
    {
        var count = Count.Parse(actionSet);
        return WrittenCount is not null ? count : Element.Max(Element.RoundToInt(count, Rounding.Up), Element.Num(1));
    }

    /// <summary>The wait between batches: a tick, Wait(0.016, Ignore Condition), or the seconds given.</summary>
    public Element Wait(ActionSet actionSet) => Seconds is null
        ? Element.Wait()
        : Element.Part("Wait", Seconds.Parse(actionSet), ElementRoot.Instance.GetEnumValueFromWorkshop("WaitBehavior", "Ignore Condition"));

    /// <summary>At the top of a loop's pass: waits when <paramref name="passes"/>, the passes made before this one, is a
    /// whole number of batches, but not before the first. One at a time needs no remainder: every pass but the first.</summary>
    public void WaitBefore(ActionSet actionSet, IWorkshopTree passes)
    {
        Element started = Element.Compare(passes, Operator.GreaterThan, Element.Num(0));
        Element condition = WrittenCount == 1 ? started
            : Element.And(started, Element.Compare(Element.Modulo(passes, CountValue(actionSet)), Operator.Equal, Element.Num(0)));
        actionSet.AddAction(Element.If(condition));
        actionSet.AddAction(Wait(actionSet));
        actionSet.AddAction(Element.End());
    }
}

/// <summary>
/// The passes a while loop or a for loop has made, for its pace, when nothing else counts them: a variable of the
/// loop's own, set to 0 before it and counted at the top of each pass. In a recursive method each call has its own.
/// </summary>
public class PaceCounter
{
    readonly IndexReference _counter;
    readonly RecursiveIndexReference? _stack;
    readonly ActionSet _actionSet;

    /// <summary>Makes the variable and sets it to 0: before the loop starts.</summary>
    public PaceCounter(ActionSet actionSet)
    {
        _actionSet = actionSet;
        var counter = actionSet.VarCollection.Assign("loopPasses", actionSet.IsGlobal, false);
        if (actionSet.IsRecursive)
        {
            // A call of its own inside the loop has a counter of its own: the last of the variable's values.
            _stack = new RecursiveIndexReference(counter);
            actionSet.InitialSet().AddAction(_stack.Reset());
            actionSet.AddAction(_stack.Push(Element.Num(0)));
            actionSet.ReturnHandler.AdditionalPopOnReturn.Add(_stack);
            _counter = _stack;
        }
        else
        {
            actionSet.AddAction(counter.SetVariable(Element.Num(0)));
            _counter = counter;
        }
    }

    /// <summary>At the top of a pass: waits when a batch is done, and counts the pass.</summary>
    public void Pass(ActionSet actionSet, Pace pace)
    {
        pace.WaitBefore(actionSet, _counter.GetVariable());
        actionSet.AddAction(_counter.ModifyVariable(Operation.Add, Element.Num(1)));
    }

    /// <summary>After the loop: a recursive method's call lets its counter go.</summary>
    public void Finish()
    {
        if (_stack is null) return;
        _actionSet.AddAction(_stack.Pop());
        _actionSet.ReturnHandler.AdditionalPopOnReturn.Remove(_stack);
    }
}

/// <summary>
/// A work queue: <c>workqueue Reward(Player player, Vector at) 2 per tick { ... }</c>, work any rule can add and a rule
/// of its own does a few at a time (see the top of this file). Code uses it with <c>Reward.Add(player, spot)</c>,
/// <c>Reward.Count</c> and <c>Reward.Clear()</c>.
/// </summary>
public class WorkQueueProvider : IApplyBlock, IGetContent, IDeclarationKey
{
    public string Name { get; }
    public WorkQueueContext Context { get; }
    public ScriptFile Script { get; }
    public LanguageServer.Location DefinedAt { get; }
    public ParsedMetaComment? MetaComment { get; }
    public ParameterProvider[] ParameterProviders { get; }
    public CodeParameter[] Parameters { get; }
    public IVariableInstance[] ParameterVars { get; }
    public CallInfo CallInfo { get; }
    public BlockAction? Block { get; private set; }
    /// <summary>How fast it goes: null for 1 per tick.</summary>
    public Pace? Pace { get; private set; }
    public WorkQueueType Type { get; }
    /// <summary>Whether any code adds work. Work nothing adds never comes: the queue needs no variables or rule, its
    /// Count is 0 and Clear does nothing.</summary>
    public bool IsAdded { get; set; }

    readonly ParseInfo _parseInfo;
    readonly Scope _scope;
    WorkQueueWorkshop? _workshop;

    public WorkQueueProvider(ParseInfo parseInfo, Scope rootScope, WorkQueueContext context)
    {
        _parseInfo = parseInfo;
        Context = context;
        Script = parseInfo.Script;
        Name = context.Identifier.GetText();
        var nameRange = context.Identifier.Range;
        DefinedAt = new(parseInfo.Script.Uri, nameRange);

        // One rule takes the work for the whole game.
        if (context.PlayerVar is not null)
            parseInfo.Error("A work queue is the game's: one rule takes its work. Give the player as a value instead, as in workqueue " + Name + "(Player player)", context.PlayerVar.Range);

        // The values: global variables of the queue's own, which the rule sets from the work it takes.
        _scope = rootScope.Child(true);
        MetaComment = ParsedMetaComment.FromMetaComment(context.MetaComment);
        ParameterProviders = ParameterProvider.GetParameterProviders(parseInfo, _scope, context.Parameters, true, true, MetaComment, ExtensionMethods.InWorkQueue);
        Parameters = new CodeParameter[ParameterProviders.Length];
        ParameterVars = new IVariableInstance[ParameterProviders.Length];
        for (int i = 0; i < Parameters.Length; i++)
        {
            var parameterInstance = ParameterProviders[i].GetInstance(InstanceAnonymousTypeLinker.Empty);
            Parameters[i] = parameterInstance.Parameter;
            ParameterVars[i] = parameterInstance.Variable;
        }

        CallInfo = new CallInfo(parseInfo.Script);

        // Reward.Add(...), Reward.Count and Reward.Clear(): the queue is a type with those static members. The name
        // can't be taken by anything: a type, a variable, an event, a method or a workshop function.
        Type = new WorkQueueType(this, parseInfo.TranslateInfo.Types);
        if (SemanticsHelper.Conflicts(rootScope, new(Name), parseInfo.TranslateInfo) == ScopeConflict.NoConflict)
            rootScope.AddType(new GenericCodeTypeInitializer(Type));
        else
            parseInfo.Error($"The definition '{Name}' already exists in the current scope", nameRange);

        // Editor support: colors, rename and go to definition. The hover waits for the values' types.
        parseInfo.Script.AddToken(context.WorkQueueToken.Range, SemanticTokenType.Keyword);
        parseInfo.Script.AddToken(nameRange, SemanticTokenType.Type, TokenModifier.Declaration);
        parseInfo.Script.Elements.AddDeclarationCall(this, new DeclarationCall(nameRange, true));

        parseInfo.TranslateInfo.StagedInitiation.On(this);
    }

    /// <summary>Analyzes the pace and the actions, once every method and type is known.</summary>
    public void GetContent()
    {
        // A value waits in an array of its own, one place for each piece of work: a struct's parts would need one each.
        for (int i = 0; i < ParameterProviders.Length; i++)
            if (ParameterProviders[i].Type?.Attributes.IsStruct == true)
                _parseInfo.Error($"A work queue's value can't be a struct: each value waits in an array, one place for each piece of work. Give {ParameterProviders[i].Name}'s parts as values of their own",
                    Context.Parameters[i].Identifier?.Range ?? Context.Identifier.Range);

        var parseInfo = new ParseInfo(_parseInfo.Script, _parseInfo.TranslateInfo)
            .SetCallInfo(CallInfo)
            .SetReturnType(null)
            .SetReturnTracker(new ReturnTracker());
        Pace = Pace.Get(parseInfo, _scope, Context.Pace);
        if (Context.Block is not null)
            Block = new BlockAction(parseInfo, _scope, Context.Block);

        // It runs in a rule of its own for the game, apart from the rules that add work: values only some events have
        // (Event Player, Attacker...) can't be used.
        CallInfo.CheckRestrictedCalls(RuleEvent.OngoingGlobal);

        _parseInfo.Script.AddHover(Context.Identifier.Range, GetLabel(_parseInfo.TranslateInfo, LabelInfo.Hover));
    }

    /// <summary>"2 per tick", "1 every 0.5": the pace as written, for the hover.</summary>
    string PaceText()
    {
        if (Context.Pace is not { } pace) return "1 per tick";
        string Text(IParseExpression? expression) => expression is NumberExpression number ? number.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "…";
        return Text(pace.Count) + (pace.EveryToken is null ? " per tick" : " every " + Text(pace.Seconds));
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo)
    {
        var builder = new MarkupBuilder().StartCodeLine()
            .Add("workqueue " + Name + "(" + string.Join(", ", ParameterProviders.Select(parameter => parameter.GetLabel(deltinScript, labelInfo.AnonymousLabelInfo))) + ") " + PaceText())
            .EndCodeLine();

        if (labelInfo.IncludeDocumentation)
        {
            if (MetaComment is not null)
                builder.NewSection().Add(MetaComment.Description);
            builder.NewSection().Add($"Work any rule can add with {Name}.Add(…), done {PaceText()}, first added first, by a rule of its own. {Name}.Count is how much waits; {Name}.Clear() drops it.");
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

    WorkQueueWorkshop WorkshopFor(Workshop.ToWorkshop toWorkshop)
    {
        if (_workshop is null || _workshop.ToWorkshop != toWorkshop)
            _workshop = new WorkQueueWorkshop(this, toWorkshop);
        return _workshop;
    }

    /// <summary>Compiles Add or Clear. Values are Add's values.</summary>
    internal void Compile(ActionSet actionSet, WorkQueueMethodKind kind, IWorkshopTree[] values)
    {
        // Nothing adds work: there is none to clear.
        if (!IsAdded) return;
        var workshop = WorkshopFor(actionSet.ToWorkshop);
        if (kind == WorkQueueMethodKind.Add) workshop.Add(actionSet, values);
        else workshop.Clear(actionSet);
    }

    /// <summary>How much work waits.</summary>
    internal IWorkshopTree CountValue(ActionSet actionSet) => IsAdded ? WorkshopFor(actionSet.ToWorkshop).Count() : Element.Num(0);

    /// <summary>The rule that does the work, after the other rules (Translate.cs). None when nothing adds work.</summary>
    public void ToWorkshop(Workshop.ToWorkshop toWorkshop)
    {
        if (!IsAdded) return;
        WorkshopFor(toWorkshop).AddRule();
    }
}

/// <summary>
/// What a work queue becomes in the workshop: an array for each value, of the work waiting (a count when it has no
/// values), and the rule that does the work. Made the first time code that uses the queue is compiled.
/// </summary>
class WorkQueueWorkshop
{
    public Workshop.ToWorkshop ToWorkshop { get; }

    readonly WorkQueueProvider _provider;
    /// <summary>An array of what waits for each value, or one count when there are no values.</summary>
    readonly IndexReference[] _waiting;
    readonly bool _counted;

    public WorkQueueWorkshop(WorkQueueProvider provider, Workshop.ToWorkshop toWorkshop)
    {
        _provider = provider;
        ToWorkshop = toWorkshop;
        var variables = toWorkshop.DeltinScript.VarCollection;
        _counted = provider.ParameterProviders.Length == 0;
        _waiting = _counted
            ? [variables.Assign(provider.Name + "Waiting", true, false)]
            : provider.ParameterProviders.Select(parameter => variables.Assign(provider.Name + Capitalized(parameter.Name), true, false)).ToArray();
    }

    static string Capitalized(string name) => name.Length == 0 ? name : char.ToUpperInvariant(name[0]) + name[1..];

    /// <summary>Adds work: each value at the end of its array (or one more counted).</summary>
    public void Add(ActionSet actionSet, IWorkshopTree[] values)
    {
        if (_counted)
        {
            actionSet.AddAction(_waiting[0].ModifyVariable(Operation.Add, Element.Num(1)));
            return;
        }
        for (int i = 0; i < _waiting.Length && i < values.Length; i++)
            actionSet.AddAction(_waiting[i].SetVariable((Element)values[i], null, Element.CountOf(_waiting[i].Get())));
    }

    /// <summary>Drops the work that waits.</summary>
    public void Clear(ActionSet actionSet)
    {
        foreach (var waiting in _waiting)
            actionSet.AddAction(waiting.SetVariable(_counted ? Element.Num(0) : Element.EmptyArray()));
    }

    /// <summary>How much work waits.</summary>
    public Element Count() => _counted ? _waiting[0].Get() : Element.CountOf(_waiting[0].Get());

    /// <summary>The rule that does the work: while some waits, takes up to the pace's count of it, one after another,
    /// then waits (see the top of WorkSpread.cs).</summary>
    public void AddRule()
    {
        var deltinScript = ToWorkshop.DeltinScript;
        var rule = new TranslateRule(deltinScript, "Work queue: " + _provider.Name, RuleEvent.OngoingGlobal);
        rule.Conditions.Add(new Condition(Count(), Operator.GreaterThan, Element.Num(0)));
        var actionSet = rule.ActionSet.ContainVariableAssigner();

        // One at a time (the default) needs no loop: the rule's own loop takes the next.
        var pace = _provider.Pace;
        bool batches = pace is not null && pace.WrittenCount != 1;
        if (batches)
        {
            var batch = deltinScript.VarCollection.Assign(_provider.Name + "Batch", true, false);
            new ForBuilder(actionSet, batch, (Element)pace!.CountValue(actionSet)).Init();
            // Nothing left: the rule ends, and work added later starts it again.
            actionSet.AddAction(Element.Part("Abort If Condition Is False"));
        }

        // Take the first of what waits: its values go in the queue's value variables.
        if (_counted)
            actionSet.AddAction(_waiting[0].ModifyVariable(Operation.Subtract, Element.Num(1)));
        else
            for (int i = 0; i < _waiting.Length; i++)
            {
                var value = _provider.ParameterVars[i]
                    .GetAssigner(new(actionSet))
                    .GetValue(new GettableAssignerValueInfo(actionSet) { SetInitialValue = SetInitialValue.DoNotSet });
                actionSet.IndexAssigner.Add(_provider.ParameterVars[i].Provider, value);
                value.Set(actionSet, Element.FirstOf(_waiting[i].Get()));
                actionSet.AddAction(_waiting[i].ModifyVariable(Operation.RemoveFromArrayByIndex, Element.Num(0)));
            }

        // The actions: return goes on to the next piece of work.
        if (_provider.Block is not null)
        {
            var returnHandler = new ReturnHandler(actionSet, null, false);
            actionSet.New(returnHandler).CompileStatement(_provider.Block);
            returnHandler.ApplyReturnSkips();
        }

        if (batches) actionSet.AddAction(Element.End());
        actionSet.AddAction(pace?.Wait(actionSet) ?? Element.Wait());
        actionSet.AddAction(Element.LoopIfConditionIsTrue());
        deltinScript.WorkshopRules.Add(deltinScript.GetRule(rule.GetRule()));
    }
}

/// <summary>A work queue as a type: its name, with the static members Add, Clear and Count.</summary>
public class WorkQueueType : CodeType
{
    public WorkQueueProvider Provider { get; }
    readonly Scope _staticScope;

    public WorkQueueType(WorkQueueProvider provider, ITypeSupplier types) : base(provider.Name)
    {
        Provider = provider;
        TokenType = SemanticTokenType.Type;
        _staticScope = new Scope("workqueue " + Name);
        _staticScope.AddNativeMethod(new WorkQueueMethod(provider, WorkQueueMethodKind.Add));
        _staticScope.AddNativeMethod(new WorkQueueMethod(provider, WorkQueueMethodKind.Clear));
        _staticScope.AddNativeVariable(new WorkQueueCount(provider, types));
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

enum WorkQueueMethodKind { Add, Clear }

/// <summary>Add or Clear of a work queue.</summary>
class WorkQueueMethod : IMethod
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

    readonly WorkQueueProvider _provider;
    readonly WorkQueueMethodKind _kind;

    public WorkQueueMethod(WorkQueueProvider provider, WorkQueueMethodKind kind)
    {
        _provider = provider;
        _kind = kind;
        Name = kind.ToString();
        Parameters = kind == WorkQueueMethodKind.Add ? provider.Parameters : [];
        Documentation = new MarkupBuilder().Add(kind == WorkQueueMethodKind.Add
            ? $"Adds work to {provider.Name}, with these values: its rule does it after the work added before."
            : $"Drops the work waiting in {provider.Name}. Work being done goes on.");

        // Actions: not for conditions.
        Attributes.CallInfo = new CallInfo(new RecursiveCallHandler(provider, recursionAllowed: true, typeName: "work queue"), provider.Script);
        Attributes.CallInfo.AddRestrictedCall(new RestrictedCall(RestrictedCallType.Action, provider.DefinedAt, kind == WorkQueueMethodKind.Add ? "Adding work is an action" : "Clearing a work queue is an action"));
        Attributes.GetRestrictedCallTypes = Attributes.CallInfo;
    }

    public IWorkshopTree? Parse(ActionSet actionSet, MethodCall methodCall)
    {
        _provider.Compile(actionSet, _kind, methodCall.ParameterValues);
        return null;
    }

    public object? Call(ParseInfo parseInfo, DocRange callRange)
    {
        // Work only a test adds doesn't count (Tests.cs).
        if (_kind == WorkQueueMethodKind.Add && parseInfo.TranslateInfo.CountsUses)
            _provider.IsAdded = true;
        return null;
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) => IMethod.DefaultLabel(deltinScript, labelInfo, this);
    public CompletionItem GetCompletion(DeltinScript deltinScript) => IMethod.GetFunctionCompletion(deltinScript, this);
}

/// <summary>A work queue's Count: how much work waits, a value that can't be set.</summary>
class WorkQueueCount : IVariable, IVariableInstance
{
    public string Name => "Count";
    public LanguageServer.Location DefinedAt => _provider.DefinedAt;
    public MarkupBuilder Documentation { get; }
    public VariableType VariableType => VariableType.ElementReference;
    public IVariable Provider => this;
    public IVariableInstanceAttributes Attributes { get; }
    public ICodeTypeSolver CodeType { get; }
    public bool WholeContext => true;
    public AccessLevel AccessLevel => AccessLevel.Public;

    readonly WorkQueueProvider _provider;

    public WorkQueueCount(WorkQueueProvider provider, ITypeSupplier types)
    {
        _provider = provider;
        CodeType = types.Number();
        Documentation = new MarkupBuilder().Add($"How much work waits in {provider.Name}: added, and not yet taken by its rule.");
        // Not the default assigner: it compiles through ToWorkshop, to the count.
        Attributes = new VariableInstanceAttributes() { UseDefaultVariableAssigner = false, CanBeSet = false, CanBeIndexed = false, ContainingType = provider.Type };
    }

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
        DefaultValue = IVariableDefault.FromWorkshopValue(Element.Num(0))
    });

    IWorkshopTree IVariableInstance.ToWorkshop(ActionSet actionSet) => _provider.CountValue(actionSet);

    MarkupBuilder IVariableInstance.GetLabel(DeltinScript deltinScript, LabelInfo labelInfo, MarkupBuilder documentation) =>
        new MarkupBuilder().StartCodeLine().Add("Number " + _provider.Name + ".Count").EndCodeLine().NewSection().Add(Documentation);

    CompletionItem IScopeable.GetCompletion(DeltinScript deltinScript) => new()
    {
        Label = Name,
        Kind = CompletionItemKind.Property,
        Detail = "Number " + _provider.Name + ".Count",
        Documentation = Extras.GetMarkupContent(Documentation.ToString())
    };
}

/// <summary>The work queues of a script, by name.</summary>
public class WorkQueuesComponent : IComponent
{
    readonly Dictionary<string, WorkQueueProvider> _queues = new();

    public IEnumerable<WorkQueueProvider> Queues => _queues.Values;

    public void Init(DeltinScript deltinScript) { }

    public WorkQueueProvider? Get(string name) => _queues.GetValueOrDefault(name);

    /// <summary>Declares a work queue (at the top of a file).</summary>
    public void Declare(ParseInfo parseInfo, Scope rootScope, WorkQueueContext context)
    {
        var provider = new WorkQueueProvider(parseInfo, rootScope, context);
        _queues.TryAdd(NamespacesComponent.QualifiedName(rootScope, provider.Name), provider);
    }

    /// <summary>The rules that do the work, in the order the queues are declared.</summary>
    public void ToWorkshop(Workshop.ToWorkshop toWorkshop)
    {
        foreach (var queue in _queues.Values)
            queue.ToWorkshop(toWorkshop);
    }
}
