using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Parse.Types;

namespace Deltin.Deltinteger.Parse
{
    public class SwitchAction : IStatement
    {
        private readonly IExpression Expression;
        private readonly SwitchSection[] paths;
        private readonly PathInfo[] pathInfo;
        private SwitchBuilder switchBuilder;

        /// <summary>The project enum without values it is over: its cases name members as values.</summary>
        private readonly EnumType _enum;
        /// <summary>The project enum with values it is over: its cases are member patterns (SwitchPatterns.cs).</summary>
        private readonly EnumType _valuesEnum;
        /// <summary>The variable it is over, when it is over an enum with values: case names read it.</summary>
        private readonly VariableResolve _variable;
        /// <summary>Setting a case's name sets the variable.</summary>
        private readonly bool _mutable;
        /// <summary>A case is a member pattern or has 'when': cases are found by their tests, not by the value.</summary>
        private readonly bool _tests;

        public SwitchAction(ParseInfo parseInfo, Scope scope, Switch switchContext)
        {
            parseInfo.NotifyCreatesAction(switchContext.Range);
            // Get the expression.
            Expression = parseInfo.GetExpression(scope, switchContext.Expression);

            var valueType = Expression.Type();
            _enum = SwitchCoverage.EnumOf(valueType);
            _valuesEnum = SwitchPatterns.ValuesEnumOf(valueType);
            if (_valuesEnum != null)
            {
                _variable = PatternMatching.GetPatternOperand(parseInfo, Expression).LinkedVariable;
                _mutable = _variable != null && _variable.SetVariable.Calling.Attributes.CanBeSet;
            }

            var elements = ResolveElements(parseInfo.SetBreaksAllowed(true), scope, switchContext);
            paths = GetSections(elements);
            _tests = elements.Any(element => element.Type == SwitchElementType.Case && (element.Member != null || element.Guard != null));

            // A switch over one of the project's enums handles every member, unless it has a default (SwitchExpressions.cs).
            // A case with 'when', or with a value to equal, handles only some of its member's values.
            if (!elements.Any(element => element.Type == SwitchElementType.Default))
            {
                var coverage = new SwitchCoverage.Tracker(SwitchCoverage.CoveredEnumOf(valueType));
                foreach (var element in elements.Where(element => element.Type == SwitchElementType.Case))
                    coverage.Add(element.MemberIndex, element.Guard == null && element.Member?.NamesOnly != false);
                if (coverage.Problem(arm: false) is string problem)
                    parseInfo.Error(problem, switchContext.Expression?.Range ?? switchContext.Range);
            }

            // A case that gives names, reached by running on from the case before it: the names would be read from that one's member.
            for (int i = 1; i < paths.Length; i++)
                if (paths[i].Cases.FirstOrDefault(element => element.Member?.HasNames == true) is SwitchElement named && !EndsAway(paths[i - 1].Block))
                    parseInfo.Script.Diagnostics.Warning("The case before this one runs on into it, with no break: its names would be read from the other case's member. End that case with break", named.ErrorRange);

            pathInfo = new PathInfo[paths.Length];

            for (int i = 0; i < pathInfo.Length; i++)
                pathInfo[i] = new PathInfo(paths[i].Block, paths[i].ErrorRange, paths[i].IsDefault);
        }

        /// <summary>The statements end with break, return or continue: they don't run on into the next case.</summary>
        static bool EndsAway(BlockAction block) =>
            block.Statements.LastOrDefault() is BreakAction or ReturnAction or ContinueAction;

        private SwitchElement[] ResolveElements(ParseInfo parseInfo, Scope scope, Switch switchContext)
        {
            List<SwitchElement> elements = new List<SwitchElement>();
            // Each case's statements are a branch (NullSafety.cs).
            var flow = parseInfo.NullFlow ?? new NullFlow();
            NullFlow branch = null;
            bool inSection = false;
            bool caseError = false;
            bool gotDefault = false;

            // The statements after a case that gives names are in the case's scope, with the names (SwitchPatterns.cs).
            Scope statementScope = scope;
            // The cases and defaults just before the statements, and whether one of them gives names.
            bool afterLabel = false;
            int labels = 0;
            bool labelNames = false;
            // A case's 'when' is worked out at the start of the switch, with every case's test: it can't run actions.
            var guardParseInfo = parseInfo.SetRestrictedCallHandler(new NoActions(parseInfo, parseInfo.RestrictedCallHandler,
                "A case's 'when' can't run actions: every case's test is worked out at the start of the switch"));

            // Resolve paths.
            foreach (var statement in switchContext.Statements)
            {
                var switchCase = statement as SwitchCase;

                // Syntax error if there is a statement before a case.
                if (switchCase == null && !inSection && !caseError)
                {
                    parseInfo.Script.Diagnostics.Error("Expected case or default.", statement.Range);
                    caseError = true;
                }

                // Don't throw the syntax error multiple times in one switch.
                if (switchCase != null) inSection = true;

                if (switchCase != null || branch == null)
                {
                    if (branch != null) flow.AfterBranch(branch);
                    branch = flow.Branch();
                }

                if (switchCase != null)
                {
                    if (!afterLabel)
                    {
                        labels = 0;
                        labelNames = false;
                        statementScope = scope;
                    }
                    labels++;
                    afterLabel = true;
                }
                else
                    afterLabel = false;

                // Default case.
                if (switchCase != null && switchCase.IsDefault)
                {
                    if (gotDefault) parseInfo.Script.Diagnostics.Error("Switch cannot have multiple defaults.", switchCase.Range);
                    gotDefault = true;
                    if (labelNames)
                        parseInfo.Error("This default shares its statements with a case that gives names, which would have no values when the default is chosen: give it statements of its own", switchCase.Token.Range);
                }

                // Get the statement
                if (switchCase == null) elements.Add(new SwitchElement(parseInfo.SetNullFlow(branch).GetStatement(statementScope, statement)));
                // Get the case
                else if (!switchCase.IsDefault)
                {
                    var element = ResolveCase(parseInfo, guardParseInfo, scope, switchCase, out var caseScope);
                    if (element.Member?.HasNames == true)
                    {
                        if (labels > 1)
                            parseInfo.Error("A case that gives names needs statements of its own: the case or default before it shares them, and the names would have no values when that one is chosen", switchCase.Token.Range);
                        labelNames = true;
                        statementScope = caseScope;
                    }
                    else if (labelNames)
                        parseInfo.Error("This case shares its statements with a case that gives names, which would have no values when this one is chosen: give it statements of its own", switchCase.Token.Range);
                    elements.Add(element);
                }
                // Get default
                else elements.Add(new SwitchElement(switchCase.Token.Range));
            }
            if (branch != null) flow.AfterBranch(branch);

            return elements.ToArray();
        }

        /// <summary>A case: a member pattern when the switch is over an enum with values, else a value; and its 'when'.</summary>
        private SwitchElement ResolveCase(ParseInfo parseInfo, ParseInfo guardParseInfo, Scope scope, SwitchCase switchCase, out Scope caseScope)
        {
            caseScope = scope;
            MemberPattern member = null;
            IExpression value = null;
            int memberIndex = -1;
            if (_valuesEnum != null)
            {
                // A case's names are its own: for its 'when' and its statements.
                caseScope = scope.Child();
                member = SwitchPatterns.Member(parseInfo, caseScope, switchCase.Value, _valuesEnum, _mutable, true, out bool named);
                if (member != null)
                    memberIndex = member.MemberIndex;
                else if (!named)
                    value = parseInfo.GetExpression(caseScope, switchCase.Value);
            }
            else
            {
                value = parseInfo.GetExpression(scope, switchCase.Value);
                memberIndex = _enum == null ? -1 : SwitchCoverage.MemberIndex(value, _enum);
            }
            // A case's value is found with the workshop's ==, which a struct's values (a Shape with values, a Point) don't have.
            if (value != null && (Expression.Type().Attributes.IsStruct || value.Type().Attributes.IsStruct))
                parseInfo.Error($"A {Expression.Type().GetNameOrAny()} can't be compared with a {value.Type().GetNameOrAny()}", switchCase.Value.Range);
            var guard = switchCase.Guard == null ? null : guardParseInfo.GetExpression(caseScope, switchCase.Guard);
            return new SwitchElement(switchCase.Token.Range, value, member, guard, memberIndex);
        }

        private SwitchSection[] GetSections(SwitchElement[] elements)
        {
            List<SwitchSection> sections = new List<SwitchSection>();

            List<IStatement> currentStatements = new List<IStatement>();
            List<SwitchElement> currentCases = new List<SwitchElement>();
            bool currentIsDefault = false;
            bool addingStatements = false;
            DocRange errorRange = null;

            for (int i = 0; i < elements.Length; i++)
            {
                SwitchElement element = elements[i];
                bool switchCondition = element.Type == SwitchElementType.Case || element.Type == SwitchElementType.Default;
                bool isLast = i == elements.Length - 1;

                if (switchCondition && addingStatements)
                {
                    // Add the switch section.
                    sections.Add(new SwitchSection(errorRange, currentIsDefault, currentCases.ToArray(), currentStatements.ToArray()));

                    // Reset case info.
                    currentStatements = new List<IStatement>();
                    currentCases = new List<SwitchElement>();
                    currentIsDefault = false;
                    addingStatements = false;
                    errorRange = null;
                }

                if (errorRange == null) errorRange = element.ErrorRange;

                switch (element.Type)
                {
                    // Set is default.
                    case SwitchElementType.Default:
                        currentIsDefault = true;
                        break;

                    // Add case.
                    case SwitchElementType.Case:
                        currentCases.Add(element);
                        break;

                    // Add statement.
                    case SwitchElementType.Statement:
                        currentStatements.Add(element.Statement);
                        addingStatements = true;
                        break;
                }

                if (isLast && addingStatements)
                {
                    // Add the switch section.
                    sections.Add(new SwitchSection(errorRange, currentIsDefault, currentCases.ToArray(), currentStatements.ToArray()));
                }
            }

            return sections.ToArray();
        }

        public void Translate(ActionSet actionSet)
        {
            IWorkshopTree expression = Expression.Parse(actionSet);

            if (!_tests)
            {
                switchBuilder = new SwitchBuilder(actionSet, false);

                foreach (SwitchSection section in paths)
                {
                    foreach (SwitchElement switchCase in section.Cases)
                        switchBuilder.NextCase((Element)switchCase.Condition.Parse(actionSet));

                    if (section.IsDefault) switchBuilder.AddDefault();
                    actionSet.SetBreakHandler(switchBuilder).CompileStatement(section.Block);
                }

                switchBuilder.Finish((Element)expression);
                return;
            }

            // Patterns or 'when': the case is found by its tests (SwitchPatterns.cs). A value that isn't a variable is kept in
            // one first when names read it later, or when it is random, so every test and name sees the same value.
            IGettable kept = null;
            if (_variable == null && (paths.Any(section => section.Cases.Any(element => element.Member?.HasNames == true)) || SwitchPatterns.IsRandom(expression)))
            {
                kept = Expression.Type().GetGettableAssigner(new AssigningAttributes("switchValue", actionSet.IsGlobal, false))
                    .GetValue(new GettableAssignerValueInfo(actionSet) { SetInitialValue = SetInitialValue.DoNotSet });
                kept.Set(actionSet, expression);
                expression = kept.GetVariable();
            }
            var operand = new SwitchOperand(expression, _variable, kept);

            switchBuilder = new SwitchBuilder(actionSet, false);
            foreach (SwitchSection section in paths)
            {
                // A case that gives names has them to itself: its test gives them their values, which its statements read.
                var sectionSet = section.Cases.Any(element => element.Member?.HasNames == true) ? actionSet.ContainVariableAssigner() : actionSet;
                foreach (SwitchElement switchCase in section.Cases)
                    switchBuilder.NextCase(Test(sectionSet, expression, operand, switchCase));

                if (section.IsDefault) switchBuilder.AddDefault();
                sectionSet.SetBreakHandler(switchBuilder).CompileStatement(section.Block);
            }
            switchBuilder.Finish(Element.True());
        }

        /// <summary>A case's test: its member pattern, or its value compared; And its 'when'.</summary>
        static IWorkshopTree Test(ActionSet actionSet, IWorkshopTree value, SwitchOperand operand, SwitchElement switchCase)
        {
            IWorkshopTree test = switchCase.Member != null ? switchCase.Member.Compile(actionSet, value, operand)
                : switchCase.Condition != null ? Element.Compare(value, Operator.Equal, switchCase.Condition.Parse(actionSet))
                // A member the enum doesn't have (an error).
                : Element.False();
            return switchCase.Guard == null ? test : Element.And(test, switchCase.Guard.Parse(actionSet));
        }

        public PathInfo[] GetPaths() => pathInfo;
    }

    class SwitchSection
    {
        public DocRange ErrorRange { get; }
        public bool IsDefault { get; }
        public SwitchElement[] Cases { get; }
        public BlockAction Block { get; }

        public SwitchSection(DocRange errorRange, bool isDefault, SwitchElement[] cases, IStatement[] statements)
        {
            ErrorRange = errorRange;
            IsDefault = isDefault;
            Cases = cases;
            Block = new BlockAction(statements);
        }
    }

    class SwitchElement
    {
        public SwitchElementType Type { get; }
        public IStatement Statement { get; }
        /// <summary>A case's value, or null for a member pattern.</summary>
        public IExpression Condition { get; }
        /// <summary>A case's member pattern, in a switch over an enum with values (SwitchPatterns.cs).</summary>
        public MemberPattern Member { get; }
        /// <summary>A case's 'when', or null.</summary>
        public IExpression Guard { get; }
        /// <summary>The project enum member a case is about, by place; -1 for none.</summary>
        public int MemberIndex { get; } = -1;
        public DocRange ErrorRange { get; }

        public SwitchElement(DocRange range)
        {
            Type = SwitchElementType.Default;
            ErrorRange = range;
        }
        public SwitchElement(IStatement statement)
        {
            Type = SwitchElementType.Statement;
            Statement = statement;
        }
        public SwitchElement(DocRange range, IExpression condition, MemberPattern member, IExpression guard, int memberIndex)
        {
            Type = SwitchElementType.Case;
            Condition = condition;
            Member = member;
            Guard = guard;
            MemberIndex = memberIndex;
            ErrorRange = range;
        }
    }

    enum SwitchElementType
    {
        Statement,
        Case,
        Default
    }
}
