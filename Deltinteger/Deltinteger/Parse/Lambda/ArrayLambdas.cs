using System;
using System.Linq;
using Deltin.Deltinteger.Compiler;

#nullable enable

namespace Deltin.Deltinteger.Parse.Lambda;

/// <summary>The lambdas of array functions: list.Where(value => ...), Sorted Array, Map and the like, and the
/// Where of a class (EntityQueries.cs). Their parameters compile to Current Array Element and Current Array Index,
/// which the workshop has one of: the innermost array function's.</summary>
public static class ArrayLambdas
{
    /// <summary>Errors when <paramref name="variable"/> is a parameter of an array function's lambda read in another
    /// array function's lambda inside it. It would compile to Current Array Element (or Index), which there is the inner
    /// array's: <c>a.Where(x => b.Any(y => y == x))</c> would compare each y with itself.</summary>
    public static void CheckOuterValue(ParseInfo parseInfo, IVariableInstance variable, string name, DocRange range)
    {
        var trackers = parseInfo.LocalVariableTracker;
        if (trackers is null)
            return;

        // The innermost array function's lambda, and the one the value belongs to, further out.
        int inner = Array.FindLastIndex(trackers, tracker => tracker is LambdaAction { ForArrayElements: true });
        if (inner <= 0)
            return;
        for (int i = 0; i < inner; i++)
            if (trackers[i] is LambdaAction { ForArrayElements: true, Parameters: not null } outer)
            {
                int parameter = Array.FindIndex(outer.Parameters, parameter => ReferenceEquals(parameter, variable.Provider));
                if (parameter != -1)
                {
                    parseInfo.Error(Message(name, isIndex: parameter == 1), range);
                    return;
                }
            }
    }

    /// <summary>The error: the value is Current Array Element, or its index Current Array Index.</summary>
    public static string Message(string name, bool isIndex) =>
        $"{name} can't be read inside this inner lambda: {name} is the workshop's Current Array {(isIndex ? "Index" : "Element")}, " +
        $"and in here that is this array's {(isIndex ? "index" : "value")}, not {name}. " +
        $"Read {name} outside the inner lambda (such as list.Contains({name})), or use a loop";
}
