using System.Text.RegularExpressions;
using Deltin.Deltinteger.Emulator;

namespace Deltinteger.Tests;

/// <summary>
/// The OSTW library's collections (Modules/OSTW library/collections/collections.ostw): List, Queue, Set and
/// Dictionary are generic structs over workshop arrays, run here in the emulator.
/// </summary>
[TestClass]
public class CollectionsTest
{
    const string Import = """import "!OSTW library/collections/collections.ostw";""" + "\n";

    static EmulateValue[] Values(params EmulateValue[] values) => values;

    /// <summary>The names in the compiled code's variables block.</summary>
    static string[] VariableNames(string code)
    {
        var block = Regex.Match(code, @"variables\s*\{(.*?)\}", RegexOptions.Singleline).Groups[1].Value;
        return Regex.Matches(block, @"^\s*\d+:\s*(\w+)", RegexOptions.Multiline).Select(match => match.Groups[1].Value).ToArray();
    }

    [TestMethod("Collections: a list")]
    public void ListOperations()
    {
        Compile(Import + """
        globalvar List<Number> numbers;

        rule: "List" {
            define startCount = numbers.Count;
            numbers.Add(3);
            numbers.AddAll([4, 5]);
            numbers.Insert(1, 9);
            numbers.SetAt(0, 1);
            numbers.RemoveAt(2);
            numbers.Remove(5);
            define items = numbers.Items;
            define count = numbers.Count;
            define first = numbers.First;
            define last = numbers.Last;
            define second = numbers.ValueAt(1);
            define whereNine = numbers.IndexOf(9);
            define hasNine = numbers.Contains(9);
            define hasFive = numbers.Contains(5);
            define wasEmpty = numbers.IsEmpty;
            numbers.Clear();
            define isEmpty = numbers.IsEmpty;
        }
        """).AssertOk().EmulateTick()
        // A collection starts empty, not as 0 (appending to 0 would give [0, value]).
        .AssertVariable("startCount", 0)
        // [3] -> [3, 4, 5] -> [3, 9, 4, 5] -> [1, 9, 4, 5] -> [1, 9, 5] -> [1, 9]
        .AssertVariable("items", Values(1, 9))
        .AssertVariable("count", 2)
        .AssertVariable("first", 1)
        .AssertVariable("last", 9)
        .AssertVariable("second", 9)
        .AssertVariable("whereNine", 1)
        .AssertVariable("hasNine", true)
        .AssertVariable("hasFive", false)
        .AssertVariable("wasEmpty", false)
        .AssertVariable("isEmpty", true)
        .AssertVariable("numbers_Items", Values());
    }

    [TestMethod("Collections: a queue gives values back in the order they came")]
    public void QueueOperations()
    {
        Compile(Import + """
        globalvar Queue<Number> waiting;
        globalvar Number taken;
        globalvar Number takenAgain;

        rule: "Queue" {
            waiting.Add(10);
            waiting.Add(20);
            waiting.Add(30);
            waiting.Add(40);
            define nextBefore = waiting.Next;
            waiting.TakeNext(taken);
            waiting.RemoveNext();
            waiting.TakeNext(takenAgain);
            define left = waiting.Items;
            define count = waiting.Count;
            define hasForty = waiting.Contains(40);
            waiting.Remove(40);
            define emptyAfterRemove = waiting.IsEmpty;
            waiting.Add(50);
            waiting.Clear();
            define countAfterClear = waiting.Count;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("nextBefore", 10)
        .AssertVariable("taken", 10)
        .AssertVariable("takenAgain", 30)
        .AssertVariable("left", Values(40))
        .AssertVariable("count", 1)
        .AssertVariable("hasForty", true)
        .AssertVariable("emptyAfterRemove", true)
        .AssertVariable("countAfterClear", 0);
    }

    [TestMethod("Collections: a set keeps each value once")]
    public void SetOperations()
    {
        Compile(Import + """
        globalvar Set<Number> visited;

        rule: "Set" {
            visited.Add(7);
            visited.Add(8);
            visited.Add(7);
            define count = visited.Count;
            define hasSeven = visited.Contains(7);
            visited.Remove(7);
            define hasSevenAfter = visited.Contains(7);
            define left = visited.Items;
            visited.Clear();
            define isEmpty = visited.IsEmpty;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("count", 2)
        .AssertVariable("hasSeven", true)
        .AssertVariable("hasSevenAfter", false)
        .AssertVariable("left", Values(8))
        .AssertVariable("isEmpty", true);
    }

    [TestMethod("Collections: a dictionary finds values by key")]
    public void DictionaryOperations()
    {
        Compile(Import + """
        globalvar Dictionary<Number, Number> scores;

        rule: "Dictionary" {
            scores.Set(1, 100);
            scores.Set(2, 200);
            scores.Set(3, 300);
            scores.Set(2, scores.ValueOf(2) + 5);
            define two = scores.ValueOf(2);
            define missing = scores.ValueOf(9);
            define fallback = scores.ValueOf(9, -1);
            define notFallback = scores.ValueOf(1, -1);
            define hasThree = scores.Has(3);
            define hasNine = scores.Has(9);
            define keyOf300 = scores.KeyOf(300);
            scores.Remove(1);
            scores.Remove(9);
            define keys = scores.Keys;
            define values = scores.Values;
            define count = scores.Count;
            define three = scores.ValueOf(3);
            scores.Clear();
            define isEmpty = scores.IsEmpty;
            define valuesAfterClear = scores.Values;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("two", 205)
        .AssertVariable("missing", 0)
        .AssertVariable("fallback", -1)
        .AssertVariable("notFallback", 100)
        .AssertVariable("hasThree", true)
        .AssertVariable("hasNine", false)
        .AssertVariable("keyOf300", 3)
        // Removing key 1 took its value too; removing a key that is not there changed nothing.
        .AssertVariable("keys", Values(2, 3))
        .AssertVariable("values", Values(205, 300))
        .AssertVariable("count", 2)
        .AssertVariable("three", 300)
        .AssertVariable("isEmpty", true)
        .AssertVariable("valuesAfterClear", Values());
    }

    [TestMethod("Collections: a dictionary counts per key")]
    public void DictionaryCounting()
    {
        Compile(Import + """
        globalvar Dictionary<Number, Number> kills;

        rule: "Count kills" {
            kills.Set(4, kills.ValueOf(4) + 1);
            kills.Set(4, kills.ValueOf(4) + 1);
            kills.Set(6, kills.ValueOf(6) + 1);
            define four = kills.ValueOf(4);
            define six = kills.ValueOf(6);
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("four", 2)
        .AssertVariable("six", 1);
    }

    [TestMethod("Collections: a local collection starts empty")]
    public void LocalStartsEmpty()
    {
        Compile(Import + """
        rule: "Local" {
            List<Number> picked;
            picked.Add(1);
            define items = picked.Items;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("items", Values(1));
    }

    [TestMethod("Collections: a class field starts empty in each new object")]
    public void ClassFieldStartsEmpty()
    {
        Compile(Import + """
        class Zombie {
            public Queue<Number> Path;
        }

        rule: "Objects" {
            Zombie first = new Zombie();
            first.Path.Add(5);
            first.Path.Add(6);
            delete first;
            // The new object takes the deleted one's slot: its queue must not keep 5 and 6.
            Zombie second = new Zombie();
            define count = second.Path.Count;
            second.Path.Add(7);
            define items = second.Path.Items;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("count", 0)
        .AssertVariable("items", Values(7));
    }

    [TestMethod("Collections: no hidden variables")]
    public void NoHiddenVariables()
    {
        var code = Compile(Import + """
        globalvar Queue<Number> waiting;
        globalvar Dictionary<Number, Number> scores;
        globalvar Set<Number> seen;
        globalvar Number taken;

        rule: "Uses" {
            waiting.Add(1);
            waiting.TakeNext(taken);
            waiting.TakeNext(taken);
            scores.Set(1, 2);
            scores.Remove(1);
            seen.Add(3);
        }
        """).AssertOk().Code;
        CollectionAssert.AreEquivalent(new[] { "waiting_Items", "scores_Keys", "scores_Values", "seen_Items", "taken" }, VariableNames(code));
    }

    [TestMethod("Collections: player variables and the whole library compile")]
    public void PlayerVariablesCompile()
    {
        Compile("""
        import "!OSTW library/library.ostw";

        playervar Queue<Vector> waypoints;
        playervar Vector target;
        globalvar Dictionary<Player, Number> kills;

        rule: "Player" Event.OngoingPlayer {
            waypoints.Add(PositionOf(EventPlayer()));
            waypoints.TakeNext(target);
            kills.Set(EventPlayer(), kills.ValueOf(EventPlayer()) + 1);
        }
        """).AssertOk();
    }

    [TestMethod("Collections: an array is kept as one value")]
    public void ArraysAreKeptWhole()
    {
        var result = Compile(Import + """
        globalvar List<Number[]> rows;
        globalvar Dictionary<Number, Number[]> paths;

        rule: "Arrays" {
            rows.Add([1, 2]);
            rows.Add([3]);
            rows.Insert(1, [5, 6]);
            rows.AddAll([[7], [8, 9]]);
            define count = rows.Count;
            define first = rows.First;
            define second = rows.ValueAt(1);
            define last = rows.Last;
            paths.Set(1, [10, 11]);
            paths.Set(2, [12]);
            paths.Set(1, [13]);
            define pathCount = paths.Count;
            define one = paths.ValueOf(1);
            define two = paths.ValueOf(2);
        }
        """).AssertOk();
        // Append To Array adds an array's values one by one: the compiler wraps a T that is an array where the
        // generic code is compiled, as it does for a Number[][] written out.
        StringAssert.Contains(result.Code, "Modify Global Variable(rows_Items, Append To Array, Array(Array(1, 2)));");
        result.EmulateTick()
            .AssertVariable("count", 5)
            .AssertVariable("first", Values(1, 2))
            .AssertVariable("second", Values(5, 6))
            .AssertVariable("last", Values(8, 9))
            // Each key keeps its own array: the values stay at their keys' positions.
            .AssertVariable("pathCount", 2)
            .AssertVariable("one", Values(13))
            .AssertVariable("two", Values(12));
    }

    [TestMethod("Generic code: an array T is wrapped by +=, + and ModAppend alike")]
    public void GenericArrayOperandsAreWrapped()
    {
        Compile("""
        struct Stack<single T>
        {
            public T[] Items;
            public ref void Push(in T value) { Items += value; }
            public ref void PushLast(in T value) { Items.ModAppend(value); }
            public T[] With(in T value): Items + value;
        }
        globalvar Stack<Number[]> stack = {Items: []};
        globalvar Stack<Number> numbers = {Items: []};

        rule: "Stack" {
            stack.Push([1, 2]);
            stack.PushLast([3]);
            define count = stack.Items.Length;
            define copyCount = stack.With([4, 5]).Length;
            numbers.Push(1);
            numbers.PushLast(2);
            define numberCount = numbers.With(3).Length;
        }
        """).AssertOk().EmulateTick()
        .AssertVariable("count", 2)
        .AssertVariable("copyCount", 3)
        .AssertVariable("numberCount", 3);
    }

    [TestMethod("Collections: a collection of structs is an error that says what fits")]
    public void StructsAreRejected()
    {
        Compile(Import + """
        struct Point { public Number X; public Number Y; }
        globalvar List<Point> points;
        globalvar List<List<Number>> nested;
        """).AssertSearchError("'Point' is a struct, and 'T' here takes a type that is one workshop value");
    }
}
