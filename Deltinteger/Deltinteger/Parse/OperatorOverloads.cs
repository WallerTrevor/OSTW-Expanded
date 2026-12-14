#nullable enable
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// Operators of structs and records (backlog #15):
/// <code>
/// struct Vec2
/// {
///     public Number X;
///     public Number Y;
///     public Vec2 operator +(Vec2 left, Vec2 right): {X: left.X + right.X, Y: left.Y + right.Y};
///     public Vec2 operator *(Vec2 vector, Number scale): {X: vector.X * scale, Y: vector.Y * scale};
///     public Vec2 operator *(Number scale, Vec2 vector): vector * scale;
///     public Vec2 operator -(Vec2 value): {X: -value.X, Y: -value.Y};
///     public Boolean operator ==(Vec2 left, Vec2 right): left.X == right.X &amp;&amp; left.Y == right.Y;
/// }
/// </code>
/// <para>An operator is a static method of its struct, named by the operator: <c>spot + step</c> calls it with spot and
/// step. A value after ':' makes it a macro, so <c>spot = spot + step</c> compiles to what would be written by hand
/// (spot_X = spot_X + step_X, spot_Y = spot_Y + step_Y): no variable and no action of its own. A block body is a method's
/// and runs actions, so that operator can't be used in a condition.</para>
/// <para>Which: + - * / % ^ == != &lt; &lt;= &gt; &gt;= with two values, - with one (the negative) and ! with one. One
/// value must be the struct the operator is in; the other may be anything, on either side: <c>2 * spot</c> finds the
/// <c>*(Number, Vec2)</c> in spot's struct. &amp;&amp; and || can't be given: they work out their right side only when
/// they need it, and a method works out every value it is given.</para>
/// <para>+= and the others use the operator: <c>spot += step</c> is <c>spot = spot + step</c>, when + gives a Vec2. !=
/// is the opposite of == when only == is given, and == the opposite of !=; nothing else is made from another (&lt; is
/// not made from &gt;=). A record's own == replaces the one that compares its values one by one.</para>
/// <para>Operators are in no scope: the types on each side find them (StructOperations). Hover, go to definition and
/// find uses work on the operator where it is used; it can't be renamed.</para>
/// </summary>
static class OperatorOverloads
{
    /// <summary>The operators a struct can give with two values, by symbol.</summary>
    static readonly Dictionary<string, TypeOperator> binaryOperators = new()
    {
        ["+"] = TypeOperator.Add,
        ["-"] = TypeOperator.Subtract,
        ["*"] = TypeOperator.Multiply,
        ["/"] = TypeOperator.Divide,
        ["%"] = TypeOperator.Modulo,
        ["^"] = TypeOperator.Pow,
        ["=="] = TypeOperator.Equal,
        ["!="] = TypeOperator.NotEqual,
        ["<"] = TypeOperator.LessThan,
        ["<="] = TypeOperator.LessThanOrEqual,
        [">"] = TypeOperator.GreaterThan,
        [">="] = TypeOperator.GreaterThanOrEqual,
    };

    /// <summary>The words that name an operator in workshop variables, as in returnValue_Vec2Add.</summary>
    static readonly Dictionary<TypeOperator, string> binaryWords = new()
    {
        [TypeOperator.Add] = "Add",
        [TypeOperator.Subtract] = "Subtract",
        [TypeOperator.Multiply] = "Multiply",
        [TypeOperator.Divide] = "Divide",
        [TypeOperator.Modulo] = "Modulo",
        [TypeOperator.Pow] = "Power",
        [TypeOperator.Equal] = "Equal",
        [TypeOperator.NotEqual] = "NotEqual",
        [TypeOperator.LessThan] = "LessThan",
        [TypeOperator.LessThanOrEqual] = "AtMost",
        [TypeOperator.GreaterThan] = "GreaterThan",
        [TypeOperator.GreaterThanOrEqual] = "AtLeast",
    };

    public const string Allowed = "+ - * / % ^ == != < <= > >= and !";

    public const string ThisRefused = "An operator can't take this: its values are the two sides of the operator, as left and right in Vec2 operator +(Vec2 left, Vec2 right)";
    public const string NoThis = "An operator has no 'this': it works on its values, as left and right in Vec2 operator +(Vec2 left, Vec2 right)";

    /// <summary>What two values (left op right) an operator method gives, or null: it takes one value, or isn't one.</summary>
    public static TypeOperator? BinaryOperator(DefinedMethodProvider method) =>
        method.ParameterProviders.Length == 2 && binaryOperators.TryGetValue(method.Name, out var op) ? op : null;

    /// <summary>What one value (-value, !value) an operator method gives, or null.</summary>
    public static UnaryTypeOperator? UnaryOperator(DefinedMethodProvider method) =>
        method.ParameterProviders.Length != 1 ? null : method.Name switch
        {
            "-" => UnaryTypeOperator.Minus,
            "!" => UnaryTypeOperator.Not,
            _ => null
        };

    /// <summary>What an operator's workshop variables are named from: its struct, then what it does (Vec2Add,
    /// Vec2Negate). A block body with more than one return keeps its value in returnValue_Vec2Add.</summary>
    public static string WorkshopName(DefinedMethodProvider method)
    {
        string what = BinaryOperator(method) is { } binary ? binaryWords[binary]
            : UnaryOperator(method) is { } unary ? (unary == UnaryTypeOperator.Minus ? "Negate" : "Not")
            : "Operator";
        return (method.ContainingType?.Name ?? "") + what;
    }

    /// <summary>The operator and its values, as code shows them: Vec2 + Vec2, -Vec2.</summary>
    public static string Describe(DefinedMethodProvider method)
    {
        var types = method.ParameterTypes.Select(type => type?.GetName() ?? "?").ToArray();
        return types.Length == 1 ? method.Name + types[0] : string.Join(" " + method.Name + " ", types);
    }

    /// <summary>
    /// Checks an operator where it is declared: that it is in a struct or a record, which operator it is, how many values
    /// it takes and that one is the struct, its type, its modifiers and that it has a body.
    /// </summary>
    public static void CheckDeclaration(ParseInfo parseInfo, DefinedMethodProvider method, IDefinedTypeInitializer? containingType)
    {
        var context = method.Context;
        string op = method.Name;
        var range = context.Identifier.Range;

        parseInfo.Script.AddToken(context.OperatorWord.Range, SemanticTokenType.Keyword);

        // Where: a struct's values are what an operator works on. A class's == compares objects.
        if (containingType is not DefinedStructInitializer structType)
        {
            parseInfo.Error(containingType is null
                ? $"An operator goes in the struct or record whose values it works on: move operator {op} into one"
                : $"Operators go in a struct or a record: {containingType.Name} is a class, and == compares its objects", range);
            return;
        }

        // Which.
        int count = context.Parameters.Count;
        if (!binaryOperators.ContainsKey(op) && op != "!")
        {
            parseInfo.Error(op is "&&" or "||"
                ? $"{op} can't be an operator of a struct: it works out its right side only when it needs it. These can: {Allowed}"
                : $"{op} can't be an operator of a struct. These can: {Allowed}", range);
            return;
        }

        // How many values.
        string name = structType.Name;
        if (op == "!" && count != 1)
            parseInfo.Error($"operator ! takes one value, the one it is before: Boolean operator !({name} value)", range);
        else if (op == "-" && count is not (1 or 2))
            parseInfo.Error($"operator - takes one value, as in -spot, or two, as in spot - step: ({name} value) or ({name} left, {name} right)", range);
        else if (op != "-" && op != "!" && count != 2)
            parseInfo.Error($"operator {op} takes two values, its left side and its right: ({name} left, {name} right)", range);
        else if (!method.ParameterTypes.Any(type => IsStructOf(type, structType)))
            parseInfo.Error($"One of operator {op}'s values must be a {name}, the {(structType.IsRecord ? "record" : "struct")} it is in", range);

        // Its values are the sides of the operator: always given, never variables to change.
        for (int i = 0; i < method.ParameterProviders.Length && i < count; i++)
        {
            var parameter = context.Parameters[i];
            var parameterRange = parameter.Identifier?.Range ?? range;
            if (method.ParameterProviders[i].DefaultValue is not null)
                parseInfo.Error("An operator's values can't have defaults: both sides of the operator are always given", parameterRange);
            if (parameter.Attributes?.Ref is not null)
                parseInfo.Error("An operator's values can't be ref: an operator gives a new value and changes none", parameter.Attributes.Ref.Range);
        }

        // What it gives.
        if (context.Type is null || context.Type.IsVoid)
            parseInfo.Error($"operator {op} must give a value: give it a type, as in {name} operator {op}(...)", range);

        // Modifiers: an operator is public and static, and no type extends a struct.
        var attributes = context.Attributes;
        foreach (var word in new[] { attributes.Private, attributes.Protected })
            if (word is not null)
                parseInfo.Error($"An operator can't be {word.Text}: it is used wherever its {(structType.IsRecord ? "record" : "struct")} is", word.Range);
        foreach (var word in new[] { attributes.Virtual, attributes.Override, attributes.Abstract, attributes.Sealed })
            if (word is not null)
                parseInfo.Error($"An operator can't be {word.Text}: no type extends a struct", word.Range);
        if (attributes.Recursive is not null)
            parseInfo.Error("An operator can't be recursive: give it a value, or call a recursive subroutine from it", attributes.Recursive.Range);
        if (attributes.Ref is not null)
            parseInfo.Error("An operator can't be ref: it gives a new value and changes none", attributes.Ref.Range);

        // Its body.
        if (context.Block is null && context.MacroValue is null)
            parseInfo.Error($"operator {op} needs a value: {name} operator {op}(...): value; or a body {{ ... }}", range);
    }

    /// <summary>What an operator has where it is declared: its hover, its uses (code lens, find uses).</summary>
    public static void OnDeclared(ParseInfo parseInfo, DefinedMethodProvider method)
    {
        var range = method.Context.Identifier.Range;
        parseInfo.Script.AddHover(range, method.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));
        parseInfo.Script.AddCodeLensRange(new ReferenceCodeLensRange(method, parseInfo, CodeLensSourceType.Function, range));
        parseInfo.Script.Elements.AddDeclarationCall(method, new DeclarationCall(range, true));
    }

    /// <summary>Two operators of a struct for the same values: the second would never be used.</summary>
    public static void CheckDuplicates(ParseInfo parseInfo, DefinedStructInitializer structType, List<DefinedMethodProvider> operators)
    {
        for (int i = 1; i < operators.Count; i++)
            for (int j = 0; j < i; j++)
                if (operators[i].Name == operators[j].Name
                    && operators[i].ParameterTypes.Length == operators[j].ParameterTypes.Length
                    && operators[i].ParameterTypes.Zip(operators[j].ParameterTypes).All(pair => pair.First is not null && pair.Second is not null && pair.First.Is(pair.Second)))
                {
                    parseInfo.Error($"{structType.Name} already has an operator for {Describe(operators[i])}: this one would never be used", operators[i].Context.Identifier.Range);
                    break;
                }
    }

    static bool IsStructOf(CodeType? type, DefinedStructInitializer structType) => type is DefinedStructInstance instance && instance.Provider == structType;

    /// <summary>
    /// The operation for left op right after the left's type found <paramref name="fromLeft"/>, or none: a struct's
    /// operator with the struct on its right is found here (2 * spot). Both sides' structs having one for these values is
    /// an error, unless it is the same operator (spot + step, both Vec2s). Without <paramref name="parseInfo"/> it isn't
    /// said: a property's += has it said by the += itself (CheckBothSides).
    /// </summary>
    public static ITypeOperation? WithRight(ParseInfo? parseInfo, ITypeOperation? fromLeft, CodeType? left, TypeOperator op, CodeType? right, DocRange range)
    {
        if (left is null || right?.Operations is not StructOperations rightOperations)
            return fromLeft;
        var fromRight = rightOperations.FindBinary(op, left, right);
        if (fromRight is null)
            return fromLeft;
        if (fromLeft is BinaryOperation leftOperation)
        {
            if (!leftOperation.SameAs(fromRight))
                parseInfo?.Error(BothSides(left, right, op), range);
            return fromLeft;
        }
        // A struct's own operator comes before what every value has.
        return fromRight;
    }

    /// <summary>
    /// += and the others where the value's struct has the operator, as in <c>spot += offset</c> with
    /// <c>Vec2 operator +(Vec2 spot, Offset offset)</c> in Offset. What the operator gives must fit the variable.
    /// </summary>
    public static IAssignmentOperation? CompoundWithRight(CodeType? variableType, AssignmentOperator op, CodeType? valueType)
    {
        if (variableType is null || valueType?.Operations is not StructOperations valueOperations || BinaryOf(op) is not { } binary)
            return null;
        var method = valueOperations.Match(binary, variableType, valueType);
        return method is not null && valueOperations.Gives(method, variableType) ? new CompoundAssignment(new OperatorCall(method), op, valueType) : null;
    }

    /// <summary>spot *= twice when Vec2 and Scale both have an operator * for a Vec2 and a Scale: an error, as spot * twice
    /// is (WithRight).</summary>
    public static void CheckBothSides(ParseInfo parseInfo, CodeType? variableType, AssignmentOperator op, CodeType? valueType, DocRange range)
    {
        if (variableType?.Operations is StructOperations own && valueType?.Operations is StructOperations other && BinaryOf(op) is { } binary
            && own.Match(binary, variableType, valueType) is { } ownMethod && other.Match(binary, variableType, valueType) is { } otherMethod
            && ownMethod.Provider != otherMethod.Provider)
            parseInfo.Error(BothSides(variableType, valueType, binary), range);
    }

    static string BothSides(CodeType left, CodeType right, TypeOperator op) =>
        $"Both {left.GetName()} and {right.GetName()} have an operator {Symbol(op)} for these values: remove one of them";

    /// <summary>
    /// Why <c>variable op= value</c> can't be made from a struct's operator for the two: what it gives is not what the
    /// variable is ("Vec2 * Vec2 gives a Number, not a Vec2"). Null when no struct has one.
    /// </summary>
    public static string? CompoundMismatch(DeltinScript deltinScript, CodeType? variableType, AssignmentOperator op, CodeType? valueType)
    {
        if (variableType is null || valueType is null || BinaryOf(op) is not { } binary)
            return null;
        var method = (variableType.Operations as StructOperations)?.Match(binary, variableType, valueType)
            ?? (valueType.Operations as StructOperations)?.Match(binary, variableType, valueType);
        return method?.CodeType?.GetCodeType(deltinScript) is { } gives
            ? $"{Describe(method.Provider)} gives {ExtensionMethods.Article(gives.GetName())}, not {ExtensionMethods.Article(variableType.GetName())}"
            : null;
    }

    static TypeOperator? BinaryOf(AssignmentOperator op) => op switch
    {
        AssignmentOperator.AddEqual => TypeOperator.Add,
        AssignmentOperator.SubtractEqual => TypeOperator.Subtract,
        AssignmentOperator.MultiplyEqual => TypeOperator.Multiply,
        AssignmentOperator.DivideEqual => TypeOperator.Divide,
        AssignmentOperator.ModuloEqual => TypeOperator.Modulo,
        AssignmentOperator.PowEqual => TypeOperator.Pow,
        _ => null
    };

    static string Symbol(TypeOperator op) => binaryOperators.First(pair => pair.Value == op).Key;

    /// <summary>
    /// The operations of a struct or record of the project: its operators first, then the = every struct has and a
    /// record's ==. Each DefinedStructInstance has its own: its operators are made for its type arguments.
    /// </summary>
    public sealed class StructOperations(DefinedStructInstance instance, InstanceAnonymousTypeLinker typeLinker) : TypeOperatorInfo(instance)
    {
        DefinedMethodInstance[]? _operators;

        DeltinScript DeltinScript => instance.Provider.DeltinScript;

        /// <summary>The struct's operators, as methods of this instance of it.</summary>
        DefinedMethodInstance[] Operators
        {
            get
            {
                if (_operators is not null)
                    return _operators;
                instance.Provider.DependMeta();
                var operators = instance.Provider.Operators.Select(provider => new DefinedMethodInstance(provider, typeLinker, instance)).ToArray();
                // Kept once the struct has them all.
                if (instance.Provider.MetaDone)
                    _operators = operators;
                return operators;
            }
        }

        CodeType ParameterType(DefinedMethodInstance method, int index) => method.Parameters[index].GetCodeType(DeltinScript);

        /// <summary>Whether what an operator gives fits <paramref name="type"/>, as += needs.</summary>
        public bool Gives(DefinedMethodInstance method, CodeType type) => method.CodeType?.GetCodeType(DeltinScript) is { } result && result.Implements(type);

        /// <summary>The operator for left op right that the struct has: the first whose values take them.</summary>
        public DefinedMethodInstance? Match(TypeOperator op, CodeType? left, CodeType? right) => left is null || right is null ? null :
            Operators.FirstOrDefault(method => BinaryOperator(method.Provider) == op
                && left.Implements(ParameterType(method, 0)) && right.Implements(ParameterType(method, 1)));

        /// <summary>The struct's operation for left op right: its operator, or != as the opposite of its == (and == of
        /// its !=).</summary>
        public BinaryOperation? FindBinary(TypeOperator op, CodeType left, CodeType right)
        {
            if (Match(op, left, right) is { } method)
                return new BinaryOperation(new OperatorCall(method), op, ParameterType(method, 1), method.CodeType?.GetCodeType(DeltinScript) ?? DeltinScript.Types.Unknown(), false);

            if (op is TypeOperator.Equal or TypeOperator.NotEqual
                && Match(op == TypeOperator.Equal ? TypeOperator.NotEqual : TypeOperator.Equal, left, right) is { } opposite
                && opposite.CodeType?.GetCodeType(DeltinScript) is { } oppositeType && CodeTypeHelpers.IsCompatibleWithAny(oppositeType))
                return new BinaryOperation(new OperatorCall(opposite), op, ParameterType(opposite, 1), DeltinScript.Types.Boolean(), true);

            return null;
        }

        public override ITypeOperation GetOperation(TypeOperator op, CodeType right) =>
            (right is null ? null : FindBinary(op, instance, right)) ?? base.GetOperation(op, right);

        public override IUnaryTypeOperation GetOperation(UnaryTypeOperator op)
        {
            var method = Operators.FirstOrDefault(method => UnaryOperator(method.Provider) == op && instance.Implements(ParameterType(method, 0)));
            return method is null ? base.GetOperation(op)
                : new UnaryOperation(new OperatorCall(method), op, method.CodeType?.GetCodeType(DeltinScript) ?? DeltinScript.Types.Unknown());
        }

        /// <summary>= as every struct has; += and the others from the struct's operator, when it gives this struct.</summary>
        public override IAssignmentOperation GetOperation(AssignmentOperator op, CodeType value)
        {
            if (base.GetOperation(op, value) is { } assignment)
                return assignment;
            if (BinaryOf(op) is { } binary && Match(binary, instance, value) is { } method && Gives(method, instance))
                return new CompoundAssignment(new OperatorCall(method), op, ParameterType(method, 1));
            return null!;
        }
    }

    /// <summary>A use of an operator: what a call of a method has (go to definition, find uses, hover, recursion, what
    /// it uses that the place it is used in may not allow), and the call itself.</summary>
    public sealed class OperatorCall(DefinedMethodInstance method)
    {
        public DefinedMethodProvider Provider => method.Provider;

        public void Validate(ParseInfo parseInfo, DocRange range)
        {
            // Go to definition, find uses, and the recursion check: an operator that uses itself never ends.
            method.Call(parseInfo, range);
            parseInfo.Script.AddHover(range, Provider.GetLabel(parseInfo.TranslateInfo, LabelInfo.Hover));

            // What it uses: Event Player in a rule without one, actions (a block body) in a condition.
            var provider = Provider;
            parseInfo.TranslateInfo.StagedInitiation.On(InitiationStage.PostContent, () =>
            {
                foreach (var type in CallInfoVisitor.CollectRestrictedCalls(provider.CallInfo))
                    parseInfo.RestrictedCallHandler.AddRestrictedCall(new RestrictedCall(type, parseInfo.GetLocation(range), Restricted(provider, type), true));
            });
        }

        static string Restricted(DefinedMethodProvider provider, RestrictedCallType type) => type is RestrictedCallType.Action
            ? $"The operator {Describe(provider)} runs actions (its body is a block), so it can't be used here: give it a value after ':' instead"
            : $"The operator {Describe(provider)} uses a restricted value of type '{RestrictedCall.StringFromCallType(type)}'.";

        public IWorkshopTree Call(ActionSet actionSet, params IWorkshopTree[] values) =>
            method.Parse(actionSet, new MethodCall(values) { TypeArgs = InstanceAnonymousTypeLinker.Empty });

        public bool SameAs(OperatorCall other) => other.Provider == Provider;
    }

    /// <summary>left op right with a struct's operator: <c>spot + step</c>. With <paramref name="opposite"/>, the
    /// opposite of what it gives (!= from ==).</summary>
    public sealed class BinaryOperation(OperatorCall call, TypeOperator op, CodeType right, CodeType returnType, bool opposite) : ITypeOperation
    {
        public TypeOperator Operator => op;
        public CodeType Right => right;
        public CodeType ReturnType => returnType;
        public OperatorCall Call => call;

        public bool SameAs(BinaryOperation other) => call.SameAs(other.Call) && op == other.Operator;

        public void Validate(ParseInfo parseInfo, DocRange range, IExpression left, IExpression right) => call.Validate(parseInfo, range);

        public IWorkshopTree Resolve(ActionSet actionSet, IExpression left, IExpression right)
        {
            var result = call.Call(actionSet, left.Parse(actionSet), right.Parse(actionSet));
            return opposite ? Element.Not(result) : result;
        }
    }

    /// <summary>-value or !value with a struct's operator.</summary>
    public sealed class UnaryOperation(OperatorCall call, UnaryTypeOperator op, CodeType returnType) : IUnaryTypeOperation
    {
        public UnaryTypeOperator Operator => op;
        public CodeType ReturnType => returnType;
        public void Validate(ParseInfo parseInfo, DocRange range, IExpression value) => call.Validate(parseInfo, range);
        public IWorkshopTree Resolve(ActionSet actionSet, IExpression value) => call.Call(actionSet, value.Parse(actionSet));
    }

    /// <summary><c>spot += step</c>: spot is set to what the operator gives for its value now and step. Setting a
    /// struct reads every value first where a later one needs it (StructAssignerValue).</summary>
    public sealed class CompoundAssignment(OperatorCall call, AssignmentOperator op, CodeType valueType) : IAssignmentOperation
    {
        public AssignmentOperator Operator => op;
        public CodeType ValueType => valueType;
        public bool IsModification => true;
        public void Validate(ParseInfo parseInfo, DocRange range, IExpression value) => call.Validate(parseInfo, range);
        public void Resolve(AssignmentOperationInfo info) => info.Set(call.Call(info.ActionSet, info.Variable.GetVariable(info.Target), info.Value));
    }
}
