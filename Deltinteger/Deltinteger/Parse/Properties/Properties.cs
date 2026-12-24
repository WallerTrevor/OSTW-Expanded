#nullable enable
using System.Linq;
using System.Runtime.CompilerServices;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse.Properties;

// Properties: Type Name { get: value; [public|protected|private] set ["Subroutine"] { ... } }, in a class or at the top
// of a file. A property is a macro of its get's value: reading it is that value, wherever it is read (rule conditions
// too). Its set is a method, void Name(Type value) { ... }, that the parser makes and no scope holds: assigning the
// property (=, +=, ++ and the like) calls it, for the object the property belongs to, with the new value. So a property
// compiles to what its get and set say, as a macro and a method would. When the set reads value once, at the start
// (PropertySetters.UsesValueAsIs), the assigned value goes in its place; else value is kept in a variable first, as a
// method's parameter is.

/// <summary>Marks a declaration with a get (and a set) as a property.</summary>
class PropertyComponent(VariableDeclaration declaration) : IVariableComponent
{
    public DocRange Range => declaration.Identifier?.Range ?? declaration.Property.OpenBrace.Range;
    public bool WasRejected { get; set; }
    public string RejectMessage() => "Properties can't be declared here";
    public bool CheckConflicts(VariableComponentCollection componentCollection) => true;

    public void Validate(VariableComponentCollection componentCollection)
    {
        // A property is no variable: it keeps nothing itself.
        foreach (var attribute in new[] { AttributeType.GlobalVar, AttributeType.PlayerVar, AttributeType.TeamVar, AttributeType.Persist })
            if (componentCollection.IsAttribute(attribute))
                componentCollection.Diagnostics.Error($"A property keeps no value of its own, so it can't be '{attribute.ToString().ToLower()}': the variables its get and set use can", Range);

        // A virtual get alone is a virtual macro; a set can't be overridden yet.
        if (declaration.Property.Setter is not null && (componentCollection.IsAttribute(AttributeType.Virtual) || componentCollection.IsAttribute(AttributeType.Override)))
            componentCollection.Diagnostics.Error("A property with a set can't be virtual or override another yet", Range);
    }

    public void Apply(VarInfo varInfo)
    {
        varInfo.IsProperty = true;
        varInfo.HasSetter = declaration.Property.Setter is not null;
    }
}

static class PropertySetters
{
    /// <summary>
    /// Makes a property's set a method of its class (containingType), or of the top level when there is none. No
    /// scope holds it: assignments to the property run it. A struct's property and a generic class's can't have a set.
    /// </summary>
    public static void Make(ParseInfo parseInfo, IScopeHandler scopeHandler, IDefinedTypeInitializer? containingType, VariableDeclaration declaration, Var var)
    {
        var property = declaration.Property;
        if (property?.Setter is null)
            return;

        if (containingType is not null && CodeTypeHelpers.IsProviderStruct(containingType))
            parseInfo.Error("A struct's property can't have a set: a struct is a value, so change it with a ref method instead", property.Set);
        else if (containingType is not null && containingType.GenericsCount != 0)
            parseInfo.Error("A generic class's property can't have a set yet: use a method", property.Set);
        else
            var.PropertySetter = DefinedMethodProvider.GetDefinedMethod(parseInfo, scopeHandler, property.Setter, containingType, setterOf: var);
    }

    static readonly ConditionalWeakTable<DefinedMethodProvider, StrongBox<bool>> usesValueAsIs = new();

    /// <summary>
    /// Whether a set can use the assigned value as it is, with no variable for it: the set reads value once, in the
    /// part of its first statement that its first action works out (an assignment or define, or an if's condition),
    /// where nothing runs actions before that action does. Value is then the same there as before the set began, and
    /// the set compiles as if written out by hand: zombie.Health -= 30 is health = Min(Max(health - 30, 0), 100). A
    /// set compiled as a subroutine keeps value in its parameter's variable.
    /// </summary>
    public static bool UsesValueAsIs(DefinedMethodProvider setter) => usesValueAsIs.GetValue(setter, setter => new(Check(setter))).Value;

    static bool Check(DefinedMethodProvider setter)
    {
        if (setter.IsSubroutine || setter.Context.Block is null || setter.ParameterProviders.Length != 1)
            return false;
        var value = setter.ParameterProviders[0].Var;
        if (value.IsAssigned)
            return false;

        var reads = setter.Script.Elements.DeclarationCalls.TryGetValue(value, out var calls) ? calls.Where(call => !call.IsDeclaration).ToArray() : [];
        if (reads.Length == 0)
            return true;
        var statements = setter.Context.Block.Statements;
        if (reads.Length > 1 || statements.Count == 0)
            return false;

        var first = statements[0];
        DocRange? firstPart = first switch
        {
            Assignment or VariableDeclaration => first.Range,
            If ifStatement => ifStatement.Expression?.Range,
            _ => null
        };
        if (firstPart is null || first.Range is null || !Contains(firstPart, reads[0].CallRange))
            return false;

        // Nothing there may run actions first: no actions but the statement's own, and no new object.
        if (setter.CallInfo.RestrictedCalls.Any(call => call.CallType == RestrictedCallType.Action
            && Contains(firstPart, call.CallRange.range) && call.CallRange.range != first.Range))
            return false;
        var tokens = setter.Script.Document.ParseResult.Tokens;
        for (int i = 0; i < tokens.Count; i++)
            if (tokens[i].TokenType == TokenType.New && Contains(firstPart, tokens[i].Range))
                return false;
        return true;
    }

    static bool Contains(DocRange outer, DocRange inner) => outer.IsInside(inner.Start) && outer.IsInside(inner.End);
}

/// <summary>
/// An assignment to a property (=, +=, ++ and the like): runs its set with the new value, for the object the property
/// belongs to. For += and the like, the new value is the get's value and the assigned one, with the operator.
/// </summary>
class PropertyAssignment
{
    readonly CallVariableAction _property;
    readonly ExpressionTree? _tree;
    readonly IExpression _value;
    readonly ITypeOperation? _combine;
    readonly DefinedMethodInstance? _setter;

    PropertyAssignment(CallVariableAction property, ExpressionTree? tree, IExpression value, ITypeOperation? combine, DefinedMethodInstance? setter)
    {
        _property = property;
        _tree = tree;
        _value = value;
        _combine = combine;
        _setter = setter;
    }

    /// <summary>The assignment, when what it assigns is a property; else null. Errors when the property can't be
    /// assigned here.</summary>
    public static PropertyAssignment? Create(ParseInfo parseInfo, VariableResolve resolve, AssignmentOperator op, IExpression value, DocRange operatorRange, DocRange targetRange)
    {
        if (resolve.SetVariable?.Calling is not VariableInstance { Var.IsProperty: true } property)
            return null;

        // Without a set (VariableResolve says so), or when it could not be made (its declaration says why).
        var setterProvider = property.Var.PropertySetter;
        if (setterProvider is null)
            return new(resolve.SetVariable, resolve.Tree, value, null, null);

        // Who can assign it: whom its set is for.
        var containingType = property.Attributes.ContainingType;
        if (!SemanticsHelper.AccessLevelMatches(setterProvider.AccessLevel, containingType, parseInfo.ThisType))
            parseInfo.Error($"'{property.Name}' can't be assigned here: its set is {setterProvider.AccessLevel.ToString().ToLower()}", targetRange);

        // += and the like: the operator that goes with it.
        ITypeOperation? combine = null;
        if (op != AssignmentOperator.Equal)
        {
            var typeOperator = op switch
            {
                AssignmentOperator.AddEqual => TypeOperator.Add,
                AssignmentOperator.SubtractEqual => TypeOperator.Subtract,
                AssignmentOperator.MultiplyEqual => TypeOperator.Multiply,
                AssignmentOperator.DivideEqual => TypeOperator.Divide,
                AssignmentOperator.ModuloEqual => TypeOperator.Modulo,
                _ => TypeOperator.Pow
            };
            var propertyType = resolve.SetVariable.Type();
            combine = propertyType.Operations.GetOperation(typeOperator, value.Type());
            // Both structs having one for the two is said by the += itself (SetVariable.cs), as for a variable.
            combine = OperatorOverloads.WithRight(null, combine, propertyType, typeOperator, value.Type(), operatorRange);
            if (combine is null)
                parseInfo.Error($"The property '{property.Name}' ({propertyType.GetNameOrAny()}) can't be combined with a {value.Type().GetNameOrAny()} by this operator", operatorRange);
            // A struct's operator (OperatorOverloads.cs) is checked as the variable's is, by the += itself (SetVariable.cs):
            // what it uses, and that what it gives fits.
        }

        // The set is called here: for recursion checks, and for what it uses (Event Player, actions...).
        parseInfo.CurrentCallInfo?.Call(setterProvider.CallInfo.Function, targetRange);
        RestrictedCall.BridgeMethodCall(parseInfo, setterProvider.CallInfo, targetRange, property.Name, !setterProvider.IsSubroutine);

        var setter = (DefinedMethodInstance)setterProvider.GetDefaultInstance(containingType);
        return new(resolve.SetVariable, resolve.Tree, value, combine, setter);
    }

    public void Translate(ActionSet actionSet, string? comment)
    {
        if (_setter is null)
            return;

        // The object the property belongs to is 'this' for its get and set: the expression before it, or this one.
        var objectSet = _tree is null ? actionSet : _tree.ParseToLast(actionSet);

        var newValue = _value.Parse(actionSet);
        if (_combine is not null)
            newValue = _combine.Resolve(actionSet, new ParsedValue(_property.Parse(objectSet), _property.Type()), new ParsedValue(newValue, _value.Type()));

        // The value as it is, when the set allows (no variable, no action); else kept in the set's variable.
        var parameter = PropertySetters.UsesValueAsIs(_setter.Provider)
            ? new WorkshopParameter(newValue, null, new VariableElements(new WorkshopElementReference(newValue), null))
            : new WorkshopParameter(newValue, null, null);
        _setter.Parse(objectSet, new MethodCall(new[] { parameter }) { ActionComment = comment });
    }
}

/// <summary>A value already in workshop code, as an expression: for operators, which take expressions.</summary>
sealed class ParsedValue(IWorkshopTree value, CodeType type) : IExpression
{
    public CodeType Type() => type;
    public IWorkshopTree Parse(ActionSet actionSet) => value;
}
