using System;
using System.Linq;
using System.Collections.Generic;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Variables.VanillaLink;

namespace Deltin.Deltinteger.Parse
{
    public class StructAssigner : IGettableAssigner
    {
        readonly StructSlot[] _structSlots;
        readonly StructAssigningAttributes _attributes;
        readonly bool _isArray;

        public StructAssigner(StructInstance structInstance, StructAssigningAttributes attributes, bool isArray)
        {
            _structSlots = structInstance.GetSlots();
            _attributes = attributes;
            _isArray = isArray;
        }

        public StructAssigner(StructSlot[] slots, StructAssigningAttributes attributes, bool isArray)
        {
            _structSlots = slots;
            _attributes = attributes;
            _isArray = isArray;
        }

        public GettableAssignerResult GetResult(GettableAssignerValueInfo info)
        {
            IStructValue initialValue = null;

            // When targetting a vanilla workshop variable, use this instead of the VarCollection.
            var vanillaLinkRetriever = _attributes.TargetVariable?.GetLinkRetriever(info.ActionSet);

            // Set the initial value.
            // If an initial value is provided, use that.
            if (info.InitialValueOverride != null)
                initialValue = StructHelper.ExtractStructValue(info.InitialValueOverride);
            // Otherwise, use the default initial value if it exists.
            else if (_attributes.DefaultValue != null)
                initialValue = StructHelper.ExtractStructValue(_attributes.DefaultValue.GetDefaultValue(info.ActionSet));
            // 'initialValue' may still be null.

            bool inline = info.Inline || _attributes.StoreType == StoreType.None;

            var values = new Dictionary<string, IGettable>();
            foreach (var var in _structSlots)
                // Get the child gettable.
                values.Add(
                    var.Name,
                    var.GetAssigner(new(info.ActionSet, _attributes.Name + "_", _attributes.Persist, IGetLinkedVariableAssigner.From(vanillaLinkRetriever)))
                        .GetValue(new GettableAssignerValueInfo(
                            actionSet: info.ActionSet,
                            setInitialValue: info.SetInitialValue,
                            initialValue: initialValue?.GetValue(var.Name),
                            inline: inline,
                            indexReferenceCreator: info.IndexReferenceCreator,
                            isGlobal: info.IsGlobal,
                            isRecursive: info.IsRecursive,
                            forceNonpersistentClear: info.ForceNonpersistentClear)));

            var result = new StructAssignerValue(values);
            return new GettableAssignerResult(result, result);
        }

        public LinkedStructValue GetValues(ActionSet actionSet)
        {
            // Create an array linking variable names and their values.
            var values = new Dictionary<string, IWorkshopTree>();

            // Link the variable values to their names.
            foreach (var variable in _structSlots)
                values.Add(variable.Name, variable.GetAssigner(new(actionSet)).GetValue(new GettableAssignerValueInfo(actionSet) { Inline = true }).GetVariable());

            return new LinkedStructValue(values);
        }

        public IGettable AssignClassStacks(GetClassStacks info)
        {
            if (_attributes.StoreType == StoreType.None)
                return null;

            int offset = info.StackOffset;
            var values = new Dictionary<string, IGettable>();
            foreach (var var in _structSlots)
            {
                var assigner = var.GetAssigner(default);
                var stack = assigner.AssignClassStacks(new GetClassStacks(info.StackData, offset));
                if (stack != null)
                {
                    values.Add(var.Name, stack);
                    offset += assigner.StackDelta();
                }
            }

            return new StructAssignerValue(values);
        }

        public int StackDelta()
        {
            if (_attributes.StoreType == StoreType.None)
                return 0;

            int delta = 0;
            for (int i = 0; i < _structSlots.Length; i++)
                delta += _structSlots[i].GetAssigner(default).StackDelta();
            return delta;
        }

        public IGettable Unfold(IUnfoldGettable unfolder)
        {
            var values = new Dictionary<string, IGettable>();
            foreach (var var in _structSlots)
                values.Add(var.Name, var.GetAssigner(default).Unfold(unfolder));

            return new StructAssignerValue(values);
        }

        public (IWorkshopTree Value, bool HasDefault) GetInitialValue(GettableAssignerValueInfo info, IGettable bonusRegister)
        {
            // If an initial value is provided, use that.
            if (info.InitialValueOverride != null)
                return (StructHelper.ExtractStructValue(info.InitialValueOverride), true);
            // Otherwise, use the default initial value if it exists.
            else if (_attributes.DefaultValue != null)
                return (StructHelper.ExtractStructValue(_attributes.DefaultValue.GetDefaultValue(info.ActionSet)), true);

            // Without a value of its own, the struct's variables can still have starting values ("public T[] Items = [];").
            // A global or player variable of the struct's type gets them through GetResult; this is how a class field of
            // the struct's type gets them when its object is made, instead of keeping what a deleted object left in its slot.
            var slotValues = new Dictionary<string, IWorkshopTree>();
            bool anySlotDefault = false;
            foreach (var slot in _structSlots)
            {
                var (slotValue, slotHasDefault) = slot.GetAssigner(default).GetInitialValue(info, null);
                anySlotDefault |= slotHasDefault;
                slotValues.Add(slot.Name, slotValue ?? Element.Num(0));
            }
            return anySlotDefault ? (new LinkedStructValue(slotValues), true) : (null, false);
        }
    }

    public readonly record struct StructSlot(string Name, Func<GetVariablesAssigner, IGettableAssigner> GetAssigner);

    public struct StructAssigningAttributes
    {
        public string Name;
        public StoreType StoreType;
        public IVariableDefault DefaultValue;
        public bool Persist;
        public IGetLinkedVariableAssigner TargetVariable;

        public StructAssigningAttributes(AssigningAttributes attributes)
        {
            Name = attributes.Name;
            StoreType = attributes.StoreType;
            DefaultValue = attributes.DefaultValue;
            Persist = attributes.Persist;
            TargetVariable = attributes.TargetVariable;
        }
    }

    class StructAssignerValue : IGettable, IStructValue
    {
        private readonly Dictionary<string, IGettable> _children;
        IWorkshopTree IStructValue.GetValue(string variableName) => _children[variableName].GetVariable();
        IGettable IStructValue.GetGettable(string variableName) => _children[variableName];

        public StructAssignerValue(Dictionary<string, IGettable> children)
        {
            _children = children;
        }

        // *** IGettable ***

        // Encode target player into struct.
        IWorkshopTree IGettable.GetVariable(Element eventPlayer) => eventPlayer is null ? this : new TargetPlayerStruct(eventPlayer, this);

        void IGettable.Set(ActionSet actionSet, IWorkshopTree value, Element target, Element[] index) =>
            SetValues(actionSet, ReadFirst(actionSet, StructHelper.ExtractStructValue(KeepIndexes(actionSet, value)), target, index, true), target, index);

        /// <summary>Sets each value. A struct inside this one is set the same way, what it reads already read first.</summary>
        void SetValues(ActionSet actionSet, IStructValue structValue, Element target, Element[] index)
        {
            foreach (var child in _children)
                if (child.Value is StructAssignerValue inner)
                    inner.SetValues(actionSet, StructHelper.ExtractStructValue(inner.KeepIndexes(actionSet, structValue.GetValue(child.Key))), target, index);
                else
                    child.Value.Set(actionSet, structValue.GetValue(child.Key), target, index);
        }

        /// <summary>A filtered or sorted struct array keeps its indexes in a variable before its values are set one by
        /// one: in 'list = list.Filter(...)' the first one set would change the indexes the others are picked by.</summary>
        IWorkshopTree KeepIndexes(ActionSet actionSet, IWorkshopTree value) =>
            value is IndexedStructArray indexed && _children.Count > 1 ? indexed.KeepIndexes(actionSet) : value;

        void IGettable.Modify(ActionSet actionSet, Operation operation, IWorkshopTree value, Element target, Element[] index)
        {
            switch (operation)
            {
                case Operation.RemoveFromArrayByIndex:
                    // The same index for each array. One that reads them is worked out first, as they shrink one by one:
                    // pairs.ModRemoveByIndex(pairs.Length - 1) would take the last 'a', then the 'b' before the last.
                    if (LeafGettables().SkipLast(1).Any(leaf => leaf.GetWorkshopVariablePosition() is WorkshopVariablePosition position && Reads(value, position, index)))
                        value = Keep(actionSet, value);

                    foreach (var child in _children)
                        child.Value.Modify(actionSet, operation, value, target, index);
                    break;

                default:
                    var structValue = ReadFirst(actionSet, StructHelper.ExtractStructValue(KeepIndexes(actionSet, value)), target, index, false);

                    foreach (var child in _children)
                        child.Value.Modify(actionSet, operation, structValue.GetValue(child.Key), target, index);
                    break;
            }
        }

        void IGettable.Push(ActionSet actionSet, IWorkshopTree value)
        {
            var structValue = ReadFirst(actionSet, StructHelper.ExtractStructValue(value), null, null, false);

            foreach (var child in _children)
                child.Value.Push(actionSet, structValue.GetValue(child.Key));
        }

        /// <summary>
        /// The values are set one by one, so a value that reads a variable set before it would read the new value:
        /// 'range = (range.high, range.low)' sets range_low first, then range_high to range_low, which is already the new
        /// one. Such values are kept in variables of their own before anything is set; when no value reads one, the
        /// struct is set as it always was. 'setting' is false for a modify or push: a value set to itself (what
        /// 'stats with { ... }' gives the values it doesn't change) changes nothing, but one appended to itself does.
        /// </summary>
        IStructValue ReadFirst(ActionSet actionSet, IStructValue value, Element target, Element[] index, bool setting)
        {
            var leaves = new List<(string Path, IGettable Gettable, IWorkshopTree Value)>();
            if (!CollectLeaves(value, "", leaves))
                return value;

            var written = new List<WorkshopVariablePosition>();
            Dictionary<string, IWorkshopTree> kept = null;
            foreach (var (path, gettable, leafValue) in leaves)
            {
                if (written.Any(position => Reads(leafValue, position, index)))
                    (kept ??= new())[path] = Keep(actionSet, leafValue);

                if (gettable.GetWorkshopVariablePosition() is WorkshopVariablePosition position && !(setting && SetsItself(gettable, leafValue, target, index)))
                    written.Add(position);
            }
            return kept is null ? value : Rebuild(value, "", kept);
        }

        /// <summary>The values to set, in the order they are set, with where each goes. False when one can't be followed
        /// (a filtered struct array inside the struct), and the struct is set as before.</summary>
        bool CollectLeaves(IStructValue value, string path, List<(string Path, IGettable Gettable, IWorkshopTree Value)> leaves)
        {
            foreach (var child in _children)
            {
                var childValue = value.GetValue(child.Key);
                if (child.Value is StructAssignerValue inner)
                {
                    if (childValue is not IStructValue innerValue || childValue is IndexedStructArray || !inner.CollectLeaves(innerValue, path + "." + child.Key, leaves))
                        return false;
                }
                else
                    leaves.Add((path + "." + child.Key, child.Value, childValue));
            }
            return true;
        }

        /// <summary>The struct value with the kept values in place of those that read a variable set before them.</summary>
        IStructValue Rebuild(IStructValue value, string path, Dictionary<string, IWorkshopTree> kept)
        {
            var values = new Dictionary<string, IWorkshopTree>();
            foreach (var child in _children)
            {
                var childValue = value.GetValue(child.Key);
                string childPath = path + "." + child.Key;
                values.Add(child.Key, child.Value is StructAssignerValue inner ? inner.Rebuild((IStructValue)childValue, childPath, kept)
                    : kept.TryGetValue(childPath, out var keptValue) ? keptValue : childValue);
            }
            return new LinkedStructValue(values);
        }

        /// <summary>Where each value goes, in the order they are set.</summary>
        internal IEnumerable<IGettable> LeafGettables() => _children.Values.SelectMany(child => child is StructAssignerValue inner ? inner.LeafGettables() : [child]);

        /// <summary>The value, worked out now into a variable of its own.</summary>
        internal static IWorkshopTree Keep(ActionSet actionSet, IWorkshopTree value)
        {
            var kept = actionSet.VarCollection.Assign("_structValue", actionSet.IsGlobal, true);
            actionSet.AddAction(kept.SetVariable((Element)value));
            return kept.Get();
        }

        /// <summary>Whether setting the value changes nothing: it is what the variable holds (IndexReference.Set then
        /// sets nothing).</summary>
        internal static bool SetsItself(IGettable gettable, IWorkshopTree value, Element target, Element[] index)
        {
            var current = gettable.GetVariable(target);
            foreach (var at in index ?? [])
                current = Element.ValueInArray(current, at);
            return current.EqualTo(value);
        }

        /// <summary>Whether the value reads the variable a value is set in. Another constant slot of the same array doesn't
        /// count: an extended variable reading another, Value In Array(Global Variable(collection), 5) for slot 3.</summary>
        internal static bool Reads(IWorkshopTree value, WorkshopVariablePosition position, Element[] index) =>
            Reads(value, position.WorkshopVariable, (position.Index ?? []).Concat(index ?? []).FirstOrDefault() as NumberElement);

        static bool Reads(IWorkshopTree value, WorkshopVariable variable, NumberElement slot) => value switch
        {
            WorkshopVariable read => read.EqualTo(variable),
            Element { Function.Name: "Value In Array", ParameterValues: [Element { Function.Name: "Global Variable" or "Player Variable" } array, NumberElement other] }
                when slot is not null && other.Value != slot.Value && array.ParameterValues.LastOrDefault() is WorkshopVariable read && read.EqualTo(variable) => false,
            Element element => element.ParameterValues?.Any(parameter => parameter is not null && Reads(parameter, variable, slot)) ?? false,
            _ => false
        };

        void IGettable.Pop(ActionSet actionSet)
        {
            foreach (var child in _children)
                child.Value.Pop(actionSet);
        }

        IGettable IGettable.ChildFromClassReference(IWorkshopTree reference)
        {
            var values = new Dictionary<string, IGettable>();

            foreach (var child in _children)
                values.Add(child.Key, child.Value.ChildFromClassReference(reference));

            return new StructAssignerValue(values);
        }

        bool IGettable.CanBeSet() => _children.All(c => c.Value.CanBeSet());

        // *** IStructValue ***
        IWorkshopTree IStructValue.GetArbritraryValue() => GetArbritraryGettable().GetVariable();

        IWorkshopTree[] IStructValue.GetAllValues() => GetAllValuesWithTarget(null);

        private IGettable GetArbritraryGettable() => _children.First().Value;
        private IWorkshopTree[] GetAllValuesWithTarget(Element target) => IStructValue.ExtractAllValues(_children.Select(child => child.Value.GetVariable(target)));

        public WorkshopVariablePosition? GetWorkshopVariablePosition() => null;

        public string[] GetNames() => _children.Keys.ToArray();

        /// <summary>Targets a player struct variable with a known player.</summary>
        public class TargetPlayerStruct(Element target, StructAssignerValue parent) : IStructValue, IGettable
        {
            readonly StructAssignerValue _parent = parent;
            readonly Element _target = target;
            readonly IGettable _parentGettable = parent;

            // Wrap the parent with the known target.
            public IWorkshopTree[] GetAllValues() => _parent.GetAllValuesWithTarget(this._target);
            public IWorkshopTree GetArbritraryValue() => _parent.GetArbritraryGettable().GetVariable(_target);
            public IGettable GetGettable(string variableName) => StructHelper.AddTargetToGettable(_parent._children[variableName], _target);
            public IWorkshopTree GetValue(string variableName) => _parent._children[variableName].GetVariable(_target);
            public string[] GetNames() => _parent.GetNames();

            bool IGettable.CanBeSet()
            {
                throw new NotImplementedException();
            }

            // Implement IGettable through parent.
            IWorkshopTree IGettable.GetVariable(Element eventPlayer)
                => _parentGettable.GetVariable(eventPlayer ?? _target);
            void IGettable.Set(ActionSet actionSet, IWorkshopTree value, Element target, params Element[] index)
                => _parentGettable.Set(actionSet, value, target ?? _target, index);
            void IGettable.Modify(ActionSet actionSet, Operation operation, IWorkshopTree value, Element target, params Element[] index)
                => _parentGettable.Modify(actionSet, operation, value, target ?? _target, index);
            void IGettable.Pop(ActionSet actionSet)
                => _parentGettable.Pop(actionSet);
            void IGettable.Push(ActionSet actionSet, IWorkshopTree value)
                => _parentGettable.Push(actionSet, value);
            IGettable IGettable.ChildFromClassReference(IWorkshopTree reference)
                => _parentGettable.ChildFromClassReference(reference);
            WorkshopVariablePosition? IGettable.GetWorkshopVariablePosition()
                => _parentGettable.GetWorkshopVariablePosition();
        }
    }

    /*
    Hierarchy tree for struct types.

    IStructValue    - An interface that represents any type of struct value.
        StructArray    - Creates an array of struct values.
        ValueInStructArray    - Gets a value in a struct array.
        IInlineStructDictionary    - A dictionary linking variable names and values.
            (LinkedStructAssigner)    - Default IInlineStructDictionary implementation.
            IAssignedStructDictionary    - A dictionary linking variable names and workshop variables.
                (StructAssignerValue)    - Assigns struct to workshop variables. Default IAssignedStructDictionary implementation.
    */

    /// <summary>Represents a struct value or a struct array.</summary>
    public interface IStructValue : IWorkshopTree
    {
        IWorkshopTree GetValue(string variableName);
        IGettable GetGettable(string variableName);
        IWorkshopTree GetArbritraryValue();
        IWorkshopTree[] GetAllValues();
        IWorkshopTree[] GetValues() => GetNames().Select(n => GetValue(n)).ToArray();
        string[] GetNames();
        BridgeGetStructValue Bridge(Func<BridgeArgs, IWorkshopTree> bridge) => new BridgeGetStructValue(this, bridge);
        BridgeGetStructValue BridgeArbritrary(Func<IWorkshopTree, IWorkshopTree> bridge) => Bridge(b => bridge(b.Value));
        bool IWorkshopTree.EqualTo(IWorkshopTree other)
        {
            if (other is not IStructValue otherStruct)
                return false;

            var values = GetAllValues();
            var otherValues = otherStruct.GetAllValues();

            return values.Length == otherValues.Length && values.Zip(otherValues).All(compare => compare.First.EqualTo(compare.Second));
        }
        void IWorkshopTree.ToWorkshop(WorkshopBuilder b, ToWorkshopContext context) => AsUnparalleled().ToWorkshop(b, context);
        IWorkshopTree AsUnparalleled() => Element.CreateArray(GetValues());

        /// <summary>Flattens structs within an array of workshop values.</summary>
        public static IWorkshopTree[] ExtractAllValues(IEnumerable<IWorkshopTree> children)
        {
            var values = new List<IWorkshopTree>();

            foreach (var child in children)
            {
                if (child is IStructValue structValue)
                    values.AddRange(structValue.GetAllValues());
                else
                    values.Add(child);
            }

            return values.ToArray();
        }

        /// <summary>Steps into a struct to get the specified value. For example, the struct <code>{x: 1, y: { z: 2 }}</code>
        /// with the path <code>"y", "z"</code> will return 2.</summary>
        public static IWorkshopTree GetValueWithPath(IStructValue structValue, IEnumerable<string> path)
        {
            IWorkshopTree current = structValue;
            foreach (var step in path)
                current = ((IStructValue)current).GetValue(step);

            return current;
        }
    }

    /// <summary>Struct variables linked to workshop values.</summary>
    public class LinkedStructValue : IStructValue
    {
        public Dictionary<string, IWorkshopTree> Values { get; }
        public IWorkshopTree GetValue(string variableName) => Values[variableName];
        public IWorkshopTree GetArbritraryValue() => Values.First().Value;
        public IWorkshopTree[] GetAllValues() => IStructValue.ExtractAllValues(Values.Select(v => v.Value));
        public IGettable GetGettable(string variableName) => new WorkshopElementReference(Values[variableName]);

        public LinkedStructValue(Dictionary<string, IWorkshopTree> values)
        {
            Values = values;
        }

        public string[] GetNames() => Values.Keys.ToArray();
    }

    /// <summary>Represents an array of struct values.</summary>
    public class StructArray : IStructValue
    {
        public IStructValue[] Children { get; }

        public StructArray(IStructValue[] children)
        {
            Children = children;
        }

        public IWorkshopTree GetValue(string variableName)
        {
            // Check if we need to do an array subsection.
            if (Children.Any(child => child.GetValue(variableName) is IStructValue))
            {
                // If we do, create a new StructArray with the target variable.
                // This will convert the data structure like so:
                //
                // variableName == 'b'
                //   [{a: 0, b: {c: 0}}, {a: 0, b: {c: 0}}]
                //   to
                //   [b: {c: 0}, b: {c: 0}]
                var childrenAsSubstructList = Children.Select(c => StructHelper.ExtractStructValue(c.GetValue(variableName))).ToArray();
                return new StructArray(childrenAsSubstructList);
            }

            // Otherwise, create a normal workshop array.
            return Element.CreateArray(Children.Select(c => c.GetValue(variableName)).ToArray());
        }

        public IGettable GetGettable(string variableName) => new WorkshopElementReference(GetValue(variableName));
        public IWorkshopTree GetArbritraryValue()
        {
            // Shouldn't be possible, but just in case.
            if (Children.Length == 0) return Element.EmptyArray();
            return GetAllValues()[0];
        }
        public IWorkshopTree[] GetAllValues()
        {
            // This isn't possible, but if it was, we would return an empty array.
            if (Children.Length == 0) return new IWorkshopTree[0];

            // The first child is used as a reference for the other children, 'Children[x].GetAllValues().Length' will all equal the same thing.
            var primaryStructValues = Children[0].GetAllValues();
            // The number of values in each array.
            int valueCount = primaryStructValues.Length;
            // The number of arrays.
            int arrayCount = Children.Length;

            // 'transposed' is the struct values shifted into their respective arrays.
            // The data we recieve from the children's GetAllValues will look something like this:
            // [x1, y1], [x2, y2]
            // We want to change that into:
            // [x1, x2], [y1, y2]
            var transposed = new IWorkshopTree[valueCount, arrayCount];

            // Add the primary values (Children[0]).
            for (int v = 0; v < valueCount; v++)
                transposed[v, 0] = primaryStructValues[v];

            // Add other values. Start at 1 since 0 was added earlier.
            for (int c = 1; c < arrayCount; c++)
            {
                var childValues = Children[c].GetAllValues();
                for (int v = 0; v < valueCount; v++)
                    transposed[v, c] = childValues[v];
            }

            // 'transposed' is now a 2d array where the first dimension represents the workshop array
            // and the second dimension represents that array's values.

            // Return transposed converted to a range of workshop arrays.
            var arrays = new IWorkshopTree[valueCount];
            for (int v = 0; v < valueCount; v++)
            {
                // Convert the v'th dimension into its own array.
                var array = new IWorkshopTree[arrayCount];
                for (int a = 0; a < arrayCount; a++)
                    array[a] = transposed[v, a];

                // Turn that array into a singular element.
                arrays[v] = Element.CreateArray(array);
            }

            return arrays;
        }

        public string[] GetNames() => Children.Length == 0 ? null : Children[0].GetNames();

        IWorkshopTree IStructValue.AsUnparalleled() => Element.CreateArray(Children.Select(c => c.AsUnparalleled()).ToArray());
    }

    /// <summary>Gets a value in a struct array by an index.</summary>
    public class ValueInStructArray : IStructValue
    {
        private readonly IStructValue _structValue;
        private readonly IWorkshopTree _index;

        public ValueInStructArray(IStructValue structValue, IWorkshopTree index)
        {
            _structValue = structValue;
            _index = index;
        }

        public IWorkshopTree GetValue(string variableName)
        {
            // Get the struct value.
            var value = _structValue.GetValue(variableName);
            return StructHelper.ValueInArray(value, _index);
        }

        public IGettable GetGettable(string variableName) => _structValue.GetGettable(variableName).ChildFromClassReference(_index);
        public IWorkshopTree GetArbritraryValue() => _structValue;
        public IWorkshopTree[] GetAllValues() => _structValue.GetAllValues().Select(value => Element.ValueInArray(value, _index)).ToArray();
        public string[] GetNames() => _structValue.GetNames();
    }

    /// <summary>Applies a modification to a struct value.</summary>
    public class BridgeGetStructValue : IStructValue
    {
        private readonly IStructValue _structValue;
        private readonly Func<BridgeArgs, IWorkshopTree> _bridge;
        readonly IEnumerable<string> _path;

        public BridgeGetStructValue(IStructValue structValue, Func<BridgeArgs, IWorkshopTree> bridge, IEnumerable<string> path = null)
        {
            _structValue = structValue;
            _bridge = bridge;
            _path = path ?? Enumerable.Empty<string>();
        }

        public IWorkshopTree GetValue(string variableName)
        {
            // Get the struct value.
            var value = _structValue.GetValue(variableName);

            var newPath = _path.Append(variableName);

            // Check if we need to do a subsection.
            if (value is IStructValue subvalue)
                return new BridgeGetStructValue(subvalue, _bridge, newPath);

            return _bridge(new BridgeArgs(value, newPath));
        }

        public IWorkshopTree GetWorkshopValue()
        {
            IWorkshopTree current = _structValue;
            while (current is IStructValue structValue)
                current = structValue.GetArbritraryValue();

            return _bridge(new BridgeArgs(current));
        }

        public IGettable GetGettable(string variableName) => new WorkshopElementReference(GetValue(variableName));
        // The first value, bridged: a bridge can give another array (a Map's values, a Slice), so the value before it
        // can't stand for it ('pairs.Map(pair => (pair.b, pair.a)).Length' counted the struct the lambda gives).
        public IWorkshopTree GetArbritraryValue() => _structValue.GetNames().FirstOrDefault() is string first ? GetValue(first) : _structValue;
        public IWorkshopTree[] GetAllValues() => _structValue.GetAllValues().Select(v => _bridge(new BridgeArgs(v))).ToArray();
        public string[] GetNames() => _structValue.GetNames();
    }

    /// <summary>Arguments from bridging struct values.</summary>
    public struct BridgeArgs
    {
        /// <summary>The bridge's workshop value to be modified by the receiver.</summary>
        public IWorkshopTree Value;
        /// <summary>The path used to obtain the value.</summary>
        public IEnumerable<string> Path;

        public BridgeArgs(IWorkshopTree value, IEnumerable<string> path)
        {
            Value = value;
            Path = path;
        }

        public BridgeArgs(IWorkshopTree value)
        {
            Value = value;
            Path = null;
        }
    }

    /// <summary>Represents a struct array converted into a single array of indices with the same length of the struct array.</summary>
    class IndexedStructArray : IStructValue
    {
        public IStructValue StructArray { get; }
        public Element IndexedArray { get; private set; }
        readonly bool _operationModifiesLength;

        public IndexedStructArray(IStructValue structArray, Element indexedArray, bool operationModifiesLength)
        {
            StructArray = structArray;
            IndexedArray = indexedArray;
            _operationModifiesLength = operationModifiesLength;
        }

        public IWorkshopTree GetArbritraryValue() => StructArray;
        public IGettable GetGettable(string variableName) => new WorkshopElementReference(IndexedArray);
        public IWorkshopTree[] GetAllValues() => throw new NotImplementedException();

        /// <summary>The struct array the indexes pick out, whole: each value's array in the indexes' order, as
        /// 'Mapped Array(indexes, values[Current Array Element])'. Storing a filtered or sorted struct array needs it
        /// (StructHelper.ExtractStructValue); GetValue gives the values the indexes pick from.</summary>
        public IStructValue Whole() => Whole(StructArray);

        IStructValue Whole(IStructValue structArray)
        {
            var values = new Dictionary<string, IWorkshopTree>();
            foreach (var name in structArray.GetNames())
            {
                var value = structArray.GetValue(name);
                values.Add(name, value is IStructValue inner ? Whole(inner) : Element.Map(IndexedArray, Element.ValueInArray(value, Element.ArrayElement())));
            }
            return new LinkedStructValue(values);
        }

        /// <summary>The same struct array, its indexes worked out once into a variable.</summary>
        public IndexedStructArray KeepIndexes(ActionSet actionSet)
        {
            var kept = actionSet.VarCollection.Assign("_structIndexes", actionSet.IsGlobal, true);
            actionSet.AddAction(kept.SetVariable(IndexedArray));
            return new IndexedStructArray(StructArray, kept.Get(), _operationModifiesLength);
        }

        public IWorkshopTree GetValue(string variableName)
        {
            // Get the struct value.
            var value = StructArray.GetValue(variableName);

            // Check if we need to do a subsection.
            if (value is IStructValue subvalue)
                return new IndexedStructArray(subvalue, IndexedArray, _operationModifiesLength);

            return value;
        }

        public void AppendModification(Func<(IStructValue structArray, Element indexArray), Element> append) =>
            IndexedArray = append((new ValueInStructArray(StructArray, Element.ArrayElement()), IndexedArray));

        // Hook the bridge so that it is being used with the indexed array rather than the struct value 'v'.
        public BridgeGetStructValue Bridge(Func<BridgeArgs, IWorkshopTree> bridge) => new BridgeGetStructValue(this, v => Element.ValueInArray(v.Value, bridge(new BridgeArgs(IndexedArray))));
        public BridgeGetStructValue BridgeArbritrary(Func<IWorkshopTree, IWorkshopTree> bridge)
        {
            // In typical scenarios, this will equal true.
            if (_operationModifiesLength)
                return new BridgeGetStructValue(this, v => bridge(IndexedArray));

            // It is completely useless for the user to do something like this, but if an arbritrary value is needed and
            // the length won't change, we can optimize and just use the original array.
            return new BridgeGetStructValue(this, b => bridge(b.Value));
        }

        public string[] GetNames() => StructArray.GetNames();
    }
}