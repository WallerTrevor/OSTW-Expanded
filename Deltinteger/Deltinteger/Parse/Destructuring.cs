#nullable enable

using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Parse.Tuples;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse.Destructure;

/*
Destructuring: a tuple taken apart into variables (backlog #33, with tuples, #14).

    (x, y) = (y, x);                            a swap
    (Number health, Vector at) = Strongest();   two new variables
    define (health, at) = Strongest();          the same, with the tuple's types
    (Number health, at) = Strongest();          a new variable and one that exists
    (health, _) = Strongest();                  _ skips a value ('Number _' checks its type)
    ((a, b), c) = Nested();                     a tuple in a tuple, taken apart too
    foreach ((Number id, Vector at) in pairs)   each value of an array of tuples, taken apart

A record is taken apart the same way, its values in the order it declares them: (Number hp, Number speed) = stats.

Every value on the right is worked out before anything is set, then the variables are set one by one, left to right,
each with its own Set Variable action: what you'd write by hand. So a value that reads a variable set before it would
read the new value; like a struct set (StructAssigner's ReadFirst), only such a value is kept first, in a variable of
its own: a swap costs one action more than its two sets, and (x, y) = Find() none. A variable's own parts are worked out
when it is set, so (i, list[i]) = (1, 5) sets list[1]. A property's set can change anything, so every value after one
that isn't constant is kept first.

A foreach that takes its values apart has no variable of its own: each name reads its value in the array.
*/

/// <summary>A tuple taken apart: <c>(x, y) = value;</c>, <c>(Number health, Vector at) = value;</c>, <c>define (health, at) = value;</c>.</summary>
class DestructuringAction : IStatement
{
    readonly Pattern _pattern;
    readonly IExpression _value;
    string? _comment;

    public DestructuringAction(ParseInfo parseInfo, Scope scope, Destructuring syntax)
    {
        // The variables that exist first, then the value, which is expected to fit them: a tuple value's lambdas and
        // struct values get their types from them.
        _pattern = new Pattern(parseInfo, scope, syntax.Pattern, syntax.Define is not null, inForeach: false);
        _value = parseInfo.SetExpectType(_pattern.ExpectedType(parseInfo)).GetExpression(scope, syntax.Value);

        if (syntax.AssignmentToken is not null && syntax.AssignmentToken.TokenType != TokenType.Equal)
            parseInfo.Script.Diagnostics.Error($"Only = takes a tuple apart: {syntax.AssignmentToken.Text} can't", syntax.AssignmentToken.Range);

        // Then the new variables: the value can't read them. A variable that doesn't exist has an error already.
        var valueType = MissingVariable.Is(_value) ? parseInfo.TranslateInfo.Types.Unknown() : _value.Type();
        _pattern.Bind(parseInfo, valueType, _value as TupleAction, syntax.Value?.Range ?? syntax.Range);
        parseInfo.NotifyCreatesAction(syntax.Range);
    }

    public void Translate(ActionSet actionSet)
    {
        actionSet = actionSet.SetNextComment(_comment);

        // The variables' own parts (an index, the object a field is in) that run actions, then the value, as an
        // assignment does.
        var elements = new Dictionary<Target, VariableElements>();
        _pattern.ParseElements(actionSet, elements);
        var value = _value.Parse(actionSet);

        // What each variable is given, left to right.
        var leaves = new List<(Target Target, IWorkshopTree Value)>();
        _pattern.Collect(value, leaves);

        // Every value is worked out before anything is set: one that reads a variable set before it is kept first.
        var written = new List<WorkshopVariablePosition>();
        bool anything = false;
        var values = new IWorkshopTree[leaves.Count];
        for (int i = 0; i < leaves.Count; i++)
        {
            values[i] = KeepIfRead(actionSet, leaves[i].Value, written, anything);
            anything |= leaves[i].Target.Writes(elements, values[i], written);
        }

        // Then each is set.
        for (int i = 0; i < leaves.Count; i++)
            leaves[i].Target.Set(actionSet, elements, values[i]);
    }

    public void OutputComment(FileDiagnostics diagnostics, DocRange range, string comment) => _comment = comment;

    /// <summary>The value, or what is kept of it: worked out now into a variable when it reads one in
    /// <paramref name="written"/> (or, after a property's set, anything that isn't constant). A struct value keeps the
    /// values in it that do.</summary>
    static IWorkshopTree KeepIfRead(ActionSet actionSet, IWorkshopTree value, List<WorkshopVariablePosition> written, bool anything)
    {
        if (written.Count == 0 && !anything)
            return value;

        switch (value)
        {
            // A filtered or sorted struct array: whole, when what it picks from changes.
            case IndexedStructArray indexed:
                var whole = indexed.Whole();
                var keptWhole = KeepIfRead(actionSet, whole, written, anything);
                return ReferenceEquals(keptWhole, whole) ? value : keptWhole;

            case IStructValue structValue:
                if (structValue.GetNames() is not string[] names)
                    return value;
                var values = new Dictionary<string, IWorkshopTree>();
                bool changed = false;
                foreach (var name in names)
                {
                    var child = structValue.GetValue(name);
                    var kept = KeepIfRead(actionSet, child, written, anything);
                    changed |= !ReferenceEquals(kept, child);
                    values.Add(name, kept);
                }
                return changed ? new LinkedStructValue(values) : value;

            case Element element when anything ? !IsConstant(element) : written.Any(position => StructAssignerValue.Reads(element, position, null)):
                return StructAssignerValue.Keep(actionSet, element);

            default:
                return value;
        }
    }

    /// <summary>Whether a property's set can't change the value: a number, a text, true, a vector of such values...</summary>
    static bool IsConstant(IWorkshopTree value) => value switch
    {
        NumberElement or StringElement => true,
        Element { Function.Name: "True" or "False" or "Null" or "Vector" or "Custom String" or "String" or "Empty Array" or "Array"
            or "Up" or "Down" or "Left" or "Right" or "Forward" or "Backward" } element => element.ParameterValues?.All(parameter => parameter is null || IsConstant(parameter)) ?? true,
        _ => false
    };
}

/// <summary>The parentheses a tuple is taken apart into: a target for each of its values.</summary>
class Pattern : Target
{
    readonly Target[] _items;
    readonly DestructuringPattern _syntax;
    /// <summary>The keys of the tuple's (or record's) values, in order, once its type is known.</summary>
    string[] _keys = [];

    /// <param name="documentation">What the new names' hovers say, if anything (a rule template's names).</param>
    public Pattern(ParseInfo parseInfo, Scope scope, DestructuringPattern syntax, bool namesOnly, bool inForeach, MarkupBuilder? documentation = null) : base(syntax.Range)
    {
        _syntax = syntax;
        _items = syntax.Elements.Select(element => From(parseInfo, scope, element, namesOnly, inForeach, documentation)).ToArray();
        for (int i = 0; i < _items.Length; i++)
            _items[i].Position = i;
    }

    static Target From(ParseInfo parseInfo, Scope scope, DestructuringElement element, bool namesOnly, bool inForeach, MarkupBuilder? documentation)
    {
        if (element.Nested is not null)
            return new Pattern(parseInfo, scope, element.Nested, namesOnly, inForeach, documentation);
        if (element.IsSkip)
            return new SkipTarget(parseInfo, scope, element);
        if (element.Name is not null)
            return new NewTarget(parseInfo, scope, element, inForeach, documentation);

        // A foreach takes its values apart into new variables only.
        if (inForeach)
        {
            parseInfo.Script.Diagnostics.Error("A foreach takes its values apart into new variables: give this one a type (Number id), or write define before the parentheses", element.Range);
            return new SkipTarget(parseInfo, scope, element);
        }
        return new SetTarget(parseInfo, scope, element);
    }

    /// <summary>The tuple the value is expected to be: each value's type, when all are known (no 'define', no '_').</summary>
    public CodeType? ExpectedType(ParseInfo parseInfo) => KnownType(parseInfo);

    public override CodeType? KnownType(ParseInfo parseInfo)
    {
        var types = _items.Select(item => item.KnownType(parseInfo)).ToArray();
        if (types.Length < 2 || types.Any(type => type is null))
            return null;
        return parseInfo.TranslateInfo.GetComponent<TupleProviders>().Get(types!, new string?[types.Length]);
    }

    /// <summary>The keys and types of a tuple's or a record's values, in order; null for another type.</summary>
    public static (string Key, CodeType Type)[]? PartsOf(CodeType? type, DeltinScript deltinScript) => type switch
    {
        TupleType tuple => [.. tuple.Generics.Select((generic, index) => (TupleType.Key(index), generic))],
        DefinedStructInstance { Provider.IsRecord: true } record => [.. record.Variables.Select(variable => (variable.Name, variable.CodeType.GetCodeType(deltinScript)))],
        _ => null
    };

    public override void Bind(ParseInfo parseInfo, CodeType? type, IExpression? literal, DocRange valueRange)
    {
        var parts = PartsOf(type, parseInfo.TranslateInfo);
        var literalValues = (literal as TupleAction)?.Values;

        if (parts is null)
        {
            // Another type. Unknown (an error said why) or missing (a type with an error): no error of its own.
            if (type is not null && !CodeTypeHelpers.IsUnknown(type))
                parseInfo.Script.Diagnostics.Error($"Only a tuple or a record can be taken apart: {type.GetName()} is neither", valueRange);
        }
        else if (parts.Length != _items.Length)
            parseInfo.Script.Diagnostics.Error($"{type!.GetName()} has {parts.Length} values, not {_items.Length}: give a variable for each, or _ to skip one", _syntax.Range);
        else
            _keys = parts.Select(part => part.Key).ToArray();

        // The variables are made even when the value doesn't fit, so the code after them doesn't say they are missing.
        for (int i = 0; i < _items.Length; i++)
        {
            bool fits = _keys.Length == _items.Length;
            _items[i].Bind(parseInfo, fits ? parts![i].Type : null,
                fits && literalValues?.Length == _items.Length ? literalValues[i] : null,
                _syntax.Elements[i].Range);
        }
    }

    public override void ParseElements(ActionSet actionSet, Dictionary<Target, VariableElements> elements)
    {
        foreach (var item in _items)
            item.ParseElements(actionSet, elements);
    }

    public override void Collect(IWorkshopTree value, List<(Target, IWorkshopTree)> leaves)
    {
        var structValue = StructHelper.ExtractStructValue(value);
        for (int i = 0; i < _items.Length && i < _keys.Length; i++)
            _items[i].Collect(structValue.GetValue(_keys[i]), leaves);
    }

    public override void AddForeachValues(ActionSet actionSet, IWorkshopTree value)
    {
        var structValue = StructHelper.ExtractStructValue(value);
        for (int i = 0; i < _items.Length && i < _keys.Length; i++)
            _items[i].AddForeachValues(actionSet, structValue.GetValue(_keys[i]));
    }

    public IEnumerable<NewTarget> NewTargets() => _items.SelectMany(item => item switch
    {
        Pattern pattern => pattern.NewTargets(),
        NewTarget newTarget => [newTarget],
        _ => Enumerable.Empty<NewTarget>()
    });
}

/// <summary>Where one value of a tuple goes.</summary>
abstract class Target(DocRange range)
{
    public DocRange Range { get; } = range;
    /// <summary>The position of the value in its tuple, from 0, as a type error names it.</summary>
    public int Position { get; set; } = -1;

    /// <summary>The type the value is expected to be, or null when any is fine.</summary>
    public virtual CodeType? KnownType(ParseInfo parseInfo) => null;

    /// <summary>Checks the value's type against the target, and makes a new variable. <paramref name="type"/> is null
    /// when unknown; <paramref name="literal"/> is the value when it is written in a tuple value, (x, 5).</summary>
    public abstract void Bind(ParseInfo parseInfo, CodeType? type, IExpression? literal, DocRange valueRange);

    public virtual void ParseElements(ActionSet actionSet, Dictionary<Target, VariableElements> elements) { }

    /// <summary>Adds each target with its value, left to right.</summary>
    public virtual void Collect(IWorkshopTree value, List<(Target, IWorkshopTree)> leaves) => leaves.Add((this, value));

    /// <summary>Adds what setting this target writes to <paramref name="written"/>; true when it can write anything.</summary>
    public virtual bool Writes(Dictionary<Target, VariableElements> elements, IWorkshopTree value, List<WorkshopVariablePosition> written) => false;

    public virtual void Set(ActionSet actionSet, Dictionary<Target, VariableElements> elements, IWorkshopTree value) { }

    /// <summary>A foreach's value: each new variable reads its part of it.</summary>
    public virtual void AddForeachValues(ActionSet actionSet, IWorkshopTree value) { }

    protected string Ordinal => Position >= 0 ? TupleType.Ordinal(Position + 1) + " " : "";

    protected static string Article(string name) => "aeiouAEIOU".Contains(name.FirstOrDefault()) ? "an " + name : "a " + name;
}

/// <summary><c>_</c>, or <c>Number _</c> whose type is checked: the value is skipped.</summary>
class SkipTarget : Target
{
    readonly CodeType? _type;
    readonly DocRange? _typeRange;

    public SkipTarget(ParseInfo parseInfo, Scope scope, DestructuringElement syntax) : base(syntax.Range)
    {
        if (syntax.Type is not null && syntax.IsSkip && syntax.Type is not ITypeContextHandler { Infer: true })
        {
            _type = TypeFromContext.GetCodeTypeFromContext(parseInfo, scope, syntax.Type);
            _typeRange = syntax.Type.Range;
        }
    }

    public override CodeType? KnownType(ParseInfo parseInfo) => _type;

    public override void Bind(ParseInfo parseInfo, CodeType? type, IExpression? literal, DocRange valueRange)
    {
        if (_type is not null && type is not null && !CodeTypeHelpers.DoesTypeImplement(_type, type))
            parseInfo.Script.Diagnostics.Error($"The {Ordinal}value is {Article(type.GetName())}, not {Article(_type.GetName())}", _typeRange ?? Range);
    }

    public override void Collect(IWorkshopTree value, List<(Target, IWorkshopTree)> leaves) { }
}

/// <summary>A new variable: <c>Number health</c>, <c>define health</c>, or a name after 'define ('.</summary>
class NewTarget : Target
{
    readonly ParseInfo _parseInfo;
    readonly Scope _scope;
    readonly DestructuringElement _syntax;
    readonly bool _inForeach;
    readonly MarkupBuilder? _documentation;
    /// <summary>The type written, or null for 'define' and a name after 'define (': the value's.</summary>
    readonly CodeType? _written;

    public Var? Variable { get; private set; }

    public NewTarget(ParseInfo parseInfo, Scope scope, DestructuringElement syntax, bool inForeach, MarkupBuilder? documentation = null) : base(syntax.Range)
    {
        _parseInfo = parseInfo;
        _scope = scope;
        _syntax = syntax;
        _inForeach = inForeach;
        _documentation = documentation;
        if (syntax.Type is not null and not ITypeContextHandler { Infer: true })
            _written = TypeFromContext.GetCodeTypeFromContext(parseInfo, scope, syntax.Type);
    }

    public override CodeType? KnownType(ParseInfo parseInfo) => _written;

    public override void Bind(ParseInfo parseInfo, CodeType? type, IExpression? literal, DocRange valueRange)
    {
        var handler = new NewVariableContext(_parseInfo, _syntax, _documentation);
        var variableType = _written ?? type ?? parseInfo.TranslateInfo.Types.Any();
        Variable = _inForeach
            ? new ForeachPartVariable(_scope, handler, variableType).GetVar()
            : new NewVariable(_scope, handler, variableType).GetVar();

        if (_written is not null && type is not null && !CodeTypeHelpers.DoesTypeImplement(_written, type))
            parseInfo.Script.Diagnostics.Error($"The {Ordinal}value is {Article(type.GetName())}, which can't go into {Variable.Name}, {Article(_written.GetName())}", _syntax.Type?.Range ?? Range);
        // A Direction into a Position (Kinds.cs).
        else if (_written is not null)
            Kinds.CheckVariable(parseInfo, Variable.Name, _written, type, literal is not null ? valueRange : _syntax.Type?.Range ?? Range);

        // A value that may be null in a variable without '?'; then what the variable is known to be (NullSafety.cs).
        if (!_inForeach)
            NullSafety.OnDefineValue(parseInfo, Variable, literal, valueRange);
    }

    public override void Set(ActionSet actionSet, Dictionary<Target, VariableElements> elements, IWorkshopTree value)
    {
        // As a declaration does (DefineAction), with the value as its starting value.
        var instance = Variable!.GetInstance(null, actionSet.ThisTypeLinker);
        var gettable = instance.GetAssigner(new(actionSet)).GetValue(new GettableAssignerValueInfo(actionSet) { InitialValueOverride = value });
        actionSet.IndexAssigner.Add(Variable, gettable);
        if (actionSet.IsRecursive)
            actionSet.RecursiveVariableTracker.Add(gettable);
    }

    public override void AddForeachValues(ActionSet actionSet, IWorkshopTree value) => actionSet.IndexAssigner.Add(Variable!, value);
}

/// <summary>A variable that exists: <c>x</c>, <c>Global.x</c>, <c>zombie.hp</c>, <c>list[i]</c>, <c>pair.Item1</c>, or a
/// property, whose set runs.</summary>
class SetTarget : Target
{
    readonly IExpression _expression;
    readonly VariableResolve _resolve;
    readonly CodeType _type;
    readonly DocRange _range;
    /// <summary>A property: its set runs with the value (Properties.cs).</summary>
    Properties.PropertyAssignment? _property;
    PartValue? _propertyValue;

    public SetTarget(ParseInfo parseInfo, Scope scope, DestructuringElement syntax) : base(syntax.Range)
    {
        _range = syntax.Expression.Range;
        _expression = parseInfo.GetExpression(scope, syntax.Expression);
        _resolve = new VariableResolve(parseInfo, new VariableResolveOptions() { ShouldBeSettable = true, AllowProperty = true }, _expression, _range);
        _type = _resolve.SetVariable?.Type() ?? _expression.Type() ?? parseInfo.TranslateInfo.Types.Unknown();
    }

    public override CodeType? KnownType(ParseInfo parseInfo) => _resolve.DoesResolveToVariable ? _type : null;

    public override void Bind(ParseInfo parseInfo, CodeType? type, IExpression? literal, DocRange valueRange)
    {
        if (!_resolve.DoesResolveToVariable)
            return;

        // As an assignment checks it (SetVariableAction).
        if (type is not null && _type.Operations.GetOperation(AssignmentOperator.Equal, type) is null
            && !(_type.Operations.DefaultAssignment && CodeTypeHelpers.IsCompatibleWithAny(_type) && CodeTypeHelpers.IsCompatibleWithAny(type)))
            parseInfo.Script.Diagnostics.Error($"The {Ordinal}value is {Article(type.GetName())}, which can't go into {_resolve.SetVariable!.Calling.Name}, {Article(_type.GetNameOrAny())}", _range);
        // A Direction into a Position (Kinds.cs).
        else
            Kinds.CheckVariable(parseInfo, _resolve.SetVariable!.Calling.Name, _type, type, literal is not null ? valueRange : _range);

        var value = literal ?? new PartValue(type ?? _type);
        _propertyValue = new PartValue(type ?? _type);
        _property = Properties.PropertyAssignment.Create(parseInfo, _resolve, AssignmentOperator.Equal, _propertyValue, _range, _range);

        // A value that may be null into a variable without '?'; then what the variable is known to be (NullSafety.cs).
        NullSafety.OnAssign(parseInfo, _resolve, value, true, literal is not null ? valueRange : _range);

        // An owned field: what it holds, which delete destroys (Destructors.cs). Only a create action written in the
        // tuple value says what that is.
        if (_resolve.SetVariable?.Calling is VariableInstance { Var.Owned: true } owned)
            Destructors.OnOwnedValue(parseInfo, owned.Var, literal, AssignmentOperator.Equal, literal is not null ? valueRange : _range);
    }

    public override void ParseElements(ActionSet actionSet, Dictionary<Target, VariableElements> elements)
    {
        if (_property is null)
            elements[this] = _resolve.ParseElements(actionSet);
    }

    public override bool Writes(Dictionary<Target, VariableElements> elements, IWorkshopTree value, List<WorkshopVariablePosition> written)
    {
        // A property's set can change anything.
        if (_property is not null)
            return true;

        var gettable = elements[this].IndexReference;
        // A struct: each of its variables.
        if (gettable is StructAssignerValue structValue)
        {
            foreach (var leaf in structValue.LeafGettables())
                if (leaf.GetWorkshopVariablePosition() is WorkshopVariablePosition leafPosition)
                    written.Add(leafPosition);
                else
                    return true;
            return false;
        }
        // A value set to itself sets nothing (IndexReference.Set).
        if (value is Element && StructAssignerValue.SetsItself(gettable, value, elements[this].Target, null))
            return false;
        if (gettable.GetWorkshopVariablePosition() is not WorkshopVariablePosition position)
            return true;
        written.Add(position);
        return false;
    }

    public override void Set(ActionSet actionSet, Dictionary<Target, VariableElements> elements, IWorkshopTree value)
    {
        if (_property is not null)
        {
            _propertyValue!.Value = value;
            _property.Translate(actionSet, null);
            return;
        }

        var variable = elements[this];
        variable.IndexReference.Set(actionSet, value, variable.Target, null);
        // @Inspect: log the new value (Tags.cs).
        TagRules.LogAssignment(actionSet, _resolve, variable);
    }
}

/// <summary>A value of a tuple, worked out when the code is translated: given to a property's set, and standing for
/// the value in the null checks.</summary>
sealed class PartValue(CodeType type) : IExpression
{
    public IWorkshopTree? Value { get; set; }
    public CodeType Type() => type;
    public IWorkshopTree Parse(ActionSet actionSet) => Value!;
}

/// <summary>A new variable's name and type, written in the parentheses.</summary>
class NewVariableContext(ParseInfo parseInfo, DestructuringElement syntax, MarkupBuilder? documentation = null) : IVarContextHandler
{
    public MarkupBuilder? Documentation() => documentation;
    public ParseInfo ParseInfo { get; } = parseInfo;
    public Location GetDefineLocation() => ParseInfo.Script.GetLocation(GetNameRange());
    public string GetName() => syntax.Name.GetText();
    public DocRange GetNameRange() => syntax.Name.GetRange(syntax.Range);
    public IParseType? GetCodeType() => syntax.Type;
    public DocRange? GetTypeRange() => syntax.Type?.Range;

    public void GetComponents(VariableComponentCollection componentCollection, VariableSetKind variableSetKind)
    {
        // A type with '?': its values may be null.
        if (syntax.Type is ParseType { Nullable: not null } nullableType)
            componentCollection.AddComponent(new NullableComponent(nullableType.Nullable.Range));
    }
}

/// <summary>A new variable of a statement that takes a tuple apart: a local variable whose type is already known.</summary>
class NewVariable(Scope scope, IVarContextHandler handler, CodeType type) : ScopedVariable(false, scope, handler)
{
    protected override void GetCodeType() => ApplyCodeType(type);
}

/// <summary>A new variable of a foreach that takes its values apart: it reads its part of the array's value.</summary>
class ForeachPartVariable(Scope scope, IVarContextHandler handler, CodeType type) : ForeachVariable(scope, handler)
{
    protected override void GetCodeType() => ApplyCodeType(type);
}

/// <summary><c>foreach ((Number id, Vector at) in pairs)</c>: the array's type checked, and each name made.</summary>
class ForeachPattern
{
    readonly Pattern _pattern;

    public ForeachPattern(ParseInfo parseInfo, Scope varScope, Foreach syntax, IExpression array)
    {
        _pattern = new Pattern(parseInfo, varScope, syntax.Pattern, syntax.PatternDefine is not null, inForeach: true);

        CodeType? valueType = null;
        var arrayType = array.Type();
        if (arrayType is ArrayType { ArrayOfType: var ofType })
            valueType = ofType;
        else if (arrayType is not null && !CodeTypeHelpers.IsUnknown(arrayType) && !MissingVariable.Is(array))
            parseInfo.Script.Diagnostics.Error($"Only an array's values can be taken apart: {arrayType.GetName()} isn't one", syntax.Expression.Range);

        _pattern.Bind(parseInfo, valueType, null, syntax.Expression.Range);
    }

    /// <summary>The name the loop's index variable is called: the first new variable's.</summary>
    public string IndexName => _pattern.NewTargets().FirstOrDefault()?.Variable?.Name ?? "item";

    public void AddValues(ActionSet actionSet, IWorkshopTree value) => _pattern.AddForeachValues(actionSet, value);
}
