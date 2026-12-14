#nullable enable

using System.Linq;
using System.Collections.Generic;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Workshop;
using Deltin.Deltinteger.LanguageServer;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;

namespace Deltin.Deltinteger.Parse.Tuples;

/*
Tuples: several values as one, so a method can give back more than one (backlog #14).

    (Number health, Vector at) Strongest() { ... return (health: 100, at: Position); }

    define found = Strongest();
    SmallMessage(AllPlayers(), found.health);

A tuple type is a struct the compiler makes, with one value for each type in the parentheses: like a generic struct
Tuple<T1, T2> whose type arguments are those types. Each value is its own workshop variable: found_health, found_at.

The values are kept by position (Item1, Item2...), not by name, so tuples whose names differ, or that have none, can be
given to each other: (Number, Vector) and (Number health, Vector at) are the same shape. The names only say what to call
the values (found.health) and name the workshop variables. A tuple without names calls its values Item1, Item2...

    (5, v)              a tuple value; (health: 5, at: v) names its values.
    (Number, Vector)[]  an array of tuples: one workshop array for each value, like any struct.
    a == b, a != b      every value the same, or any not.

Taking a tuple apart into variables, (x, y) = Find(), is Destructuring.cs (backlog #33).
*/

/// <summary>The tuples of one compile, one for each list of names: (Number health, Vector at) and (Text health,
/// Player at) are the same tuple with other type arguments.</summary>
class TupleProviders : IComponent
{
    DeltinScript _deltinScript = null!;
    readonly Dictionary<string, TupleProvider> _providers = new();

    public void Init(DeltinScript deltinScript) => _deltinScript = deltinScript;

    /// <summary>The tuple type with these values. <paramref name="names"/> is null for a value with no name.</summary>
    public TupleType Get(CodeType[] types, string?[] names)
    {
        var key = string.Join(",", names.Select(name => name ?? "#"));
        if (!_providers.TryGetValue(key, out var provider))
            _providers.Add(key, provider = new TupleProvider(_deltinScript, names));

        return (TupleType)provider.GetInstance(new InstanceAnonymousTypeLinker(provider.GenericTypes, types));
    }
}

/// <summary>A tuple with a list of names: a struct with a type argument for each value.</summary>
class TupleProvider : IStructProvider
{
    public string Name => "tuple";
    public bool Parallel => true;
    public IVariable[] Variables { get; }
    public IVariable[] StaticVariables { get; } = [];
    public IEnumerable<IVariable> InstanceInlineVariables { get; } = [];
    public IMethodProvider[] Methods { get; } = [];
    public AnonymousType[] GenericTypes { get; }
    /// <summary>The names written for the values; null for one with no name (it is called Item1, Item2...).</summary>
    public string?[] WrittenNames { get; }
    public DeltinScript DeltinScript { get; }

    public TupleProvider(DeltinScript deltinScript, string?[] names)
    {
        DeltinScript = deltinScript;
        WrittenNames = names;
        GenericTypes = names.Select((_, index) => new AnonymousType("T" + (index + 1), new AnonymousTypeAttributes(false))).ToArray();
        Variables = names.Select((name, index) => VariableMaker.New(name ?? TupleType.Key(index), GenericTypes[index])).ToArray();
    }

    public StructInstance GetInstance(InstanceAnonymousTypeLinker typeLinker) => new TupleType(this, typeLinker);
    public void DependMeta() { }
    public void DependContent() { }
}

/// <summary>A tuple type: (Number, Vector), (Number health, Vector at). Its type arguments are its values' types.</summary>
class TupleType : StructInstance
{
    public TupleProvider Provider { get; }

    public TupleType(TupleProvider provider, InstanceAnonymousTypeLinker typeLinker) : base(provider, typeLinker)
    {
        Provider = provider;
        ObjectScope.ErrorName = "tuple " + GetName();
        // Every value the same, or any not.
        Operations.AddTypeOperation(Records.RecordValues.Equality(this, provider.DeltinScript.Types.Boolean()));
    }

    /// <summary>The key the value at <paramref name="index"/> is kept by in a tuple's struct value: Item1, Item2...
    /// It is the value's name too when the tuple gives it none.</summary>
    public static string Key(int index) => "Item" + (index + 1);

    /// <summary>The number of values.</summary>
    public int Count => Generics.Length;

    /// <summary>The value's name: the written one, or Item1, Item2...</summary>
    public string NameOf(int index) => Provider.WrittenNames[index] ?? Key(index);

    public override string GetName(GetTypeName settings = default) => "(" + string.Join(", ", Generics.Select((type, index) =>
        type.GetName(settings) + (Provider.WrittenNames[index] is string name ? " " + name : ""))) + ")";

    // The values are kept by position, so tuples with other names fit.
    public override StructSlot[] GetSlots() => [.. Variables.Select((variable, index) => new StructSlot(Key(index), variable.GetAssigner))];

    public override IVariableInstance? VariableFromKey(string key) =>
        key.StartsWith("Item") && int.TryParse(key[4..], out int number) && number >= 1 && number <= Variables.Length ? Variables[number - 1] : null;

    public override void AddObjectVariablesToAssigner(ToWorkshop toWorkshop, SourceIndexReference source, VarIndexAssigner assigner)
    {
        var structValue = (IStructValue)source.Value;
        for (int i = 0; i < Variables.Length; i++)
            assigner.Add(Variables[i].Provider, structValue.GetGettable(Key(i)));
    }

    public override CompletionItem GetCompletion() => new CompletionItem() { Label = GetName(), Kind = CompletionItemKind.Struct };

    /// <summary>The tuple type written in code: (Number, Vector), (Number health, Vector at), and arrays of them.</summary>
    public static CodeType FromContext(ParseInfo parseInfo, Scope scope, TupleTypeContext context)
    {
        var types = new CodeType[context.Elements.Count];
        var names = new string?[context.Elements.Count];

        for (int i = 0; i < types.Length; i++)
        {
            var element = context.Elements[i];
            if (element.Type.IsVoid)
            {
                parseInfo.Script.Diagnostics.Error("A tuple's values can't be void", element.Type.Range);
                types[i] = parseInfo.TranslateInfo.Types.Any();
            }
            else
                types[i] = TypeFromContext.GetCodeTypeFromContext(parseInfo, scope, element.Type);

            if (element.Name)
            {
                names[i] = element.Name.Text;
                parseInfo.Script.AddToken(element.Name.Range, SemanticTokenType.Property, TokenModifier.Declaration);
                parseInfo.Script.AddHover(element.Name.Range, new MarkupBuilder().StartCodeLine().Add(types[i].GetName() + " " + names[i]).EndCodeLine());
            }
        }

        CheckNames(parseInfo, names, context.Elements.Select(element => element.Name?.Range).ToArray());

        CodeType result = parseInfo.TranslateInfo.GetComponent<TupleProviders>().Get(types, names);
        for (int i = 0; i < context.ArrayCount; i++)
            result = new ArrayType(parseInfo.TranslateInfo.Types, result);
        return result;
    }

    /// <summary>Two values of a tuple can't have the same name. A value with no name is called by its position (Item2),
    /// which a name before it may have taken: the error goes on that name.</summary>
    public static void CheckNames(ParseInfo parseInfo, string?[] names, DocRange?[] ranges)
    {
        for (int i = 0; i < names.Length; i++)
            for (int before = 0; before < i; before++)
                if ((names[i] ?? Key(i)) == (names[before] ?? Key(before)) && (ranges[i] ?? ranges[before]) is DocRange range)
                {
                    parseInfo.Script.Diagnostics.Error(names[i] is null
                        ? $"Two values of a tuple can't have the same name: {Key(i)} is the {Ordinal(i + 1)} value's, which has no name of its own"
                        : $"Two values of a tuple can't have the same name: {names[i]}", range);
                    break;
                }
    }

    public static string Ordinal(int number) => number + (number % 100 is 11 or 12 or 13 ? "th" : (number % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
}

/// <summary>A tuple value: (5, EventPlayer()), or with names, (health: 5, at: EventPlayer()).</summary>
class TupleAction : IExpression
{
    readonly IExpression[] _values;
    readonly TupleType _type;

    /// <summary>The values written, in order.</summary>
    public IExpression[] Values => _values;

    public TupleAction(ParseInfo parseInfo, Scope scope, TupleExpression syntax)
    {
        // The tuple the value goes into, when it is known and has as many values: the types it expects.
        var expected = parseInfo.ExpectingType as TupleType;
        if (expected?.Count != syntax.Values.Count)
            expected = null;

        _values = new IExpression[syntax.Values.Count];
        var types = new CodeType[_values.Length];
        var names = new string?[_values.Length];

        for (int i = 0; i < _values.Length; i++)
        {
            var value = syntax.Values[i];
            var valueParseInfo = parseInfo.ClearExpectations();
            if (expected is not null)
                valueParseInfo = valueParseInfo.SetExpectType(expected.Generics[i]);

            _values[i] = valueParseInfo.GetExpression(scope, value.Value);
            types[i] = _values[i].Type() ?? parseInfo.TranslateInfo.Types.Any();

            if (value.Name)
            {
                names[i] = value.Name.Text;
                // The tuple it goes into calls this value something else: its name is the one used.
                if (expected?.Provider.WrittenNames[i] is string expectedName && expectedName != names[i])
                    parseInfo.Script.Diagnostics.Warning($"The name {names[i]} isn't used: {expected.GetName()} calls its {TupleType.Ordinal(i + 1)} value {expectedName}", value.Name.Range);
            }
        }

        TupleType.CheckNames(parseInfo, names, syntax.Values.Select(value => value.Name?.Range).ToArray());

        _type = parseInfo.TranslateInfo.GetComponent<TupleProviders>().Get(types, names);
    }

    public CodeType Type() => _type;

    public IWorkshopTree Parse(ActionSet actionSet)
    {
        var values = new Dictionary<string, IWorkshopTree>();
        for (int i = 0; i < _values.Length; i++)
            values.Add(TupleType.Key(i), _values[i].Parse(actionSet));
        return new LinkedStructValue(values);
    }
}
