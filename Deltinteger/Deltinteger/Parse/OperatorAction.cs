using System;
using System.Diagnostics;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler.SyntaxTree;

namespace Deltin.Deltinteger.Parse
{
    public class OperatorAction : IExpression
    {
        public IExpression Left { get; private set; }
        public IExpression Right { get; private set; }
        public ITypeOperation Operation { get; private set; }
        /// <summary>What is written: an assert tells the values of a comparison's sides (Tests.cs).</summary>
        public BinaryOperatorExpression Syntax { get; }
        private readonly CodeType _defaultType;

        public OperatorAction(ParseInfo parseInfo, Scope scope, BinaryOperatorExpression context)
        {
            Syntax = context;
            Left = parseInfo.GetExpression(scope, context.Left);
            // The right of && knows what the left checks; the right of || what it checks when false (NullSafety.cs).
            var rightParseInfo = parseInfo;
            if (context.Operator.Text is "&&" or "||")
            {
                var (whenTrue, whenFalse) = NullSafety.Checks(Left);
                rightParseInfo = parseInfo.SetNullFlow((parseInfo.NullFlow ?? new NullFlow()).Branch(context.Operator.Text == "&&" ? whenTrue : whenFalse));
            }
            Right = rightParseInfo.GetExpression(scope, context.Right);
            // Without an operation (an error says so), the value's type is unknown: what uses it adds no error of its own.
            _defaultType = parseInfo.Types.Unknown();

            string op = context.Operator.Text;
            var typeOperator = TypeOperation.TypeOperatorFromString(op);
            Operation = Left.Type()?.Operations.GetOperation(typeOperator, Right.Type());
            // A struct's operator with the struct on its right, as in 2 * spot (OperatorOverloads.cs).
            Operation = OperatorOverloads.WithRight(parseInfo, Operation, Left.Type(), typeOperator, Right.Type(), context.Operator.Token.Range);
            Operation ??= GetDefaultOperation(op, parseInfo.TranslateInfo.Types);

            if (Operation == null)
                parseInfo.Script.Diagnostics.Error("Operator '" + op + "' cannot be applied to the types '" + Left.Type().GetNameOrAny() + "' and '" + Right.Type().GetNameOrAny() + "'.", context.Operator.Token.Range);
            else
            {
                Operation.Validate(parseInfo, context.Operator.Token, Left, Right);
                // A Position plus a Direction is a Position; Seconds plus Meters is a warning (Kinds.cs).
                if (Kinds.Arithmetic(parseInfo.Types, typeOperator, Left.Type(), Right.Type()) is KindType kind)
                    Operation = new KindOperation(Operation, kind);
                Kinds.CheckMixing(parseInfo, typeOperator, Left.Type(), Right.Type(), context.Operator.Token.Range);
            }
        }

        private TypeOperation GetDefaultOperation(string op, ITypeSupplier supplier)
        {
            if (Left.Type() == null || Right.Type() == null || Left.Type().IsConstant() || Right.Type().IsConstant() ||
                !CodeTypeHelpers.IsCompatibleWithAny(Left.Type()) || !CodeTypeHelpers.IsCompatibleWithAny(Right.Type()))
                return null;

            return new TypeOperation(supplier, TypeOperation.TypeOperatorFromString(op), supplier.Any());
        }

        public CodeType Type() => Operation?.ReturnType ?? _defaultType;
        public IWorkshopTree Parse(ActionSet actionSet) => Operation.Resolve(actionSet, Left, Right);
    }
}
