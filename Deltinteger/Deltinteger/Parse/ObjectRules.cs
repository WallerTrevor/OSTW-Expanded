#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Workshop;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// Rules of a class, run for each of its objects (backlog #19). In them, <c>this</c> is the object, as in its methods.
/// Two kinds, each what would be written by hand:
///  - <c>rule every 0.25 { ... }</c>: one rule that goes over the objects of the class (and of the classes that extend
///    it) every 0.25 seconds, and runs its actions for each whose conditions hold. It is a global rule: there is no
///    Event Player. A wait in its actions pauses the loop; return goes on to the next object.
///  - <c>rule for self { ... }</c>, where <c>playervar Turret self;</c> holds a player's object: a rule for each player
///    whose self is an object of the class, with that player as Event Player. It can take a player event
///    (Ongoing - Each Player by default) and conditions, and with every, it repeats while they hold.
/// </summary>
public class ObjectRules : IComponent
{
    public const string OnlyInClass = "for and every go on a rule in a class, which runs for each of its objects: rule every 0.25 { ... } or rule for self { ... }";

    readonly List<ObjectRule> _rules = new();

    public void Init(DeltinScript deltinScript) { }

    public void Add(ObjectRule rule) => _rules.Add(rule);

    /// <summary>Their rules, after the top-level ones.</summary>
    public void ToWorkshop(ToWorkshop toWorkshop)
    {
        foreach (var rule in _rules)
            rule.ToWorkshop(toWorkshop);
    }

    /// <summary>A struct or record can't have rules: none of its values is kept where a rule can find it.</summary>
    public static void RejectInStruct(ParseInfo parseInfo, ClassContext context, string name)
    {
        foreach (var rule in context.Rules)
            parseInfo.Error($"Rules run for a class's objects, and a struct's values aren't kept where a rule could find them: make {name} a class for its rules", rule.RuleToken.Range);
    }
}

/// <summary>One rule of a class (ObjectRules).</summary>
public class ObjectRule : IGetContent
{
    readonly ParseInfo _parseInfo;
    readonly DefinedClassInitializer _class;
    readonly RuleContext _context;
    readonly Scope _objectScope;
    readonly Scope _staticScope;
    readonly RuleSettings _settings;

    IVariableInstance? _player;
    IExpression? _every;
    IExpression[] _conditions = [];
    IStatement? _block;

    /// <summary>A rule for a player variable's object (rule for self), else one loop over the objects.</summary>
    bool ForPlayer => _context.ForToken is not null;

    public ObjectRule(ParseInfo parseInfo, DefinedClassInitializer classInitializer, RuleContext context, Scope objectScope, Scope staticScope)
    {
        _parseInfo = parseInfo;
        _class = classInitializer;
        _context = context;
        _objectScope = objectScope;
        _staticScope = staticScope;
        _settings = RuleAction.ReadSettings(parseInfo, context.Settings);

        foreach (var word in new[] { context.ForToken, context.EveryToken })
            if (word is not null)
                parseInfo.Script.AddToken(word.Range, SemanticTokenType.Keyword);

        // for … in [list] makes rules from a list, at the top of a file (RuleTemplates.cs).
        if (context.Template is not null)
            parseInfo.Error(RuleTemplate.InClass, context.Template.ForToken.Range + context.Template.InToken.Range);
        else if (!ForPlayer)
        {
            // One rule for every object: a global loop, with no player and no event of its own.
            if (_settings.AnySet)
                parseInfo.Error($"A rule over every {classInitializer.Name} is one loop, a global rule: Event, Team and Player go on a rule for a player variable's object, as in rule for self Event.OnDeath {{ ... }}", context.Settings[0].Range);
            if (context.EveryToken is null)
                parseInfo.Error($"A rule over every {classInitializer.Name} runs on an interval: rule every 0.25 {{ ... }}, or rule for self {{ ... }} for the object a player variable holds", context.RuleToken.Range);
        }
        // Written as Ongoing - Global: a player's rule has a player event (Team.All alone is the default, Ongoing - Each Player).
        else if (context.Settings.FirstOrDefault(setting => setting.Setting?.Text == "Event" && setting.Value?.Text == "OngoingGlobal") is { } global)
            parseInfo.Error("A rule for a player variable's object runs for each player: give it a player event, as in Event.OngoingPlayer", global.Range);

        parseInfo.TranslateInfo.StagedInitiation.On(this);
        parseInfo.TranslateInfo.GetComponent<ObjectRules>().Add(this);
    }

    RuleEvent EventType => ForPlayer ? (_settings.AnySet && _settings.EventType != RuleEvent.OngoingGlobal ? _settings.EventType : RuleEvent.OngoingPlayer) : RuleEvent.OngoingGlobal;

    public void GetContent()
    {
        // The player variable whose object it runs for: a playervar that can hold this class's objects.
        if (ForPlayer && _context.ForVariable is { } forVariable)
        {
            var name = forVariable.Text;
            _player = _parseInfo.TranslateInfo.PlayerVariableScope.GetAllVariables(name, false).FirstOrDefault(variable => variable.Provider is Var);
            var classType = _class.WorkingInstance;
            if (_player is null)
                _parseInfo.Error($"{name} isn't a player variable: rule for {name} runs for the object a player's {name} holds, as in playervar {_class.Name} {name};", forVariable.Range);
            else
            {
                _player.Call(_parseInfo, forVariable.Range);
                var type = _player.CodeType?.GetCodeType(_parseInfo.TranslateInfo);
                if (type is null || !classType.Implements(type))
                    _parseInfo.Error($"{name} holds {(type is null ? "any value" : ExtensionMethods.Article(type.GetName()))}, which can't be {ExtensionMethods.Article(_class.Name)}: give it the type {_class.Name}, as in playervar {_class.Name} {name};", forVariable.Range);
            }
        }

        var callInfo = new CallInfo(_parseInfo.Script);
        var parseInfo = _parseInfo.SetCallInfo(callInfo).SetThisType(_class);

        // How often: once for all the objects (the loop's), or each player's (for a player variable's object).
        if (_context.Every is { } every)
        {
            // The loop waits once for all of them, so its interval can't be a field of each.
            if (!ForPlayer && every is Identifier { Token: { } word } && !_staticScope.GetAllVariables(word.Text, false).Any()
                && _objectScope.GetAllVariables(word.Text, false).Any())
                _parseInfo.Error($"{word.Text} is each {_class.Name}'s own, and a rule over every {_class.Name} waits once for all of them: give it a number, or run it for a player variable's object, as in rule for self every {word.Text}", every.Range);
            else
            {
                _every = parseInfo.SetExpectType(_parseInfo.Types.Number()).GetExpression(ForPlayer ? _objectScope : _staticScope, every);
                SemanticsHelper.ExpectValueType(parseInfo, _every, _parseInfo.Types.Number(), every.Range);
            }
        }

        // The conditions, about the object: checked in the loop for each object, or as the rule's conditions.
        _conditions = _context.Conditions.Select(condition =>
        {
            var restricted = IRestrictedCallHandler.New(call =>
            {
                if (call.CallType == RestrictedCallType.Action)
                    call.AddDiagnostic(_parseInfo.Script.Diagnostics);
                else
                    callInfo.AddRestrictedCall(call);
            });
            var expression = parseInfo.SetRestrictedCallHandler(restricted).GetExpression(_objectScope, condition.Expression);
            if (!CodeTypeHelpers.IsCompatibleWithAny(expression.Type()))
                _parseInfo.Error("The value of a condition cannot be a constant or parallel value", condition.Expression.Range);
            return expression;
        }).ToArray();

        // The actions, with what the conditions check known (NullSafety.cs); return goes on to the next object.
        var flow = new NullFlow(_conditions.SelectMany(condition => NullSafety.Checks(condition).WhenTrue));
        _block = parseInfo.SetNullFlow(flow).SetReturnType(null).SetReturnTracker(new ReturnTracker()).GetStatement(_objectScope.Child(), _context.Statement);

        callInfo.CheckRestrictedCalls(EventType);
    }

    /// <summary>The rule's name in the workshop: the class's, then the rule's own or what it is.</summary>
    string WorkshopName() => _class.Name + ": " + (_context.Name
        ?? (ForPlayer ? "for " + _context.ForVariable?.Text : "every " + (_context.Every is NumberExpression number ? number.Value.ToString() : "…")));

    public void ToWorkshop(ToWorkshop toWorkshop)
    {
        var deltinScript = toWorkshop.DeltinScript;
        var classData = deltinScript.GetComponent<ClassData>();
        var classType = _class.WorkingInstance;

        // The class IDs of its objects: the class's own, and those of the classes that extend it. None is ever made:
        // there is nothing to run for.
        var ids = toWorkshop.ClassInitializer.Relations
            .Where(relation => relation.Instance.Implements(classType))
            .Select(relation => relation.Combo.ID).Distinct().ToArray();
        if (ids.Length == 0 || _block is null || (ForPlayer ? _player is null : _every is null))
            return;

        Element IsOfClass(IWorkshopTree pointer)
        {
            var classIndex = Element.ValueInArray(classData.ClassIndexes.Get(), pointer);
            return ids.Length == 1
                ? Element.Compare(classIndex, Operator.Equal, Element.Num(ids[0]))
                : Element.Contains(Element.CreateArray(ids.Select(id => (IWorkshopTree)Element.Num(id)).ToArray()), classIndex);
        }

        var rule = new TranslateRule(deltinScript, WorkshopName(), EventType, ForPlayer ? _settings.Team : Team.All, ForPlayer ? _settings.Player : PlayerSelector.All, _context.Disabled is not null);

        if (ForPlayer)
        {
            // The player's object: Event Player.self. The rule runs while it is one of the class's, and the conditions hold.
            var self = deltinScript.DefaultIndexAssigner[_player!.Provider].GetVariable(Element.EventPlayer());
            var objectSet = ObjectSet(toWorkshop, rule.ActionSet, self);
            rule.Conditions.Add(new Condition(IsOfClass(classData.GetPointer((Element)self))));
            foreach (var condition in _conditions)
                rule.Conditions.Add(new Condition((Element)condition.Parse(objectSet)));
            CompileBlock(objectSet);
            // With every, again while the conditions hold.
            if (_every is not null)
            {
                rule.ActionSet.AddAction(Wait(_every.Parse(objectSet)));
                rule.ActionSet.AddAction(Element.LoopIfConditionIsTrue());
            }
        }
        else
        {
            // Each object: the slots of the class index array (slot 0 is no object), whose class is one of these.
            var actionSet = rule.ActionSet;
            var slot = deltinScript.VarCollection.Assign(classType.Name + "Each", true, false);
            var loop = new ForBuilder(actionSet, slot, Element.CountOf(classData.ClassIndexes.Get()), Element.Num(1));
            loop.Init();
            Element reference = classData.UseClassGenerations
                ? Element.Vector(slot.Get(), Element.ValueInArray(classData.ClassGenerations.Get(), slot.Get()), Element.Num(0))
                : slot.Get();
            var objectSet = ObjectSet(toWorkshop, actionSet, reference);
            Element test = IsOfClass(slot.Get());
            foreach (var condition in _conditions)
                test = Element.And(test, (Element)condition.Parse(objectSet));
            actionSet.AddAction(Element.If(test));
            CompileBlock(objectSet);
            actionSet.AddAction(Element.End());
            loop.End();
            actionSet.AddAction(Wait(_every!.Parse(actionSet)));
            actionSet.AddAction(Element.Part("Loop"));
        }

        deltinScript.WorkshopRules.Add(deltinScript.GetRule(rule.GetRule()));
    }

    /// <summary>Actions with <c>this</c> as <paramref name="reference"/>: the object's variables, as in its methods.</summary>
    ActionSet ObjectSet(ToWorkshop toWorkshop, ActionSet actionSet, IWorkshopTree reference)
    {
        var objectSet = actionSet.New(reference).SetThis(reference).ContainVariableAssigner();
        _class.WorkingInstance.AddObjectVariablesToAssigner(toWorkshop, new SourceIndexReference(reference), objectSet.IndexAssigner);
        return objectSet;
    }

    void CompileBlock(ActionSet objectSet)
    {
        var returnHandler = new ReturnHandler(objectSet, null, false);
        objectSet.New(returnHandler).CompileStatement(_block!);
        returnHandler.ApplyReturnSkips();
    }

    static Element Wait(IWorkshopTree seconds) => Element.Part("Wait", seconds, ElementRoot.Instance.GetEnumValueFromWorkshop("WaitBehavior", "Ignore Condition"));
}
