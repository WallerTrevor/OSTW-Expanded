using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;

namespace Deltin.Deltinteger.Parse
{
    public class IfAction : IStatement
    {
        public IExpression Expression { get; }
        public IStatement Block { get; }
        public ElseIfAction[] ElseIfs { get; }
        public IStatement ElseBlock { get; }
        private PathInfo[] Paths { get; }
        /// <summary>The file it is in and its syntax, for the parts dead code finds never run (DeadCode.cs).</summary>
        public System.Uri Uri { get; }
        readonly If _context;
        private string Comment;
        private string ElseComment;
        private string EndComment;

        public IfAction(ParseInfo parseInfo, Scope scope, If ifContext)
        {
            parseInfo.NotifyCreatesAction(ifContext.Range);
            Uri = parseInfo.Script.Uri;
            _context = ifContext;

            // Get the if condition.
            Expression = parseInfo.SetIsUsedAsValue(true).GetExpression(scope, ifContext.Expression);

            SemanticsHelper.ExpectNonConstant(parseInfo, ifContext.Expression.Range, Expression.Type());

            // Contains the path info of all blocks in the if/else-if/else list.
            var paths = new List<PathInfo>();

            // Each branch knows what the conditions before it check (NullSafety.cs).
            var flow = parseInfo.NullFlow ?? new NullFlow();
            var (whenTrue, whenFalse) = NullSafety.Checks(Expression);
            var branches = new List<NullFlow>();
            var otherwise = new List<string>(whenFalse);

            // Get the if's block.
            var thenFlow = flow.Branch(whenTrue);
            branches.Add(thenFlow);
            Block = parseInfo.SetNullFlow(thenFlow).GetStatement(scope, ifContext.Statement);

            // Add the if block path info.
            paths.Add(new PathInfo(Block, ifContext.Range, false));

            // Get the else-ifs.
            ElseIfs = new ElseIfAction[ifContext.ElseIfs.Count];
            for (int i = 0; i < ElseIfs.Length; i++)
            {
                var elseIfFlow = flow.Branch(otherwise);
                ElseIfs[i] = new ElseIfAction(parseInfo.SetNullFlow(elseIfFlow), scope, ifContext.ElseIfs[i], branches);
                otherwise.AddRange(NullSafety.Checks(ElseIfs[i].Expression).WhenFalse);
                paths.Add(new PathInfo(Block, ifContext.Range, false));
            }

            // If there is an else statement, get the else block.
            if (ifContext.Else != null)
            {
                var elseFlow = flow.Branch(otherwise);
                branches.Add(elseFlow);
                ElseBlock = parseInfo.SetNullFlow(elseFlow).GetStatement(scope, ifContext.Else.Statement);
                ElseComment = ifContext.Else.Comment?.GetContents();

                // Add the else path info.
                paths.Add(new PathInfo(ElseBlock, ifContext.Range, true));
            }
            Paths = paths.ToArray();

            // After the if: what a branch assigned isn't known. When only the if's block runs and always leaves
            // ("if (target == null) return;"), what its condition says when false holds after it.
            foreach (var branch in branches)
                flow.AfterBranch(branch);
            if (ElseIfs.Length == 0 && ElseBlock is null && NullSafety.AlwaysLeaves(Block))
                flow.Add(whenFalse);

            if (Block is BlockAction block)
            {
                EndComment = block.EndComment;
            }
        }

        public PathInfo[] GetPaths() => Paths;

        /// <summary>Where a part is in the code: 0 is the if's (its test and block), then each else if's, then the else's.</summary>
        public DocRange PartRange(int part) =>
            part == 0 ? (_context.Range is null || _context.Statement?.Range is null ? null : new DocRange(_context.Range.Start, _context.Statement.Range.End))
            : part <= _context.ElseIfs.Count ? _context.ElseIfs[part - 1].Range
            : _context.Else?.Range;

        public void OutputComment(FileDiagnostics diagnostics, DocRange range, string comment)
        {
            Comment = comment;
        }

        public void TranslateSkip(ActionSet actionSet)
        {
            // Create the skip for the start of the if statement.
            SkipStartMarker ifStart = new SkipStartMarker(actionSet, Expression.Parse(actionSet));
            actionSet.AddAction(ifStart);

            // Translate the if block.
            actionSet.CompileStatement(Block);

            // 'block caps' are skips that are added to the end of the if block and each else-if block.
            // The skips skip to the end of the entire if/else-if/else.
            List<SkipStartMarker> blockCaps = new List<SkipStartMarker>();

            // Add the if cap if there is an else block or there is an else-if block. 
            if (ElseBlock != null || ElseIfs.Length > 0)
            {
                SkipStartMarker ifCap = new SkipStartMarker(actionSet);
                actionSet.AddAction(ifCap);
                blockCaps.Add(ifCap);
            }

            // Marks the end of the if statement. If the if-condition is false, `ifStart` will skip to here.
            SkipEndMarker ifEnd = new SkipEndMarker();
            actionSet.AddAction(ifEnd);

            // Set the if-skip's count.
            ifStart.SetEndMarker(ifEnd);

            // Get the else-ifs.
            for (int i = 0; i < ElseIfs.Length; i++)
            {
                // This will equal true if this is at the last else-if and there is no else.
                bool isLast = i == ElseIfs.Length - 1 && ElseBlock == null;

                // Create the skip for the start of the else-if.
                SkipStartMarker elseIfStart = new SkipStartMarker(actionSet, ElseIfs[i].Expression.Parse(actionSet));
                actionSet.AddAction(elseIfStart);

                // Translate the else-if block.
                actionSet.CompileStatement(ElseIfs[i].Block);

                // If this is not the last block in the entire if/else-if/else list, add the 'block cap'.
                if (!isLast)
                {
                    SkipStartMarker elseIfCap = new SkipStartMarker(actionSet);
                    actionSet.AddAction(elseIfCap);
                    blockCaps.Add(elseIfCap);
                }

                // Marks the end of the else-if statement. If the condition is false, `elseIfStart` will skip to here.
                SkipEndMarker elseIfEnd = new SkipEndMarker();
                actionSet.AddAction(elseIfEnd);
                elseIfStart.SetEndMarker(elseIfEnd);
            }

            // If there is an else block, translate it.
            if (ElseBlock != null) actionSet.CompileStatement(ElseBlock);

            // contextCap marks the end of the entire if/else-if/list.
            SkipEndMarker contextCap = new SkipEndMarker();
            actionSet.AddAction(contextCap);

            // Set all the block caps so they skip to the end of the list.
            foreach (var blockCap in blockCaps)
                blockCap.SetEndMarker(contextCap);
        }

        public void Translate(ActionSet actionSet)
        {
            // A build for some maps works out its tests of the current map (MapBuilds.cs).
            var maps = actionSet.DeltinScript.MapBuild;
            if (!maps.ForAllMaps)
            {
                TranslateFor(actionSet, maps);
                return;
            }

            // Add the if action. Dead code may find parts that never run (DeadCode.cs).
            Element newIf = Element.If(Expression.Parse(actionSet));
            newIf.Comment = Comment;
            actionSet.AddAction(newIf);
            actionSet.DeltinScript.DeadCode.Translated(newIf, this);

            // Translate the if block.
            actionSet.CompileStatement(Block);

            // Add the else-ifs.
            for (int i = 0; i < ElseIfs.Length; i++)
            {
                // Add the else-if action.
                actionSet.AddAction(Element.ElseIf(ElseIfs[i].Expression.Parse(actionSet)).AddComment(ElseIfs[i].Comment));

                // Translate the else-if block.
                actionSet.CompileStatement(ElseIfs[i].Block);
            }

            // If there is an else block, translate it.
            if (ElseBlock != null)
            {
                actionSet.AddAction(Element.Else().AddComment(ElseComment));
                actionSet.CompileStatement(ElseBlock);
            }

            // Add the end of the if.
            var end = Element.End();
            end.Comment = EndComment;
            actionSet.AddAction(end);
        }

        /// <summary>The if statement in a build for some maps (MapBuilds.cs). A part whose condition the build works out
        /// to false is left out; one worked out to true is the last part, run without a test (an Else after the parts
        /// before it). Without any part left that needs a test, no If is added at all.</summary>
        void TranslateFor(ActionSet actionSet, MapBuild maps)
        {
            bool opened = false;

            // Adds a part; true when it always runs, so the parts after it never do.
            bool AddPart(IWorkshopTree written, IStatement block, string comment)
            {
                bool? holds = maps.Holds(written, out var condition);
                switch (holds)
                {
                    case false:
                        return false;

                    case true:
                        if (opened)
                            actionSet.AddAction(Element.Else().AddComment(comment));
                        actionSet.CompileStatement(block);
                        return true;

                    default:
                        var test = opened ? Element.ElseIf(condition) : Element.If(condition);
                        test.Comment = comment;
                        actionSet.AddAction(test);
                        opened = true;
                        actionSet.CompileStatement(block);
                        return false;
                }
            }

            bool ended = AddPart(Expression.Parse(actionSet), Block, Comment);
            for (int i = 0; !ended && i < ElseIfs.Length; i++)
                ended = AddPart(ElseIfs[i].Expression.Parse(actionSet), ElseIfs[i].Block, ElseIfs[i].Comment);

            if (!ended && ElseBlock != null)
            {
                if (opened)
                    actionSet.AddAction(Element.Else().AddComment(ElseComment));
                actionSet.CompileStatement(ElseBlock);
            }

            if (opened)
            {
                var end = Element.End();
                end.Comment = EndComment;
                actionSet.AddAction(end);
            }
        }
    }

    public class ElseIfAction
    {
        public IExpression Expression { get; }
        public IStatement Block { get; }
        public string Comment { get; }

        public ElseIfAction(ParseInfo parseInfo, Scope scope, ElseIf elseIfContext, List<NullFlow> branches = null)
        {
            // Get the else-if's expression.
            Expression = parseInfo.SetIsUsedAsValue(true).GetExpression(scope, elseIfContext.Expression);

            SemanticsHelper.ExpectNonConstant(parseInfo, elseIfContext.Expression.Range, Expression.Type());

            // Get the else-if's block, knowing what its condition checks.
            var blockFlow = (parseInfo.NullFlow ?? new NullFlow()).Branch(NullSafety.Checks(Expression).WhenTrue);
            branches?.Add(blockFlow);
            Block = parseInfo.SetNullFlow(blockFlow).GetStatement(scope, elseIfContext.Statement);

            Comment = elseIfContext.Comment?.GetContents();
        }
    }
}
