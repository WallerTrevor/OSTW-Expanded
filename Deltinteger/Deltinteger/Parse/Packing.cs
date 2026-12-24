#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Types;

namespace Deltin.Deltinteger.Parse;

// Packed variables: @Packed before a globalvar or a playervar keeps its value in a few bits of a workshop variable it
// shares with other packed variables, as workshop makers pack flags and small numbers by hand to save variables (there
// are 128 global and 128 player variables).
//
//   @Packed globalvar Boolean doorOpen;        1 bit: true or false
//   @Packed(0, 15) playervar Number level;     4 bits: whole numbers from 0 to 15
//   @Packed(-8, 7) playervar Number tilt;      4 bits, kept as tilt + 8
//   @Packed playervar Weapon weapon;           one of the project's enums: the bits its members' numbers need
//
// The Workshop has no bitwise operations, so a packed value is read with arithmetic: level, in the 4 bits from bit 1,
// is Round To Integer(packed / 2, Down) % 16 (with no division for the lowest bits, no % for the highest, and + the
// lowest value when it isn't 0). Setting it adds the difference in its place, in one action that leaves the others as
// they are: Modify Player Variable(Event Player, packed, Add, (new - old) * 2). += and -= add the value in its place,
// which for a number written out is one number: level += 1 is Modify Player Variable(Event Player, packed, Add, 2).
// That is what a workshop maker writes by hand, and it costs elements on each use (shown on @Packed's hover), so
// packing is opt-in: for flags and small numbers, not for a value read in a loop every tick.
//
// A workshop number holds whole numbers exactly up to 16,777,215: 24 bits. Packed variables are placed in the order
// they are declared, each in the first shared variable of its kind (global or player) with bits enough left, from its
// lowest free bit; the shared variables are named packed, packed2... (_packed when the project has a variable named
// packed, which keeps its name). Starting values written out are added up into
// one Set of the shared variable, in the Initial Global or Initial Player rule; others are added in their own place.
// A packed Boolean reads as 1 or 0, which the Workshop takes as true or false (a string shows 1 or 0). A packed Number
// holds whole numbers from its lowest to its highest: a fraction, or a number outside them, changes the variables
// packed beside it, so numbers written out are checked, and /= (which can make a fraction) is an error.

/// <summary>What a packed variable holds: whole numbers from Min to Max (0 and 1 for a Boolean), in Bits bits.</summary>
public sealed record PackedRange(double Min, double Max, int Bits)
{
    /// <summary>The bits whole numbers from min to max need: 1 for two values, 4 for 0 to 15.</summary>
    public static int BitsFor(double min, double max)
    {
        long span = (long)(max - min);
        int bits = 1;
        while ((1L << bits) - 1 < span)
            bits++;
        return bits;
    }

    /// <summary>What it starts as without a starting value: 0, as a variable does, or its lowest value when 0 is
    /// outside its range.</summary>
    public double Start => Min <= 0 && 0 <= Max ? 0 : Min;

    /// <summary>Whether it holds the number: a whole number from Min to Max.</summary>
    public bool Holds(double value) => value >= Min && value <= Max && value == Math.Floor(value);
}

/// <summary>A workshop variable shared by packed variables of one kind, global or player.</summary>
public sealed class PackedStorage(bool isGlobal, int number, string codeName)
{
    public bool IsGlobal { get; } = isGlobal;
    /// <summary>0 for the first shared variable of its kind, 1 for the next...</summary>
    public int Number { get; } = number;
    /// <summary>The bits in use, from bit 0.</summary>
    public int Used { get; set; }
    public List<PackedPlace> Places { get; } = [];
    /// <summary>Its name: packed, packed2... (_packed when one of the project's variables of its kind is named packed).</summary>
    public string CodeName { get; } = codeName;
    /// <summary>The workshop variable, once the variables have places (PackedVariables.Assign).</summary>
    public IndexReference? Variable { get; set; }
}

/// <summary>A packed variable's place: the shared variable it is in, and its lowest bit. Builds its reads and writes.</summary>
public sealed class PackedPlace(Var var, PackedRange range, PackedStorage storage, int offset)
{
    public Var Var { get; } = var;
    public PackedRange Range { get; } = range;
    public PackedStorage Storage { get; } = storage;
    /// <summary>Its lowest bit (0 to 23).</summary>
    public int Offset { get; } = offset;
    /// <summary>No variable is packed above it, so reading it needs no %.</summary>
    public bool Highest => Offset + Range.Bits == Storage.Used;
    /// <summary>Alone in its shared variable: the shared variable is its value (counted from its lowest), set as a
    /// variable of its own is.</summary>
    public bool Alone => Offset == 0 && Highest;
    /// <summary>2 to the power of its lowest bit: what a value is multiplied by in its place.</summary>
    public double PlaceValue => Math.Pow(2, Offset);

    /// <summary>Its bits of the shared variable, as a number from 0: Round To Integer(packed / 16, Down) % 16.</summary>
    public Element Stored(IWorkshopTree shared)
    {
        var value = (Element)shared;
        if (Offset > 0)
            value = Element.RoundToInt(Element.Divide(value, Element.Num(PlaceValue)), Rounding.Down);
        if (!Highest)
            value = Element.Modulo(value, Element.Num(Math.Pow(2, Range.Bits)));
        return value;
    }

    /// <summary>Its value: its bits, plus its lowest value when that isn't 0 (- 8 for a lowest value of -8).</summary>
    public Element Read(IWorkshopTree shared) => Plus(Stored(shared), Range.Min);

    /// <summary>What to add to the shared variable to set it to the value: (value - lowest - its bits now), in its place.</summary>
    public Element Change(IWorkshopTree value, IWorkshopTree shared) => InPlace(Element.Subtract(FromLowest(value), Stored(shared)));

    /// <summary>The value counted from its lowest value: what its bits hold for it.</summary>
    public Element FromLowest(IWorkshopTree value) => Plus(AsNumber(value), -Range.Min);

    /// <summary>A value plus a number written out: value + 3, value - 8, or the value alone for 0.</summary>
    static Element Plus(Element value, double number) => number switch
    {
        0 => value,
        > 0 => Element.Add(value, Element.Num(number)),
        _ => Element.Subtract(value, Element.Num(-number))
    };

    /// <summary>A number in its place: times 2 to the power of its lowest bit.</summary>
    public Element InPlace(IWorkshopTree value) => Offset == 0 ? AsNumber(value) : Element.Multiply(AsNumber(value), Element.Num(PlaceValue));

    /// <summary>True or false written out as 1 or 0; any other value as it is (the Workshop counts true as 1).</summary>
    public static Element AsNumber(IWorkshopTree value) => value is Element element && element.TryGetConstant(out bool boolean)
        ? Element.Num(boolean ? 1 : 0)
        : (Element)value;

    /// <summary>Its read in words: Round To Integer(packed / 16, Down) % 16 + 3, with the shared variable written as given
    /// (Global.packed) or by its name.</summary>
    public string ReadInWords(string? shared = null)
    {
        string words = shared ?? Storage.CodeName;
        if (Offset > 0)
            words = $"Round To Integer({words} / {PlaceValue}, Down)";
        if (!Highest)
            words += $" % {Math.Pow(2, Range.Bits)}";
        if (Range.Min > 0)
            words += $" + {Range.Min}";
        else if (Range.Min < 0)
            words += $" - {-Range.Min}";
        return words;
    }

    /// <summary>The elements each use costs more than for a variable of its own: a read; = (a Modify of the shared
    /// variable by the change in its place, where a variable of its own is Set to the value; alone, a Set too); and += or
    /// -= of a value worked out as the game runs (with a number written out, the value in its place is one number, so no
    /// more).</summary>
    public (int Read, int Set, int Add) Costs()
    {
        // Stand-ins of one element: the shared variable, and the value given.
        var shared = Element.EventPlayer();
        var value = Element.EventPlayer();
        return (
            Read(shared).ElementCount() - shared.ElementCount(),
            (Alone ? FromLowest(value) : Change(value, shared)).ElementCount() - value.ElementCount(),
            InPlace(value).ElementCount() - value.ElementCount());
    }
}

/// <summary>The project's packed variables, in the order they are declared, and the shared variables they are placed in.</summary>
public class PackedVariables : IComponent
{
    /// <summary>A workshop number holds whole numbers exactly up to 16,777,215: 24 bits.</summary>
    public const int BitsPerVariable = 24;
    const double Largest = 16_777_215;

    public const string Place = "@Packed goes on a globalvar or a playervar: it keeps the variable's value in a few bits of a workshop variable shared with other packed variables";
    public const string LabelNote = "Packed: kept in a few bits of a workshop variable shared with other packed variables, so each use costs a few elements more. Hover @Packed for its bits and costs.";

    DeltinScript _deltinScript = null!;
    readonly List<Var> _declared = [];
    readonly Dictionary<Var, (ScriptFile Script, DocRange Name, string Written)> _tags = [];
    readonly Dictionary<Var, PackedPlace> _places = [];
    readonly List<PackedStorage> _storages = [];
    readonly List<Action> _checks = [];
    bool _laidOut;
    IndexReference? _keptGlobal, _keptPlayer;

    public void Init(DeltinScript deltinScript)
    {
        _deltinScript = deltinScript;
        deltinScript.StagedInitiation.On(InitiationStage.PostContent, Layout);
    }

    /// <summary>The shared variables, global ones first.</summary>
    public IEnumerable<PackedStorage> Storages => _storages.OrderBy(storage => storage.IsGlobal ? 0 : 1).ThenBy(storage => storage.Number);

    /// <summary>Where a packed variable is, or null when it isn't packed (or an error said it can't be).</summary>
    public PackedPlace? PlaceOf(Var var) => _places.GetValueOrDefault(var);

    /// <summary>A packed variable is declared (Translate.CollectVariables): they are placed in this order.</summary>
    public void Declared(Var var) => _declared.Add(var);

    /// <summary>@Packed's documentation, before its variable is placed.</summary>
    public static MarkupBuilder Documentation() => new MarkupBuilder().StartCodeLine().Add("@Packed  |  @Packed(lowest, highest)").EndCodeLine().NewSection()
        .Add("Keeps the variable's value in a few bits of a workshop variable it shares with other packed variables, to save variables. "
            + "A Boolean takes 1 bit, one of your enums the bits its members' numbers need, and a Number whole numbers from the lowest value to the highest given, "
            + "as in @Packed(0, 15) (4 bits). The Workshop has no bitwise operations, so each read and each set costs a few elements more.");

    /// <summary>
    /// Works out what a @Packed variable holds, from its type and, for a Number, the lowest and highest values given. Its
    /// starting value written out, and a lobby setting it starts as, must fit. Errors say why it can't be packed.
    /// </summary>
    internal static void Resolve(ParseInfo parseInfo, Scope scope, Var var, TagComponent tag, SettingAction? setting, DocRange? valueRange)
    {
        var values = new TagValues(parseInfo, scope, tag, 2, [], "it takes a Number's lowest and highest values, as in @Packed(0, 15)");
        var type = var.CodeType;

        // What needs a workshop variable of its own.
        string? own = var.Persist ? "persist"
            : var.InExtendedCollection ? "a place in the extended collection"
            : var.ID != -1 ? $"a workshop variable number of its own ({var.ID})"
            : var.LinkTargetVanilla is not null ? "a link to a workshop variable"
            : null;
        if (own is not null)
        {
            parseInfo.Error($"A packed variable shares a workshop variable with others, so it can't have {own}", tag.Range);
            return;
        }

        PackedRange? range = null;
        if (type is BooleanType)
        {
            if (values.InOrder > 0)
                parseInfo.Error("A Boolean is one bit: @Packed takes no range for it", values.RangeAt(0));
            else
                range = new PackedRange(0, 1, 1);
        }
        else if (Kinds.IsNumber(type))
            range = NumberRange(parseInfo, values, tag);
        else if (SwitchCoverage.EnumOf(type) is EnumType enumType)
            range = EnumRange(parseInfo, values, tag, enumType);
        else
            parseInfo.Error($"@Packed packs a Boolean, a whole Number from a lowest to a highest value, as in @Packed(0, 15), or one of your enums: a {type?.GetName() ?? "value of no type"} can't be packed", tag.Range);

        if (range is null)
            return;

        // The starting value written out must fit; so must the numbers of a lobby setting it starts as.
        if (Kinds.IsNumber(type) && Unwrap(var.InitialValueExpression) is NumberAction start && !range.Holds(start.Value))
        {
            parseInfo.Error($"{var.Name} holds whole numbers from {range.Min} to {range.Max} (@Packed): {start.Value} doesn't fit", valueRange ?? tag.Range);
            return;
        }
        if (setting is { Real: true })
        {
            parseInfo.Error("A packed Number holds whole numbers, and this lobby setting can have fractions: write its numbers without a point", tag.Range);
            return;
        }
        if (setting is { Low: double low, High: double high } && (low < range.Min || high > range.Max))
        {
            parseInfo.Error($"The lobby setting goes from {low} to {high}, and {var.Name} holds {range.Min} to {range.Max} (@Packed): give @Setting a min: and a max: inside them", tag.Range);
            return;
        }

        var.Packing = range;
        string written = tag.Syntax.Values is { Count: > 0 } ? $"@Packed({range.Min}, {range.Max})" : "@Packed";
        parseInfo.TranslateInfo.GetComponent<PackedVariables>()._tags[var] = (parseInfo.Script, tag.Syntax.Name.Range, written);
    }

    /// <summary>A Number's range: two whole numbers written out, the lowest first, at most 24 bits apart.</summary>
    static PackedRange? NumberRange(ParseInfo parseInfo, TagValues values, TagComponent tag)
    {
        if (values.InOrder < 2)
        {
            parseInfo.Error("A packed Number needs its lowest and highest values, as in @Packed(0, 15): it holds whole numbers from the one to the other", tag.Range);
            return null;
        }
        var low = values.NumberAt(0, "lowest value", "@Packed(0, 15)");
        var high = values.NumberAt(1, "highest value", "@Packed(0, 15)");
        if (low is null || high is null)
            return null;
        if (low.Value != Math.Floor(low.Value) || high.Value != Math.Floor(high.Value))
        {
            parseInfo.Error($"A packed Number holds whole numbers: {(low.Value != Math.Floor(low.Value) ? low.Value : high.Value)} has a fraction", values.RangeAt(low.Value != Math.Floor(low.Value) ? 0 : 1));
            return null;
        }
        if (high.Value <= low.Value)
        {
            parseInfo.Error($"The highest value, {high.Value}, must be above the lowest, {low.Value}", values.RangeAt(1));
            return null;
        }
        if (low.Value < -Largest || high.Value > Largest || high.Value - low.Value > Largest)
        {
            parseInfo.Error("A workshop variable holds whole numbers exactly up to 16,777,215 (24 bits): keep the lowest and highest values, and the numbers between them, within that", tag.Range);
            return null;
        }
        return new PackedRange(low.Value, high.Value, PackedRange.BitsFor(low.Value, high.Value));
    }

    /// <summary>An enum's range: its members' numbers, which are their places unless they are given others.</summary>
    static PackedRange? EnumRange(ParseInfo parseInfo, TagValues values, TagComponent tag, EnumType enumType)
    {
        if (values.InOrder > 0)
        {
            parseInfo.Error($"An enum's values are its members: @Packed takes no range for {enumType.GetName()}", values.RangeAt(0));
            return null;
        }
        var numbers = enumType.EnumMembers.Select(member => member.Number).ToArray();
        if (numbers.Length == 0 || numbers.Any(number => number is not double value || value != Math.Floor(value) || Math.Abs(value) > Largest)
            || numbers.Max()!.Value - numbers.Min()!.Value > Largest)
        {
            parseInfo.Error($"{enumType.GetName()} can be packed when its members are whole numbers (as they are unless they are given other values), at most 16,777,215 apart", tag.Range);
            return null;
        }
        double low = numbers.Min()!.Value, high = numbers.Max()!.Value;
        return new PackedRange(low, high, PackedRange.BitsFor(low, high));
    }

    /// <summary>
    /// An assignment to a packed variable (SetVariableAction): /= is an error, as it can make a fraction. A number written
    /// out must fit: for =, from the lowest value to the highest; for += and -=, a whole number no larger than the
    /// distance between them. Checked once the variables are placed, when every range is known.
    /// </summary>
    public static void OnAssign(ParseInfo parseInfo, Var var, AssignmentOperator op, IExpression value, DocRange valueRange, DocRange operatorRange)
    {
        if (op == AssignmentOperator.DivideEqual)
        {
            parseInfo.Error($"{var.Name} is packed, so it holds whole numbers, and /= can make a fraction: write {var.Name} = RoundDown({var.Name} / …) instead", operatorRange);
            return;
        }
        if (var.CodeType is not NumberType || Unwrap(value) is not NumberAction number
            || op is not (AssignmentOperator.Equal or AssignmentOperator.AddEqual or AssignmentOperator.SubtractEqual))
            return;

        void Check()
        {
            if (var.Packing is not PackedRange range)
                return;
            if (op == AssignmentOperator.Equal)
            {
                if (!range.Holds(number.Value))
                    parseInfo.Error($"{var.Name} holds whole numbers from {range.Min} to {range.Max} (@Packed): {number.Value} doesn't fit, and would change the variables packed beside it", valueRange);
            }
            else if (number.Value != Math.Floor(number.Value))
                parseInfo.Error($"{var.Name} holds whole numbers (@Packed): {number.Value} has a fraction, which would change the variables packed beside it", valueRange);
            else if (Math.Abs(number.Value) > range.Max - range.Min)
                parseInfo.Error($"{var.Name} holds whole numbers from {range.Min} to {range.Max} (@Packed): {(op == AssignmentOperator.AddEqual ? "adding" : "taking away")} {number.Value} always goes past them", valueRange);
        }

        var packed = parseInfo.TranslateInfo.GetComponent<PackedVariables>();
        if (packed._laidOut)
            Check();
        else
            packed._checks.Add(Check);
    }

    /// <summary>The message where a variable of its own is needed (VariableResolve: chasing it, a for loop's counter...).</summary>
    public static string NotOwn(string name) =>
        $"'{name}' is packed: it is kept in a few bits of a workshop variable shared with others, and this needs a variable of its own";

    /// <summary>
    /// Places the packed variables, in the order they are declared, each in the first shared variable of its kind with
    /// bits enough left; says on each @Packed where its variable is and what each use costs; checks the numbers given.
    /// </summary>
    void Layout()
    {
        _laidOut = true;
        foreach (var var in _declared)
        {
            if (var.Packing is not PackedRange range)
                continue;
            bool isGlobal = var.VariableType != VariableType.Player;
            var storage = _storages.FirstOrDefault(shared => shared.IsGlobal == isGlobal && shared.Used + range.Bits <= BitsPerVariable);
            if (storage is null)
            {
                int number = _storages.Count(shared => shared.IsGlobal == isGlobal);
                storage = new PackedStorage(isGlobal, number, FreeName(isGlobal, number));
                _storages.Add(storage);
            }
            var place = new PackedPlace(var, range, storage, storage.Used);
            storage.Used += range.Bits;
            storage.Places.Add(place);
            _places[var] = place;
        }

        foreach (var place in _places.Values)
            if (_tags.TryGetValue(place.Var, out var tag))
                tag.Script.AddHover(tag.Name, Hover(place, tag.Written));

        foreach (var check in _checks)
            check();
        _checks.Clear();
    }

    /// <summary>A shared variable's name: packed, packed2..., with _ before it while one of the project's variables of its
    /// kind has that name, so that variable keeps its name in the workshop.</summary>
    string FreeName(bool isGlobal, int number)
    {
        var taken = _deltinScript.RulesetVariables
            .Where(var => !var.IsPacked && (var.VariableType == VariableType.Player) != isGlobal)
            .Select(var => var.Name).ToHashSet();
        string name = number == 0 ? "packed" : "packed" + (number + 1);
        while (taken.Contains(name))
            name = "_" + name;
        return name;
    }

    /// <summary>@Packed's hover once its variable is placed: its bits, what it holds, how it is read and what each use
    /// costs.</summary>
    static MarkupBuilder Hover(PackedPlace place, string written)
    {
        var range = place.Range;
        var var = place.Var;
        string bits = range.Bits == 1 ? $"Bit {place.Offset}" : $"Bits {place.Offset} to {place.Offset + range.Bits - 1}";
        var others = place.Storage.Places.Where(other => other != place).Select(other => other.Var.Name).ToArray();
        string shared = others.Length == 0 ? "" : others.Length <= 3
            ? $", which it shares with {Words(others)}"
            : $", which it shares with {string.Join(", ", others.Take(2))} and {others.Length - 2} more";
        string holds = var.CodeType is BooleanType ? "It holds true or false, read as 1 or 0 (which the Workshop takes as true or false)."
            : SwitchCoverage.EnumOf(var.CodeType) is EnumType enumType ? $"It holds a {enumType.GetName()}: its members' numbers, {range.Min} to {range.Max}."
            : $"It holds whole numbers from {range.Min} to {range.Max}: a fraction or a number outside them would change the variables packed beside it.";
        if (others.Length == 0)
            holds += " Nothing else is packed beside it yet, so packing it saves no variable.";
        var (read, set, add) = place.Costs();
        string costs = Kinds.IsNumber(var.CodeType)
            ? $"Each use costs elements a variable of its own doesn't: reading it {More(read)}, = {More(set)}, += and -= none with a number written out ({More(add)} with a value worked out as the game runs)."
            : $"Each use costs elements a variable of its own doesn't: reading it {More(read)}, = {More(set)}.";

        return new MarkupBuilder().StartCodeLine().Add(written).EndCodeLine().NewSection()
            .Add($"{bits} of the {(place.Storage.IsGlobal ? "global" : "player")} variable {place.Storage.CodeName}{shared}. {holds}").NewSection()
            .Add($"Read as {place.ReadInWords()}. {costs}");
    }

    static string More(int count) => count == 0 ? "none" : $"{count} more";

    static string Words(string[] names) => names.Length == 1 ? names[0] : string.Join(", ", names[..^1]) + " and " + names[^1];

    /// <summary>
    /// A packed variable's value, as the variables get their places (Translate.ToWorkshop, in declaration order). Its
    /// shared variable is made when the first variable in it is reached, set to the starting values written out of all
    /// the variables in it, added up; a starting value worked out as the game runs (such as a lobby setting) is added in
    /// its own place, where its bits are still 0. Null when the variable isn't packed (or an error said it can't be).
    /// </summary>
    public IGettable? Assign(Var var, ActionSet initialSet)
    {
        if (!_places.TryGetValue(var, out var place))
            return null;
        var storage = place.Storage;
        if (storage.Variable is null)
        {
            var variable = storage.Variable = _deltinScript.VarCollection.Assign(storage.CodeName, storage.IsGlobal, false);
            double start = storage.Places.Sum(packed => (StartWrittenOut(packed) is double value ? value - packed.Range.Min : 0) * packed.PlaceValue);
            if (start != 0)
                variable.Set(initialSet, Element.Num(start));
            else if (initialSet.ToWorkshop.PersistentVariables is { Enabled: true } persistent)
                persistent.AddNonpersistent(variable, Element.Num(0));
        }

        if (var.InitialValue is not null && StartWrittenOut(place) is null)
            storage.Variable.Modify(initialSet, Operation.Add, place.InPlace(place.FromLowest(var.InitialValue.GetDefaultValue(initialSet))), null, []);
        return new PackedValue(place, this);
    }

    /// <summary>Where a player picked at random is kept while their bits are read and changed: one extended variable for
    /// global rules and one for player rules, as the change follows it with nothing between.</summary>
    IndexReference Kept(ActionSet actionSet) => actionSet.IsGlobal
        ? _keptGlobal ??= actionSet.VarCollection.Assign("_packedPlayer", true, true)
        : _keptPlayer ??= actionSet.VarCollection.Assign("_packedPlayer", false, true);

    /// <summary>What a packed variable starts as, when that is known as the code compiles: its starting value written out
    /// (a number, true or false, or one of its enum's members), or, without one, 0 (its lowest value when 0 is outside
    /// its range). Null for a starting value worked out as the game runs, such as a lobby setting.</summary>
    static double? StartWrittenOut(PackedPlace place)
    {
        var var = place.Var;
        if (var.InitialValue is null)
            return place.Range.Start;
        switch (Unwrap(var.InitialValueExpression))
        {
            case NumberAction number:
                return number.Value;
            case BoolAction boolean:
                return boolean.Value ? 1 : 0;
        }
        if (SwitchCoverage.EnumOf(var.CodeType) is EnumType enumType && var.InitialValueExpression is IExpression given
            && SwitchCoverage.MemberIndex(given, enumType) is int index and >= 0)
            return enumType.EnumMembers[index].Number;
        return null;
    }

    /// <summary>The value a tree ends with (Weapon.Rifle), or the value.</summary>
    static IExpression? Unwrap(IExpression? value) => value is ExpressionTree { Completed: true } tree ? tree.Result : value;

    /// <summary>A packed variable's value in its shared variable: read from its bits, and set or changed by adding to the
    /// shared variable in its place, in one action, which leaves the variables packed beside it as they are.</summary>
    sealed class PackedValue(PackedPlace place, PackedVariables packed) : IGettable
    {
        IndexReference Shared => place.Storage.Variable!;

        public bool CanBeSet() => true;

        public IWorkshopTree GetVariable(Element? eventPlayer = null) => place.Read(Shared.Get(eventPlayer));

        public void Set(ActionSet actionSet, IWorkshopTree value, Element? target, params Element[]? index)
        {
            // A value set to itself sets nothing (as IndexReference.Set).
            if (place.Read(Shared.Get(target)).EqualTo(value))
                return;
            // Alone in its shared variable: set it, as a variable of its own.
            if (place.Alone)
            {
                Shared.Set(actionSet, place.FromLowest(value), target, []);
                return;
            }
            target = Steady(actionSet, target);
            Shared.Modify(actionSet, Operation.Add, place.Change(value, Shared.Get(target)), target, []);
        }

        public void Modify(ActionSet actionSet, Operation operation, IWorkshopTree value, Element? target, params Element[]? index)
        {
            // += and -=: the value in its place, one number when the value is written out.
            if (operation is Operation.Add or Operation.Subtract)
                Shared.Modify(actionSet, operation, place.InPlace(value), target, []);
            // The others work out the new value, then set it.
            else
            {
                target = Steady(actionSet, target);
                Set(actionSet, Apply(operation, place.Read(Shared.Get(target)), value), target);
            }
        }

        /// <summary>The player whose variable changes. One picked at random is kept first, as the change reads their bits
        /// again: Random Value In Array(All Players()).hasKey = true would pick twice.</summary>
        Element? Steady(ActionSet actionSet, Element? target)
        {
            if (target is null || !Random(target))
                return target;
            var kept = packed.Kept(actionSet);
            actionSet.AddAction(kept.SetVariable(target));
            return kept.Get();
        }

        static readonly string[] RandomValues = ["Random Integer", "Random Real", "Random Value In Array", "Randomized Array"];

        static bool Random(IWorkshopTree? value) => value is Element element
            && (RandomValues.Contains(element.Function.Name) || element.ParameterValues.Any(Random));

        static Element Apply(Operation operation, Element current, IWorkshopTree value) => operation switch
        {
            Operation.Multiply => Element.Multiply(current, value),
            Operation.Divide => Element.Divide(current, value),
            Operation.Modulo => Element.Modulo(current, value),
            Operation.RaiseToPower => Element.Pow(current, value),
            Operation.Min => Element.Min(current, value),
            Operation.Max => Element.Max(current, value),
            Operation.AppendToArray => Element.Append(current, value),
            Operation.RemoveFromArrayByValue => Element.Remove(current, value),
            _ => Element.Part("Remove From Array By Index", current, value)
        };

        public void Pop(ActionSet actionSet) => throw new Exception("A packed variable is not a stack");
        public void Push(ActionSet actionSet, IWorkshopTree value) => throw new Exception("A packed variable is not a stack");
        public IGettable ChildFromClassReference(IWorkshopTree reference) => throw new Exception("A packed variable has no items");
        public WorkshopVariablePosition? GetWorkshopVariablePosition() => null;
    }
}
