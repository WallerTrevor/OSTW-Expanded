#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Parse.Functions.Builder;
using Deltin.Deltinteger.Parse.Variables.Build;
using Deltin.Deltinteger.Parse.Workshop;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// Destructors and owned entities (backlog #13). A class's destructor, <c>destructor() { ... }</c>, runs when delete
/// deletes one of its objects, while its fields can still be read. An owned field (<c>owned Any glow;</c>) holds an
/// entity a create action made (<c>glow = CreateEffect(...)</c>); delete destroys it with the matching action. The
/// compiler learns what each owned field holds from the create actions that set it.
///
/// For an object of a class that extends another, delete runs, in order: the class's destructor, then its owned fields'
/// destroy actions, then the same for the class it extends, and so on. Then the object is deleted as before. A delete
/// whose objects have none of these compiles as it did.
/// </summary>
public static class Destructors
{
    public const string OwnedPlace = "Only an object's field can be owned: deleting the object destroys the entity the field holds";
    public const string OwnedArray = "An owned field holds one entity, not an array: give each entity an object of its own, or destroy them in a destructor";
    public const string StaticOwned = "A static field belongs to no object, so no delete destroys what it holds: remove owned or static";
    public const string DestructorParameters = "A destructor takes no parameters: delete runs it with none";
    public const string DestructorModifiers = "A destructor takes no modifiers: delete runs it";

    public static string OwnedValue(string name) =>
        $"{name} is owned, so delete destroys what it holds: set it with a create action, such as {name} = CreateEffect(...), or with null";
    public static string OwnedOperator(string name) => $"{name} is owned and holds one entity: set it with =";
    public static string OwnedKindClash(string name, OwnedKind had, OwnedKind now) =>
        $"{name} already holds {had.Article}, so it can't hold {now.Article}: delete destroys one kind of entity for each owned field";
    public static string OwnedNeverSet(string name) =>
        $"{name} is owned, but no create action sets it, so delete has nothing to destroy: set it with one, such as {name} = CreateEffect(...)";
    public static string SecondDestructor(string className) => $"A class has one destructor: {className} already has one";
    public static string InStruct(bool record) =>
        $"A {(record ? "record" : "struct")} is a value, which is never deleted, so it has no destructor: use a class";

    /// <summary>What an owned field holds: the actions that make it, and the action that destroys it.</summary>
    public record OwnedKind(string Name, string Article, string Destroy)
    {
        public override string ToString() => Name;
    }

    public static readonly OwnedKind Effect = new("effect", "an effect", "Destroy Effect");
    public static readonly OwnedKind Icon = new("icon", "an icon", "Destroy Icon");
    public static readonly OwnedKind HudText = new("HUD text", "a HUD text", "Destroy HUD Text");
    public static readonly OwnedKind InWorldText = new("in-world text", "an in-world text", "Destroy In-World Text");
    public static readonly OwnedKind ProgressBarHudText = new("progress bar HUD text", "a progress bar HUD text", "Destroy Progress Bar HUD Text");
    public static readonly OwnedKind ProgressBarInWorldText = new("progress bar in-world text", "a progress bar in-world text", "Destroy Progress Bar In-World Text");
    public static readonly OwnedKind DamageOverTime = new("damage over time", "a damage over time", "Stop Damage Over Time");
    public static readonly OwnedKind HealOverTime = new("heal over time", "a heal over time", "Stop Heal Over Time");
    public static readonly OwnedKind DamageModification = new("damage modification", "a damage modification", "Stop Damage Modification");
    public static readonly OwnedKind HealingModification = new("healing modification", "a healing modification", "Stop Healing Modification");
    public static readonly OwnedKind HealthPool = new("health pool", "a health pool", "Remove Health Pool From Player");
    public static readonly OwnedKind Assist = new("assist", "an assist", "Stop Assist");
    /// <summary>Destroyed with Destroy Dummy Bot(Team Of(bot), Slot Of(bot)), if the bot is still there.</summary>
    public static readonly OwnedKind DummyBot = new("dummy bot", "a dummy bot", "Destroy Dummy Bot");

    /// <summary>The create actions an owned field can be set with (each gives back its entity), by workshop name.</summary>
    public static readonly IReadOnlyDictionary<string, OwnedKind> KindOfAction = new Dictionary<string, OwnedKind>
    {
        ["Create Effect"] = Effect,
        ["Create Beam Effect"] = Effect,
        ["Create Projectile Effect"] = Effect,
        ["Create Icon"] = Icon,
        ["Create HUD Text"] = HudText,
        ["Create In-World Text"] = InWorldText,
        ["Create Progress Bar HUD Text"] = ProgressBarHudText,
        ["Create Progress Bar In-World Text"] = ProgressBarInWorldText,
        ["Start Damage Over Time"] = DamageOverTime,
        ["Start Heal Over Time"] = HealOverTime,
        ["Start Damage Modification"] = DamageModification,
        ["Start Healing Modification"] = HealingModification,
        ["Add Health Pool To Player"] = HealthPool,
        ["Start Assist"] = Assist,
        ["Create Dummy Bot"] = DummyBot,
    };

    /// <summary>What a value made by a create action holds, or null for any other value.</summary>
    public static OwnedKind? KindOf(IExpression? value) =>
        value is CallMethodAction { Extension: null, CallingMethod: ElementList element } &&
        KindOfAction.TryGetValue(element.WorkshopFunction.Name, out var kind) ? kind : null;

    /// <summary>
    /// An owned field is given a value (an assignment, or its starting value): a create action, whose kind it holds from
    /// now on, or null. Anything else is an error: delete would destroy what the field holds.
    /// </summary>
    public static void OnOwnedValue(ParseInfo parseInfo, Var field, IExpression? value, AssignmentOperator op, DocRange range)
    {
        if (op != AssignmentOperator.Equal)
        {
            parseInfo.Script.Diagnostics.Error(OwnedOperator(field.Name), range);
            return;
        }
        if (value is NullAction)
            return;
        if (KindOf(value) is not OwnedKind kind)
        {
            parseInfo.Script.Diagnostics.Error(OwnedValue(field.Name), range);
            return;
        }
        if (field.OwnedKind is null)
            field.OwnedKind = kind;
        else if (field.OwnedKind != kind)
            parseInfo.Script.Diagnostics.Error(OwnedKindClash(field.Name, field.OwnedKind, kind), range);
    }

    /// <summary>The destructor of a class, from what is written in it: the first one, with errors for any more and for
    /// parameters and modifiers.</summary>
    public static DestructorProvider? GetDestructor(DefinedClassInitializer type, ParseInfo parseInfo, Scope scope, List<DestructorContext> written)
    {
        if (written.Count == 0)
            return null;
        foreach (var extra in written.Skip(1))
            parseInfo.Script.Diagnostics.Error(SecondDestructor(type.Name), extra.DestructorToken.Range);
        var first = written[0];
        if (first.Attributes?.AllAttributes.Count > 0)
            parseInfo.Script.Diagnostics.Error(DestructorModifiers, first.Attributes.AllAttributes[0].Range);
        if (first.Parameters?.Count > 0)
            parseInfo.Script.Diagnostics.Error(DestructorParameters, first.Parameters[0].Range);
        return new DestructorProvider(type, parseInfo, scope, first);
    }

    /// <summary>A struct or a record with a destructor: an error, as nothing deletes a value.</summary>
    public static void RejectInStruct(ParseInfo parseInfo, ClassContext context)
    {
        foreach (var destructor in context.Destructors)
            parseInfo.Script.Diagnostics.Error(InStruct(context.Record is not null), destructor.DestructorToken.Range);
    }

    /// <summary>
    /// A delete, when it is read: it runs the destructors of the classes its value's objects can be of (and of the
    /// classes they extend), so a destructor that deletes an object of its own class, directly or through methods, is
    /// recursion (an error).
    /// </summary>
    public static void OnDelete(ParseInfo parseInfo, CodeType type, DocRange range)
    {
        if (parseInfo.CurrentCallInfo is null)
            return;
        var found = new HashSet<DestructorProvider>();
        foreach (var candidate in parseInfo.TranslateInfo.Types.DefinedTypes.OfType<DefinedClassInitializer>())
            if (CanBeOf(candidate, type))
                foreach (var current in AndBases(candidate))
                    if (current.Destructor is { IsEmpty: false } destructor && found.Add(destructor))
                        parseInfo.CurrentCallInfo.Call(destructor.RecursiveHandler, range);
    }

    /// <summary>Whether a value of a type can be an object of the class: the class, a class it extends, an interface
    /// it implements, or Any.</summary>
    static bool CanBeOf(DefinedClassInitializer candidate, CodeType type) => type switch
    {
        ClassType { Provider: DefinedClassInitializer declared } => candidate == declared || ClassModifiers.Extends(candidate, declared),
        Interfaces.InterfaceType interfaceType => AndBases(candidate).Any(current =>
            current.Interfaces.Any(implemented => implemented.Type.Provider.Includes(interfaceType.Provider))),
        ClassType => false,
        _ => true
    };

    /// <summary>A class, then the class it extends, and so on.</summary>
    static IEnumerable<DefinedClassInitializer> AndBases(DefinedClassInitializer type)
    {
        var current = type;
        for (int depth = 0; current is not null && depth < 100; depth++)
        {
            yield return current;
            current = current.Extends?.Provider as DefinedClassInitializer;
        }
    }

    /// <summary>Destroys what an owned field holds. A dummy bot is destroyed if it is still there: Team Of and Slot Of
    /// of a bot that left would name another one.</summary>
    public static void Destroy(ActionSet actionSet, OwnedKind kind, Element value)
    {
        if (kind == DummyBot)
        {
            actionSet.AddAction(Element.If(Element.Part("Entity Exists", value)));
            actionSet.AddAction(Element.Part("Destroy Dummy Bot", Element.Part("Team Of", value), Element.Part("Slot Of", value)));
            actionSet.AddAction(Element.End());
        }
        else
            actionSet.AddAction(Element.Part(kind.Destroy, value));
    }
}

/// <summary>A class's destructor: its block, read with the class's members, and what it calls (for recursion).</summary>
public class DestructorProvider : IApplyBlock, IGetContent
{
    public DefinedClassInitializer Type { get; }
    public string? SubroutineName { get; }
    public CallInfo CallInfo { get; }
    public RecursiveCallHandler RecursiveHandler { get; }
    public DestructorContext Context { get; }
    public BlockAction? Block { get; private set; }
    public ValueSolveSource ContentReady { get; } = new ValueSolveSource();
    /// <summary>No statements: a delete has nothing to run.</summary>
    public bool IsEmpty => Context.Block?.Statements is null or { Count: 0 };

    readonly ParseInfo _parseInfo;
    readonly Scope _scope;

    public DestructorProvider(DefinedClassInitializer type, ParseInfo parseInfo, Scope scope, DestructorContext context)
    {
        Type = type;
        Context = context;
        _parseInfo = parseInfo;
        _scope = scope.Child(true);

        // A destructor never runs inside itself: each delete site and subroutine has one 'this'.
        RecursiveHandler = new RecursiveCallHandler(this, false, "destructor");
        CallInfo = new CallInfo(RecursiveHandler, parseInfo.Script, ContentReady);
        SubroutineName = context.SubroutineName?.Text.RemoveQuotes();

        parseInfo.TranslateInfo.StagedInitiation.On(this);
        parseInfo.TranslateInfo.GetComponent<RecursionCheckComponent>().AddCheck(CallInfo);
        var hover = new MarkupBuilder().StartCodeLine().Add(type.Name + ".destructor()").EndCodeLine();
        if (context.Doc?.GetContents() is string doc && doc.Length > 0)
            hover.NewSection().Add(doc);
        parseInfo.Script.AddHover(context.DestructorToken.Range, hover
            .NewSection().Add($"Runs when delete deletes a {type.Name}, or an object of a class that extends it, while its fields can still be read. " +
                "Then the entities its owned fields hold are destroyed, then the destructor of the class it extends runs."));
    }

    public void GetContent()
    {
        if (Context.Block is not null)
            Block = new BlockAction(_parseInfo.SetCallInfo(CallInfo).SetThisType(Type), _scope, Context.Block);
        ContentReady.Set();
    }

    public MarkupBuilder GetLabel(DeltinScript deltinScript, LabelInfo labelInfo) =>
        new MarkupBuilder().StartCodeLine().Add(Type.Name + ".destructor()").EndCodeLine();

    /// <summary>Runs the destructor on the object the action set is on (its CurrentObject), with the fields of the class
    /// as it is used.</summary>
    public void Call(ActionSet actionSet, ClassType classType) =>
        WorkshopFunctionBuilder.Call(actionSet, new MethodCall(Array.Empty<WorkshopParameter>()), new DestructorController(this, classType, actionSet.ToWorkshop));
}

/// <summary>Compiles a destructor: inline at each delete, or as its subroutine when it has a subroutine name, which the
/// object is given to as a method's is.</summary>
class DestructorController : IWorkshopFunctionController
{
    public WorkshopFunctionControllerAttributes Attributes { get; } = new() { IsInstance = true };

    readonly DestructorProvider _provider;
    readonly ClassType _classType;
    readonly ToWorkshop _toWorkshop;

    public DestructorController(DestructorProvider provider, ClassType classType, ToWorkshop toWorkshop)
    {
        _provider = provider;
        _classType = classType;
        _toWorkshop = toWorkshop;
    }

    InstanceAnonymousTypeLinker? TypeLinker => (_classType as DefinedClass)?.TypeLinker;

    // 'return' ends the destructor early: what its fields own is still destroyed.
    public ReturnHandler GetReturnHandler(ActionSet actionSet) => new(actionSet, null, false);

    public IParameterHandler CreateParameterHandler(ActionSet actionSet, WorkshopParameter[]? providedParameters) => new NoParameters();

    public SubroutineCatalogItem? GetSubroutine()
    {
        if (_provider.SubroutineName is null)
            return null;
        var combo = _toWorkshop.ClassInitializer.ComboFromClassType(_classType);
        return _toWorkshop.SubroutineCatalog.GetSubroutine((_provider, combo), () => new(new SubroutineBuilder(_toWorkshop.DeltinScript, new()
        {
            Controller = this,
            ElementName = _classType.GetName() + "_destructor",
            RuleName = _provider.SubroutineName,
            ObjectStackName = _classType.Name + "_destructorObject",
            VariableGlobalDefault = true,
            ContainingType = _classType,
            TypeLinker = TypeLinker
        })));
    }

    public object StackIdentifier() => _provider;

    public void Build(ActionSet actionSet)
    {
        if (_provider.Block is null)
            return;
        actionSet = actionSet.ContainVariableAssigner();
        _classType.AddObjectVariablesToAssigner(actionSet.ToWorkshop, new(actionSet.CurrentObject), actionSet.IndexAssigner);
        actionSet.SetThisTypeLinker(TypeLinker).CompileStatement(_provider.Block);
    }

    class NoParameters : IParameterHandler
    {
        public void Set(ActionSet actionSet, IWorkshopTree[] parameterValues) { }
        public void Push(ActionSet actionSet, IWorkshopTree[] parameterValues) { }
        public void Pop(ActionSet actionSet) { }
        public void AddParametersToAssigner(VarIndexAssigner assigner) { }
    }
}

/// <summary>
/// What a delete runs before it deletes the object: for each class the object can be of, its cleanup (the destructor
/// and owned fields of the class and of each class it extends). Classes with the same cleanup share it; with one for
/// every class it runs as it is, otherwise the object's class picks it (an If, or a switch on its class ID).
/// </summary>
class DeleteCleanup
{
    /// <summary>One class's part of the cleanup: its destructor (or null) and its owned fields.</summary>
    record Link(ClassWorkshopRelation Relation, DestructorProvider? Destructor, IVariableInstance[] Owned);

    /// <summary>Classes (by class ID) whose objects get the same cleanup.</summary>
    record Group(string Key, List<int> ClassIds, List<Link> Chain);

    readonly List<Group> _groups;
    /// <summary>Every class the object can be of has the one cleanup: no check of its class.</summary>
    readonly bool _forEveryClass;

    /// <summary>Whether a destructor runs for some class. Without one, the cleanup only destroys what owned fields hold,
    /// which changes no variable, so the deleted expression needs no keeping.</summary>
    public bool RunsDestructors => _groups.Any(group => group.Chain.Any(link => link.Destructor is not null));

    DeleteCleanup(List<Group> groups, bool forEveryClass)
    {
        _groups = groups;
        _forEveryClass = forEveryClass;
    }

    /// <summary>The cleanup of deleting a value of a type, or null when no class it can be of has any.</summary>
    public static DeleteCleanup? Plan(ActionSet actionSet, CodeType type)
    {
        var groups = new List<Group>();
        var ids = new HashSet<int>();
        bool someWithout = false;
        foreach (var relation in Candidates(actionSet, type))
        {
            if (!ids.Add(relation.Combo.ID))
                continue;
            var chain = ChainOf(relation);
            if (chain.Count == 0)
            {
                someWithout = true;
                continue;
            }
            string key = string.Join(",", chain.Select(link => link.Relation.Combo.ID));
            var group = groups.FirstOrDefault(group => group.Key == key);
            if (group is null)
                groups.Add(group = new Group(key, new List<int>(), chain));
            group.ClassIds.Add(relation.Combo.ID);
        }
        return groups.Count == 0 ? null : new DeleteCleanup(groups, !someWithout && groups.Count == 1);
    }

    /// <summary>The classes (and combinations of type arguments) a value of the type can be an object of. An abstract
    /// class is never one: its objects are made as the classes that extend it.</summary>
    static IEnumerable<ClassWorkshopRelation> Candidates(ActionSet actionSet, CodeType type)
    {
        var relations = actionSet.ToWorkshop.ClassInitializer.Relations
            .Where(relation => relation.Instance.Provider is not DefinedClassInitializer { IsAbstract: true });
        switch (type)
        {
            case Interfaces.InterfaceType interfaceType:
                return relations.Where(relation => Interfaces.InterfaceImplementation.ClassImplements(relation.Instance, interfaceType.Provider));
            case ClassType { Provider: DefinedClassInitializer declared } classType:
                var real = actionSet.ThisTypeLinker is null ? classType : classType.GetRealType(actionSet.ThisTypeLinker);
                var exact = relations.Where(relation => AndBases(relation).Any(current => current.Instance.Is(real))).ToList();
                // Type arguments that are not known here: every combination of the class.
                return exact.Count > 0 ? exact : relations.Where(relation => AndBases(relation).Any(current => current.Instance.Provider == declared));
            case ClassType:
                return Enumerable.Empty<ClassWorkshopRelation>();
            default:
                return relations;
        }
    }

    static IEnumerable<ClassWorkshopRelation> AndBases(ClassWorkshopRelation relation)
    {
        for (var current = relation; current is not null; current = current.Extending)
            yield return current;
    }

    /// <summary>The cleanup of an object of a class: the class's part, then the part of each class it extends.</summary>
    static List<Link> ChainOf(ClassWorkshopRelation relation)
    {
        var chain = new List<Link>();
        foreach (var current in AndBases(relation))
        {
            var destructor = (current.Instance.Provider as DefinedClassInitializer)?.Destructor;
            if (destructor is { IsEmpty: true })
                destructor = null;
            var owned = current.Instance.Variables.Where(variable => variable.Provider is Var { Owned: true, OwnedKind: not null }).ToArray();
            if (destructor is not null || owned.Length > 0)
                chain.Add(new Link(current, destructor, owned));
        }
        return chain;
    }

    /// <summary>
    /// Whether the cleanup can't change what the deleted expression gives: no destructor runs, or the expression is
    /// 'this' or a local variable or parameter (not a ref one or a macro), which a destructor can't name. Anything else
    /// (a global, a field, a list's item) is kept in a variable first, so the right object is deleted after its
    /// destructor runs.
    /// </summary>
    public bool IsSteady(IExpression value) => !RunsDestructors || value is ThisAction ||
        value is CallVariableAction { Index.Length: 0, Calling: VariableInstance { Var: { RequiresCapture: true, Ref: false, IsMacro: false } } };

    /// <summary>The object to delete, in a variable: a destructor can change what the deleted expression gives.</summary>
    public static Element Keep(ActionSet actionSet, Element value, string typeName)
    {
        var kept = actionSet.VarCollection.Assign("_delete_" + typeName + "_object", actionSet.IsGlobal, true);
        actionSet.AddAction(kept.SetVariable(value));
        return (Element)kept.GetVariable();
    }

    /// <summary>Runs the cleanup of the object, which is still valid: its class ID and fields are as they were.</summary>
    public void Emit(ActionSet actionSet, Element reference)
    {
        if (_forEveryClass)
        {
            EmitChain(actionSet, reference, _groups[0].Chain);
            return;
        }

        var classData = actionSet.DeltinScript.GetComponent<ClassData>();
        var classOf = Element.ValueInArray(classData.ClassIndexes.GetVariable(), classData.GetPointer(reference));

        // One cleanup, for some of the classes: an If.
        if (_groups.Count == 1)
        {
            var classIds = _groups[0].ClassIds;
            actionSet.AddAction(Element.If(classIds.Count == 1
                ? Element.Compare(classOf, Operator.Equal, Element.Num(classIds[0]))
                : Element.Contains(Element.CreateArray(classIds.Select(id => (IWorkshopTree)Element.Num(id)).ToArray()), classOf)));
            EmitChain(actionSet, reference, _groups[0].Chain);
            actionSet.AddAction(Element.End());
            return;
        }

        // Several: a case for each, with the IDs of its classes. Other classes skip them all.
        var selector = new SwitchBuilder(actionSet);
        for (int i = 0; i < _groups.Count; i++)
        {
            foreach (var classId in _groups[i].ClassIds)
                selector.NextCase(Element.Num(classId));
            int before = actionSet.ActionCount;
            EmitChain(actionSet, reference, _groups[i].Chain);
            // A cleanup with no actions would fall into the next case: end its case.
            if (actionSet.ActionCount == before && i < _groups.Count - 1)
                selector.AddBreak(null);
        }
        selector.Finish(classOf);
    }

    static void EmitChain(ActionSet actionSet, Element reference, List<Link> chain)
    {
        var running = actionSet.DeltinScript.GetComponent<OwnedFields>().Running;
        foreach (var link in chain)
        {
            // The destructor, on the object. (A destructor that deletes its own class is an error, so this is only a
            // guard against compiling one inside itself forever.)
            if (link.Destructor is not null && running.Add(link.Destructor))
            {
                link.Destructor.Call(actionSet.New(reference), link.Relation.Instance);
                running.Remove(link.Destructor);
            }

            // Then what its owned fields hold.
            if (link.Owned.Length > 0)
            {
                var fields = link.Relation.Combo.GetVariableGettables(link.Relation.Instance.Variables, reference);
                foreach (var field in link.Owned)
                    if (fields.TryGetValue(field, out var gettable))
                        Destructors.Destroy(actionSet, ((Var)field.Provider).OwnedKind!, (Element)gettable.GetVariable());
            }
        }
    }
}

/// <summary>The owned fields of the script: those no create action sets are warned about once every block is read.
/// Also the destructors being compiled, so none is compiled inside itself.</summary>
public class OwnedFields : IComponent
{
    readonly List<(Var Field, FileDiagnostics Diagnostics)> _fields = new();
    public HashSet<DestructorProvider> Running { get; } = new();

    public void Add(Var field, FileDiagnostics diagnostics) => _fields.Add((field, diagnostics));

    public void Init(DeltinScript deltinScript) { }

    /// <summary>Warns about each owned field no create action sets. Called once the rules are read too (Translate.cs):
    /// a rule can set one, and rules come after every stage of the types.</summary>
    public void WarnUnset()
    {
        foreach (var (field, diagnostics) in _fields)
            if (field.OwnedKind is null && field.DefinedAt is not null)
                diagnostics.Warning(Destructors.OwnedNeverSet(field.Name), field.DefinedAt.range);
    }
}

/// <summary>'owned' on a field (Destructors.cs): an object's field, not a static one, a const, a macro or a property.</summary>
class OwnedComponent(DocRange range) : IVariableComponent
{
    public DocRange Range { get; } = range;
    public bool WasRejected { get; set; }
    public string RejectMessage() => Destructors.OwnedPlace;
    public bool CheckConflicts(VariableComponentCollection componentCollection) => true;

    public void Validate(VariableComponentCollection componentCollection)
    {
        if (WasRejected)
            return;
        string? problem =
            componentCollection.IsAttribute(AttributeType.Static) ? Destructors.StaticOwned
            : componentCollection.IsComponent<ConstComponent>() ? "A const holds no entity: remove owned"
            : componentCollection.IsComponent<Properties.PropertyComponent>() ? "A property has no variable to hold an entity: remove owned"
            : componentCollection.IsComponent<MacroComponent>() ? "A macro holds no entity: remove owned"
            : null;
        if (problem is not null)
        {
            componentCollection.Diagnostics.Error(problem, Range);
            WasRejected = true;
        }
    }

    public void Apply(VarInfo varInfo) => varInfo.Owned = true;
}
