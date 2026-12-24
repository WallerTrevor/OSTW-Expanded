using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;

namespace Deltin.Deltinteger.Parse
{
    public class SetVariableAction : IStatement
    {
        private readonly VariableResolve _variableResolve;
        private readonly IExpression _value;
        private readonly IAssignmentOperation _operation;
        /// <summary>Assigning a property runs its set instead (Properties.cs).</summary>
        private readonly Properties.PropertyAssignment _property;
        private string _comment;

        public SetVariableAction(ParseInfo parseInfo, Scope scope, Assignment assignmentContext)
        {
            // Get the variable expression.
            IExpression variableExpression = parseInfo.GetExpression(scope, assignmentContext.VariableExpression);

            // Extract the variable data.
            _variableResolve = new VariableResolve(parseInfo, new VariableResolveOptions() { ShouldBeSettable = true, AllowProperty = true }, variableExpression, assignmentContext.VariableExpression.Range);

            // Get the value.
            _value = parseInfo.SetExpectType(_variableResolve.SetVariable?.Type()).GetExpression(scope, assignmentContext.Value);

            // Get the operation.
            Token assignmentToken = assignmentContext.AssignmentToken;
            CodeType variableType = variableExpression.Type(), valueType = _value.Type();
            AssignmentOperator op = AssignmentOperation.OperatorFromTokenType(assignmentToken.TokenType);
            _operation = variableType.Operations.GetOperation(op, valueType);
            // += and the others with an operator of the value's struct (OperatorOverloads.cs).
            _operation ??= OperatorOverloads.CompoundWithRight(variableType, op, valueType);
            // Both structs having an operator for the two is an error, as it is for spot * twice.
            OperatorOverloads.CheckBothSides(parseInfo, variableType, op, valueType, assignmentToken.Range);

            // No operators exist for the variable and value pair.
            if (_operation == null)
            {
                // If the variable type is any, use default operation.
                if (assignmentToken.TokenType == TokenType.Equal && variableType.Operations.DefaultAssignment
                    && CodeTypeHelpers.IsCompatibleWithAny(variableType)
                    && CodeTypeHelpers.IsCompatibleWithAny(valueType))
                    _operation = new AssignmentOperation(op, parseInfo.Types.Any());
                // Otherwise, add an error: with a struct's operator for the two, why it can't be used (OperatorOverloads.cs).
                else
                {
                    string why = OperatorOverloads.CompoundMismatch(parseInfo.TranslateInfo, variableType, op, valueType);
                    parseInfo.Script.Diagnostics.Error("Operator '" + assignmentToken.Text + "' cannot be applied to the types '" + variableType.GetNameOrAny() + "' and '" + valueType.GetNameOrAny() + "'" + (why is null ? "" : ": " + why) + ".", assignmentToken.Range);
                }
            }

            if (_operation != null)
            {
                _operation.Validate(parseInfo, assignmentContext.AssignmentToken.Range, _value);
            }

            _property = Properties.PropertyAssignment.Create(parseInfo, _variableResolve, op, _value, assignmentToken.Range, assignmentContext.VariableExpression.Range);

            // A value that may be null into a variable without '?'; then what the variable is known to be (NullSafety.cs).
            NullSafety.OnAssign(parseInfo, _variableResolve, _value, op == AssignmentOperator.Equal, assignmentContext.Value.Range);

            // A value of another kind than the variable holds: a Direction set to a Position (Kinds.cs).
            if (_operation != null && _variableResolve.SetVariable is CallVariableAction setting)
            {
                // A value of an array, stops[0]: the array is what to declare otherwise.
                string name = setting.Calling.Name + (setting.Index.Length != 0 ? "[…]" : "");
                (string, CodeType)? declared = setting.Index.Length != 0 && setting.Calling.CodeType.GetCodeType(parseInfo.TranslateInfo) is CodeType array
                    ? (setting.Calling.Name, array) : null;
                if (op == AssignmentOperator.Equal)
                    Kinds.CheckVariable(parseInfo, name, variableType, valueType, assignmentContext.Value.Range, declared);
                else if (KindOperator(op) is TypeOperator kindOperator)
                {
                    Kinds.CheckMixing(parseInfo, kindOperator, variableType, valueType, assignmentToken.Range);
                    Kinds.CheckModify(parseInfo, name, variableType, kindOperator, valueType, assignmentContext.Value.Range, declared);
                }
            }

            // An owned field: what it holds, which delete destroys (Destructors.cs).
            if (_variableResolve.SetVariable?.Calling is VariableInstance { Var.Owned: true } owned)
                Destructors.OnOwnedValue(parseInfo, owned.Var, _value, op, assignmentContext.Value.Range);

            // A packed variable: /= can make a fraction, and a number written out must fit (Packing.cs).
            if (_variableResolve.SetVariable?.Calling is VariableInstance { Var.IsPacked: true } packed)
                PackedVariables.OnAssign(parseInfo, packed.Var, op, _value, assignmentContext.Value.Range, assignmentToken.Range);

            parseInfo.NotifyCreatesAction(assignmentContext.Range);
        }

        /// <summary>+= is +: what the variable holds after it, of what kind (Kinds.cs).</summary>
        static TypeOperator? KindOperator(AssignmentOperator op) => op switch
        {
            AssignmentOperator.AddEqual => TypeOperator.Add,
            AssignmentOperator.SubtractEqual => TypeOperator.Subtract,
            AssignmentOperator.MultiplyEqual => TypeOperator.Multiply,
            AssignmentOperator.DivideEqual => TypeOperator.Divide,
            _ => null
        };

        public void Translate(ActionSet actionSet)
        {
            if (_property != null)
            {
                _property.Translate(actionSet, _comment);
                return;
            }

            var elements = _variableResolve.ParseElements(actionSet);

            // Do not use TempAssign if the operation is a modification and not an overwrite. (#485)
            var valueActionSet = _operation.IsModification ? actionSet : actionSet.SetTempAssign(new(elements.IndexReference));

            var value = _value.Parse(valueActionSet);
            _operation.Resolve(new AssignmentOperationInfo(_comment, actionSet, elements, value));

            // @Inspect: log the new value (Tags.cs).
            TagRules.LogAssignment(actionSet, _variableResolve, elements);
        }

        public void OutputComment(FileDiagnostics diagnostics, DocRange range, string comment) => _comment = comment;

        public static Element[] CommentAll(string comment, Element[] actions)
        {
            if (comment != null)
            {
                // If there is just one action used to set or modify the variable, set that action's comment.
                if (actions.Length == 1)
                    actions[0].Comment = comment;
                // If multiple actions are required, precede the comment with (#) where # is the order of the relevent action.
                else
                    for (int i = 0; i < actions.Length; i++)
                        actions[i].Comment = "(" + i + ") " + comment;
            }
            return actions;
        }
    }

    public class IncrementAction : IStatement
    {
        private readonly VariableResolve _resolve;
        private readonly bool _decrement;
        /// <summary>++ or -- on a property runs its set with one more or one less (Properties.cs).</summary>
        private readonly Properties.PropertyAssignment _property;
        private string _comment;

        public IncrementAction(ParseInfo parseInfo, Scope scope, Increment increment)
        {
            _decrement = increment.Decrement;

            // Get the variable.
            IExpression variableExpr = parseInfo.GetExpression(scope, increment.VariableExpression);
            _resolve = new VariableResolve(parseInfo, new VariableResolveOptions() { AllowProperty = true }, variableExpr, increment.VariableExpression.Range);
            // An owned field holds an entity, not a count (Destructors.cs).
            if (_resolve.SetVariable?.Calling is VariableInstance { Var.Owned: true } owned)
                Destructors.OnOwnedValue(parseInfo, owned.Var, null, AssignmentOperator.AddEqual, increment.Range ?? increment.VariableExpression.Range);
            _property = Properties.PropertyAssignment.Create(parseInfo, _resolve, _decrement ? AssignmentOperator.SubtractEqual : AssignmentOperator.AddEqual,
                new Properties.ParsedValue((Element)1, parseInfo.Types.Number()), increment.Range ?? increment.VariableExpression.Range, increment.VariableExpression.Range);

            // It is an action, as x += 1 is: a method with x++ in it can't be used in a condition, which would have put
            // its ++ among the rule's actions with no error.
            parseInfo.NotifyCreatesAction(increment.Range ?? increment.VariableExpression.Range);
        }

        /// <summary>+= is +: what the variable holds after it, of what kind (Kinds.cs).</summary>
        static TypeOperator? KindOperator(AssignmentOperator op) => op switch
        {
            AssignmentOperator.AddEqual => TypeOperator.Add,
            AssignmentOperator.SubtractEqual => TypeOperator.Subtract,
            AssignmentOperator.MultiplyEqual => TypeOperator.Multiply,
            AssignmentOperator.DivideEqual => TypeOperator.Divide,
            _ => null
        };

        public void Translate(ActionSet actionSet)
        {
            if (_property != null)
            {
                _property.Translate(actionSet, _comment);
                return;
            }

            VariableElements elements = _resolve.ParseElements(actionSet);

            // Increment
            if (!_decrement)
                elements.IndexReference.Modify(actionSet, Operation.Add, (Element)1, elements.Target);
            // Decrement
            else
                elements.IndexReference.Modify(actionSet, Operation.Subtract, (Element)1, elements.Target);

            // @Inspect: log the new value (Tags.cs).
            TagRules.LogAssignment(actionSet, _resolve, elements);
        }

        public void OutputComment(FileDiagnostics diagnostics, DocRange range, string comment)
        {
            _comment = comment;
        }
    }
}