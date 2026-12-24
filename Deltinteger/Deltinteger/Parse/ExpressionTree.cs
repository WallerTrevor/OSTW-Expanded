using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;

namespace Deltin.Deltinteger.Parse
{
    public class ExpressionTree : IExpression, IStatement
    {
        public IExpression[] Tree { get; }
        public IExpression Result { get; }
        public bool Completed { get; } = true;
        public ITreeContextPart[] ExprContextTree { get; }

        private Token _trailingSeperator = null;
        private readonly ParseInfo _parseInfo;

        public ExpressionTree(ParseInfo parseInfo, Scope scope, BinaryOperatorExpression exprContext, bool usedAsValue)
        {
            _parseInfo = parseInfo;
            ExprContextTree = Flatten(parseInfo.Script, exprContext);

            // Setup
            var usageResolvers = new UsageResolver[ExprContextTree.Length];
            for (int i = 0; i < ExprContextTree.Length; i++)
            {
                usageResolvers[i] = new UsageResolver();

                ParseInfo partInfo = parseInfo.SetUsageResolver(usageResolvers[i], i == 0 ? null : usageResolvers[i - 1]);
                // If this is not the first expression, clear tail data and set the source expression.
                if (i != 0) partInfo = partInfo.ClearTail().SetSourceExpression(new(this, ExprContextTree[i - 1]));
                // If this is not the last expression, clear head data.
                if (i != ExprContextTree.Length - 1) partInfo = partInfo.ClearHead().SetIsUsedAsValue(true);

                ExprContextTree[i].Setup(new TreeContextParseInfo()
                {
                    ParseInfo = partInfo,
                    Getter = scope,
                    Scope = i == 0 ? scope : ExprContextTree[i - 1].GetScope() ?? new Scope(),
                    Parent = i == 0 ? null : ExprContextTree[i - 1],
                    UsedAsExpression = usedAsValue || i < ExprContextTree.Length - 1,
                    IsLast = i == ExprContextTree.Length - 1
                });
            }

            for (int i = 0; i < usageResolvers.Length; i++)
                usageResolvers[i].ResolveUnknownIfNotResolved();

            // Get expressions
            Tree = new IExpression[ExprContextTree.Length];
            IExpression current = ExprContextTree[0].GetExpression();
            Tree[0] = current;
            if (current != null)
                for (int i = 1; i < ExprContextTree.Length; i++)
                {
                    current = ExprContextTree[i].GetExpression();

                    Tree[i] = current;

                    if (current == null)
                    {
                        Completed = false;
                        break;
                    }
                }
            else Completed = false;

            if (Completed)
            {
                Result = Tree[Tree.Length - 1];

                // Reading through a value that may be null (NullSafety.cs).
                for (int i = 0; i < Tree.Length - 1; i++)
                    NullSafety.CheckReadThrough(parseInfo, Tree, i, ExprContextTree[i].GetRange());
            }

            // Get the completion items for each expression in the path.
            GetCompletion(parseInfo, scope);
        }

        private ITreeContextPart[] Flatten(ScriptFile script, BinaryOperatorExpression exprContext)
        {
            var exprList = new List<ITreeContextPart>();
            Flatten(script, exprContext, exprList);
            return exprList.ToArray();

            // Recursive flatten function.
            void Flatten(ScriptFile script, BinaryOperatorExpression exprContext, List<ITreeContextPart> exprList)
            {
                // If the expression is a Tree, recursively flatten.
                if (exprContext.Left is BinaryOperatorExpression op && op.IsDotExpression())
                    Flatten(script, op, exprList);
                // Otherwise, add the expression to the list.
                else
                {
                    // Get the function.
                    if (exprContext.Left is FunctionExpression method)
                        exprList.Add(new FunctionPart(method));
                    // Get the variable.
                    else if (exprContext.Left is Identifier variable)
                        exprList.Add(new VariableOrTypePart(variable));
                    // Get the expression.
                    else exprList.Add(new ExpressionPart(exprContext.Left));
                }

                // Get the expression to the right of the dot.

                // If the expression is a Tree, recursively flatten.
                if (exprContext.Right is BinaryOperatorExpression rop && rop.IsDotExpression())
                    Flatten(script, rop, exprList);
                // Otherwise, add the expression to the list.
                else
                {
                    // Get the method.
                    if (exprContext.Right is FunctionExpression rightMethod)
                        exprList.Add(new FunctionPart(rightMethod));
                    // Get the variable.
                    else if (exprContext.Right is Identifier rightVariable && rightVariable.Token)
                        exprList.Add(new VariableOrTypePart(rightVariable));
                    // Missing function or variable, set the _trailingSeperator.
                    else
                        _trailingSeperator = exprContext.Operator.Token;
                }
            }
        }

        private void GetCompletion(ParseInfo parseInfo, Scope scope)
        {
            for (int i = 0; i < Tree.Length; i++)
                if (Tree[i] != null)
                {
                    // Get the treescope. Don't get the completion items if it is null.
                    var treeScope = ExprContextTree[i].GetScope();
                    if (treeScope != null)
                    {
                        DocRange range;
                        if (i < Tree.Length - 1)
                        {
                            range = ExprContextTree[i + 1].GetRange();
                        }
                        // Expression path has a trailing '.'
                        else if (_trailingSeperator != null && !parseInfo.Script.IsTokenLast(_trailingSeperator))
                        {
                            range = new DocRange(
                                _trailingSeperator.Range.End,
                                parseInfo.Script.NextToken(_trailingSeperator).Range.Start
                            );
                        }
                        else continue;

                        // The value's members, and the extension methods that can be called on it (ExtensionMethods.cs).
                        var completion = new CompletionRange(parseInfo.TranslateInfo, treeScope, parseInfo.ThisType, range, CompletionRangeKind.ClearRest);
                        parseInfo.Script.AddCompletionRange(ExtensionMethods.WithCompletion(parseInfo, scope, Tree[i], treeScope, completion));
                    }
                }
        }

        public Scope ReturningScope()
        {
            if (Completed)
                return Result.ReturningScope();
            else
                return null;
        }

        public CodeType Type() => Result?.Type() ?? _parseInfo.TranslateInfo.Types.Unknown();

        public IWorkshopTree Parse(ActionSet actionSet)
        {
            return ParseTree(actionSet, true).Result;
        }

        public void Translate(ActionSet actionSet)
        {
            ParseTree(actionSet, false);
        }

        /// <summary>Sets the related output comment. This assumes that the result is both an IExpression and an IStatement.</summary>
        public void OutputComment(FileDiagnostics diagnostics, DocRange range, string comment) => (Result as IStatement)?.OutputComment(diagnostics, range, comment);

        public ExpressionTreeParseResult ParseTree(ActionSet actionSet, bool expectingValue) => ParseTree(actionSet, expectingValue, Tree.Length, out _);

        /// <summary>Parses every part but the last, and gives the action set the last one is parsed with: the object
        /// before it as 'this'. A property's set runs in it (Properties.cs).</summary>
        public ActionSet ParseToLast(ActionSet actionSet)
        {
            ParseTree(actionSet, false, Tree.Length - 1, out var lastSet);
            return lastSet;
        }

        /// <summary>Parses the first <paramref name="count"/> parts. <paramref name="nextSet"/> is the action set the
        /// part after them is parsed with, when it is not a variable kept in a workshop variable.</summary>
        ExpressionTreeParseResult ParseTree(ActionSet actionSet, bool expectingValue, int count, out ActionSet nextSet)
        {
            IGettable currentObjectReference = null;
            IWorkshopTree target = null; // The resulting player.
            IWorkshopTree previousTarget = null;
            IWorkshopTree result = null; // The resulting value.
            VarIndexAssigner currentAssigner = actionSet.IndexAssigner;
            IWorkshopTree currentObject = null;
            List<IWorkshopTree> resultingSources = new List<IWorkshopTree>();

            for (int i = 0; i < count; i++)
            {
                bool isLast = i == Tree.Length - 1;
                IWorkshopTree current = null;

                // TODO: Make this an interface function.
                if (Tree[i] is CallVariableAction callVariableAction && callVariableAction.Calling.Attributes.UseDefaultVariableAssigner)
                {
                    // Get the reference.
                    var reference = currentObjectReference = currentAssigner.Get(callVariableAction.Calling.Provider);

                    // If the reference was obtained with a player target, wrap the reference with the target.
                    if (target is Element targetElement)
                    {
                        reference = new TargetGettable(reference, targetElement);
                    }
                    current = reference.GetVariable();

                    // Get the index.
                    for (int ai = 0; ai < callVariableAction.Index.Length; ai++)
                    {
                        var workshopIndex = callVariableAction.Index[ai].Parse(actionSet);
                        current = StructHelper.ValueInArray(current, workshopIndex);
                        currentObjectReference = currentObjectReference.ChildFromClassReference(workshopIndex);
                    }
                }
                else
                {
                    var newCurrent = Tree[i].Parse(actionSet.New(currentAssigner).New(currentObject).New(new SourceIndexReference(currentObjectReference, previousTarget as Element, currentObject)));
                    if (newCurrent != null)
                    {
                        current = newCurrent;
                    }
                    currentObjectReference = null;
                }

                currentObject = current;
                if (Tree[i].Type() != null)
                {
                    // Through a type parameter given another one, as far as the links go (GenericConstraints.cs).
                    var type = GenericConstraints.RealType(Tree[i].Type(), actionSet.ThisTypeLinker);
                    currentAssigner = actionSet.IndexAssigner.CreateContained();

                    SourceIndexReference source = new SourceIndexReference(currentObjectReference, currentObject);
                    type.AddObjectVariablesToAssigner(actionSet.ToWorkshop, source, currentAssigner);

                    if ((type is ClassType || type is Interfaces.InterfaceType) && currentObject is Element currentObjectAsElement && actionSet.ValidateReferences is not null)
                        actionSet.ValidateReferences.Add(currentObjectAsElement, ExprContextTree[i].ReferenceErrorName(), _parseInfo.Script, ExprContextTree[i].GetRange());
                }

                // If this isn't the last in the tree, set it as the target.
                if (!isLast && (Tree[i].Type() == null || Tree[i].Type().Attributes.UpdateTarget))
                {
                    previousTarget = target;
                    target = current;
                }

                result = current;
                resultingSources.Add(result);
            }

            nextSet = count < Tree.Length
                ? actionSet.New(currentAssigner).New(currentObject).New(new SourceIndexReference(currentObjectReference, previousTarget as Element, currentObject))
                : null;

            if (result == null && expectingValue) throw new Exception("Expression tree result is null");
            return new ExpressionTreeParseResult(result, target, currentObjectReference);
        }

        public bool IsStatement() => _trailingSeperator || (Result?.IsStatement() ?? true);

        public bool TargetCanBeSet(ITreeContextPart stopAtItem = null)
        {
            bool settable = true;

            for (int i = 0; i < ExprContextTree.Length; i++)
            {
                if (!ExprContextTree[i].CanBeSetDirectly())
                    settable = false;

                else if (!settable && ExprContextTree[i - 1].CanBeSetReference())
                    settable = true;

                if (ReferenceEquals(ExprContextTree[i], stopAtItem))
                    break;
            }

            return settable;
        }
    }

    /// <summary>Data that gets sent to ITreeContextPart.</summary>
    public class TreeContextParseInfo
    {
        public ParseInfo ParseInfo;
        public Scope Scope;
        public Scope Getter;
        public bool UsedAsExpression;
        public ITreeContextPart Parent;
        public bool IsLast;

        public void Error(string message, DocRange range) => ParseInfo.Script.Diagnostics.Error(message, range);
    }

    /// <summary>The base interface for any element in an expression tree.</summary>
    public interface ITreeContextPart
    {
        void Setup(TreeContextParseInfo tcParseInfo);
        void OnResolve(Action<IExpression> resolved) => resolved.Invoke(GetExpression());
        Scope GetScope();
        void RetrievedScopeable(IScopeable scopeable) { }
        /// <summary>An extension method was called on this part: it is a value (ExtensionMethods.cs).</summary>
        void RetrievedExtensionReceiver() { }
        IExpression GetExpression();
        DocRange GetRange();
        bool CanBeSetDirectly();
        bool CanBeSetReference();
        string ReferenceErrorName();
    }

    /// <summary>Expressions in the tree.</summary>
    class ExpressionPart : ITreeContextPart
    {
        private readonly IParseExpression _expressionContext;
        private IExpression _expression;

        public ExpressionPart(IParseExpression expression)
        {
            _expressionContext = expression;
        }

        public void Setup(TreeContextParseInfo tcParseInfo)
        {
            _expression = tcParseInfo.ParseInfo.GetExpression(tcParseInfo.Scope, _expressionContext);
        }

        public Scope GetScope() => _expression.ReturningScope();
        public IExpression GetExpression() => _expression;
        public DocRange GetRange() => _expressionContext.Range;
        public bool CanBeSetDirectly() => false;
        public bool CanBeSetReference() => _expression.Type()?.AsReferenceResetSettability ?? true;
        public string ReferenceErrorName() => null;
    }

    /// <summary>Functions in the expression tree.</summary>
    class FunctionPart : ITreeContextPart
    {
        private readonly FunctionExpression _methodContext;
        private CallMethodAction _methodCall;

        public FunctionPart(FunctionExpression method)
        {
            _methodContext = method;
        }

        public void Setup(TreeContextParseInfo tcParseInfo)
        {
            _methodCall = new CallMethodAction(tcParseInfo.ParseInfo, tcParseInfo.Scope, _methodContext, tcParseInfo.UsedAsExpression, tcParseInfo.Getter, tcParseInfo.Parent);

            // An extension method was called on the part before: it is a value (ExtensionMethods.cs).
            if (_methodCall.Extension != null)
                tcParseInfo.Parent?.RetrievedExtensionReceiver();
            else if (_methodCall.Result != null)
                tcParseInfo.Parent?.RetrievedScopeable(_methodCall.Result.TargetScopeable);
        }

        public Scope GetScope() => _methodCall.ReturningScope();
        public IExpression GetExpression() => _methodCall;
        public DocRange GetRange() => _methodContext.Target.Range;
        public bool CanBeSetDirectly() => false;
        public bool CanBeSetReference() => _methodCall.Type().AsReferenceResetSettability;
        public string ReferenceErrorName() => null;
    }

    /// <summary>Variables or types in the expression tree.</summary>
    class VariableOrTypePart : ITreeContextPart
    {
        private readonly Identifier _identifier;
        private readonly DocRange _range;
        private readonly string _name;
        private bool _canBeType;
        private TreeContextParseInfo _tcParseInfo;
        private List<IPotentialPathOption> _potentialPaths;
        private IPotentialPathOption _chosenPath;

        public VariableOrTypePart(Identifier variable)
        {
            _identifier = variable;
            _range = _identifier.Token.Range;
            _name = variable.Token.Text;
        }

        /// <summary>A namespace's name: Shapes in Shapes.Draw() (Namespaces.cs).</summary>
        public NamespaceInfo Namespace => (_chosenPath as NamespaceOption)?.Info;

        public void Setup(TreeContextParseInfo tcParseInfo)
        {
            // A type can be named at the start, or after a namespace's name (Shapes.Circle).
            _canBeType = (_identifier.Index == null || _identifier.Index.Count == 0) &&
                (tcParseInfo.Parent == null || tcParseInfo.Parent is VariableOrTypePart { Namespace: not null });
            _tcParseInfo = tcParseInfo;
            _potentialPaths = GetPotentialPaths(tcParseInfo);

            // If there are any paths.
            if (_potentialPaths.Count > 0)
            {
                _chosenPath = _potentialPaths[0];
                // This is the last expression in the tree, which means RetrievedScopeable will not be called. At this point, nothing can be done about ambiguities.
                // If ParseInfo implements something like ExpectingCodeType, that can be used to further narrow down the chosen path.
                // A namespace is the only path when it is one, and what comes after it may not tell it what it found (a
                // type's name does not), so it is accepted now.
                if (tcParseInfo.IsLast || _chosenPath is NamespaceOption)
                {
                    CheckAmbiguitiesAndAccept();
                }
            }
            else // There are no paths.
            {
                NoPathsError();
            }
        }

        /// <summary>Whether anything has the name.</summary>
        public bool Found => _potentialPaths?.Count > 0;

        void NoPathsError()
        {
            // The part before has no meaning either: its error is enough.
            if (_tcParseInfo.Parent is VariableOrTypePart { Found: false })
                return;
            var namespaces = _tcParseInfo.ParseInfo.TranslateInfo.Namespaces;
            // After a namespace's name (Namespaces.cs).
            if (_tcParseInfo.Parent is VariableOrTypePart { Namespace: NamespaceInfo info })
                _tcParseInfo.ParseInfo.Script.Diagnostics.Error($"There's nothing called {_name} in {info.FullName}", _range);
            // Library. without the library imported.
            else if (_tcParseInfo.Parent == null && _name == namespaces.LibraryRoot.Name && !namespaces.UsesLibrary)
                _tcParseInfo.ParseInfo.Script.Diagnostics.Error(namespaces.NotFound(null, _name), _range);
            // May resolve to type or variable.
            else if (_canBeType)
                _tcParseInfo.ParseInfo.Script.Diagnostics.Error($"No variable or type by the name of '{_name}' exists in the current scope.", _range);
            // May resolve to only variable.
            else
                _tcParseInfo.ParseInfo.Script.Diagnostics.Error($"No variable by the name of '{_name}' exists in the {_tcParseInfo.Scope.ErrorName}.", _range);
        }

        private List<IPotentialPathOption> GetPotentialPaths(TreeContextParseInfo tcParseInfo)
        {
            List<IPotentialPathOption> potentialPaths = new List<IPotentialPathOption>();

            // Get the potential variable.
            foreach (var variable in tcParseInfo.Scope.GetAllVariables(_name, false))
            {
                // Variable handler.
                var apply = new VariableApply(tcParseInfo.ParseInfo, tcParseInfo.Getter, null, variable, _identifier);

                // Check accessor.
                bool accessorMatches = SemanticsHelper.AccessLevelMatches(variable.AccessLevel, variable.Attributes.ContainingType, tcParseInfo.ParseInfo.ThisType);

                // Add the potential path.
                potentialPaths.Add(new VariableOption(tcParseInfo.Parent, apply, tcParseInfo.ParseInfo, accessorMatches));
            }

            // Get the potential type.
            // Currently, OSTW does not support nested types, so make sure there is no parent (or a namespace's name).
            if (_canBeType)
            {
                var typeErrorHandler = new DefaultTypeContextError(tcParseInfo.ParseInfo, _identifier, false);
                var type = TypeFromContext.GetCodeTypeFromContext(typeErrorHandler, tcParseInfo.ParseInfo, tcParseInfo.Scope, _identifier);
                // If the type exists, add it to potentialPaths.
                if (typeErrorHandler.Exists)
                    potentialPaths.Add(new TypeOption(typeErrorHandler, type, tcParseInfo.ParseInfo, _range));
            }

            // A namespace's name, when nothing else has it (Namespaces.cs): at the start, or after a namespace's name.
            if (potentialPaths.Count == 0 && _canBeType && (_identifier.TypeArgs == null || _identifier.TypeArgs.Count == 0))
            {
                var namespaces = tcParseInfo.ParseInfo.TranslateInfo.Namespaces;
                var info = tcParseInfo.Parent is VariableOrTypePart { Namespace: NamespaceInfo outer }
                    ? outer.Children.GetValueOrDefault(_name)
                    : namespaces.Find(tcParseInfo.Scope, _name);
                if (info != null)
                    potentialPaths.Add(new NamespaceOption(info, tcParseInfo, _range));
            }

            return potentialPaths;
        }

        /// <summary>An extension method was called on this: it is a variable, not a type (ExtensionMethods.cs).</summary>
        public void RetrievedExtensionReceiver()
        {
            if (_chosenPath is NamespaceOption) return; // Accepted already.
            _potentialPaths.RemoveAll(path => path is TypeOption);
            CheckAmbiguitiesAndAccept();
        }

        public void RetrievedScopeable(IScopeable scopeable)
        {
            if (scopeable == null || _chosenPath is NamespaceOption) return;

            // Narrow down the potential paths. A type without static members has no scope: a variable named Number (or
            // Position: Kinds.cs) read as Number.X was a crash.
            for (int i = _potentialPaths.Count - 1; i >= 0; i--)
                if (_potentialPaths[i].GetScope()?.ScopeContains(scopeable) != true)
                    _potentialPaths.RemoveAt(i);

            // Done
            CheckAmbiguitiesAndAccept();
        }

        public Scope GetScope()
        {
            // A namespace's names, types too (Namespaces.cs).
            if (_chosenPath is NamespaceOption namespaceOption)
                return namespaceOption.GetScope();

            // Get the name of the scope batch.
            var batchNameGroup = _potentialPaths.Select(pp => pp.GetScope()?.ErrorName).Where(name => name != null).Distinct(); // Gets all scope names in an enumerable with no duplicates.
            string name = "current scope"; // The default scope name.

            // Set the scope name.
            if (batchNameGroup.Count() == 1) name = batchNameGroup.First();
            else name = "'" + string.Join(", ", batchNameGroup) + "'";

            // Create the scope.
            Scope scopeBatch = new Scope(name) { TagPlayerVariables = true };

            // Add all potential path's scopes to the scope batch.
            foreach (var path in _potentialPaths)
            {
                var scope = path.GetScope();

                if (scope != null)
                    scopeBatch.CopyAll(scope);
            }

            // Finished.
            return scopeBatch;
        }
        public IExpression GetExpression() => _chosenPath?.GetExpression();
        public DocRange GetRange() => _range;

        void CheckAmbiguitiesAndAccept()
        {
            CheckAmbiguities();

            if (_potentialPaths.Count == 0)
            {
                NoPathsError();
            }
            else
            {
                _chosenPath = _potentialPaths[0];
                _chosenPath.Accept();
                CallResolvers();
            }
        }

        void CheckAmbiguities()
        {
            for (int i = 0; i < _potentialPaths.Count; i++)
                for (int a = 0; a < _potentialPaths.Count; a++)
                    if (a != i && _potentialPaths[i].IsAmbiguousTo(_potentialPaths[a]))
                    {
                        _tcParseInfo.Error("'" + _name + "' is ambiguous.", _range);
                        return;
                    }
        }

        private readonly List<Action<IExpression>> _onResolve = new List<Action<IExpression>>();
        public void OnResolve(Action<IExpression> resolved) => _onResolve.Add(resolved);
        void CallResolvers()
        {
            IExpression result = GetExpression();
            foreach (var onResolve in _onResolve) onResolve.Invoke(result);
        }

        public bool CanBeSetDirectly() => _chosenPath == null ? false : _chosenPath.CanBeSetDirectly();
        public bool CanBeSetReference() => _chosenPath == null ? false : _chosenPath.CanBeSetReference();
        public string ReferenceErrorName() => _name;

        interface IPotentialPathOption
        {
            Scope GetScope();
            IExpression GetExpression();
            void Accept();
            bool IsAmbiguousTo(IPotentialPathOption other);
            bool CanBeSetDirectly();
            bool CanBeSetReference();
        }
        class TypeOption : IPotentialPathOption
        {
            private readonly CodeType _type;
            private readonly ParseInfo _parseInfo;
            private readonly DocRange _callRange;
            private readonly ITypeContextError _errorHandler;

            public TypeOption(ITypeContextError typeErrorHandler, CodeType type, ParseInfo parseInfo, DocRange callRange)
            {
                _type = type;
                _parseInfo = parseInfo;
                _callRange = callRange;
                _errorHandler = typeErrorHandler;
            }

            public Scope GetScope() => _type.ReturningScope();
            public IExpression GetExpression() => _type;
            public bool IsAmbiguousTo(IPotentialPathOption other) => other is TypeOption;
            public void Accept()
            {
                _type.Call(_parseInfo, _callRange);
                _errorHandler.ApplyErrors();
            }
            public bool CanBeSetDirectly() => false; // Can't set types
            public bool CanBeSetReference() => true; // Static variables
        }
        /// <summary>A namespace's name before a dot: what comes after is one of its names (Namespaces.cs).</summary>
        class NamespaceOption : IPotentialPathOption
        {
            public NamespaceInfo Info { get; }
            readonly TreeContextParseInfo _tcParseInfo;
            readonly DocRange _range;
            readonly NamespaceExpression _expression;

            public NamespaceOption(NamespaceInfo info, TreeContextParseInfo tcParseInfo, DocRange range)
            {
                Info = info;
                _tcParseInfo = tcParseInfo;
                _range = range;
                _expression = new NamespaceExpression(info);
            }

            public Scope GetScope() => Info.Members;
            public IExpression GetExpression() => _expression;
            public bool IsAmbiguousTo(IPotentialPathOption other) => false;
            public void Accept()
            {
                var parseInfo = _tcParseInfo.ParseInfo;
                parseInfo.TranslateInfo.Namespaces.Reference(parseInfo.Script, Info, _range);
                if (_tcParseInfo.IsLast)
                    parseInfo.Error(NamespaceAlone(Info), _range);
            }
            public bool CanBeSetDirectly() => false;
            public bool CanBeSetReference() => true; // Its variables
        }

        /// <summary>The error for a namespace's name used as a value.</summary>
        public static string NamespaceAlone(NamespaceInfo info) => $"{info.FullName} is a namespace: write {info.FullName}. and then one of its names";

        class VariableOption : IPotentialPathOption
        {
            private readonly ITreeContextPart _parent;
            private readonly VariableApply _apply;
            private readonly IVariableInstance _variable;
            private readonly ParseInfo _parseInfo;
            private readonly DocRange _callRange;
            private readonly bool _accessorMatches;
            private readonly IExpression _expression;

            public VariableOption(ITreeContextPart parent, VariableApply apply, ParseInfo parseInfo, bool accessorMatches)
            {
                _parent = parent;
                _apply = apply;
                _variable = apply.Variable;
                _parseInfo = parseInfo;
                _callRange = apply.CallRange;
                _accessorMatches = accessorMatches;
                _expression = apply.VariableCall;
            }

            public Scope GetScope() => GenericConstraints.ObjectScopeOrPlayerVariables(_expression.Type(), _parseInfo.TranslateInfo.PlayerVariableScope);
            public IExpression GetExpression() => _expression;
            public void Accept()
            {
                _apply.Accept();

                // Check accessor.
                if (!_accessorMatches)
                    _parseInfo.Script.Diagnostics.Error(string.Format("'{0}' is inaccessable due to its access level.", _variable.Name), _callRange);

                // Notify parent about which element was retrieved with it's scope.
                if (_expression is CallMethodGroup callMethodGroup)
                    _parent?.RetrievedScopeable(callMethodGroup.ChosenFunction);
                else
                    _parent?.RetrievedScopeable(_variable);
            }

            public bool IsAmbiguousTo(IPotentialPathOption other)
            {
                if (other is VariableOption variableOption)
                {
                    if (_variable is IAmbiguityCheck check && variableOption._variable is IAmbiguityCheck otherCheck)
                        return check.CanBeAmbiguous() || otherCheck.CanBeAmbiguous();
                    else
                        return true;
                }
                return false;
            }

            public bool CanBeSetDirectly() => _variable.Attributes.CanBeSet;
            public bool CanBeSetReference() => _variable.CodeType.GetCodeType(_parseInfo.TranslateInfo).AsReferenceResetSettability;
        }
    }

    /// <summary>The result from converting an expression tree to the workshop.</summary>
    public class ExpressionTreeParseResult
    {
        public IWorkshopTree Result { get; }
        public IWorkshopTree Target { get; }
        public IGettable ResultingVariable { get; }

        public ExpressionTreeParseResult(IWorkshopTree result, IWorkshopTree target, IGettable resultingVariable)
        {
            Result = result;
            Target = target;
            ResultingVariable = resultingVariable;
        }
    }

    public interface IAmbiguityCheck
    {
        bool CanBeAmbiguous();
    }

    public class UsageResolver
    {
        public bool WasResolved { get; private set; }
        private readonly List<Action<UsageType>> _onResolve = new List<Action<UsageType>>();

        public void ResolveUnknownIfNotResolved() => Resolve(UsageType.Unknown);

        public void OnResolve(Action<UsageType> action) => _onResolve.Add(action);

        public void Resolve(UsageType usageType)
        {
            if (WasResolved) return;
            WasResolved = true;
            foreach (var action in _onResolve)
                action(usageType);
        }
    }

    public enum UsageType
    {
        Unknown,
        StringFormat
    }

#nullable enable
    /// <summary>This type is accessible in ParseInfo. It it used for the parser to get information about
    /// it's source expression in a call chain.</summary>
    public class ExpressionSourceInformation(ExpressionTree expressionTree, ITreeContextPart treeContextPart)
    {
        readonly ExpressionTree expressionTree = expressionTree;
        readonly ITreeContextPart treeContextPart = treeContextPart;

        /// <summary>The actual source information can only be obtained once it is resolved.</summary>
        public void OnResolve(Action<ResolvedTargetInformation> onResolve)
        {
            // Wrap the given function in our own to expose only certain things
            // about the ITreeContextPart.
            treeContextPart.OnResolve(expr =>
            {
                onResolve(new(this));
            });
        }

        public class ResolvedTargetInformation(ExpressionSourceInformation sourceInformation)
        {
            // Cache set status
            bool? itemCanBeSet = null;

            public bool ItemCanBeSet
            {
                get
                {
                    if (!itemCanBeSet.HasValue)
                        itemCanBeSet = sourceInformation.expressionTree.TargetCanBeSet(sourceInformation.treeContextPart);
                    return itemCanBeSet.Value;
                }
            }

            public IExpression Expression => sourceInformation.treeContextPart.GetExpression();
        }
    }
}