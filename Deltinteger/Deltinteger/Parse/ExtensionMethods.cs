#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.LanguageServer;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;

namespace Deltin.Deltinteger.Parse;

// Extension methods:
//   void Heal(this Player player, Number amount) { ... }   a function outside classes and structs whose first parameter
//                                                           is 'this' can also be called on a value of that type:
//   EventPlayer().Heal(50);                                 is Heal(EventPlayer(), 50).
//   Number Doubled(this Number value): value * 2;           macros too: Global.score.Doubled().
//
// Nothing is added to the type, and the call compiles to the plain call: the value before the dot is given first. That
// value is the one the expression tree has already worked out (ActionSet.CurrentObject), so it is worked out once. A
// method of the type's own (an array's Contains, a class's Heal) wins, and the function is then only called plainly; it
// is still callable plainly anyway. An extension method is found the way the plain call finds it: in the scopes the
// call is written in.

/// <summary>The messages and rules of extension methods.</summary>
public static class ExtensionMethods
{
    const string Example = "void Heal(this Player player, Number amount)";

    /// <summary>'this' anywhere but a parameter (the parser reads it nowhere else).</summary>
    public const string ThisPlace = "this goes on a function's first parameter: " + Example + " is called as EventPlayer().Heal(50)";
    public const string NotFirst = "Only the first parameter can be this: it is the value the function is called on, as player in " + Example;
    public const string WithRef = "this can't go with ref: the value a function is called on is given to it, not a variable for it to change";

    // Where 'this' can't go, for ParameterProvider.GetParameterProviders.
    public const string InConstructor = "A constructor can't take this: only a function outside classes and structs can, as in " + Example;
    public const string InEvent = "An event can't take this: only a function outside classes and structs can, as in " + Example;
    public const string InSequence = "A sequence can't take this: only a function outside classes and structs can, as in " + Example;
    public const string InWorkQueue = "A work queue can't take this: only a function outside classes and structs can, as in " + Example;
    public const string InInterface = "An interface's method can't take this: only a function outside classes and structs can, as in " + Example;
    public static string InType(string method, string type) =>
        $"{method} is in {type}, so it is already called on {Article(type)}: only a function outside classes and structs can take this";

    /// <summary>Why a method can't take 'this', or null when it can: a function outside classes and structs.</summary>
    public static string? Refusal(string method, IDefinedTypeInitializer? containingType) =>
        containingType is null ? null : InType(method, containingType.Name);

    /// <summary>
    /// Whether parameter <paramref name="index"/>, written with 'this', is the value its function is called on. When it
    /// can't be, gives the error and false; <paramref name="refused"/> says why its function can't take 'this' (null
    /// when it can).
    /// </summary>
    public static bool CheckThis(ParseInfo parseInfo, VariableDeclaration parameter, int index, string? refused)
    {
        var thisRange = parameter.Attributes.This.Range;
        if (index != 0)
        {
            parseInfo.Error(NotFirst, thisRange);
            return false;
        }
        if (refused is not null)
        {
            parseInfo.Error(refused, thisRange);
            return false;
        }
        if (parameter.Attributes.Ref is not null)
        {
            parseInfo.Error(WithRef, parameter.Attributes.Ref.Range);
            return false;
        }
        // The value is always given: a default could never be used.
        if (parameter.InitialValue is not null)
            parseInfo.Error($"{parameter.Identifier?.Text ?? "It"} is the value the function is called on, so it can't have a default", parameter.InitialValue.Range);
        return true;
    }

    public static bool IsExtension(IMethod method) => method is DefinedMethodInstance { Provider.IsExtension: true };

    /// <summary>"a Player", "an Enemy".</summary>
    public static string Article(string typeName) => ("AEIOU".Contains(char.ToUpperInvariant(typeName.FirstOrDefault())) ? "an " : "a ") + typeName;

    /// <summary>The extension methods named <paramref name="name"/> that the code at <paramref name="getter"/> can call
    /// plainly: those in it and in the scopes around it, nearest first.</summary>
    static List<IMethod> Named(Scope getter, string name)
    {
        var found = new List<IMethod>();
        for (var scope = getter; scope is not null; scope = scope.Parent)
            foreach (var method in scope.MethodsNamed(name))
                if (IsExtension(method) && !found.Contains(method))
                    found.Add(method);
        return found;
    }

    static CodeType? FirstType(DeltinScript deltinScript, IMethod method) => method.Parameters[0].GetCodeType(deltinScript);

    /// <summary>Whether a value of <paramref name="valueType"/> fits the first parameter's type. Type arguments (T, T[])
    /// are left to the call, which works them out from the value; only an array's shape is checked here.</summary>
    static bool Fits(CodeType? parameterType, CodeType valueType)
    {
        if (parameterType is null or AnonymousType)
            return true;
        if (!parameterType.Attributes.ContainsGenerics)
            return CodeTypeHelpers.IsParameterInputValid(parameterType, valueType);
        if (parameterType is ArrayType parameterArray)
            return valueType is ArrayType valueArray && Fits(parameterArray.ArrayOfType, valueArray.ArrayOfType);
        return true;
    }

    /// <summary>
    /// receiver.Name(...) when the receiver's type has no method Name: a call of the extension methods named Name, given
    /// the receiver first. Null when there is none to call, and the call goes on as it did before extension methods (and
    /// fails as it did).
    /// </summary>
    public static ExtensionCall? TryCall(ParseInfo parseInfo, Scope receiverScope, Scope getter, FunctionExpression call, ITreeContextPart receiverPart, bool usedAsExpression)
    {
        if (call.Target is not Identifier { Token: Token nameToken } identifier || identifier.Index?.Count > 0)
            return null;
        string name = nameToken.Text;

        // A method of the type's own, or a lambda it holds, wins.
        if (receiverScope.GetAllVariables(name, true).Any())
            return null;

        var methods = Named(getter, name);
        if (methods.Count == 0)
            return null;

        // Called on a value: not on a type (Zombie.Heal() would be a static method; a type has no type of its own),
        // nor on a function's name (Ping.Echo(): its type is a lambda's, but it is not a value here).
        var receiver = receiverPart.GetExpression();
        if (receiver is null or CallMethodGroup || receiver.Type() is not CodeType receiverType)
            return null;

        parseInfo.Script.AddToken(nameToken.Range, SemanticTokenType.Function);

        var deltinScript = parseInfo.TranslateInfo;
        var fitting = methods.Where(method => Fits(FirstType(deltinScript, method), receiverType)).ToArray();
        if (fitting.Length == 0)
        {
            var takes = methods.Select(method => FirstType(deltinScript, method)?.GetName()).OfType<string>().Distinct().Select(Article);
            parseInfo.Error($"{name} is called on {string.Join(" or ", takes)}, not on {Article(receiverType.GetName())}", nameToken.Range);
            CallMethodAction.DiscardParameters(parseInfo, getter, call.Parameters);
            return new ExtensionCall(null);
        }

        // As the plain call Heal(receiver, ...): the receiver is the first value given.
        var values = new List<ParameterValue> { new(null, new ReceiverSyntax(new ExtensionReceiver(receiver), receiverPart.GetRange())) };
        values.AddRange(call.Parameters);

        var typeArgs = identifier.TypeArgs?.Select(typeArg => TypeFromContext.GetCodeTypeFromContext(parseInfo, getter, typeArg)).ToArray() ?? Array.Empty<CodeType>();
        var invoke = new InvokeData(parseInfo, call, null, receiverScope, getter, usedAsExpression);
        // The value before the dot is not one of those in the parentheses, which are what a wrong count is about.
        var errors = new Overload.OverloadError("method '" + name + "'")
        {
            BadParameterCount = $"No overload of {name} takes {call.Parameters.Count} values after the one it is called on"
        };
        return new ExtensionCall(MethodGroupInvokeInfo.Choose(invoke, fitting, values, typeArgs, errors));
    }

    /// <summary>
    /// The completion after "value.": the type's own members, then the extension methods that can be called on the
    /// value, worked out when asked for. <paramref name="members"/> unchanged when the project has none.
    /// </summary>
    public static ICompletionRange WithCompletion(ParseInfo parseInfo, Scope getter, IExpression? value, Scope members, ICompletionRange completion)
    {
        var all = parseInfo.TranslateInfo.GetComponent<ExtensionMethodsComponent>();
        if (!all.Any || value is null or CodeType or CallMethodGroup)
            return completion;
        var deltinScript = parseInfo.TranslateInfo;
        return ICompletionRange.New(completion.Range, completion.Kind, request =>
        {
            var items = completion.GetCompletion(request.Pos, request.Immediate);
            if (value.Type() is not CodeType valueType)
                return items;
            var callable = all.Names()
                .Where(name => !members.GetAllVariables(name, true).Any())
                .SelectMany(name => Named(getter, name))
                .Where(method => Fits(FirstType(deltinScript, method), valueType))
                .Select(method => IMethod.GetFunctionCompletion(deltinScript, method));
            return items.Concat(callable);
        });
    }
}

/// <summary>An extension method's call: the overload chosen (null when none fits the value), and what it takes.</summary>
public class ExtensionCall(IInvokeResult? result)
{
    public IInvokeResult? Result { get; } = result;

    /// <summary>Its first parameter takes null (this Player? player): calling it on a value that may be null is fine.</summary>
    public bool TakesNull => Result?.Function is DefinedMethodInstance method && method.ParameterVars[0].Provider is Var { Nullable: true };
}

/// <summary>The value an extension method is called on, given as its first value: the value before the dot. The
/// expression tree has already worked it out and gives it to the call as its current object.</summary>
public class ExtensionReceiver(IExpression receiver) : IExpression
{
    public IExpression Receiver { get; } = receiver;
    public CodeType Type() => Receiver.Type();
    public Scope ReturningScope() => Receiver.ReturningScope();
    public IWorkshopTree Parse(ActionSet actionSet) => actionSet.CurrentObject;
}

/// <summary>In an extension method's call, where the value it is called on goes among the values given: first.</summary>
public class ReceiverSyntax : Node, IParseExpression
{
    public ExtensionReceiver Value { get; }

    public ReceiverSyntax(ExtensionReceiver value, DocRange range)
    {
        Value = value;
        Range = range;
    }

    public override string ToString() => "(the value it is called on)";
}

/// <summary>The project's extension methods, by name: what completion after a dot offers.</summary>
public class ExtensionMethodsComponent : IComponent
{
    readonly List<DefinedMethodProvider> _methods = new();

    public void Init(DeltinScript deltinScript) { }

    public bool Any => _methods.Count > 0;

    /// <summary>Every extension method, in the order they were declared.</summary>
    public IReadOnlyList<DefinedMethodProvider> Methods => _methods;

    public IEnumerable<string> Names() => _methods.Select(method => method.Name).Distinct();

    public void Add(ParseInfo parseInfo, DefinedMethodProvider method)
    {
        _methods.Add(method);

        // Once every type has its members: a method the type has itself is the one value.Name() calls.
        parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.PostMeta, () =>
        {
            var type = method.ParameterTypes.FirstOrDefault();
            var members = type is null or AnonymousType ? null : type.GetObjectScope();
            if (members is null || !members.GetAllVariables(method.Name, true).Any())
                return;
            string value = method.ParameterProviders[0].Name;
            // "…" stands for the values after the one it is called on, when it takes any.
            bool more = method.ParameterProviders.Length > 1;
            parseInfo.Warning($"{type!.GetName()} already has {method.Name}: {value}.{method.Name}({(more ? "…" : "")}) calls that one, so call this one as {method.Name}({value}{(more ? ", …" : "")})",
                method.Context.Identifier.GetRange(method.Context.Range));
        });
    }
}
