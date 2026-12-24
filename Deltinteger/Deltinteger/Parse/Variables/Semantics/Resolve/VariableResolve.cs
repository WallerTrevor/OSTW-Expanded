using System;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Elements;

namespace Deltin.Deltinteger.Parse
{
    public class VariableResolve
    {
        public bool DoesResolveToVariable { get; }

        private DocRange NotAVariableRange { get; }
        private DocRange VariableRange { get; }

        public CallVariableAction SetVariable { get; }
        /// <summary>The expression the variable ends (<c>zombie.Health</c>), or null when it is named alone.</summary>
        public ExpressionTree Tree { get; }

        public VariableResolve(ParseInfo parseInfo, VariableResolveOptions options, IExpression expression, DocRange expressionRange)
            : this(parseInfo, options, expression, expressionRange, new VariableResolveErrorHandler(parseInfo.Script.Diagnostics))
        { }

        public VariableResolve(ParseInfo parseInfo, VariableResolveOptions options, IExpression expression, DocRange expressionRange, IVariableResolveErrorHandler errorHandler)
        {
            bool treeSettable = true;

            // The expression is a variable.
            if (expression is CallVariableAction)
            {
                // Get the variable being set and the range.
                SetVariable = (CallVariableAction)expression;
                VariableRange = expressionRange;
            }
            // The expression is an expression tree.
            else if (expression is ExpressionTree tree)
            {
                Tree = tree;
                if (tree.Completed)
                {
                    // If the resulting expression in the tree is not a variable.
                    if (tree.Result is CallVariableAction == false)
                        NotAVariableRange = tree.ExprContextTree.Last().GetRange();
                    else
                    {
                        // Get the variable and the range.
                        SetVariable = (CallVariableAction)tree.Result;
                        VariableRange = tree.ExprContextTree.Last().GetRange();
                        treeSettable = tree.TargetCanBeSet();
                    }
                }
            }
            // The expression is not a variable.
            else if (expression != null)
                NotAVariableRange = expressionRange;

            // NotAVariableRange will not be null if the resulting expression is a variable.
            if (NotAVariableRange != null)
                errorHandler.Error("Expected a variable.", NotAVariableRange);

            // A property has no variable of its own: only an assignment (or ++, --) can use one, by running its set.
            bool isProperty = SetVariable?.Calling is VariableInstance { Var.IsProperty: true };
            if (isProperty && !options.AllowProperty)
            {
                errorHandler.Error($"'{SetVariable.Calling.Name}' is a property, which has no variable of its own to use here", VariableRange);
                SetVariable = null;
            }

            // Make sure the variable can be set to.
            if (SetVariable != null)
            {
                // Check if the variable is settable.
                if (options.ShouldBeSettable)
                {
                    if (SetVariable.Calling is VariableInstance assigned)
                        assigned.Var.IsAssigned = true;

                    // A property without a set.
                    if (isProperty && !SetVariable.Calling.Attributes.CanBeSet)
                        errorHandler.Error($"The property '{SetVariable.Calling.Name}' has no set, so it can't be assigned", VariableRange);

                    // A record's value: outside the record, or in one of its methods.
                    else if (SetVariable.Calling is VariableInstance { Var.ReadOnly: true } recordValue)
                        errorHandler.Error(recordValue.Attributes.ContainingType is CodeType record
                            ? $"'{recordValue.Name}' is a value of the record {record.GetName()}, which can't change: make a changed copy with 'with' instead, such as stats = stats with {{ {recordValue.Name} = ... }}"
                            : $"'{recordValue.Name}' is a value of this record, which can't change: give back a changed copy instead, such as this with {{ {recordValue.Name} = ... }}", VariableRange);

                    // A const: its value is known when the code compiles (ClassModifiers.cs).
                    else if (SetVariable.Calling is VariableInstance { Var.IsConst: true } constant)
                        errorHandler.Error($"{constant.Name} is const: its value can't change", VariableRange);

                    // A readonly variable: its starting value and, for a field, the constructors of its class and of the classes that
                    // extend it set it.
                    else if (SetVariable.Calling is VariableInstance { Var.Readonly: true } readonlyVariable && !ClassModifiers.CanSetReadonly(parseInfo, readonlyVariable, Tree))
                        errorHandler.Error(ClassModifiers.ReadonlyMessage(readonlyVariable), VariableRange);

                    // The variable can never be set.
                    else if (!SetVariable.Calling.Attributes.CanBeSet)
                        errorHandler.Error($"The variable '{SetVariable.Calling.Name}' cannot be set", VariableRange);

                    // The variable is normally settable, but not in the current context.
                    else if (!treeSettable || (parseInfo.ContextualVariableModifiers != null && !parseInfo.ContextualVariableModifiers.IsSettable(SetVariable.Calling)))
                        errorHandler.Error($"The variable '{SetVariable.Calling.Name}' cannot be set in the current context", VariableRange);
                }

                // Check if the variable is a whole workshop variable.
                else if ((options.FullVariable && SetVariable.Calling.Attributes.StoreType != StoreType.FullVariable) || (!options.CanBeIndexed && SetVariable.Index.Length != 0))
                    errorHandler.Error($"The variable '{SetVariable.Calling.Name}' cannot be indexed", VariableRange);
            }

            // A packed variable has no workshop variable of its own to chase, count a for loop in or hand to a ref parameter
            // (Packing.cs: a method's body is checked once, not for each variable handed to it). Checked on its own: the
            // check above is never reached when the variable must be settable, which it must by default.
            if ((options.FullVariable || options.RefParameter) && SetVariable?.Calling is VariableInstance { Var.IsPacked: true } packed)
                errorHandler.Error(PackedVariables.NotOwn(packed.Name), VariableRange);

            DoesResolveToVariable = SetVariable != null;
        }

        public VariableElements ParseElements(ActionSet actionSet)
        {
            IGettable var;
            Element target = null;

            if (Tree != null)
            {
                // Parse the tree.
                ExpressionTreeParseResult treeParseResult = Tree.ParseTree(actionSet, true);
                // Get the variable.
                var = treeParseResult.ResultingVariable;
                // Get the target.
                target = treeParseResult.Target as Element;
            }
            else
            {
                // Get the variable.
                var = actionSet.IndexAssigner[SetVariable.Calling.Provider];
                // Get the index.
                var index = Array.ConvertAll(SetVariable.Index, index => (Element)index.Parse(actionSet));

                for (int i = 0; i < index.Length; i++)
                    var = var.ChildFromClassReference(index[i]);
            }

            return new VariableElements(var, target);
        }
    }
}