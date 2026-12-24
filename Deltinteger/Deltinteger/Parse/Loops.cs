using System;
using System.Collections.Generic;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Parse.Variables.Build;

namespace Deltin.Deltinteger.Parse
{
    public abstract class LoopAction : IStatement
    {
        /// <summary>The path info of the loop block.</summary>
        protected PathInfo Path;
        /// <summary>The meta comment preceeding the loop.</summary>
        protected string Comment { get; private set; }
        /// <summary>4 per tick, 1 every 0.5: the waits that spread its work over ticks, or null (WorkSpread.cs).</summary>
        protected WorkSpread.Pace Pace;

        // If statements nested in while loops will cause the workshop's Continue action
        // to restart right before the if statement instead of at the end of the loop.
        const bool ContinueWorkaround = true;

        public abstract void Translate(ActionSet actionSet);

        public PathInfo[] GetPaths() => new PathInfo[] { Path };

        public void OutputComment(FileDiagnostics diagnostics, DocRange range, string comment) => Comment = comment;
    }

    class WhileAction : LoopAction
    {
        private IExpression Condition { get; }
        private IStatement Block { get; }

        public WhileAction(ParseInfo parseInfo, Scope scope, While whileContext)
        {
            parseInfo.NotifyCreatesAction(whileContext.Range);
            Condition = parseInfo.SetIsUsedAsValue(true).GetExpression(scope, whileContext.Condition);

            SemanticsHelper.ExpectNonConstant(parseInfo, whileContext.Condition.Range, Condition.Type());
            Pace = WorkSpread.Pace.Get(parseInfo, scope, whileContext.Pace);

            var flow = parseInfo.NullFlow ?? new NullFlow();
            var bodyFlow = flow.Branch(NullSafety.Checks(Condition).WhenTrue);
            Block = parseInfo.SetLoopAllowed(true).SetNullFlow(bodyFlow).GetStatement(scope, whileContext.Statement);
            flow.AfterBranch(bodyFlow);
            Path = new PathInfo(Block, whileContext.Range, false);
        }

        public override void Translate(ActionSet actionSet)
        {
            // A pace counts the passes in a variable of the loop's own, set to 0 first (WorkSpread.cs).
            var counter = Pace is null ? null : new WorkSpread.PaceCounter(actionSet);

            int actionCountPreCondition = actionSet.ActionCount;

            Element condition = (Element)Condition.Parse(actionSet);
            bool actionsAdded = actionSet.ActionCount > actionCountPreCondition;

            if (!actionsAdded)
            {
                // Create a normal while loop.
                actionSet.AddAction(Element.While(condition).AddComment(Comment));
                counter?.Pass(actionSet, Pace);

                // Translate the block.
                var loopHelper = new LoopFlowHelper(actionSet);
                actionSet.SetLoop(loopHelper).CompileStatement(Block);

                // Resolve continues.
                loopHelper.ContinueToHere();

                // Cap the block.
                actionSet.AddAction(Element.End());

                // Resolve breaks.
                loopHelper.BreakToHere();
            }
            else
            {
                // The while condition requires actions to get the value.
                actionSet.ActionList.Insert(actionCountPreCondition, new ALAction(Element.While(Element.True()).AddComment(Comment)));

                SkipStartMarker whileEndSkip = new SkipStartMarker(actionSet, condition);
                actionSet.AddAction(whileEndSkip);
                counter?.Pass(actionSet, Pace);

                // Translate the block.
                var loopHelper = new LoopFlowHelper(actionSet);
                actionSet.SetLoop(loopHelper).CompileStatement(Block);

                // Resolve continues.
                loopHelper.ContinueToHere();

                // Cap the block.
                actionSet.AddAction(Element.End());

                // Skip to the end when the condition is false.
                SkipEndMarker whileEnd = new SkipEndMarker();
                whileEndSkip.SetEndMarker(whileEnd);
                actionSet.AddAction(whileEnd);

                // Resolve breaks.
                loopHelper.BreakToHere();
            }
            counter?.Finish();
        }
    }

    class ForAction : LoopAction
    {
        readonly bool IsAutoFor;
        readonly IStatement Block;
        readonly IExpression Condition;
        readonly IVariable DefinedVariable;

        // For
        readonly IStatement Initializer;
        readonly IStatement Iterator;

        // Auto-for
        readonly VariableResolve VariableResolve;
        readonly IExpression InitialResolveValue;
        readonly IExpression Step;

        public ForAction(ParseInfo parseInfo, Scope scope, For forContext)
        {
            parseInfo.NotifyCreatesAction(forContext.Range);

            Scope varScope = scope.Child();

            IsAutoFor = forContext.Iterator is ExpressionStatement;

            // Get the initializer.
            if (!IsAutoFor)
            {
                // Normal for loop initializer.
                if (forContext.Initializer != null)
                {
                    // Declaration for initializer.
                    if (forContext.Initializer is VariableDeclaration declaration)
                        DefinedVariable = new ScopedVariable(false, varScope, new DefineContextHandler(parseInfo, declaration)).GetVar();
                    // Variable assignment for initializer
                    else if (forContext.Initializer is Assignment assignment)
                        Initializer = new SetVariableAction(parseInfo, varScope, assignment);
                    // Any other statement: a tuple taken apart, for ((i, j) = (0, 10); ...) (Destructuring.cs), or a
                    // call. It was dropped without a word before.
                    else
                        Initializer = parseInfo.GetStatement(varScope, forContext.Initializer);
                }
            }
            else
            {
                // Auto-for initializer.
                // Missing initializer.
                if (forContext.Initializer == null)
                {
                    // Error if there is no initializer.
                    if (forContext.InitializerSemicolon)
                        parseInfo.Script.Diagnostics.Error("Auto-for loops require an initializer.", forContext.InitializerSemicolon.Range);
                }
                // Declaration
                else if (forContext.Initializer is VariableDeclaration declaration)
                {
                    DefinedVariable = new ScopedVariable(false, varScope, new DefineContextHandler(parseInfo, declaration)).GetVar();
                }
                // Assignment
                else if (forContext.Initializer is Assignment assignment)
                {
                    // Get the variable being set.
                    VariableResolve = new VariableResolve(parseInfo, new VariableResolveOptions()
                    {
                        // The for cannot be indexed and should be on the rule-level.
                        CanBeIndexed = false,
                        FullVariable = true
                    }, parseInfo.GetExpression(varScope, assignment.VariableExpression), assignment.VariableExpression.Range);

                    InitialResolveValue = parseInfo.SetIsUsedAsValue(true).GetExpression(scope, assignment.Value);
                }
                // Variable
                else if (forContext.Initializer is ExpressionStatement exprStatement)
                {
                    // The variable is defined but no start value was given. In this case, just start at 0.
                    // Get the variable.
                    VariableResolve = new VariableResolve(parseInfo, new VariableResolveOptions()
                    {
                        // The for cannot be indexed and should be on the rule-level.
                        CanBeIndexed = false,
                        FullVariable = true
                    }, parseInfo.GetExpression(varScope, exprStatement.Expression), exprStatement.Range);
                }
                // Incorrect initializer.
                else
                {
                    parseInfo.Error("Expression in for loop must be a variable declaration, assignment, or variable identifier", forContext.Initializer.Range);
                }
            }

            // Get the condition.
            if (forContext.Condition != null)
            {
                Condition = parseInfo.SetIsUsedAsValue(true).GetExpression(varScope, forContext.Condition);
                SemanticsHelper.ExpectNonConstant(parseInfo, forContext.Condition.Range, Condition.Type());
            }

            // Get the iterator.
            if (forContext.Iterator != null)
            {
                // Get the auto-for
                if (IsAutoFor)
                {
                    Step = parseInfo.SetIsUsedAsValue(true).GetExpression(varScope, ((ExpressionStatement)forContext.Iterator).Expression);
                }
                // Get the for assignment.
                else
                {
                    Iterator = parseInfo.GetStatement(varScope, forContext.Iterator);
                }
            }

            // 4 per tick, 1 every 0.5 (WorkSpread.cs).
            Pace = WorkSpread.Pace.Get(parseInfo, scope, forContext.Pace);

            // Get the block.
            var flow = parseInfo.NullFlow ?? new NullFlow();
            var bodyFlow = flow.Branch();
            Block = parseInfo.SetLoopAllowed(true).SetNullFlow(bodyFlow).GetStatement(varScope, forContext.Block);
            flow.AfterBranch(bodyFlow);
            // Get the path info.
            Path = new PathInfo(Block, forContext.Range, false);
        }

        public override void Translate(ActionSet actionSet)
        {
            if (IsAutoFor)
                TranslateAutoFor(actionSet);
            else
                TranslateFor(actionSet);
        }

        void TranslateFor(ActionSet actionSet)
        {
            actionSet = actionSet.SetNextComment(Comment);

            if (DefinedVariable != null)
            {
                // Add the defined variable to the index assigner.
                var gettable = DefinedVariable.GetInstance(null, actionSet.ThisTypeLinker).GetAssigner(new(actionSet)).GetValue(actionSet);
                actionSet.IndexAssigner.Add(DefinedVariable, gettable);
            }
            else if (Initializer != null)
                actionSet.CompileStatement(Initializer);

            // A pace counts the passes in a variable of the loop's own, set to 0 first (WorkSpread.cs).
            var counter = Pace is null ? null : new WorkSpread.PaceCounter(actionSet);

            // Get the condition.
            Element condition;
            if (Condition != null) condition = (Element)Condition.Parse(actionSet); // User-define condition
            else condition = Element.True(); // No condition, just use true.
            actionSet.AddAction(Element.While(condition));
            counter?.Pass(actionSet, Pace);

            // Only use workshop continues if there is no iterator statement.
            var loopHelper = new LoopFlowHelper(actionSet, Iterator == null);
            actionSet.SetLoop(loopHelper).CompileStatement(Block);

            // Resolve continues.
            loopHelper.ContinueToHere();

            if (Iterator != null)
                actionSet.CompileStatement(Iterator);

            actionSet.AddAction(Element.End());

            // Resolve breaks.
            loopHelper.BreakToHere();
            counter?.Finish();
        }

        /// <summary>Whether a for loop's variable hasn't passed its stop, as the workshop's For checks it: below the stop
        /// for a step of 0 or more, above it for a negative step (one worked out as the game runs is checked then).</summary>
        static Element NotPassed(IWorkshopTree value, Element stop, Element step) => step switch
        {
            NumberElement { Value: >= 0 } => Element.Compare(value, Operator.LessThan, stop),
            NumberElement => Element.Compare(value, Operator.GreaterThan, stop),
            _ => Element.TernaryConditional(Element.Compare(step, Operator.LessThan, Element.Num(0)),
                Element.Compare(value, Operator.GreaterThan, stop), Element.Compare(value, Operator.LessThan, stop))
        };

        void TranslateAutoFor(ActionSet actionSet)
        {
            Element target;
            Element start;

            IGettable gettable;

            // Existing variable being used in for.
            if (VariableResolve != null)
            {
                VariableElements elements = VariableResolve.ParseElements(actionSet);
                gettable = elements.IndexReference;

                target = gettable.GetWorkshopVariablePosition()?.Target ?? elements.Target ?? Element.EventPlayer();
                start = (Element)InitialResolveValue?.Parse(actionSet) ?? Element.Num(0);
            }
            // New variable being use in for.
            else
            {
                // Get the gettable assigner for the for variable.
                var assignerResult = DefinedVariable.GetDefaultInstance(null).GetAssigner(new(actionSet)).GetResult(new GettableAssignerValueInfo(actionSet)
                {
                    SetInitialValue = SetInitialValue.DoNotSet
                });

                // Link the value to the variable.
                actionSet.IndexAssigner.Add(DefinedVariable, assignerResult.Gettable);

                // Set variable, target, and stop.
                gettable = actionSet.IndexAssigner.Get(DefinedVariable); // Extract the workshop variable.
                target = Element.EventPlayer(); // Set target to Event Player since declaring variables has no target.
                start = (Element)assignerResult.InitialValue ?? Element.Num(0); // Set start to InitialValue or 0 if null.
            }

            Element stop = (Element)Condition.Parse(actionSet);
            Element step = (Element)Step.Parse(actionSet);

            // We can only auto for if there are no indices.
            var workshopSpot = gettable.GetWorkshopVariablePosition();
            bool canAutoFor = workshopSpot.HasValue && workshopSpot.Value.Index.Length == 0;

            // A pace (WorkSpread.cs) counts the passes with the loop's variable when it goes 0, 1, 2..., as in
            // for (i = 0; n; 1); else in a variable of the loop's own, set to 0 first.
            IWorkshopTree passes = null;
            WorkSpread.PaceCounter counter = null;
            if (Pace != null)
            {
                if (canAutoFor && start is NumberElement { Value: 0 } && step is NumberElement { Value: 1 })
                    passes = gettable.GetVariable(target);
                else
                    counter = new WorkSpread.PaceCounter(actionSet);
            }

            if (canAutoFor)
            {
                var variable = workshopSpot.Value.WorkshopVariable;

                // Global
                if (variable.IsGlobal)
                    actionSet.AddAction(Element.ForGlobalVariable(variable, start, stop, step)
                        .AddComment(Comment));
                // Player
                else
                    actionSet.AddAction(Element.ForPlayerVariable(target, variable, start, stop, step)
                        .AddComment(Comment));
            }
            else
            {
                // Init: the start value (it was 0 whatever the start, so for (box.count = 5; 8; 1) ran 8 times, not 3).
                gettable.Set(actionSet, start, target);
                // Loop until the stop is passed, as the workshop's For does.
                actionSet.AddAction(Element.While(NotPassed(gettable.GetVariable(target), stop, step)));
            }

            if (passes != null)
                Pace.WaitBefore(actionSet, passes);
            else
                counter?.Pass(actionSet, Pace);

            // Translate the block.
            var loopHelper = new LoopFlowHelper(actionSet, canAutoFor);
            actionSet.SetLoop(loopHelper).CompileStatement(Block);

            // Resolve continues.
            loopHelper.ContinueToHere();

            // The step (it was 1 whatever the step).
            if (!canAutoFor)
                gettable.Modify(actionSet, Operation.Add, step, target, new Element[0]);

            // Cap the for.
            actionSet.AddAction(Element.End());

            // Resolve breaks.
            loopHelper.BreakToHere();
            counter?.Finish();
        }
    }

    class ForeachAction : LoopAction
    {
        readonly IVariable foreachVar;
        readonly IExpression array;
        readonly IStatement block;
        readonly bool isExtended;
        /// <summary>Each value taken apart, in place of a variable: foreach ((Number id, Vector at) in pairs) (Destructuring.cs).</summary>
        readonly Destructure.ForeachPattern pattern;

        public ForeachAction(ParseInfo parseInfo, Scope scope, Foreach foreachContext)
        {
            parseInfo.NotifyCreatesAction(foreachContext.Range);
            Scope varScope = scope.Child();

            if (foreachContext.Pattern is null)
                foreachVar = new ForeachVariable(varScope, new ForeachContextHandler(parseInfo, foreachContext)).GetVar();

            // Get the array that will be iterated on.
            array = parseInfo.SetIsUsedAsValue(true).GetExpression(scope, foreachContext.Expression);

            // The names the values are taken apart into, their types the array's values' when not written.
            if (foreachContext.Pattern is not null)
                pattern = new Destructure.ForeachPattern(parseInfo, varScope, foreachContext, array);

            // Strict when struct
            else if (array.Type().Attributes.IsStruct)
            {
                // Get the declared variable's type.
                var variableType = foreachVar.GetDefaultInstance(null).CodeType.GetCodeType(parseInfo.TranslateInfo);

                // Make sure the struct is an array.
                if (array.Type() is not ArrayType arrayType)
                    parseInfo.Script.Diagnostics.Error("Struct must be an array", foreachContext.Expression.Range);

                // Make sure the type matches the array's type.
                else if (!variableType.Is(arrayType.ArrayOfType))
                    parseInfo.Script.Diagnostics.Error("Variable type must match the array's type", foreachContext.Identifier.Range);
            }

            // A Position for each of a Direction[]'s values (Kinds.cs).
            else if (foreachVar is not null && array.Type() is ArrayType valuesType)
                Kinds.CheckVariable(parseInfo, foreachVar.Name, foreachVar.GetDefaultInstance(null).CodeType.GetCodeType(parseInfo.TranslateInfo),
                    valuesType.ArrayOfType, foreachContext.Expression.Range);

            // 4 per tick, 1 every 0.5 (WorkSpread.cs).
            Pace = WorkSpread.Pace.Get(parseInfo, scope, foreachContext.Pace);

            // Get the foreach block.
            var flow = parseInfo.NullFlow ?? new NullFlow();
            var bodyFlow = flow.Branch();
            block = parseInfo.SetLoopAllowed(true).SetNullFlow(bodyFlow).GetStatement(varScope, foreachContext.Statement);
            flow.AfterBranch(bodyFlow);
            // Get the path info.
            Path = new PathInfo(block, foreachContext.Range, false);

            isExtended = foreachContext.Extended;
        }

        public override void Translate(ActionSet actionSet)
        {
            actionSet = actionSet.SetNextComment(Comment);

            ForeachBuilder foreachBuilder = new ForeachBuilder(pattern?.IndexName ?? foreachVar.Name, actionSet, array.Parse(actionSet), actionSet.IsRecursive, isExtended);

            // Add the foreach value to the assigner, or each part of it to its name.
            if (pattern is not null)
                pattern.AddValues(actionSet, foreachBuilder.IndexValue);
            else
                actionSet.IndexAssigner.Add(foreachVar, foreachBuilder.IndexValue);

            // A pace (WorkSpread.cs) counts the passes with the foreach's own index.
            Pace?.WaitBefore(actionSet, foreachBuilder.Index);

            // Translate the block.
            var loopHelper = new LoopFlowHelper(actionSet, false);
            actionSet.SetLoop(loopHelper).CompileStatement(block);

            // Resolve continues.
            loopHelper.ContinueToHere();

            // Finish the foreach.
            foreachBuilder.Finish();

            // Resolve breaks.
            loopHelper.BreakToHere();
        }

        class ForeachContextHandler : IVarContextHandler
        {
            public ParseInfo ParseInfo { get; }
            private readonly Foreach _foreachContext;

            public ForeachContextHandler(ParseInfo parseInfo, Foreach foreachContext)
            {
                ParseInfo = parseInfo;
                _foreachContext = foreachContext;
            }

            public void GetComponents(VariableComponentCollection componentCollection, VariableSetKind variableSetKind) { }
            public IParseType GetCodeType() => _foreachContext.Type;
            public Location GetDefineLocation() => _foreachContext.Identifier ? new Location(ParseInfo.Script.Uri, GetNameRange()) : null;
            public string GetName() => _foreachContext.Identifier?.Text;

            public DocRange GetNameRange() => _foreachContext.Identifier?.Range;
            public DocRange GetTypeRange() => _foreachContext.Type?.Range;
        }
    }
}