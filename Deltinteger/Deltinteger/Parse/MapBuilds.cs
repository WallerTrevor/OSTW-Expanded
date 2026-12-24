#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Deltin.Deltinteger.Elements;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// A build for some maps (ds.toml's <c>maps</c>, the editor's Build bar). The game is taken to be played only on them,
/// so a test of the current map against a map is worked out when compiling, and the other maps' data drops out:
/// <list type="bullet">
/// <item><c>CurrentMap() == Map.Hanamura</c> is true in a build for Hanamura alone and false in a build without it;
/// != the other way round. Array Contains and Index Of Array Value of the current map in a list of maps are worked out
/// the same way (<c>[Map.Busan, Map.Ilios].Contains(CurrentMap())</c>, the library's map tables).</item>
/// <item>What a worked-out test decides is worked out after it: !, &amp;&amp;, ||, If-Then-Else, comparisons of numbers and
/// Value In Array at a known index. A <c>CurrentMap() switch</c> keeps only the build's map's value. In a build for
/// several maps, a !, &amp;&amp; or || of map tests that all of them answer the same way is worked out too.</item>
/// <item>A rule with a condition that is now false is left out of the build, and a condition now true is dropped from its
/// rule. An if statement keeps only the parts that can run (IfAction).</item>
/// </list>
/// A build for every map (none named) changes nothing. CurrentMap() itself stays where it is used as a value, so a message
/// showing the map shows the one being played.
/// </summary>
public class MapBuild
{
    public static readonly MapBuild AllMaps = new([]);

    /// <summary>The build's maps, or none for a build for every map.</summary>
    public IReadOnlyList<ElementEnumMember> Maps { get; }
    public bool ForAllMaps => Maps.Count == 0;
    /// <summary>The names of the rules the build left out, in the order they were.</summary>
    public List<string> LeftOutRules { get; } = new();

    readonly HashSet<string> _maps;

    MapBuild(IReadOnlyList<ElementEnumMember> maps)
    {
        Maps = maps;
        _maps = maps.Select(map => map.Name).ToHashSet();
    }

    /// <summary>The build for the maps named. Names that aren't maps are added to <paramref name="unknown"/>.</summary>
    public static MapBuild For(IEnumerable<string>? names, List<string> unknown)
    {
        var maps = new List<ElementEnumMember>();
        foreach (var name in names ?? [])
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;
            if (FindMap(name) is ElementEnumMember map)
            {
                if (!maps.Contains(map)) maps.Add(map);
            }
            else unknown.Add(name);
        }
        return maps.Count == 0 ? AllMaps : new(maps);
    }

    /// <summary>The map with the name, written as OSTW code writes it (Kings_Row) or as the workshop does (King's Row).
    /// Case, spaces, punctuation and accents don't matter.</summary>
    public static ElementEnumMember? FindMap(string name)
    {
        string key = Key(name);
        return key.Length == 0 ? null : ElementRoot.Instance.GetEnum("Map").Members.FirstOrDefault(member => Key(member.CodeName()) == key || Key(member.Name) == key);
    }

    static string Key(string name)
    {
        var builder = new StringBuilder();
        // Decomposed, an accent is a mark of its own, which isn't a letter.
        foreach (char character in name.Normalize(NormalizationForm.FormD))
            if (char.IsLetterOrDigit(character))
                builder.Append(char.ToLowerInvariant(character));
        return builder.ToString();
    }

    /// <summary>Works out the rules' tests of the current map. A rule with a condition that is now false is left out,
    /// and a condition now true is dropped. The rules' elements are changed where they are, as the optimizer does.</summary>
    public List<Rule> Apply(List<Rule> rules)
    {
        if (ForAllMaps)
            return rules;

        var kept = new List<Rule>(rules.Count);
        foreach (var rule in rules)
        {
            if (rule.Conditions is not null)
            {
                var conditions = new List<Condition>();
                bool never = false;
                foreach (var condition in rule.Conditions)
                {
                    // A disabled condition doesn't decide anything: it stays as it is written.
                    if (condition.Disabled)
                    {
                        conditions.Add(condition);
                        continue;
                    }
                    var folded = Fold(condition.Element, out bool changed);
                    // Only a condition the build worked out: one written as false (a rule switched off) stays.
                    if (changed && Known(folded) is bool holds)
                    {
                        never = !holds;
                        if (never) break;
                        continue;
                    }
                    conditions.Add(!changed || folded is not Element element ? condition : new Condition(element) { Comment = condition.Comment, Disabled = condition.Disabled });
                }
                if (never)
                {
                    LeftOutRules.Add(rule.Name);
                    continue;
                }
                rule.Conditions = conditions.ToArray();
            }

            if (rule.Actions is not null)
                for (int i = 0; i < rule.Actions.Length; i++)
                    if (Fold(rule.Actions[i], out _) is Element action)
                        rule.Actions[i] = action;

            kept.Add(rule);
        }
        return kept;
    }

    /// <summary>Works out the value's tests of the current map and what they decide, changing its elements where they
    /// are. Gives the value that takes its place.</summary>
    public IWorkshopTree Fold(IWorkshopTree value) => ForAllMaps ? value : Fold(value, out _);

    /// <summary>Works out a condition's tests of the current map: true or false when they decide it, else null. The
    /// condition as it is left is <paramref name="folded"/>. One the build doesn't reach is left to the game even when it
    /// is true or false already.</summary>
    public bool? Holds(IWorkshopTree condition, out IWorkshopTree folded)
    {
        if (ForAllMaps)
        {
            folded = condition;
            return null;
        }
        folded = Fold(condition, out bool changed);
        return changed ? Known(folded) : null;
    }

    IWorkshopTree Fold(IWorkshopTree value, out bool changed)
    {
        changed = false;
        if (value is not Element element)
            return value;

        for (int i = 0; i < element.ParameterValues.Length; i++)
        {
            var part = Fold(element.ParameterValues[i], out bool partChanged);
            if (partChanged)
            {
                element.ParameterValues[i] = part;
                changed = true;
            }
        }

        // Only what a worked-out test reaches is simplified: the rest is the optimizer's.
        var result = Decide(element) ?? (changed ? Simplify(element) : null) ?? DecideForEachMap(element);
        if (result is null)
            return element;
        changed = true;
        return result;
    }

    /// <summary>A test of the current map that the build decides: True or False, or the index for Index Of Array Value.
    /// Null when the build leaves it to the game.</summary>
    Element? Decide(Element element)
    {
        var parts = element.ParameterValues;
        switch (element.Function.Name)
        {
            case "Compare":
                {
                    var op = ((OperatorElement)parts[1]).Operator;
                    if (op is not (Operator.Equal or Operator.NotEqual))
                        return null;
                    var map = IsCurrentMap(parts[0]) ? MapConstant(parts[2]) : IsCurrentMap(parts[2]) ? MapConstant(parts[0]) : null;
                    if (map is null)
                        return null;
                    bool? same = !_maps.Contains(map.Name) ? false : Maps.Count == 1 ? true : null;
                    return same is bool known ? Boolean(known == (op == Operator.Equal)) : null;
                }

            case "Array Contains":
                {
                    if (!IsCurrentMap(parts[1]) || MapList(parts[0]) is not List<ElementEnumMember> list)
                        return null;
                    int inList = Maps.Count(map => list.Any(item => item.Name == map.Name));
                    return inList == 0 ? Boolean(false) : inList == Maps.Count ? Boolean(true) : null;
                }

            case "Index Of Array Value":
                {
                    if (!IsCurrentMap(parts[1]) || MapList(parts[0]) is not List<ElementEnumMember> list)
                        return null;
                    // Known when every map of the build is at the same place in the list (or none is in it).
                    var indexes = Maps.Select(map => list.FindIndex(item => item.Name == map.Name)).Distinct().ToArray();
                    return indexes.Length == 1 ? Element.Num(indexes[0]) : null;
                }
        }
        return null;
    }

    /// <summary>A !, &amp;&amp; or || of tests of the current map that every map of the build answers the same way, as
    /// <c>CurrentMap() == Map.Hanamura || CurrentMap() == Map.Hanamura_Winter</c> in a build for both. Null otherwise.</summary>
    Element? DecideForEachMap(Element element)
    {
        if (Maps.Count < 2 || element.Function.Name is not ("Not" or "And" or "Or") || On(element, Maps[0]) is not bool value)
            return null;
        for (int i = 1; i < Maps.Count; i++)
            if (On(element, Maps[i]) != value)
                return null;
        return Boolean(value);
    }

    /// <summary>A value made of tests of the current map (with !, &amp;&amp; and ||) on one map, or null when something
    /// else has a say in it.</summary>
    static bool? On(IWorkshopTree value, ElementEnumMember map)
    {
        if (Known(value) is bool known)
            return known;
        if (value is not Element element)
            return null;
        var parts = element.ParameterValues;
        switch (element.Function.Name)
        {
            case "Not":
                return !On(parts[0], map);

            case "And":
                {
                    bool? a = On(parts[0], map), b = On(parts[1], map);
                    return a == false || b == false ? false : a == true && b == true ? true : null;
                }

            case "Or":
                {
                    bool? a = On(parts[0], map), b = On(parts[1], map);
                    return a == true || b == true ? true : a == false && b == false ? false : null;
                }

            case "Compare":
                {
                    var op = ((OperatorElement)parts[1]).Operator;
                    var other = IsCurrentMap(parts[0]) ? MapConstant(parts[2]) : IsCurrentMap(parts[2]) ? MapConstant(parts[0]) : null;
                    if (other is null || op is not (Operator.Equal or Operator.NotEqual))
                        return null;
                    return (other.Name == map.Name) == (op == Operator.Equal);
                }

            case "Array Contains":
                return IsCurrentMap(parts[1]) && MapList(parts[0]) is List<ElementEnumMember> list ? list.Any(item => item.Name == map.Name) : null;
        }
        return null;
    }

    /// <summary>What a value with a worked-out part works out to, when it can be known.</summary>
    static Element? Simplify(Element element)
    {
        var parts = element.ParameterValues;
        switch (element.Function.Name)
        {
            case "Not":
                return Known(parts[0]) is bool value ? Boolean(!value) : null;

            case "And":
                {
                    bool? a = Known(parts[0]), b = Known(parts[1]);
                    if (a == false || b == false) return Boolean(false);
                    if (a == true) return parts[1] as Element;
                    if (b == true) return parts[0] as Element;
                    return null;
                }

            case "Or":
                {
                    bool? a = Known(parts[0]), b = Known(parts[1]);
                    if (a == true || b == true) return Boolean(true);
                    if (a == false) return parts[1] as Element;
                    if (b == false) return parts[0] as Element;
                    return null;
                }

            case "If-Then-Else":
                return Known(parts[0]) is bool condition ? parts[condition ? 1 : 2] as Element : null;

            case "Compare":
                {
                    var op = ((OperatorElement)parts[1]).Operator;
                    if (parts[0] is NumberElement a && parts[2] is NumberElement b)
                        return Boolean(op switch
                        {
                            Operator.Equal => a.Value == b.Value,
                            Operator.NotEqual => a.Value != b.Value,
                            Operator.LessThan => a.Value < b.Value,
                            Operator.LessThanOrEqual => a.Value <= b.Value,
                            Operator.GreaterThan => a.Value > b.Value,
                            _ => a.Value >= b.Value
                        });
                    if (op is Operator.Equal or Operator.NotEqual && Known(parts[0]) is bool x && Known(parts[2]) is bool y)
                        return Boolean((x == y) == (op == Operator.Equal));
                    return null;
                }

            case "Value In Array":
                // Only a whole index inside the array: outside it, the game gives 0.
                if (parts[1] is NumberElement index && parts[0] is Element { Function.Name: "Array" } array &&
                    index.Value == Math.Floor(index.Value) && index.Value >= 0 && index.Value < array.ParameterValues.Length)
                    return array.ParameterValues[(int)index.Value] as Element;
                return null;
        }
        return null;
    }

    /// <summary>True or False when the value is one of them.</summary>
    public static bool? Known(IWorkshopTree value) => value is Element element && element.TryGetConstant(out bool boolean) ? boolean : null;

    static Element Boolean(bool value) => value ? Element.True() : Element.False();

    static bool IsCurrentMap(IWorkshopTree value) => value is Element { Function.Name: "Current Map" };

    /// <summary>The map of a map value, Map(Hanamura).</summary>
    static ElementEnumMember? MapConstant(IWorkshopTree value) =>
        value is Element { Function.Name: "Map" } map && map.ParameterValues.Length == 1 && map.ParameterValues[0] is ElementEnumMember member ? member : null;

    /// <summary>The maps of an array that holds only maps, in order.</summary>
    static List<ElementEnumMember>? MapList(IWorkshopTree value)
    {
        if (value is Element { Function.Name: "Empty Array" })
            return new();
        if (value is not Element { Function.Name: "Array" } array)
            return null;
        var maps = new List<ElementEnumMember>();
        foreach (var item in array.ParameterValues)
        {
            if (MapConstant(item) is not ElementEnumMember map)
                return null;
            maps.Add(map);
        }
        return maps;
    }
}
