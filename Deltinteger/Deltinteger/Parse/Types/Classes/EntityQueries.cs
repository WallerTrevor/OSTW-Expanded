#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Lambda;
using Deltin.Deltinteger.Parse.Workshop;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse;

// Entity queries: the objects of a class (or of the classes that implement an interface), as an array.
//
//   Drone[] hurt = Drone.Where(drone => drone.Health < 50);
//   Number left = Drone.Count;
//   foreach (Drone drone in Drone.All) { ... }
//
// Objects live in the slots of the class index array (ClassData.cs): a slot holds its object's class ID, 0 once the
// object is deleted, and slot 0 is never an object. The objects of Drone are the slots that hold Drone's ID or the ID
// of a class that extends it, in slot order:
//
//   Filtered Array(Mapped Array(Global._classIndexes, Current Array Index), Global._classIndexes[Current Array Element] == 1)
//
// Where puts its condition in that same Filtered Array, so it is one Filtered Array, not two. With class generations a
// reference is Vector(slot, generation, 0): All maps the slots to those, and Where filters them.
//
// They are static members of the type, made for each class and interface. A member of its own (or its parent's) with
// the same name wins, and a class that extends another has its own: FastDrone.All is only the FastDrones. Generic
// classes have none.

public static class EntityQueries
{
    public const string AllName = "All", CountName = "Count", WhereName = "Where";

    /// <summary>The lists All and Where made, for foreach to work out once (Keep).</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IWorkshopTree, object> _lists = new();

    static IWorkshopTree List(Element list)
    {
        _lists.AddOrUpdate(list, list);
        return list;
    }

    /// <summary>Whether a value is a list All or Where made.</summary>
    public static bool IsList(IWorkshopTree value) => _lists.TryGetValue(value, out _);

    /// <summary>A list kept in a variable, for a foreach over it: the objects it had when the loop began.</summary>
    public static IWorkshopTree Keep(ActionSet actionSet, IWorkshopTree list)
    {
        var kept = actionSet.VarCollection.Assign("_queryList", actionSet.IsGlobal, true);
        actionSet.AddAction(kept.SetVariable((Element)list));
        return kept.Get();
    }

    /// <summary>Adds All, Count and Where to the scope of Type.Name, leaving out a name it already has.</summary>
    public static void AddTo(Scope staticScope, CodeType type, ITypeSupplier supplier)
    {
        var arrayType = new ArrayType(supplier, type);
        if (!Taken(staticScope, AllName))
            staticScope.AddNativeVariable(new QueryValue(AllName, type, arrayType,
                $"Every {type.GetName()} that exists, in the order of their slots: the ones made and not yet deleted" +
                (type is Interfaces.InterfaceType ? ", of every class that implements it." : ", including those of the classes that extend it."),
                actionSet => All(actionSet, type)));
        if (!Taken(staticScope, CountName))
            staticScope.AddNativeVariable(new QueryValue(CountName, type, supplier.Number(),
                $"How many {type.GetName()} objects exist: the length of {type.GetName()}.All, counted without making the list.",
                actionSet => Count(actionSet, type)));
        if (!Taken(staticScope, WhereName))
            staticScope.AddNativeMethod(new QueryWhere(new FuncMethodBuilder()
            {
                Name = WhereName,
                Documentation = $"The {type.GetName()} objects for which the condition is true, in the order of their slots: {type.GetName()}.All with the others left out, in one Filtered Array.",
                ReturnType = arrayType,
                Parameters = [
                    new CodeParameter("condition", $"Whether to keep a {type.GetName()}. It is checked for each one; its value is the workshop's Current Array Element.",
                        PortableLambdaType.CreateArrayElementType(supplier.Boolean(), type))
                ],
                Action = (actionSet, methodCall) => Where(actionSet, type, (ILambdaInvocable)methodCall.ParameterValues[0]),
                OnCall = (parseInfo, range) =>
                {
                    parseInfo.TranslateInfo.GetComponent<EntityQueriesComponent>().Add(type, WhereName, parseInfo.Script, range);
                    return null!;
                }
            }));
    }

    static bool Taken(Scope scope, string name) => scope.HasVariableNamed(name) || scope.MethodsNamed(name).Length > 0;

    /// <summary>The queries a class or interface has: those its own members (or its parent's) don't take the names of.
    /// None for a generic class.</summary>
    public static string[] QueryNames(CodeType type)
    {
        var scope = type.ReturningScope();
        if (scope is null)
            return [];
        return new[] { AllName, CountName, WhereName }.Where(name => name == WhereName
            ? scope.MethodsNamed(name).Any(method => method is QueryWhere)
            : scope.GetAllVariables(name, false).Any(variable => variable is QueryValue)).ToArray();
    }

    /// <summary>The classes whose objects a type's queries give: it and the classes that extend it, or that implement
    /// it, but not an abstract one, which is never made itself.</summary>
    public static string[] ClassesOf(DeltinScript deltinScript, CodeType type) => deltinScript.Types.DefinedTypes
        .OfType<DefinedClassInitializer>()
        .Where(initializer => !initializer.IsAbstract && initializer.WorkingInstance is CodeType instance && instance.Implements(type))
        .Select(initializer => initializer.Name).ToArray();

    /// <summary>The elements each use of All and Count adds, and Where's without its condition: for the editor. None
    /// before the game's code is made, or when it has no classes.</summary>
    public static (int All, int Count, int Where)? Costs(DeltinScript deltinScript, CodeType type)
    {
        var toWorkshop = deltinScript.WorkshopConverter;
        if (toWorkshop is null || !deltinScript.IsComponent<ClassData>(out var classData) || classData.ClassIndexes is null)
            return null;
        int[] ids = IdsOf(toWorkshop, type);
        if (ids.Length == 0)
            return (1, 1, 1);
        int all = References(classData, Slots(classData, ids, null)).ElementCount();
        int count = Element.CountOf(Element.Filter(classData.ClassIndexes.Get(), IsOneOf(ids, Element.ArrayElement()))).ElementCount();
        // Where's condition joins the slots' test with And, or filters the references: one element more either way.
        return (all, count, all + 1);
    }

    /// <summary>The class IDs of the objects of <paramref name="type"/>: of the classes that are it or extend it, or
    /// that implement it. An abstract class is left out: its objects are of the classes that extend it.</summary>
    public static int[] IdsOf(ToWorkshop toWorkshop, CodeType type) => toWorkshop.ClassInitializer.Relations
        .Where(relation => relation.Instance.Implements(type) && relation.Instance.Provider is not DefinedClassInitializer { IsAbstract: true })
        .Select(relation => relation.Combo.ID).Distinct().ToArray();

    /// <summary>Whether a class ID is one of <paramref name="ids"/>: a comparison, or Array Contains for more than one.</summary>
    public static Element IsOneOf(int[] ids, IWorkshopTree classId) => ids.Length == 1
        ? Element.Compare(classId, Operator.Equal, Element.Num(ids[0]))
        : Element.Contains(Element.CreateArray(ids.Select(id => (IWorkshopTree)Element.Num(id)).ToArray()), classId);

    /// <summary>The slots of the objects, kept where <paramref name="condition"/> of the reference is true too.</summary>
    static Element Slots(ClassData classData, int[] ids, System.Func<Element, Element>? condition)
    {
        var classIndexes = classData.ClassIndexes.Get();
        Element test = IsOneOf(ids, Element.ValueInArray(classIndexes, Element.ArrayElement()));
        if (condition is not null)
            test = Element.And(test, condition(Element.ArrayElement()));
        return Element.Filter(Element.Map(classIndexes, Element.ArrayIndex()), test);
    }

    /// <summary>The references of the slots: the slots themselves, or with generations Vector(slot, generation, 0).</summary>
    static Element References(ClassData classData, Element slots) => classData.UseClassGenerations
        ? Element.Map(slots, Element.Vector(Element.ArrayElement(), Element.ValueInArray(classData.ClassGenerations.Get(), Element.ArrayElement()), Element.Num(0)))
        : slots;

    public static IWorkshopTree All(ActionSet actionSet, CodeType type)
    {
        int[] ids = IdsOf(actionSet.ToWorkshop, type);
        if (ids.Length == 0)
            return Element.EmptyArray();
        var classData = actionSet.DeltinScript.GetComponent<ClassData>();
        return List(References(classData, Slots(classData, ids, null)));
    }

    public static IWorkshopTree Count(ActionSet actionSet, CodeType type)
    {
        int[] ids = IdsOf(actionSet.ToWorkshop, type);
        if (ids.Length == 0)
            return Element.Num(0);
        var classData = actionSet.DeltinScript.GetComponent<ClassData>();
        return Element.CountOf(Element.Filter(classData.ClassIndexes.Get(), IsOneOf(ids, Element.ArrayElement())));
    }

    public static IWorkshopTree Where(ActionSet actionSet, CodeType type, ILambdaInvocable condition)
    {
        int[] ids = IdsOf(actionSet.ToWorkshop, type);
        if (ids.Length == 0)
            return Element.EmptyArray();
        var classData = actionSet.DeltinScript.GetComponent<ClassData>();
        Element Test(Element reference) => (Element)condition.Invoke(actionSet, reference);
        // A slot is its reference: the condition goes in the filter of the slots. With generations, the references are
        // filtered.
        return List(classData.UseClassGenerations
            ? Element.Filter(References(classData, Slots(classData, ids, null)), Test(Element.ArrayElement()))
            : Slots(classData, ids, Test));
    }
}

/// <summary>Drone.Where(drone => ...): a function, marked so the editor can tell it from a class's own Where.</summary>
class QueryWhere(FuncMethodBuilder builder) : FuncMethod(builder);

/// <summary>Drone.All or Drone.Count: a value of the type's objects, compiled where it is read.</summary>
class QueryValue : IVariable, IVariableInstance
{
    public string Name { get; }
    public LanguageServer.Location? DefinedAt => null;
    public MarkupBuilder Documentation { get; }
    public VariableType VariableType => VariableType.ElementReference;
    public IVariable Provider => this;
    public IVariableInstanceAttributes Attributes { get; }
    public ICodeTypeSolver CodeType => _valueType;
    public bool WholeContext => true;
    public AccessLevel AccessLevel => AccessLevel.Public;

    readonly CodeType _type;
    readonly CodeType _valueType;
    readonly System.Func<ActionSet, IWorkshopTree> _value;

    public QueryValue(string name, CodeType type, CodeType valueType, string documentation, System.Func<ActionSet, IWorkshopTree> value)
    {
        Name = name;
        _type = type;
        _valueType = valueType;
        _value = value;
        Documentation = new MarkupBuilder().Add(documentation);
        // Not the default assigner: it compiles through ToWorkshop, to the value.
        Attributes = new VariableInstanceAttributes() { UseDefaultVariableAssigner = false, CanBeSet = false, CanBeIndexed = false, ContainingType = type };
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

    IWorkshopTree IVariableInstance.ToWorkshop(ActionSet actionSet) => _value(actionSet);

    void IVariableInstance.Call(ParseInfo parseInfo, DocRange callRange)
    {
        IVariableInstance.Call(this, parseInfo, callRange);
        parseInfo.TranslateInfo.GetComponent<EntityQueriesComponent>().Add(_type, Name, parseInfo.Script, callRange);
    }

    string Label => _valueType.GetName() + " " + _type.GetName() + "." + Name;

    MarkupBuilder IVariableInstance.GetLabel(DeltinScript deltinScript, LabelInfo labelInfo, MarkupBuilder documentation) =>
        new MarkupBuilder().StartCodeLine().Add(Label).EndCodeLine().NewSection().Add(Documentation);

    CompletionItem IScopeable.GetCompletion(DeltinScript deltinScript) => new()
    {
        Label = Name,
        Kind = CompletionItemKind.Property,
        Detail = Label,
        Documentation = Extras.GetMarkupContent(Documentation.ToString())
    };
}

/// <summary>Where the game uses the queries, for the editor's QUERIES card (UiCompile): each use's type, query and place.</summary>
public class EntityQueriesComponent : IComponent
{
    public readonly record struct Use(CodeType Type, string Query, ScriptFile Script, DocRange Range)
    {
        /// <summary>Whether it is a use of a query of <paramref name="type"/>: each place code names a class can have
        /// its own instance of it, so classes are told apart by what declares them.</summary>
        public bool IsOf(CodeType type) => Type is ClassType classType && type is ClassType otherClass
            ? classType.Provider == otherClass.Provider
            : Type == type;
    }

    readonly List<Use> _uses = new();
    public IReadOnlyList<Use> Uses => _uses;

    public void Init(DeltinScript deltinScript) { }

    public void Add(CodeType type, string query, ScriptFile script, DocRange range)
    {
        if (!_uses.Any(use => use.Script == script && use.Range.Start.Equals(range.Start)))
            _uses.Add(new(type, query, script, range));
    }
}
