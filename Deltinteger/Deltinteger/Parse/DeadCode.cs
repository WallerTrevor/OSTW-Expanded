#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;
using Location = Deltin.Deltinteger.LanguageServer.Location;

namespace Deltin.Deltinteger.Parse;

/// <summary>Where a rule is in the code: its name, and the whole of it (DeadCode.cs). Written: its name as the code has
/// it, a rule template's with its {names}, or the function a subroutine is.</summary>
public record RuleOrigin(Uri Uri, DocRange Name, DocRange Whole, string? Written = null);

/// <summary>
/// Dead code (ds.toml's remove_dead_code, on when optimize_output is): what can never make a difference to the game is
/// left out of the workshop code. It is worked out on the rules once they are made (after MapBuild.Apply), so every
/// variable is seen the same way, the compiler's own included:
/// <list type="bullet">
/// <item>A variable that is set but never used: what sets it goes. A value read only to set a variable never used isn't
/// used either (x = y + 1 with x never used: y isn't). A For loop's variable is used. A set whose value has a lobby
/// setting stays, and what it reads is used: the setting shows in the lobby.</item>
/// <item>A variable never set, or set only to 0, is always 0: its uses read 0.</item>
/// <item>A test of variables only ever set to a few values (0 at the start, and the numbers, True or False that sets
/// give them) is worked out when every value gives the same answer, however the game compares a Boolean with a number
/// (1 == True is worked out, 2 == True isn't). A test
/// worked out true or false decides its branch: an if keeps the parts that can run, a while that never runs goes, as do a
/// Skip If, Abort If or Loop If never true. A rule condition always true goes; a rule with one never true never runs.</item>
/// <item>A subroutine nothing calls goes, and so does a call of one with nothing in it.</item>
/// <item>Tidied after: an if with nothing in any part, a skip of no actions, an Abort at the end of a rule, a rule left
/// with no actions. A rule written with no actions stays as it is: it is a title, or credits ("Made by …"). Then a
/// variable or subroutine nothing names isn't declared, and the others close up.</item>
/// </list>
/// What one finds takes away uses others had, so it is all done again until nothing changes. An action left out is taken
/// out of the actions as the rule was made too (Rule.Made), whose markers skips count to. A rule that is disabled, or has a
/// disabled part, is left as it is, and all it names is kept. A rule with a skip whose count isn't a number or a marker's
/// (a recursive function's) keeps its actions. With reset_nonpersistent variables needn't start at 0, so no value is
/// worked out.
/// </summary>
public class DeadCode(DeltinScript script)
{
    /// <summary>Whether the build left dead code out (ds.toml's remove_dead_code).</summary>
    public bool Ran { get; private set; }
    /// <summary>The elements of the rules before and after.</summary>
    public int ElementsBefore { get; private set; }
    public int ElementsAfter { get; private set; }
    public int ElementsSaved => ElementsBefore - ElementsAfter;
    /// <summary>Variables set but never used, by their workshop names.</summary>
    public List<string> NeverUsed { get; } = new();
    /// <summary>Variables never set, or set only to 0: their uses read 0.</summary>
    public List<string> NeverSet { get; } = new();
    /// <summary>Rules with a condition never true.</summary>
    public List<string> NeverRun { get; } = new();
    /// <summary>Subroutines nothing calls, by their rules' names.</summary>
    public List<string> NeverCalled { get; } = new();
    /// <summary>Rules left with nothing to do.</summary>
    public List<string> NothingLeft { get; } = new();
    /// <summary>The if parts, loops and skips that never run.</summary>
    public int Branches { get; private set; }

    const int MaxPasses = 50;

    // Why each variable was left out: the first reason found, "unused" (its sets went) or "unset" (its uses read 0). One
    // leads to the other: a variable whose sets went reads 0 where a rule that can't lose actions still reads it.
    readonly Dictionary<Place, string> _reasons = new();
    readonly List<Rule> _leftOut = new();
    // Rules written with no actions: titles and credits, kept as they are.
    readonly HashSet<Rule> _titles = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<Element, IfTrack> _ifs = new(ReferenceEqualityComparer.Instance);
    readonly Dictionary<IfAction, IfCount> _ifCounts = new(ReferenceEqualityComparer.Instance);
    readonly List<(ElementCountCodeLens Lens, List<Rule> Rules, bool Template)> _lenses = new();
    // How many rules each place in the code made (a rule template makes several).
    readonly Dictionary<RuleOrigin, int> _made = new();

    VarCollection Variables => script.VarCollection;

    // ~ What the translation tells it ~

    /// <summary>An if statement made its If (IfAction.cs): the parts left out of it are the statement's.</summary>
    public void Translated(Element ifElement, IfAction source)
    {
        _ifs[ifElement] = new IfTrack(source, null);
        if (!_ifCounts.TryGetValue(source, out var count))
            _ifCounts[source] = count = new IfCount();
        count.Translations++;
    }

    /// <summary>A rule's element count lens and the rules it counts, counted again after (Translate.cs).</summary>
    public void Counted(ElementCountCodeLens? lens, List<Rule> rules, bool template)
    {
        if (lens is not null)
            _lenses.Add((lens, rules, template));
    }

    // ~ The pass ~

    public List<Rule> Apply(List<Rule> rules)
    {
        Ran = true;
        ElementsBefore = rules.Sum(rule => rule.ElementCount());
        foreach (var rule in rules)
        {
            if (rule.Origin is not null)
                _made[rule.Origin] = _made.GetValueOrDefault(rule.Origin) + 1;
            if ((rule.Actions?.Length ?? 0) == 0 && rule.RuleType != RuleType.Subroutine)
                _titles.Add(rule);
        }
        var working = rules.ToList();

        for (int pass = 0; pass < MaxPasses; pass++)
        {
            var facts = Scan(working);
            bool changed = UseValues(working, facts);
            changed |= DecideRules(working, facts);
            changed |= DecideBranches(working, facts);
            changed |= LeaveOutUncalled(working, facts);
            changed |= LeaveOutSets(working, facts);
            changed |= Tidy(working);
            if (!changed)
                break;
        }

        ElementsAfter = working.Sum(rule => rule.ElementCount());
        // Named before the declarations go: an extended collection's places are named by what is declared in them.
        Report();
        Declarations(working);
        return working;
    }

    // ~ What the rules read, set and call ~

    /// <summary>A workshop variable, or a place of an extended collection (Index 0 or more).</summary>
    readonly record struct Place(WorkshopVariable Variable, int Index = -1);

    /// <summary>A value a variable may hold: a number, or True or False (a Boolean, 1 or 0).</summary>
    readonly record struct Value(bool Boolean, double Number)
    {
        public bool Truthy => Number != 0;
        public static readonly Value Zero = new(false, 0);

        public static Value? Of(IWorkshopTree tree) => tree switch
        {
            NumberElement number => new Value(false, number.Value),
            Element { Function.Name: "True" } => new Value(true, 1),
            Element { Function.Name: "False" } => new Value(true, 0),
            _ => null
        };
    }

    /// <summary>The values a variable may hold: 0 at the start and what sets give it, or anything.</summary>
    sealed class Values
    {
        public bool Any;
        public readonly HashSet<Value> Set = [Value.Zero];
        public bool AlwaysZero => !Any && Set.Count == 1 && Set.Contains(Value.Zero);
    }

    sealed class Facts
    {
        /// <summary>The variables a test, an effect or a condition uses, and those their values come from.</summary>
        public readonly HashSet<Place> Used = new();
        /// <summary>For each variable, the variables the values that set it read.</summary>
        public readonly Dictionary<Place, HashSet<Place>> Feeds = new();
        public readonly Dictionary<Place, Values> Values = new();
        /// <summary>The subroutines called by name, and the subroutine rules with nothing in them.</summary>
        public readonly HashSet<string> Called = new();
        /// <summary>The extended collections (global, player) used at a place not worked out: every place counts.</summary>
        public readonly bool[] Spread = new bool[2];
        /// <summary>With reset_nonpersistent, variables needn't start at 0: no value is worked out.</summary>
        public bool NoValues;

        public Values ValuesOf(Place place)
        {
            if (!Values.TryGetValue(place, out var values))
                Values[place] = values = new Values();
            if (NoValues || (place.Index >= 0 && Spread[place.Variable.IsGlobal ? 0 : 1]))
                values.Any = true;
            return values;
        }

        public bool IsUsed(Place place) => Used.Contains(place) || (place.Index >= 0 && Spread[place.Variable.IsGlobal ? 0 : 1]);
    }

    /// <summary>What a set (Set, Modify, Chase, Stop Chasing, For) sets and what it reads.</summary>
    sealed record Write(Place? Target, IWorkshopTree[] Reads, Value? Sets, bool KeepsValue, bool Loop, bool Effect);

    /// <summary>For each kind of set: whether a global's, the variable's place among its values, and what it does.</summary>
    static readonly Dictionary<string, (int Variable, int Index, char Kind)> Sets = new()
    {
        ["Set Global Variable"] = (0, -1, 'S'),
        ["Set Global Variable At Index"] = (0, 1, 's'),
        ["Modify Global Variable"] = (0, -1, 'M'),
        ["Modify Global Variable At Index"] = (0, 1, 'm'),
        ["Chase Global Variable At Rate"] = (0, -1, 'C'),
        ["Chase Global Variable Over Time"] = (0, -1, 'C'),
        ["Stop Chasing Global Variable"] = (0, -1, 'X'),
        ["For Global Variable"] = (0, -1, 'F'),
        ["Set Player Variable"] = (1, -1, 'S'),
        ["Set Player Variable At Index"] = (1, 2, 's'),
        ["Modify Player Variable"] = (1, -1, 'M'),
        ["Modify Player Variable At Index"] = (1, 2, 'm'),
        ["Chase Player Variable At Rate"] = (1, -1, 'C'),
        ["Chase Player Variable Over Time"] = (1, -1, 'C'),
        ["Stop Chasing Player Variable"] = (1, -1, 'X'),
        ["For Player Variable"] = (1, -1, 'F'),
    };

    /// <summary>What an action sets, or null for one that sets nothing. A set of an extended collection at a place not
    /// worked out has no Target: the collection is spread.</summary>
    Write? WriteOf(Element action)
    {
        if (!Sets.TryGetValue(action.Function.Name, out var kind) || action.ParameterValues.Length <= kind.Variable ||
            action.ParameterValues[kind.Variable] is not WorkshopVariable variable)
            return null;
        var p = action.ParameterValues;
        var reads = p.Where((_, i) => i != kind.Variable).ToArray();
        bool effect = reads.Any(read => Contains(read, element => element.Function.Name.StartsWith("Workshop Setting")));

        Place? target;
        if (IsCollection(variable))
        {
            // A place of the collection: only Set and Modify at a place that is a whole number.
            if (kind.Kind is 's' or 'm' && PlaceAt(p[kind.Index]) is int index)
                target = new Place(variable, index);
            else
                return new Write(null, reads, null, false, kind.Kind == 'F', effect);
            return new Write(target, reads, kind.Kind == 's' ? Value.Of(p[^1]) : null, false, false, effect);
        }
        target = new Place(variable);
        return new Write(target, reads, kind.Kind == 'S' ? Value.Of(p[^1]) : null, kind.Kind == 'X', kind.Kind == 'F', effect);
    }

    bool IsCollection(WorkshopVariable variable) => variable == Variables.ExtendedCollection(variable.IsGlobal);

    static int? PlaceAt(IWorkshopTree index) =>
        index is NumberElement number && number.Value >= 0 && number.Value == Math.Floor(number.Value) && number.Value < 100000 ? (int)number.Value : null;

    /// <summary>The variable a value reads, and the player whose it is: Global Variable, Player Variable, or a place of an
    /// extended collection (Value In Array, or First Of for the first).</summary>
    (Place Place, IWorkshopTree? Player)? ReadOf(Element element)
    {
        var p = element.ParameterValues;
        switch (element.Function.Name)
        {
            case "Global Variable" when p.Length == 1 && p[0] is WorkshopVariable variable && !IsCollection(variable):
                return (new Place(variable), null);
            case "Player Variable" when p.Length == 2 && p[1] is WorkshopVariable variable && !IsCollection(variable):
                return (new Place(variable), p[0]);
            case "Value In Array" when p.Length == 2 && PlaceAt(p[1]) is int index && CollectionOf(p[0]) is var (collection, player):
                return (new Place(collection, index), player);
            case "First Of" when p.Length == 1 && CollectionOf(p[0]) is var (collection, player):
                return (new Place(collection, 0), player);
        }
        return null;
    }

    (WorkshopVariable Collection, IWorkshopTree? Player)? CollectionOf(IWorkshopTree value) => value switch
    {
        Element { Function.Name: "Global Variable", ParameterValues: [WorkshopVariable variable] } when IsCollection(variable) => (variable, null),
        Element { Function.Name: "Player Variable", ParameterValues: [var player, WorkshopVariable variable] } when IsCollection(variable) => (variable, player),
        _ => null
    };

    /// <summary>Calls <paramref name="read"/> for each variable a value reads. An extended collection read whole spreads it.</summary>
    void Reads(IWorkshopTree tree, Facts facts, Action<Place> read)
    {
        if (tree is not Element element)
            return;
        if (ReadOf(element) is var (place, player))
        {
            read(place);
            if (player is not null)
                Reads(player, facts, read);
            return;
        }
        foreach (var part in element.ParameterValues)
        {
            if (part is WorkshopVariable variable && IsCollection(variable))
                facts.Spread[variable.IsGlobal ? 0 : 1] = true;
            Reads(part, facts, read);
        }
    }

    static bool Contains(IWorkshopTree tree, Func<Element, bool> test) =>
        tree is Element element && (test(element) || element.ParameterValues.Any(part => Contains(part, test)));

    /// <summary>Calls the subroutines an action calls: Call Subroutine, Start Rule.</summary>
    static void Calls(IWorkshopTree tree, HashSet<string> called)
    {
        if (tree is Subroutine subroutine)
            called.Add(subroutine.Name);
        else if (tree is Element element)
            foreach (var part in element.ParameterValues)
                Calls(part, called);
    }

    /// <summary>A rule left as it is: disabled, or with a disabled condition or action.</summary>
    static bool Untouched(Rule rule) =>
        rule.Disabled || (rule.Conditions?.Any(condition => condition.Disabled) ?? false) || (rule.Actions?.Any(action => action.Disabled) ?? false);

    Facts Scan(List<Rule> rules)
    {
        var facts = new Facts { NoValues = script.Settings.ResetNonpersistent };
        var setsOfSpread = new List<Place>();

        foreach (var rule in rules)
        {
            bool untouched = Untouched(rule);
            foreach (var condition in rule.Conditions ?? [])
                Reads(condition.Element, facts, place => facts.Used.Add(place));

            foreach (var action in rule.Actions ?? [])
            {
                Calls(action, facts.Called);
                var write = WriteOf(action);

                // A set of an extended collection at a place not worked out: every place may change, and is used.
                if (write is not null && write.Target is null)
                {
                    var collection = (WorkshopVariable)action.ParameterValues[Sets[action.Function.Name].Variable];
                    facts.Spread[collection.IsGlobal ? 0 : 1] = true;
                }

                // Anything else uses what it reads.
                if (write is null)
                {
                    Reads(action, facts, place => facts.Used.Add(place));
                    continue;
                }

                // An untouched rule's sets and a For loop's variable are used, and may hold anything; so does a set with a
                // lobby setting, which stays.
                if (write.Target is not Place target || untouched || write.Loop || write.Effect)
                {
                    if (write.Target is Place kept)
                    {
                        facts.Used.Add(kept);
                        facts.ValuesOf(kept).Any = true;
                    }
                    foreach (var read in write.Reads)
                        Reads(read, facts, place => facts.Used.Add(place));
                    continue;
                }

                // A set: what its value reads is used only if the variable is.
                if (!facts.Feeds.TryGetValue(target, out var feeds))
                    facts.Feeds[target] = feeds = new();
                foreach (var read in write.Reads)
                    Reads(read, facts, place => feeds.Add(place));
                var values = facts.ValuesOf(target);
                if (write.Sets is Value value)
                    values.Set.Add(value);
                else if (!write.KeepsValue)
                    values.Any = true;
            }
        }

        // The places of a spread collection are all used, and may hold anything.
        foreach (var place in facts.Feeds.Keys.Concat(facts.Values.Keys).ToList())
            if (place.Index >= 0 && facts.Spread[place.Variable.IsGlobal ? 0 : 1])
            {
                facts.Used.Add(place);
                facts.ValuesOf(place).Any = true;
            }

        // What the used variables' values read is used too.
        var stack = new Stack<Place>(facts.Used);
        while (stack.Count > 0)
            if (facts.Feeds.TryGetValue(stack.Pop(), out var feeds))
                foreach (var fed in feeds)
                    if (facts.Used.Add(fed))
                        stack.Push(fed);

        return facts;
    }

    // ~ Values worked out ~

    /// <summary>The values a value may be: a number's, True's or False's own, or a variable's when they are known.</summary>
    IReadOnlyCollection<Value>? Possible(IWorkshopTree value, Facts facts)
    {
        if (Value.Of(value) is Value constant)
            return [constant];
        if (value is Element element && ReadOf(element) is var (place, _))
        {
            var values = facts.ValuesOf(place);
            return values.Any ? null : values.Set;
        }
        return null;
    }

    /// <summary>True or False when a test always comes out the same, else null.</summary>
    bool? Decide(IWorkshopTree test, Facts facts)
    {
        if (Value.Of(test) is Value constant)
            return constant.Truthy;
        if (test is not Element element)
            return null;
        var p = element.ParameterValues;
        switch (element.Function.Name)
        {
            case "Compare" when p.Length == 3 && p[1] is OperatorElement compare:
                {
                    if (Possible(p[0], facts) is not { } left || Possible(p[2], facts) is not { } right)
                        return null;
                    bool? result = null;
                    foreach (var a in left)
                        foreach (var b in right)
                        {
                            if (Compare(a, compare.Operator, b) is not bool answer) return null;
                            if (result is null) result = answer;
                            else if (result != answer) return null;
                        }
                    return result;
                }
            case "Not" when p.Length == 1:
                return !Decide(p[0], facts);
            case "And" when p.Length == 2:
                {
                    bool? a = Decide(p[0], facts), b = Decide(p[1], facts);
                    return a == false || b == false ? false : a == true && b == true ? true : null;
                }
            case "Or" when p.Length == 2:
                {
                    bool? a = Decide(p[0], facts), b = Decide(p[1], facts);
                    return a == true || b == true ? true : a == false && b == false ? false : null;
                }
        }
        // A variable as the test: true when it isn't 0.
        if (Possible(test, facts) is { } values)
        {
            if (values.All(value => value.Truthy)) return true;
            if (values.All(value => !value.Truthy)) return false;
        }
        return null;
    }

    /// <summary>A comparison, or null when the game might make it either way. == between a Boolean and a number is worked
    /// out only when comparing them as numbers (True being 1) and by whether each is true give the same answer, so 1 ==
    /// True and False == 0 are, and 2 == True is left to the game (the emulator compares by whether each is true,
    /// EmulateValue.Compare). An order (<, >=...) is of numbers: one of a Boolean is left to the game too.</summary>
    static bool? Compare(Value left, Operator op, Value right)
    {
        if (op is Operator.Equal or Operator.NotEqual)
            return Equal(left, right) is bool equal ? equal == (op == Operator.Equal) : null;
        if (left.Boolean || right.Boolean)
            return null;
        return op switch
        {
            Operator.LessThan => left.Number < right.Number,
            Operator.LessThanOrEqual => left.Number <= right.Number,
            Operator.GreaterThan => left.Number > right.Number,
            _ => left.Number >= right.Number,
        };
    }

    static bool? Equal(Value a, Value b)
    {
        bool numbers = a.Number == b.Number;
        return a.Boolean == b.Boolean || numbers == (a.Truthy == b.Truthy) ? numbers : null;
    }

    /// <summary>Uses of variables always 0 read 0, and tests worked out are True or False; then the optimizer goes over
    /// what changed.</summary>
    bool UseValues(List<Rule> rules, Facts facts)
    {
        bool changed = false;
        foreach (var rule in rules)
        {
            if (Untouched(rule))
                continue;
            if (rule.Conditions is not null)
                for (int i = 0; i < rule.Conditions.Length; i++)
                {
                    var condition = rule.Conditions[i];
                    if (Replace(condition.Element, facts, true) is Element replaced)
                    {
                        rule.Conditions[i] = new Condition(replaced) { Comment = condition.Comment, Disabled = condition.Disabled }.Optimized();
                        changed = true;
                    }
                }
            for (int i = 0; i < rule.Actions.Length; i++)
            {
                var action = rule.Actions[i];
                bool test = action.Function.Name is "If" or "Else If" or "While" or "Skip If" or "Abort If" or "Loop If";
                bool any = false;
                for (int p = 0; p < action.ParameterValues.Length; p++)
                    if (Replace(action.ParameterValues[p], facts, test && p == 0) is IWorkshopTree replaced)
                    {
                        action.ParameterValues[p] = replaced;
                        any = true;
                    }
                if (any)
                {
                    rule.Actions[i] = action.Optimized();
                    changed = true;
                }
            }
        }
        return changed;
    }

    /// <summary>The value with its uses of variables always 0 and its tests worked out, changed where it is; a value that
    /// is itself one of them gives what takes its place. Null when nothing changes. <paramref name="test"/>: the value is
    /// a test (an if's, a condition, a !, &amp;&amp; or || of tests), where a variable worked out is True or False.</summary>
    Element? Replace(IWorkshopTree tree, Facts facts, bool test)
    {
        if (tree is not Element element || Value.Of(element) is not null)
            return null;

        if (ReadOf(element) is var (place, _) && facts.ValuesOf(place).AlwaysZero)
        {
            _reasons.TryAdd(place, "unset");
            return Element.Num(0);
        }
        if ((test || element.Function.Name == "Compare") && Decide(element, facts) is bool decided)
            return decided ? Element.True() : Element.False();

        bool changed = false;
        var p = element.ParameterValues;
        bool partsAreTests = element.Function.Name is "Not" or "And" or "Or";
        for (int i = 0; i < p.Length; i++)
            if (Replace(p[i], facts, partsAreTests || (element.Function.Name == "If-Then-Else" && i == 0)) is Element replaced)
            {
                p[i] = replaced;
                changed = true;
            }
        // In a test only whether it is true counts: True && x and False || x are x. (As a value they are True or False,
        // which x may not be.)
        if (test && p.Length == 2 && element.Function.Name is "And" or "Or")
            for (int i = 0; i < 2; i++)
                if (Value.Of(p[i]) is Value known && known.Truthy == (element.Function.Name == "And") && p[1 - i] is Element other)
                    return other;
        return changed ? element : null;
    }

    // ~ Rules and branches that never run ~

    /// <summary>A condition always true goes; a rule with one never true never runs.</summary>
    bool DecideRules(List<Rule> rules, Facts facts)
    {
        bool changed = false;
        for (int r = rules.Count - 1; r >= 0; r--)
        {
            var rule = rules[r];
            if (Untouched(rule) || _titles.Contains(rule) || rule.Conditions is null || rule.Conditions.Length == 0)
                continue;
            var kept = new List<Condition>();
            bool never = false;
            foreach (var condition in rule.Conditions)
                switch (Decide(condition.Element, facts))
                {
                    case false: never = true; break;
                    case true: break;
                    default: kept.Add(condition); break;
                }
            if (never)
            {
                NeverRun.Add(rule.Name);
                LeftOut(rule);
                rules.RemoveAt(r);
                changed = true;
            }
            else if (kept.Count != rule.Conditions.Length)
            {
                rule.Conditions = kept.ToArray();
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>The ifs, whiles, Skip Ifs, Abort Ifs and Loop Ifs whose tests are worked out.</summary>
    bool DecideBranches(List<Rule> rules, Facts facts)
    {
        bool changed = false;
        foreach (var rule in rules)
        {
            if (Untouched(rule) || !CanTakeOut(rule))
                continue;
            // One at a time: each changes where the actions are.
            while (DecideOne(rule, facts))
                changed = true;
        }
        return changed;
    }

    bool DecideOne(Rule rule, Facts facts)
    {
        var actions = rule.Actions;

        // A Skip If, Abort If or Loop If never true does nothing.
        for (int i = 0; i < actions.Length; i++)
            if (actions[i].Function.Name is "Skip If" or "Abort If" or "Loop If" && Decide(actions[i].ParameterValues[0], facts) == false)
            {
                TakeOut(rule, new HashSet<int> { i });
                Branches++;
                return true;
            }

        if (Structure(actions) is not var (chains, whiles))
            return false;
        var landings = Landings(actions);

        // A while never true never runs.
        foreach (var loop in whiles)
            if (Decide(actions[loop.Start].ParameterValues[0], facts) == false)
            {
                var all = Range(loop.Start, loop.End);
                if (!Lands(landings, all, loop.Start, loop.End))
                {
                    TakeOut(rule, all);
                    Branches++;
                    return true;
                }
            }

        // An if keeps the parts that can run: none after one always true.
        foreach (var chain in chains)
        {
            var decisions = chain.Headers.Select(header => actions[header].Function.Name == "Else" ? true : Decide(actions[header].ParameterValues[0], facts)).ToList();
            var kept = new List<int>();
            for (int part = 0; part < decisions.Count; part++)
            {
                if (decisions[part] == false) continue;
                kept.Add(part);
                if (decisions[part] == true) break;
            }
            // Nothing worked out: the If and Else Ifs stay, with an Else (true) at the end as it is.
            bool lastIsElse = actions[chain.Headers[^1]].Function.Name == "Else";
            if (kept.Count == decisions.Count && decisions.Take(lastIsElse ? decisions.Count - 1 : decisions.Count).All(decision => decision is null))
                continue;

            var remove = new HashSet<int>();
            var replace = new Dictionary<int, Element>();
            if (kept.Count == 0)
                remove.UnionWith(Range(chain.Headers[0], chain.End));
            else if (decisions[kept[0]] == true)
            {
                // The first part left always runs: its actions stay, without a test.
                remove.UnionWith(Range(chain.Headers[0], chain.End));
                remove.ExceptWith(Range(chain.Headers[kept[0]] + 1, chain.BodyEnd(kept[0]) - 1));
            }
            else
            {
                remove.UnionWith(Range(chain.Headers[0], chain.End - 1));
                foreach (var part in kept)
                    remove.ExceptWith(Range(chain.Headers[part], chain.BodyEnd(part) - 1));
                // The first part left tests with If; a later one always true is the Else.
                var first = actions[chain.Headers[kept[0]]];
                if (first.Function.Name != "If")
                    replace[chain.Headers[kept[0]]] = Element.If(first.ParameterValues[0]).AddComment(first.Comment);
                var last = kept[^1];
                if (kept.Count > 1 && decisions[last] == true && actions[chain.Headers[last]].Function.Name != "Else")
                    replace[chain.Headers[last]] = Element.Else().AddComment(actions[chain.Headers[last]].Comment);
            }

            if (Lands(landings, remove, chain.Headers[0], chain.End))
                continue;

            // Which parts of the if statement this is never run (IfAction.cs).
            if (_ifs.TryGetValue(actions[chain.Headers[0]], out var track))
            {
                var parts = track.Parts ?? Enumerable.Range(0, chain.Headers.Count).ToArray();
                for (int part = 0; part < decisions.Count; part++)
                    if (!kept.Contains(part))
                        _ifCounts[track.Source].Removed[parts[part]] = _ifCounts[track.Source].Removed.GetValueOrDefault(parts[part]) + 1;
                // The If left, if one is, is the same statement's, with the parts kept.
                if (kept.Count > 0 && decisions[kept[0]] != true)
                {
                    var newFirst = replace.GetValueOrDefault(chain.Headers[kept[0]]) ?? actions[chain.Headers[kept[0]]];
                    _ifs[newFirst] = new IfTrack(track.Source, kept.Select(part => parts[part]).ToArray());
                }
            }

            foreach (var (index, element) in replace)
                rule.Actions[index] = element;
            TakeOut(rule, remove);
            Branches += decisions.Count - kept.Count;
            return true;
        }
        return false;
    }

    /// <summary>Whether a skip outside what is taken out lands inside it: then it isn't dead. Landing on the first action
    /// (the test) or the last (an End) is the same as landing where they lead.</summary>
    static bool Lands(Dictionary<int, List<int>> landings, HashSet<int> remove, int first, int last)
    {
        foreach (var (landing, from) in landings)
            if (remove.Contains(landing) && landing != first && landing != last && from.Any(skip => !remove.Contains(skip)))
                return true;
        return false;
    }

    static HashSet<int> Range(int first, int last) => first > last ? new() : Enumerable.Range(first, last - first + 1).ToHashSet();

    /// <summary>Subroutines nothing calls go. A call of a subroutine with nothing in it does nothing.</summary>
    bool LeaveOutUncalled(List<Rule> rules, Facts facts)
    {
        bool changed = false;
        var empty = rules.Where(rule => rule.RuleType == RuleType.Subroutine && !Untouched(rule) && rule.Actions.Length == 0)
            .Select(rule => rule.Subroutine).ToHashSet();

        for (int r = rules.Count - 1; r >= 0; r--)
        {
            var rule = rules[r];
            if (rule.RuleType == RuleType.Subroutine && !Untouched(rule) && !facts.Called.Contains(rule.Subroutine))
            {
                NeverCalled.Add(rule.Name);
                LeftOut(rule);
                rules.RemoveAt(r);
                changed = true;
            }
        }

        if (empty.Count > 0)
            foreach (var rule in rules)
            {
                if (Untouched(rule) || !CanTakeOut(rule))
                    continue;
                var calls = new HashSet<int>();
                for (int i = 0; i < rule.Actions.Length; i++)
                    if (rule.Actions[i].Function.Name is "Call Subroutine" or "Start Rule" && rule.Actions[i].ParameterValues[0] is Subroutine called && empty.Contains(called.Name))
                        calls.Add(i);
                if (calls.Count > 0)
                {
                    TakeOut(rule, calls);
                    changed = true;
                }
            }
        return changed;
    }

    /// <summary>The sets of variables never used go.</summary>
    bool LeaveOutSets(List<Rule> rules, Facts facts)
    {
        bool changed = false;
        foreach (var rule in rules)
        {
            if (Untouched(rule) || !CanTakeOut(rule))
                continue;
            var dead = new HashSet<int>();
            for (int i = 0; i < rule.Actions.Length; i++)
                if (WriteOf(rule.Actions[i]) is { Target: Place target, Loop: false, Effect: false } && !facts.IsUsed(target))
                {
                    dead.Add(i);
                    _reasons.TryAdd(target, "unused");
                }
            if (dead.Count > 0)
            {
                TakeOut(rule, dead);
                changed = true;
            }
        }
        return changed;
    }

    /// <summary>An if with nothing in any part, an empty part at the end of one, a skip of no actions, an Abort at the end
    /// of a rule (not a subroutine's, which would end the rule calling it); then a rule with no actions.</summary>
    bool Tidy(List<Rule> rules)
    {
        bool changed = false;
        for (int r = rules.Count - 1; r >= 0; r--)
        {
            var rule = rules[r];
            if (Untouched(rule))
                continue;
            if (CanTakeOut(rule))
                while (TidyOne(rule))
                    changed = true;
            if (rule.Actions.Length == 0 && rule.RuleType != RuleType.Subroutine && !_titles.Contains(rule))
            {
                NothingLeft.Add(rule.Name);
                LeftOut(rule);
                rules.RemoveAt(r);
                changed = true;
            }
        }
        return changed;
    }

    bool TidyOne(Rule rule)
    {
        var actions = rule.Actions;
        if (actions.Length == 0)
            return false;

        if (actions[^1].Function.Name == "Abort" && rule.RuleType != RuleType.Subroutine)
        {
            TakeOut(rule, new HashSet<int> { actions.Length - 1 });
            return true;
        }

        for (int i = 0; i < actions.Length; i++)
            if (actions[i].Function.Name is "Skip" or "Skip If" && SkipCounts(actions[i]).All(count => CountValue(count.Count) == 0))
            {
                TakeOut(rule, new HashSet<int> { i });
                return true;
            }

        if (Structure(actions) is not var (chains, _))
            return false;
        var landings = Landings(actions);
        foreach (var chain in chains)
        {
            // Nothing in any part: the tests do nothing either.
            if (Enumerable.Range(0, chain.Headers.Count).All(part => chain.BodyEnd(part) == chain.Headers[part] + 1))
            {
                var all = Range(chain.Headers[0], chain.End);
                if (!Lands(landings, all, chain.Headers[0], chain.End))
                {
                    TakeOut(rule, all);
                    return true;
                }
            }
            // An empty part at the end, after others.
            int last = chain.Headers.Count - 1;
            if (last > 0 && chain.BodyEnd(last) == chain.Headers[last] + 1)
            {
                var header = new HashSet<int> { chain.Headers[last] };
                if (!Lands(landings, header, -1, -1))
                {
                    TakeOut(rule, header);
                    return true;
                }
            }
        }
        return false;
    }

    // ~ The actions of a rule ~

    /// <summary>An if: its If, Else If and Else actions, and its End.</summary>
    sealed record Chain(List<int> Headers, int End)
    {
        /// <summary>Where a part's actions end: the next part's header, or the End.</summary>
        public int BodyEnd(int part) => part + 1 < Headers.Count ? Headers[part + 1] : End;
    }

    sealed record Loop(int Start, int End);

    /// <summary>The ifs and whiles of a rule's actions, or null when the Ifs, loops and Ends don't pair up.</summary>
    static (List<Chain> Chains, List<Loop> Whiles)? Structure(Element[] actions)
    {
        var chains = new List<Chain>();
        var whiles = new List<Loop>();
        var open = new Stack<(string Kind, int Start, List<int> Headers)>();
        for (int i = 0; i < actions.Length; i++)
            switch (actions[i].Function.Name)
            {
                case "If":
                    open.Push(("If", i, [i]));
                    break;
                case "While":
                    open.Push(("While", i, []));
                    break;
                case "For Global Variable" or "For Player Variable":
                    open.Push(("For", i, []));
                    break;
                case "Else If" or "Else":
                    if (open.Count == 0 || open.Peek().Kind != "If" || actions[open.Peek().Headers[^1]].Function.Name == "Else")
                        return null;
                    open.Peek().Headers.Add(i);
                    break;
                case "End":
                    if (open.Count == 0)
                        return null;
                    var block = open.Pop();
                    if (block.Kind == "If") chains.Add(new Chain(block.Headers, i));
                    else if (block.Kind == "While") whiles.Add(new Loop(block.Start, i));
                    break;
            }
        return open.Count == 0 ? (chains, whiles) : null;
    }

    /// <summary>The counts of a Skip or Skip If: its own, or each of a switch's array of them; with the element each is
    /// in and its place there.</summary>
    static IEnumerable<(IWorkshopTree Count, Element Parent, int Index)> SkipCounts(Element action)
    {
        int position = action.Function.Name switch { "Skip" => 0, "Skip If" => 1, _ => -1 };
        if (position < 0 || position >= action.ParameterValues.Length)
            yield break;
        var count = action.ParameterValues[position];
        if (count is Element { Function.Name: "Value In Array", ParameterValues: [Element { Function.Name: "Array" } array, _] })
        {
            for (int i = 0; i < array.ParameterValues.Length; i++)
                yield return (array.ParameterValues[i], array, i);
        }
        else
            yield return (count, action, position);
    }

    static int? CountValue(IWorkshopTree count)
    {
        try
        {
            return count switch
            {
                DynamicSkip skip => skip.Value(),
                NumberElement number when number.Value >= 0 && number.Value == Math.Floor(number.Value) => (int)number.Value,
                _ => null
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Where the rule's skips land (the action they go on from), and the skips landing there.</summary>
    static Dictionary<int, List<int>> Landings(Element[] actions)
    {
        var landings = new Dictionary<int, List<int>>();
        for (int i = 0; i < actions.Length; i++)
            foreach (var (count, _, _) in SkipCounts(actions[i]))
                if (CountValue(count) is int value)
                {
                    if (!landings.TryGetValue(i + 1 + value, out var from))
                        landings[i + 1 + value] = from = new();
                    from.Add(i);
                }
        return landings;
    }

    /// <summary>Whether actions can be taken out of a rule: each skip's count is a number, or a marker's in the actions as
    /// made (and those line up with the rule's actions), and no marker's count is kept anywhere else.</summary>
    static bool CanTakeOut(Rule rule)
    {
        if (rule.Made is not null && rule.Made.Count(item => item.IsAction) != rule.Actions.Length)
            return false;
        foreach (var action in rule.Actions)
        {
            int counted = 0;
            if (action.Function.Name is "Skip" or "Skip If")
                foreach (var (count, _, _) in SkipCounts(action))
                {
                    if (count is DynamicSkip && rule.Made is null) return false;
                    if (count is not (DynamicSkip or NumberElement) || CountValue(count) is null) return false;
                    if (count is DynamicSkip) counted++;
                }
            if (DynamicSkips(action) != counted)
                return false;
        }
        return true;
    }

    static int DynamicSkips(IWorkshopTree tree) => tree switch
    {
        DynamicSkip => 1,
        Element element => element.ParameterValues.Sum(DynamicSkips),
        _ => 0
    };

    /// <summary>Takes actions out of a rule, and out of its actions as made; the numbers of skips over them go down (a
    /// marker's count counts again).</summary>
    static void TakeOut(Rule rule, HashSet<int> indexes)
    {
        if (indexes.Count == 0)
            return;
        var actions = rule.Actions;
        for (int i = 0; i < actions.Length; i++)
        {
            if (indexes.Contains(i))
                continue;
            foreach (var (count, parent, position) in SkipCounts(actions[i]).ToList())
                if (count is NumberElement number && CountValue(number) is int span)
                {
                    int over = indexes.Count(index => index > i && index <= i + span);
                    if (over > 0)
                        parent.ParameterValues[position] = Element.Num(span - over);
                }
        }

        // The same list the markers are in: changed where it is.
        if (rule.Made is not null)
        {
            var kept = new List<IActionList>(rule.Made.Count);
            int action = 0;
            foreach (var item in rule.Made)
            {
                if (item.IsAction && indexes.Contains(action++))
                    continue;
                kept.Add(item);
            }
            rule.Made.Clear();
            rule.Made.AddRange(kept);
        }
        rule.Actions = actions.Where((_, index) => !indexes.Contains(index)).ToArray();
    }

    void LeftOut(Rule rule) => _leftOut.Add(rule);

    // ~ After ~

    /// <summary>Variables and subroutines nothing names any more aren't declared.</summary>
    void Declarations(List<Rule> rules)
    {
        var variables = new HashSet<WorkshopVariable>();
        var places = new HashSet<(bool, int)>();
        var spread = new bool[2];
        var subroutines = new HashSet<string>(rules.Where(rule => rule.RuleType == RuleType.Subroutine).Select(rule => rule.Subroutine));

        void Name(IWorkshopTree tree)
        {
            switch (tree)
            {
                case WorkshopVariable variable:
                    variables.Add(variable);
                    break;
                case Subroutine subroutine:
                    subroutines.Add(subroutine.Name);
                    break;
                case Element element:
                    if (ReadOf(element) is var (place, player) && place.Index >= 0)
                    {
                        variables.Add(place.Variable);
                        places.Add((place.Variable.IsGlobal, place.Index));
                        if (player is not null) Name(player);
                        return;
                    }
                    if (WriteOf(element) is { Target: Place { Index: >= 0 } target })
                        places.Add((target.Variable.IsGlobal, target.Index));
                    foreach (var part in element.ParameterValues)
                    {
                        if (part is WorkshopVariable variable && IsCollection(variable) && !(WriteOf(element) is { Target.Index: >= 0 }))
                            spread[variable.IsGlobal ? 0 : 1] = true;
                        Name(part);
                    }
                    break;
            }
        }

        foreach (var rule in rules)
        {
            foreach (var condition in rule.Conditions ?? [])
                Name(condition.Element);
            foreach (var action in rule.Actions ?? [])
                Name(action);
        }

        Variables.KeepOnly(variables.Contains, (isGlobal, index) => spread[isGlobal ? 0 : 1] || places.Contains((isGlobal, index)));
        script.SubroutineCollection.KeepOnly(subroutine => subroutines.Contains(subroutine.Name));
    }

    /// <summary>The names of what was left out, and each rule's element count lens counted again.</summary>
    void Report()
    {
        foreach (var (place, reason) in _reasons)
            (reason == "unused" ? NeverUsed : NeverSet).Add(NameOf(place));
        NeverUsed.Sort(StringComparer.Ordinal);
        NeverSet.Sort(StringComparer.Ordinal);

        var left = _leftOut.ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var (lens, rules, template) in _lenses)
        {
            var kept = rules.Where(rule => !left.Contains(rule)).ToList();
            if (kept.Count == 0) lens.LeftOut();
            else lens.RulesParsed(kept, template);
        }
    }

    string NameOf(Place place) => place.Index < 0 ? place.Variable.Name
        : Variables.ExtendedName(place.Variable.IsGlobal, place.Index) ?? $"{place.Variable.Name}[{place.Index}]";

    // ~ For the editor and the language server ~

    /// <summary>A place in the code dead code leaves out, and why: "unused" (a variable set but never used), "unset" (a
    /// variable never set, or set only to 0), "never runs" (a rule), "branch" (a part of an if that never runs), "uncalled" (a
    /// subroutine), "nothing left" (a rule). Location is where it is named; Whole, all of it.</summary>
    public record Finding(string Kind, string Name, Location Location, Location? Whole);

    /// <summary>What the language server's hint over a finding says (IScriptCompiler.cs).</summary>
    public static string HintOf(Finding finding) => finding.Kind switch
    {
        "unused" => "Set but never used: its sets are left out of the workshop code (ds.toml's remove_dead_code)",
        "unset" => "Always 0: it is never set to anything else, so its uses are 0 in the workshop code (ds.toml's remove_dead_code)",
        "never runs" => "Never runs: a condition of it is never true, so it is left out of the workshop code (ds.toml's remove_dead_code)",
        "branch" => "Never runs: its test always comes out the same, so it is left out of the workshop code (ds.toml's remove_dead_code)",
        "uncalled" => "Never called: it is left out of the workshop code (ds.toml's remove_dead_code)",
        _ => "Does nothing once dead code is left out, so it is left out of the workshop code (ds.toml's remove_dead_code)",
    };

    /// <summary>What dead code left out, where the code says it: the globalvars and playervars, the rules, the
    /// subroutines of functions, the parts of if statements that never run in any place they are compiled.</summary>
    public List<Finding> Findings()
    {
        var findings = new List<Finding>();
        if (!Ran)
            return findings;

        // The globalvars and playervars, from their places.
        foreach (var variable in script.RulesetVariables)
        {
            if (!script.DefaultIndexAssigner.TryGet(variable, out var gettable) || gettable is not IndexReference reference)
                continue;
            Place? place = reference.Index is null || reference.Index.Length == 0 ? new Place(reference.WorkshopVariable)
                : reference.Index.Length == 1 && PlaceAt(reference.Index[0]) is int index ? new Place(reference.WorkshopVariable, index) : null;
            if (place is Place found && _reasons.TryGetValue(found, out var reason))
                findings.Add(new(reason, variable.Name, variable.DefinedAt, null));
        }

        // Rules: when all a rule's (a template's) are left out, with the reason the first had.
        foreach (var group in _leftOut.Where(rule => rule.Origin is not null).GroupBy(rule => rule.Origin!))
        {
            if (group.Count() < _made.GetValueOrDefault(group.Key))
                continue;
            var rule = group.First();
            string kind = NeverRun.Contains(rule.Name) ? "never runs" : NeverCalled.Contains(rule.Name) ? "uncalled" : "nothing left";
            findings.Add(new(kind, group.Key.Written ?? rule.Name, new Location(group.Key.Uri, group.Key.Name), new Location(group.Key.Uri, group.Key.Whole)));
        }

        // Parts of ifs left out every time they were compiled.
        foreach (var (source, count) in _ifCounts)
            foreach (var (part, removed) in count.Removed)
                if (removed >= count.Translations && source.PartRange(part) is DocRange range)
                {
                    findings.Add(new("branch", part == 0 ? "if" : "else", new Location(source.Uri, range), new Location(source.Uri, range)));
                }

        return findings;
    }

    sealed record IfTrack(IfAction Source, int[]? Parts);

    sealed class IfCount
    {
        public int Translations;
        public readonly Dictionary<int, int> Removed = new();
    }
}
