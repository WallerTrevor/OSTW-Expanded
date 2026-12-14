#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Model;

namespace Deltin.Deltinteger.Emulator;

/// <summary>When a subroutine started with Start Rule runs its first actions. The workshop only says it runs
/// "simultaneously" with the rule that started it, so tests of code that relies on the order can try each.</summary>
public enum StartRuleTiming
{
    /// <summary>At once: it runs until it waits or ends, then the rule that started it goes on.</summary>
    AtOnce,
    /// <summary>Later in the same tick, once the rule that started it waits or ends.</summary>
    AfterCaller,
    /// <summary>On the next tick.</summary>
    NextTick
}

/// <summary>Choices for workshop behavior the emulator can't be sure of.</summary>
public record EmulateOptions
{
    public StartRuleTiming StartRuleTiming { get; init; } = StartRuleTiming.AfterCaller;
    /// <summary>Whether Wait Until goes on in the same tick when its condition is already true. If not, it waits at
    /// least a tick, like Wait.</summary>
    public bool WaitUntilChecksAtOnce { get; init; } = true;

    /// <summary>Every combination of the choices.</summary>
    public static IEnumerable<EmulateOptions> All() =>
        from timing in Enum.GetValues<StartRuleTiming>()
        from checksAtOnce in new[] { true, false }
        select new EmulateOptions { StartRuleTiming = timing, WaitUntilChecksAtOnce = checksAtOnce };
}

/// <summary>
/// Runs compiled rules, tick by tick. An Ongoing - Global rule runs once for the game and an Ongoing - Each Player rule
/// once for each player; each starts when its conditions become true. A subroutine runs inside the rule that calls it
/// (Call Subroutine), or on its own once Start Rule starts it: one for each player, or for the game. Rules for other
/// events never run.
/// </summary>
public class EmulateScript
{
    /// <summary>The length of a tick: the shortest wait.</summary>
    public const double TickSeconds = Constants.MINIMUM_WAIT;
    /// <summary>More actions than this in a tick means a loop that never waits.</summary>
    const int MaxActionsPerTick = 1_000_000;
    /// <summary>The most subroutines that can start (at once) inside one another.</summary>
    const int MaxStartDepth = 200;

    readonly EmulateState state;
    readonly List<(Rule Rule, List<RuleInstance> Instances)> rules;
    readonly Queue<RuleInstance> startedLater = new();
    int actionsThisTick;
    int startDepth;

    public EmulateOptions Options { get; }
    /// <summary>The ticks run so far. During a tick, the number of the tick that runs (from 0).</summary>
    public int Ticks { get; private set; }
    /// <summary>The time the ticks so far took.</summary>
    public double Seconds => Ticks * TickSeconds;
    /// <summary>For random values: the same every run.</summary>
    public Random Random { get; } = new(1);

    public EmulateScript(IList<Rule> rules, IEmulateLogger logger, EmulateOptions? options = null)
    {
        Options = options ?? new();
        state = new(logger, rules, this);
        this.rules = rules.Select(rule => (rule, new List<RuleInstance>())).ToList();
        foreach (var (rule, instances) in this.rules)
            if (rule.RuleEvent == RuleEvent.OngoingGlobal)
                instances.Add(new(this, rule, state));
    }

    public void AddHostPlayer() => AddPlayer("host", true);

    /// <summary>Adds a player. Each Ongoing - Each Player rule runs for them from the next tick.</summary>
    public PlayerInformation AddPlayer(string name, bool isHost = false)
    {
        var player = state.PlayerList.AddPlayer(name, isHost);
        foreach (var (rule, instances) in rules)
            if (rule.RuleEvent == RuleEvent.OngoingPlayer)
                instances.Add(new(this, rule, state.ForEventPlayer(player.Value)));
        return player;
    }

    /// <summary>Runs one tick: each rule, in order, for each player it runs for.</summary>
    public RuleTickResult TickOne()
    {
        actionsThisTick = 0;
        try
        {
            foreach (var (_, instances) in rules)
                // Start Rule can add instances meanwhile.
                for (int i = 0; i < instances.Count; i++)
                {
                    var result = instances[i].Tick();
                    if (result == RuleTickResult.Ok)
                        result = RunStartedLater();
                    if (result != RuleTickResult.Ok)
                        return result;
                }
            return RuleTickResult.Ok;
        }
        finally
        {
            Ticks++;
        }
    }

    /// <summary>Runs ticks, stopping early if one goes wrong.</summary>
    public RuleTickResult Tick(int count)
    {
        for (int i = 0; i < count; i++)
        {
            var result = TickOne();
            if (result != RuleTickResult.Ok)
                return result;
        }
        return RuleTickResult.Ok;
    }

    /// <summary>Runs the ticks that make up some time.</summary>
    public RuleTickResult RunFor(double seconds) => Tick(TicksIn(seconds));

    /// <summary>The ticks a wait of some seconds lasts: at least one.</summary>
    public static int TicksIn(double seconds) => Math.Max(1, (int)Math.Ceiling(seconds / TickSeconds - 1e-9));

    public EmulateValue GetGlobalVariableValue(string name) => state.GetGlobalVariable(name).Value;

    /// <summary>The effects, texts and other entities the rules made and did not destroy.</summary>
    public EmulateEntities Entities => state.Entities;

    public void SetGlobalVariableValue(string name, EmulateValue value) => state.GetGlobalVariable(name).Value = value;

    public EmulateValue? GetPlayerVariableValue(string playerName, string variableName)
        => state.PlayerList.GetPlayerInformationFromName(playerName)
            ?.Variables.GetVariable(variableName).Value;

    /// <summary>Whether a subroutine started with Start Rule is running, for a player (or, with null, for the game).</summary>
    public bool IsSubroutineRunning(string subroutineName, string? playerName = null)
    {
        var player = playerName is null ? null : state.PlayerList.GetPlayerInformationFromName(playerName)?.Value;
        return rules.Where(rule => rule.Rule.Subroutine == subroutineName)
            .SelectMany(rule => rule.Instances)
            .Any(instance => instance.IsExecuting && Equals(instance.EventPlayer, player));
    }

    /// <summary>Counts an action: false once a tick runs too many.</summary>
    internal bool CountAction() => ++actionsThisTick <= MaxActionsPerTick;

    internal Rule Subroutine(string name) => state.RuleFromSubroutineName(name).Unwrap($"Failed to find rule with subroutine named '{name}'");

    /// <summary>Start Rule: starts a subroutine for the Event Player of the rule that starts it. If it is already
    /// running for them, it starts over, or (without restart) nothing happens.</summary>
    internal RuleTickResult StartRule(string subroutineName, EmulateValue? eventPlayer, bool restart)
    {
        var (rule, instances) = rules.FirstOrDefault(rule => rule.Rule.RuleEvent == RuleEvent.Subroutine && rule.Rule.Subroutine == subroutineName);
        if (rule is null)
            throw new Exception($"Failed to find rule with subroutine named '{subroutineName}'");
        if (rule.Disabled)
            return RuleTickResult.Ok;

        var instance = instances.FirstOrDefault(instance => Equals(instance.EventPlayer, eventPlayer));
        if (instance is null)
            instances.Add(instance = new(this, rule, state.ForEventPlayer(eventPlayer)));
        else if (instance.IsExecuting && !restart)
            return RuleTickResult.Ok;

        instance.Begin();
        switch (Options.StartRuleTiming)
        {
            case StartRuleTiming.AtOnce:
                if (startDepth >= MaxStartDepth)
                    return RuleTickResult.TooManyActions;
                startDepth++;
                try
                {
                    return instance.Run();
                }
                finally
                {
                    startDepth--;
                }

            case StartRuleTiming.AfterCaller:
                startedLater.Enqueue(instance);
                return RuleTickResult.Ok;

            default:
                instance.StartsOnTick = Ticks + 1;
                return RuleTickResult.Ok;
        }
    }

    RuleTickResult RunStartedLater()
    {
        while (startedLater.TryDequeue(out var instance))
        {
            var result = instance.Run();
            if (result != RuleTickResult.Ok)
                return result;
        }
        return RuleTickResult.Ok;
    }
}

public class EmulateState
{
    readonly IList<Rule> rules;
    readonly EmulateVariableSet globalVariableSet;

    public IEmulateLogger Logger { get; }
    public PlayerList PlayerList { get; }
    /// <summary>The entities made and not destroyed (EmulateEntities).</summary>
    public EmulateEntities Entities { get; }
    /// <summary>The emulation the rules run in: its time and random values.</summary>
    public EmulateScript? Script { get; }
    /// <summary>The rule's Event Player: null in a rule for the whole game.</summary>
    public EmulateValue? EventPlayer { get; init; }
    public EmulateValue? CurrentArrayValue { get; init; }
    public EmulateValue? CurrentArrayIndex { get; init; }

    public EmulateState(IEmulateLogger logger, IList<Rule> rules, EmulateScript? script = null)
    {
        Logger = logger;
        this.rules = rules;
        Script = script;
        globalVariableSet = new();
        PlayerList = new();
        Entities = new();
    }

    public EmulateState(EmulateState other)
    {
        Logger = other.Logger;
        rules = other.rules;
        Script = other.Script;
        globalVariableSet = other.globalVariableSet;
        PlayerList = other.PlayerList;
        Entities = other.Entities;
        EventPlayer = other.EventPlayer;
    }

    public EmulateVariable GetGlobalVariable(string name) => globalVariableSet.GetVariable(name);

    public EmulateVariable GetPlayerVariable(EmulateValue player, string name)
        => PlayerList.GetPlayerInformationFromValue(player)?.Variables.GetVariable(name) ?? new FalseVariable(name);

    /// <summary>A player variable of each player: the target can be one player or an array of them.</summary>
    public IEnumerable<EmulateVariable> GetPlayerVariables(EmulateValue target, string name)
        => target.CountOf() > 0 ? target.Spread().Select(player => GetPlayerVariable(player, name)) : [GetPlayerVariable(target, name)];

    public Rule? RuleFromSubroutineName(string name) => rules.FirstOrDefault(r => r.Subroutine == name);

    public EmulateState ForEventPlayer(EmulateValue? eventPlayer) => new(this) { EventPlayer = eventPlayer };

    public EmulateState WithArrayInformation(EmulateValue currentArrayValue, EmulateValue currentArrayIndex)
    {
        var copy = new EmulateState(this)
        {
            CurrentArrayValue = currentArrayValue,
            CurrentArrayIndex = currentArrayIndex
        };
        return copy;
    }

    /// <summary>Whether every condition of a rule is true.</summary>
    public bool ConditionsOk(Rule rule) => rule.Conditions.All(condition => condition.Disabled || EmulateValue.Evaluate(condition.Element, this).Unwrap().AsBoolean());
}

/// <summary>A rule running for a player, or for the game: an Ongoing rule, or a subroutine Start Rule started.</summary>
class RuleInstance(EmulateScript script, Rule rule, EmulateState state)
{
    readonly Stack<EmulateStack> stack = [];
    Waiting? waiting;
    bool conditionsWereTrue;

    public Rule Rule { get; } = rule;
    public EmulateState State { get; } = state;
    public EmulateValue? EventPlayer => State.EventPlayer;
    public bool IsExecuting => stack.Count > 0;
    /// <summary>A started subroutine that waits for the next tick to run.</summary>
    public int StartsOnTick { get; set; }

    /// <summary>The tick: starts the rule if its conditions became true, and runs it until it waits or ends.</summary>
    public RuleTickResult Tick()
    {
        if (!IsExecuting)
        {
            // Subroutines run when they are started. A rule starts when its conditions become true: it doesn't start
            // again until they were false.
            if (Rule.Disabled || Rule.RuleEvent == RuleEvent.Subroutine)
                return RuleTickResult.Ok;
            bool conditions = State.ConditionsOk(Rule);
            bool starts = conditions && !conditionsWereTrue;
            conditionsWereTrue = conditions;
            if (!starts)
                return RuleTickResult.Ok;
            Begin();
        }
        else if (script.Ticks < StartsOnTick)
            return RuleTickResult.Ok;
        else if (waiting is not null)
        {
            switch (waiting.Check(this, script.Ticks))
            {
                case WaitResult.Waiting:
                    return RuleTickResult.Ok;
                case WaitResult.Abort:
                    End();
                    return RuleTickResult.Ok;
                case WaitResult.Restart:
                    Begin();
                    break;
                default:
                    waiting = null;
                    break;
            }
        }
        return Run();
    }

    /// <summary>(Re)starts the rule from its first action.</summary>
    public void Begin()
    {
        stack.Clear();
        stack.Push(new EmulateStack(State, Rule));
        waiting = null;
        StartsOnTick = 0;
    }

    void End()
    {
        stack.Clear();
        waiting = null;
    }

    /// <summary>Runs actions until the rule waits or ends.</summary>
    public RuleTickResult Run()
    {
        while (waiting is null && script.Ticks >= StartsOnTick && stack.TryPeek(out var current))
        {
            switch (current.Continue())
            {
                case ExecutedAction.Completed:
                    stack.Pop();
                    break;

                case ExecutedAction.Wait wait:
                    // Wait Until may go on at once.
                    if (wait.Waiting is WaitUntil until && script.Options.WaitUntilChecksAtOnce && until.IsTrue(State))
                        break;
                    waiting = wait.Waiting;
                    break;

                case ExecutedAction.CallRule call:
                    if (stack.Count >= 1000)
                        return RuleTickResult.MaxStackLengthExceeded;
                    stack.Push(new(State, script.Subroutine(call.SubroutineName)));
                    break;

                case ExecutedAction.StartRule start:
                    var result = script.StartRule(start.SubroutineName, EventPlayer, start.Restart);
                    if (result != RuleTickResult.Ok)
                        return result;
                    break;

                case ExecutedAction.TooManyActions:
                    return RuleTickResult.TooManyActions;
            }
        }
        return RuleTickResult.Ok;
    }
}

enum WaitResult { Waiting, Done, Abort, Restart }

/// <summary>A rule waiting, for a time or a condition. A wait always lasts past the tick it began in, unless Wait
/// Until goes on at once (see <see cref="EmulateOptions.WaitUntilChecksAtOnce"/>).</summary>
abstract class Waiting(int startTick)
{
    protected int StartTick { get; } = startTick;
    public abstract WaitResult Check(RuleInstance instance, int tick);
}

/// <summary>Wait: some ticks. Abort When False ends the rule when its conditions become false; Restart When True
/// starts it over when they become true again.</summary>
sealed class WaitTime(int startTick, int untilTick, string behavior) : Waiting(startTick)
{
    bool wereFalse;

    public override WaitResult Check(RuleInstance instance, int tick)
    {
        if (behavior == "Abort When False" && !instance.State.ConditionsOk(instance.Rule))
            return WaitResult.Abort;
        if (behavior == "Restart When True")
        {
            if (!instance.State.ConditionsOk(instance.Rule))
                wereFalse = true;
            else if (wereFalse)
                return WaitResult.Restart;
        }
        return tick >= untilTick ? WaitResult.Done : WaitResult.Waiting;
    }
}

/// <summary>Wait Until: until a condition is true, or a timeout.</summary>
sealed class WaitUntil(int startTick, IWorkshopTree condition, int timeoutTick) : Waiting(startTick)
{
    public bool IsTrue(EmulateState state) => EmulateValue.Evaluate(condition, state).Unwrap().AsBoolean();

    public override WaitResult Check(RuleInstance instance, int tick)
        => tick > StartTick && (tick >= timeoutTick || IsTrue(instance.State)) ? WaitResult.Done : WaitResult.Waiting;
}

class EmulateStack(EmulateState state, Rule rule)
{
    readonly EmulateState state = state;
    readonly Rule rule = rule;
    readonly Stack<IBlockStack> loopStack = [];
    int action = 0;
    int skipCount = 0;
    bool breaking;

    Element ConsumeAction() => rule.Actions[action++];

    Element CurrentAction() => rule.Actions[action];

    static IWorkshopTree P(Element element, int param) => element.ParameterValues[param];

    int Now => state.Script?.Ticks ?? 0;

    public ExecutedAction Continue()
    {
        while (action < rule.Actions.Length)
        {
            if (state.Script is not null && !state.Script.CountAction())
                return new ExecutedAction.TooManyActions();

            var stackAction = ExecuteAction();
            switch (stackAction.Kind)
            {
                case StackActionKind.Abort:
                    return new ExecutedAction.Completed();
                case StackActionKind.CallRule:
                    return new ExecutedAction.CallRule(stackAction.Subroutine!);
                case StackActionKind.StartRule:
                    return new ExecutedAction.StartRule(stackAction.Subroutine!, stackAction.Restart);
                case StackActionKind.Wait:
                    return new ExecutedAction.Wait(stackAction.Waiting!);
                case StackActionKind.Loop:
                    action = 0;
                    skipCount = 0;
                    breaking = false;
                    loopStack.Clear();
                    break;
            }
        }
        return new ExecutedAction.Completed();
    }

    StackAction ExecuteAction()
    {
        var act = ConsumeAction();

        // 'Break' was executed.
        if (breaking)
        {
            // Was end of block found?
            if (act.Function.Name == "End" && loopStack.TryPeek(out var nextStackItem) && nextStackItem.UseBreakAndContinue())
            {
                loopStack.Pop();
                breaking = false;
                return StackAction.None;
            }
            else return ExecuteSkippedAction(act);
        }
        // 'Skip' or 'Skip If' was executed.
        else if (skipCount > 0)
        {
            skipCount--;
            return ExecuteSkippedAction(act);
        }

        return ExecuteActionBehaviour(act);
    }

    StackAction ExecuteSkippedAction(Element act)
    {
        switch (act.Function.Name)
        {
            case "If":
            case "While":
            case "For Global Variable":
            case "For Player Variable":
                loopStack.Push(new SkippedBlockStack());
                break;

            case "End":
                loopStack.Pop();
                break;
        }
        return StackAction.None;
    }

    StackAction ExecuteActionBehaviour(Element act)
    {
        switch (act.Function.Name)
        {
            case "Disable Inspector Recording":
            case "Enable Inspector Recording":
                break;

            case "Set Global Variable":
                {
                    var name = EmulateHelper.ExtractVariableName(P(act, 0)).Unwrap();
                    var variable = state.GetGlobalVariable(name);
                    var value = Evaluate(P(act, 1));
                    variable.Value = value;
                    break;
                }

            case "Set Player Variable":
                {
                    var target = Evaluate(P(act, 0));
                    var name = EmulateHelper.ExtractVariableName(P(act, 1)).Unwrap();
                    var value = Evaluate(P(act, 2));

                    foreach (var variable in state.GetPlayerVariables(target, name))
                        variable.Value = value;
                    break;
                }

            case "Set Global Variable At Index":
                {
                    var name = EmulateHelper.ExtractVariableName(P(act, 0)).Unwrap();
                    var variable = state.GetGlobalVariable(name);
                    var index = Evaluate(P(act, 1)).AsNumber();
                    var value = Evaluate(P(act, 2));
                    variable.Modify(var => var.SetAtIndex(index, value));
                    break;
                }

            case "Set Player Variable At Index":
                {
                    var target = Evaluate(P(act, 0));
                    var name = EmulateHelper.ExtractVariableName(P(act, 1)).Unwrap();
                    var index = Evaluate(P(act, 2)).AsNumber();
                    var value = Evaluate(P(act, 3));

                    foreach (var variable in state.GetPlayerVariables(target, name))
                        variable.Modify(var => var.SetAtIndex(index, value));
                    break;
                }

            case "Modify Global Variable":
                {
                    var name = EmulateHelper.ExtractVariableName(P(act, 0)).Unwrap();
                    var operation = EmulateHelper.ExtractOperation(P(act, 1)).Unwrap();
                    var value = Evaluate(P(act, 2));
                    var variable = state.GetGlobalVariable(name);
                    variable.Modify(var => var.Modify(operation, value));
                    break;
                }

            case "Modify Player Variable":
                {
                    var target = Evaluate(P(act, 0));
                    var name = EmulateHelper.ExtractVariableName(P(act, 1)).Unwrap();
                    var operation = EmulateHelper.ExtractOperation(P(act, 2)).Unwrap();
                    var value = Evaluate(P(act, 3));

                    foreach (var variable in state.GetPlayerVariables(target, name))
                        variable.Modify(var => var.Modify(operation, value));
                    break;
                }

            case "Modify Global Variable At Index":
                {
                    var name = EmulateHelper.ExtractVariableName(P(act, 0)).Unwrap();
                    var index = Evaluate(P(act, 1));
                    var operation = EmulateHelper.ExtractOperation(P(act, 2)).Unwrap();
                    var value = Evaluate(P(act, 3));
                    var variable = state.GetGlobalVariable(name);
                    variable.Modify(var => var.ModifyAtIndex(index, operation, value));
                    break;
                }

            case "Modify Player Variable At Index":
                {
                    var target = Evaluate(P(act, 0));
                    var name = EmulateHelper.ExtractVariableName(P(act, 1)).Unwrap();
                    var index = Evaluate(P(act, 2));
                    var operation = EmulateHelper.ExtractOperation(P(act, 3)).Unwrap();
                    var value = Evaluate(P(act, 4));

                    foreach (var variable in state.GetPlayerVariables(target, name))
                        variable.Modify(var => var.ModifyAtIndex(index, operation, value));
                    break;
                }

            case "If":
                ExecuteIf(act);
                break;

            case "Else If":
                {
                    bool tryElseIf = loopStack.TryPeek(out var stack) && stack is IfBlockStack ifStack && ifStack.RunElseBlock;

                    if (tryElseIf)
                    {
                        loopStack.Pop();
                        ExecuteIf(act);
                    }
                    else
                    {
                        ProgressToEndOfBlock(BlockType.IfChain);
                    }
                    break;
                }

            case "Else":
                {
                    bool runElseBlock = loopStack.TryPeek(out var stack) && stack is IfBlockStack ifStack && ifStack.RunElseBlock;
                    if (!runElseBlock)
                        ProgressToEndOfBlock(BlockType.Simple);

                    break;
                }

            case "While":
                ExecuteWhile(act);
                break;

            case "For Global Variable":
                {
                    string varName = EmulateHelper.ExtractVariableName(P(act, 0)).Unwrap();
                    ExecuteFor(
                        state.GetGlobalVariable(varName),
                        Evaluate(P(act, 1)),
                        Evaluate(P(act, 2)),
                        Evaluate(P(act, 3))
                    );
                    break;
                }

            case "For Player Variable":
                {
                    var target = Evaluate(P(act, 0));
                    string varName = EmulateHelper.ExtractVariableName(P(act, 1)).Unwrap();
                    ExecuteFor(
                        state.GetPlayerVariable(target, varName),
                        Evaluate(P(act, 2)),
                        Evaluate(P(act, 3)),
                        Evaluate(P(act, 4))
                    );
                    break;
                }

            case "End":
                {
                    if (loopStack.TryPeek(out var stack) && stack.OnEndReached())
                        loopStack.Pop();
                    break;
                }

            case "Break":
                breaking = true;
                break;

            case "Skip":
                {
                    skipCount = Math.Max((int)Evaluate(P(act, 0)), 0);
                    break;
                }

            case "Skip If":
                {
                    if (Evaluate(P(act, 0)))
                        skipCount = Math.Max((int)Evaluate(P(act, 1)), 0);
                    break;
                }

            case "Small Message" or "Big Message":
                state.Logger.Log(Evaluate(P(act, 1)).ToString());
                break;

            case "Log To Inspector":
                state.Logger.Log(Evaluate(P(act, 0)).ToString());
                break;

            // The emulation has no screen or players to act on: an entity is made or destroyed, and that is all.
            case var create when EmulateEntities.IsCreate(create):
                state.Entities.Create(create);
                break;

            case var destroy when EmulateEntities.IsDestroy(destroy):
                state.Entities.Destroy(destroy, Evaluate(P(act, 0)));
                break;

            case "Destroy Dummy Bot":
                state.Entities.DestroyBot(Evaluate(P(act, 1)));
                break;

            case "Call Subroutine":
                return StackAction.Call(EmulateHelper.ExtractSubroutineName(P(act, 0)).Unwrap());

            case "Start Rule":
                return StackAction.Start(
                    EmulateHelper.ExtractSubroutineName(P(act, 0)).Unwrap(),
                    (P(act, 1) as ElementEnumMember)?.Name == "Restart Rule");

            case "Abort":
                return StackAction.AbortRule;

            case "Abort If":
                if (Evaluate(P(act, 0)))
                    return StackAction.AbortRule;
                break;

            case "Abort If Condition Is True":
                if (state.ConditionsOk(rule))
                    return StackAction.AbortRule;
                break;

            case "Abort If Condition Is False":
                if (!state.ConditionsOk(rule))
                    return StackAction.AbortRule;
                break;

            case "Wait":
                {
                    var behavior = (P(act, 1) as ElementEnumMember)?.Name ?? "Ignore Condition";
                    return StackAction.WaitFor(new WaitTime(Now, Now + EmulateScript.TicksIn(Evaluate(P(act, 0))), behavior));
                }

            case "Wait Until":
                return StackAction.WaitFor(new WaitUntil(Now, P(act, 0), Now + EmulateScript.TicksIn(Evaluate(P(act, 1)))));

            case "Loop":
                return StackAction.LoopRule;

            case "Loop If":
                if (Evaluate(P(act, 0)))
                    return StackAction.LoopRule;
                break;

            case "Loop If Condition Is True":
                if (state.ConditionsOk(rule))
                    return StackAction.LoopRule;
                break;

            case "Loop If Condition Is False":
                if (!state.ConditionsOk(rule))
                    return StackAction.LoopRule;
                break;

            default:
                throw new Exception("Unhandled action: " + act.Function.Name);
        }

        return StackAction.None;
    }

    void ExecuteIf(Element ifAction)
    {
        if (Evaluate(ifAction.ParameterValues[0]))
        {
            loopStack.Push(new IfBlockStack(false));
        }
        else
        {
            loopStack.Push(new IfBlockStack(true));
            ProgressToEndOfBlock(BlockType.IfChain);
        }
    }

    void ExecuteFor(EmulateVariable variable, double start, double end, double step)
    {
        var forLoop = new ForBlockStack(this, action, variable, start, end, step);
        forLoop.Start();
        loopStack.Push(forLoop);
    }

    void ExecuteWhile(Element whileAction)
    {
        var whileLoop = new WhileBlockStack(this, action, () => Evaluate(P(whileAction, 0)));
        whileLoop.Start();
        loopStack.Push(whileLoop);
    }

    /// <summary>Moves to the block's next Else If, Else or End (only End for a simple block), passing over any block
    /// nested in it whole: a nested block's own Else If, Else and End don't count.</summary>
    void ProgressToEndOfBlock(BlockType blockType)
    {
        int depth = 0;
        while (true)
        {
            string currentActionName = CurrentAction().Function.Name;
            if (depth == 0 && linkActionsToTypes[blockType].Contains(currentActionName))
                return;
            if (opensBlock.Contains(currentActionName))
                depth++;
            else if (currentActionName == "End")
                depth--;
            action++;
        }
    }

    EmulateValue Evaluate(IWorkshopTree value) => EmulateValue.Evaluate(value, state).Unwrap();

    interface IBlockStack
    {
        /// <summary>Executed when the End action associated with this block is reached.</summary>
        /// <returns>`true` if the loop stack should be popped, or false if it needs to loop.</returns>
        bool OnEndReached();
        /// <summary>Determines if this block can use Break and Continue.</summary>
        bool UseBreakAndContinue();
    }

    record IfBlockStack(bool RunElseBlock) : IBlockStack
    {
        public bool OnEndReached() => true;
        public bool UseBreakAndContinue() => false;
    }

    class ForBlockStack(
        EmulateStack stack,
        int forActionIndex,
        EmulateVariable variable,
        double start,
        double end,
        double step) : IBlockStack
    {
        public void Start()
        {
            variable.Value = start;
            if (!CheckCondition())
                stack.ProgressToEndOfBlock(BlockType.Simple);
        }

        public bool OnEndReached()
        {
            variable.Value += step;
            if (CheckCondition())
            {
                stack.action = forActionIndex;
                return false;
            }
            return true;
        }

        // Todo: how does the workshop handle negative steps?
        bool CheckCondition() => variable.Value.AsNumber() < end;

        public bool UseBreakAndContinue() => true;
    }

    class WhileBlockStack(EmulateStack stack, int whileActionIndex, Func<bool> tryCondition) : IBlockStack
    {
        public void Start()
        {
            if (!tryCondition())
            {
                stack.ProgressToEndOfBlock(BlockType.Simple);
            }
        }

        public bool OnEndReached()
        {
            if (tryCondition())
            {
                stack.action = whileActionIndex;
                return false;
            }
            return true;
        }

        public bool UseBreakAndContinue() => true;
    }

    class SkippedBlockStack : IBlockStack
    {
        public bool OnEndReached() => true;
        public bool UseBreakAndContinue() => true;
    }

    public enum BlockType
    {
        IfChain,
        Simple
    }

    /// <summary>The actions that start a block, which an End closes.</summary>
    static readonly string[] opensBlock = ["If", "While", "For Global Variable", "For Player Variable"];

    public static readonly Dictionary<BlockType, string[]> linkActionsToTypes = new() {
        {BlockType.IfChain, ["Else If", "Else", "End"]},
        {BlockType.Simple, ["End"]},
    };

    enum StackActionKind { None, Abort, CallRule, StartRule, Wait, Loop }

    readonly record struct StackAction(StackActionKind Kind, string? Subroutine = null, bool Restart = false, Waiting? Waiting = null)
    {
        public static readonly StackAction None = new(StackActionKind.None);
        public static readonly StackAction AbortRule = new(StackActionKind.Abort);
        public static readonly StackAction LoopRule = new(StackActionKind.Loop);
        public static StackAction Call(string subroutine) => new(StackActionKind.CallRule, subroutine);
        public static StackAction Start(string subroutine, bool restart) => new(StackActionKind.StartRule, subroutine, restart);
        public static StackAction WaitFor(Waiting waiting) => new(StackActionKind.Wait, Waiting: waiting);
    }
}

/// <summary>The action an item on the rule stack takes after it executes some actions.</summary>
abstract record ExecutedAction
{
    /// <summary>The stack item completed its actions or was aborted.</summary>
    public sealed record Completed : ExecutedAction;
    /// <summary>The rule waits: for a time, or a condition.</summary>
    public sealed record Wait(Waiting Waiting) : ExecutedAction;
    /// <summary>A subroutine was executed and its rule should be added to the stack.</summary>
    /// <param name="SubroutineName">The name of the subroutine that will be added to the stack.</param>
    public sealed record CallRule(string SubroutineName) : ExecutedAction;
    /// <summary>Start Rule: a subroutine runs on its own.</summary>
    public sealed record StartRule(string SubroutineName, bool Restart) : ExecutedAction;
    /// <summary>The tick ran too many actions: a loop that never waits.</summary>
    public sealed record TooManyActions : ExecutedAction;
}

public enum RuleTickResult
{
    Ok,
    MaxStackLengthExceeded,
    /// <summary>A tick ran too many actions (a loop that never waits), or too many subroutines started in one another.</summary>
    TooManyActions
}
