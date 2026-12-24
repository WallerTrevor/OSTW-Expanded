using System;
using System.Linq;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;

namespace Deltin.Deltinteger.Parse
{
    public interface IExpression
    {
        Scope ReturningScope() => Type()?.GetObjectScope();
        CodeType Type();
        IWorkshopTree Parse(ActionSet actionSet);
        bool IsStatement() => false;
    }

    public class NumberAction : IExpression
    {
        public double Value { get; }
        /// <summary>Written with a point, as 1.0 (Tags.cs).</summary>
        public bool HasDecimalPoint { get; }
        private readonly CodeType _type;

        public NumberAction(ParseInfo parseInfo, NumberExpression numberContext)
        {
            Value = numberContext.Value;
            HasDecimalPoint = numberContext.HasDecimalPoint;
            _type = parseInfo.TranslateInfo.Types.Number();
        }

        public Scope ReturningScope() => null;
        public CodeType Type() => _type;
        public IWorkshopTree Parse(ActionSet actionSet) => Element.Num(Value);
    }

    public class BoolAction : IExpression
    {
        public bool Value { get; }
        private readonly CodeType _type;

        public BoolAction(ParseInfo parseInfo, bool value)
        {
            Value = value;
            _type = parseInfo.TranslateInfo.Types.Boolean();
        }

        public Scope ReturningScope() => null;
        public CodeType Type() => _type;

        public IWorkshopTree Parse(ActionSet actionSet) => Value ? Element.True() : Element.False();
    }

    public class NullAction : IExpression
    {
        private readonly CodeType _type;

        public NullAction(ParseInfo parseInfo) => _type = parseInfo.TranslateInfo.Types.Any();
        public Scope ReturningScope() => null;
        public CodeType Type() => _type;
        public IWorkshopTree Parse(ActionSet actionSet) => Element.Null();
    }

    public class ValueInArrayAction : IExpression
    {
        public IExpression Expression { get; }
        public IExpression[] Index { get; }
        private ParseInfo parseInfo { get; }

        public ValueInArrayAction(ParseInfo parseInfo, Scope scope, ValueInArray context)
        {
            Expression = parseInfo.GetExpression(scope, context.Array);
            var expressionType = Expression.Type();
            if (CodeTypeHelpers.IsParallel(expressionType) && !CodeTypeHelpers.IsArray(expressionType))
            {
                parseInfo.Error("This struct cannot be indexed", context.Array.Range);
            }

            var indexExpression = parseInfo.ClearContextual().GetExpression(scope, context.Index);
            if (CodeTypeHelpers.IsParallel(indexExpression.Type()))
            {
                parseInfo.Script.Diagnostics.Error("Structs cannot be used as an indexer", context.Index.Range);
            }

            Index = new IExpression[] { indexExpression };
            this.parseInfo = parseInfo;
        }

        public Scope ReturningScope() => GenericConstraints.ObjectScopeOrPlayerVariables(Type(), parseInfo.TranslateInfo.PlayerVariableScope);
        public CodeType Type() => (Expression.Type() as ArrayType)?.ArrayOfType ?? parseInfo.Types.Any();
        public IWorkshopTree Parse(ActionSet actionSet)
        {
            IWorkshopTree result = Expression.Parse(actionSet);

            // A struct array (a tuple array: Tuples.cs) is indexed value by value.
            foreach (var index in Index)
                result = StructHelper.ValueInArray(result, index.Parse(actionSet));

            return result;
        }
    }

    public class CreateArrayAction : IExpression
    {
        public IExpression[] Values { get; }
        /// <summary>Where each value is written (Compression.cs points at one that can't be compressed).</summary>
        public DocRange[] ValueRanges { get; }
        private readonly ArrayType _type;
        private readonly bool _isStructArray; // Determines if this is definitely a struct array. Will be false for empty struct arrays.

        public CreateArrayAction(ParseInfo parseInfo, Scope scope, CreateArray createArrayContext)
        {
            Values = new IExpression[createArrayContext.Values.Count];
            ValueRanges = createArrayContext.Values.Select(value => value.Range).ToArray();
            for (int i = 0; i < Values.Length; i++)
            {
                var expectingType = parseInfo.ExpectingType;
                if (expectingType is ArrayType expectingArray)
                    expectingType = expectingArray.ArrayOfType;

                Values[i] = parseInfo.SetExpectType(expectingType).GetExpression(scope, createArrayContext.Values[i]);
            }

            if (Values.Length == 0)
                _type = new ArrayType(parseInfo.TranslateInfo.Types, parseInfo.TranslateInfo.Types.Unknown());
            else
            {
                // The type of the array is the type of the first value. Positions and a Direction make a Vector[] (Kinds.cs).
                var sourceType = Values[0].Type();
                for (int i = 1; i < Values.Length; i++)
                    sourceType = Kinds.Join(parseInfo.Types, sourceType, Values[i].Type()) ?? sourceType;
                _type = new ArrayType(parseInfo.TranslateInfo.Types, sourceType);

                // Struct array
                _isStructArray = sourceType.Attributes.IsStruct;

                // If this is a struct array, the types are strict.
                if (_isStructArray)
                    for (int i = 0; i < Values.Length; i++)
                        SemanticsHelper.ExpectValueType(parseInfo, Values[i], sourceType, createArrayContext.Values[i].Range);
            }
        }

        public CodeType Type() => _type;

        public IWorkshopTree Parse(ActionSet actionSet)
        {
            IWorkshopTree[] asWorkshop = new IWorkshopTree[Values.Length];
            for (int i = 0; i < asWorkshop.Length; i++)
                asWorkshop[i] = Values[i].Parse(actionSet);

            bool isStruct = _type.ArrayOfType.GetRealType(actionSet.ThisTypeLinker).Attributes.IsStruct;

            // Struct array
            if (isStruct || asWorkshop.Any(value => value is IStructValue))
                return new StructArray(Array.ConvertAll(asWorkshop, item => (IStructValue)item));

            // Normal array
            return Element.CreateArray(asWorkshop);
        }
    }

    public class TypeConvertAction : IExpression
    {
        public IExpression Expression { get; }
        public CodeType ConvertingTo { get; }

        public TypeConvertAction(ParseInfo parseInfo, Scope scope, TypeCast typeConvert)
        {
            // Get the expression. Syntax error if there is none.
            Expression = parseInfo.GetExpression(scope, typeConvert.Expression);

            // Get the type. Syntax error if there is none.
            ConvertingTo = TypeFromContext.GetCodeTypeFromContext(parseInfo, scope, typeConvert.Type);
        }

        public Scope ReturningScope() => ConvertingTo?.GetObjectScope();
        public CodeType Type() => ConvertingTo;
        public IWorkshopTree Parse(ActionSet actionSet) => Expression.Parse(actionSet);
    }

    public class UnaryOperatorAction : IExpression
    {
        public IExpression Value { get; }
        /// <summary>"!" or "-".</summary>
        public string Operator { get; }
        private readonly IUnaryTypeOperation _operation;
        private readonly CodeType _type;

        public UnaryOperatorAction(ParseInfo parseInfo, Scope scope, UnaryOperatorExpression expression)
        {
            Value = parseInfo.GetExpression(scope, expression.Value);

            string op = expression.Operator.Text;
            Operator = op;
            _operation = Value?.Type()?.Operations.GetOperation(UnaryTypeOperation.OperatorFromString(op)) ?? GetDefaultOperation(op, parseInfo.TranslateInfo.Types);

            // A struct without this operator (OperatorOverloads.cs): its values can't be made negative or opposite one
            // by one. This was a crash when compiled.
            if (_operation == null)
            {
                parseInfo.Error($"Operator '{op}' cannot be applied to the type '{Value?.Type().GetNameOrAny()}'.", expression.Operator.Token.Range);
                _type = parseInfo.TranslateInfo.Types.Unknown();
                return;
            }
            _operation.Validate(parseInfo, expression.Operator.Token.Range, Value);
            _type = _operation.ReturnType ?? parseInfo.TranslateInfo.Types.Unknown();
        }

        public IWorkshopTree Parse(ActionSet actionSet) => _operation.Resolve(actionSet, Value);

        private UnaryTypeOperation GetDefaultOperation(string op, ITypeSupplier supplier)
        {
            // A struct's values are worked on one by one: only its own operator can (OperatorOverloads.cs).
            if (Value.Type() is null || !CodeTypeHelpers.IsCompatibleWithAny(Value.Type()))
                return null;

            switch (op)
            {
                case "!": return new UnaryTypeOperation(UnaryTypeOperation.OperatorFromString(op), supplier.Boolean(), v => !(Element)v);
                // -direction is a Direction (Kinds.cs). It was a Number, so -FacingDirectionOf(player) couldn't be given as a vector.
                case "-": return new UnaryTypeOperation(UnaryTypeOperation.OperatorFromString(op), Kinds.Negated(Value.Type()) ?? supplier.Number(), v => (Element)v * -1);
                default: throw new NotImplementedException();
            }
        }

        public CodeType Type() => _type;
    }

    public class TernaryConditionalAction : IExpression
    {
        public IExpression Condition { get; }
        public IExpression Consequent { get; }
        public IExpression Alternative { get; }
        private ParseInfo parseInfo { get; }

        public TernaryConditionalAction(ParseInfo parseInfo, Scope scope, TernaryExpression ternaryContext)
        {
            this.parseInfo = parseInfo;

            Condition = parseInfo.GetExpression(scope, ternaryContext.Condition);
            // Each branch knows what the condition checks (NullSafety.cs).
            var (whenTrue, whenFalse) = NullSafety.Checks(Condition);
            var flow = parseInfo.NullFlow ?? new NullFlow();
            Consequent = parseInfo.SetNullFlow(flow.Branch(whenTrue)).GetExpression(scope, ternaryContext.Consequent);
            Alternative = parseInfo.SetNullFlow(flow.Branch(whenFalse)).GetExpression(scope, ternaryContext.Alternative);

            var consequentType = Consequent.Type();
            var alternativeType = Alternative.Type();

            if (consequentType != null && consequentType.IsConstant())
                parseInfo.Error($"Cannot use constant types in a ternary expression.", ternaryContext.Consequent.Range);
            if (alternativeType != null && alternativeType.IsConstant())
                parseInfo.Error($"Cannot use constant types in a ternary expression.", ternaryContext.Alternative.Range);

            if (consequentType is not null && alternativeType is not null &&
                !CodeTypeHelpers.AreTypesCompatible(Consequent.Type(), Alternative.Type()))
                parseInfo.Error($"The type '{alternativeType.GetName()}' is not compatible with the ternary consequent type '{consequentType.GetName()}'", ternaryContext.Alternative.Range);
        }

        public Scope ReturningScope() => GenericConstraints.ObjectScopeOrPlayerVariables(Type(), parseInfo.TranslateInfo.PlayerVariableScope);
        public CodeType Type()
        {
            var consequentType = Consequent.Type();
            var alternativeType = Alternative.Type();

            // A Position or a Direction is a Vector (Kinds.cs).
            if (Kinds.Join(parseInfo.Types, consequentType, alternativeType) is CodeType joined)
                return joined;
            // If the types are the same, the ternary type is that type.
            if (consequentType.Is(alternativeType))
                return consequentType;
            // Otherwise, if the types are compatible, create a union with those types.
            if (consequentType.CompatibleWith(alternativeType))
                return new PipeType(consequentType, alternativeType);

            // Otherwise, the type is Any.
            return parseInfo.Types.Any();
        }
        public IWorkshopTree Parse(ActionSet actionSet)
        {
            var condition = Condition.Parse(actionSet);
            var consequent = Consequent.Parse(actionSet);
            var alternative = Alternative.Parse(actionSet);

            if (consequent is IStructValue consequentStruct)
                return new TernaryConditionalStruct(condition, consequentStruct, (IStructValue)alternative);

            return Element.TernaryConditional(condition, consequent, alternative);
        }

        /// <summary>A struct value (a tuple: Tuples.cs) chosen by a condition: If-Then-Else value by value. A switch
        /// expression chains them (SwitchExpressions.cs).</summary>
        internal class TernaryConditionalStruct : IStructValue
        {
            readonly IWorkshopTree _condition;
            readonly IStructValue _consequent;
            readonly IStructValue _alternative;

            public TernaryConditionalStruct(IWorkshopTree condition, IStructValue consequent, IStructValue alternative)
            {
                _condition = condition;
                _consequent = consequent;
                _alternative = alternative;
            }

            public IWorkshopTree GetValue(string variableName)
            {
                // Get the consequent and alternative.
                var consequent = _consequent.GetValue(variableName);
                var alternative = _alternative.GetValue(variableName);

                // Check if we need to do a ternary subsection.
                if (consequent is IStructValue consequentStruct)
                    return new TernaryConditionalStruct(_condition, consequentStruct, (IStructValue)alternative);

                // Otherwise, create the ternary normally.
                return Element.TernaryConditional(_condition, consequent, alternative);
            }

            // Both sides, chosen by the condition: the consequent's alone would be wrong when the condition is false.
            public IWorkshopTree[] GetAllValues() => _consequent.GetAllValues().Zip(_alternative.GetAllValues(),
                (consequent, alternative) => (IWorkshopTree)Element.TernaryConditional(_condition, consequent, alternative)).ToArray();
            public IGettable GetGettable(string variableName) => new WorkshopElementReference(GetValue(variableName));
            public IWorkshopTree GetArbritraryValue() => Element.TernaryConditional(_condition,
                StructHelper.ExtractArbritraryValue(_consequent), StructHelper.ExtractArbritraryValue(_alternative));
            public string[] GetNames() => _consequent.GetNames();
        }
    }

    public class RootAction : IExpression
    {
        private readonly ParseInfo _parseInfo;

        public RootAction(ParseInfo parseInfo)
        {
            _parseInfo = parseInfo;
        }

        /// <summary>The top level of the file's project (or of the library, for a library file: Namespaces.cs).</summary>
        public Scope ReturningScope()
        {
            var namespaces = _parseInfo.TranslateInfo.Namespaces;
            return namespaces.ScopeFor(_parseInfo.Script, namespaces.RootOf(_parseInfo.Script));
        }
        public CodeType Type() => null;
        public IWorkshopTree Parse(ActionSet actionSet) => null;
    }

    public class ThisAction : IExpression
    {
        readonly IDefinedTypeInitializer _typeInitializer;
        readonly CodeType _type;

        public ThisAction(ParseInfo parseInfo, Scope scope, ThisExpression context)
        {
            _typeInitializer = parseInfo.TypeInitializer;
            if (_typeInitializer == null)
            {
                parseInfo.Script.Diagnostics.Error("Keyword 'this' cannot be used here.", context.Range);
                _type = parseInfo.Types.Unknown();
            }
            else
            {
                // A static method, an operator or a static variable's value is given no object (this crashed the compiler).
                if (parseInfo.NoThis is { } why)
                    parseInfo.Script.Diagnostics.Error(why, context.Range);
                _type = _typeInitializer.WorkingInstance;
            }
        }

        public IWorkshopTree Parse(ActionSet actionSet) => actionSet.This;
        public CodeType Type() => _type;
        public Scope ReturningScope() => _typeInitializer?.GetObjectBasedScope();
    }

    /*
    public class BaseAction : IExpression
    {
        readonly CodeType baseType;

        public BaseAction(ParseInfo parseInfo, Scope scope, DeltinScriptParser.E_baseContext context)
        {
            CodeType thisType = scope.GetThis();

            // Syntax error if the 'base' keyword is used outside of classes.
            if (thisType == null)
                parseInfo.Script.Diagnostics.Error("Keyword 'base' cannot be used here.", DocRange.GetRange(context));
            
            // Syntax error if the current class does not extend anything.
            else if (thisType.Extends == null)
                parseInfo.Script.Diagnostics.Error("The current type does not extend a class.", DocRange.GetRange(context));
            
            else baseType = thisType.Extends;
        }

        public IWorkshopTree Parse(ActionSet actionSet) => null;
        public Scope ReturningScope() => baseType?.GetObjectScope();
        public CodeType Type() => baseType;
    }

    public class IsAction : IExpression
    {
        readonly IExpression expression;
        readonly ClassType checkingIfType;

        public IsAction(ParseInfo parseInfo, Scope scope, DeltinScriptParser.E_isContext isContext)
        {
            // Get the expression.
            expression = parseInfo.GetExpression(scope, isContext.expr());

            // Get the type.
            if (isContext.type == null)
                parseInfo.Script.Diagnostics.Error("Expected type name.", DocRange.GetRange(isContext.IS()));
            else
            {
                CodeType type = parseInfo.TranslateInfo.Types.GetCodeType(isContext.type.Text, parseInfo.Script.Diagnostics, DocRange.GetRange(isContext.type));

                // Make sure the received type is a class.
                if (type != null && type is ClassType == false)
                    parseInfo.Script.Diagnostics.Error("Expected a class type.", DocRange.GetRange(isContext.type));
                else
                    checkingIfType = (ClassType)type;
            }
        }

        public IWorkshopTree Parse(ActionSet actionSet)
        {
            ClassData classData = actionSet.Translate.DeltinScript.GetComponent<ClassData>();

            // Parse the expression.
            IWorkshopTree expressionResult = expression.Parse(actionSet);

            // Get the class identifier of the input expression.
            IWorkshopTree classIdentifier = classData.ClassIndexes.Get()[expressionResult];

            // Check if the expression's class identifier and the type are equal.
            return Element.Compare(classIdentifier, Operator.Equal, new NumberElement(checkingIfType.Identifier));
        }

        public Scope ReturningScope() => null;
        public CodeType Type() => null;
    }
    */
}