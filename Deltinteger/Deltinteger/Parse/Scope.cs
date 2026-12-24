using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Compiler;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse
{
    public class Scope : IScopeHandler
    {
        public IVariableInstance[] Variables => _variables.ToArray();
        public IMethod[] Methods => _methods.ToArray();
        public ICodeTypeInitializer[] Types => _types.ToArray();

        readonly List<IVariableInstance> _variables = new List<IVariableInstance>();
        readonly List<IMethod> _methods = new List<IMethod>();
        readonly List<ICodeTypeInitializer> _types = new List<ICodeTypeInitializer>();

        // Large scopes (the global scope holds thousands of functions) also keep their variables and methods grouped by
        // name, each group in the order it was added, so that looking up a name doesn't scan everything in scope.
        // Small scopes, like blocks and the temporary scopes made for each part of a dotted expression, are scanned
        // instead, because building the groups would cost more than it saves.
        // Names never change after a variable or method is created, and the lists above are only ever appended to,
        // so a group always holds exactly what a scan of its list would find, in the same order.
        const int GroupByNameAt = 16;
        Dictionary<string, List<IVariableInstance>> _variablesByName; // null while the scope is small
        Dictionary<string, List<IMethod>> _methodsByName; // null while the scope is small
        // Stands in for a null name, which a dictionary key can't be.
        const string NullNameKey = "\0null";
        static string NameKey(string name) => name ?? NullNameKey;

        void AppendVariable(IVariableInstance variable) => Append(_variables, ref _variablesByName, variable);
        void AppendMethod(IMethod method) => Append(_methods, ref _methodsByName, method);

        static void Append<T>(List<T> list, ref Dictionary<string, List<T>> groups, T element) where T : IScopeable
        {
            list.Add(element);
            if (groups != null)
                AddToGroup(groups, element);
            else if (list.Count >= GroupByNameAt)
            {
                groups = new Dictionary<string, List<T>>();
                foreach (var existing in list)
                    AddToGroup(groups, existing);
            }
        }

        static void AddToGroup<T>(Dictionary<string, List<T>> groups, T element) where T : IScopeable
        {
            string key = NameKey(element.Name);
            if (!groups.TryGetValue(key, out var group))
                groups.Add(key, group = new List<T>());
            group.Add(element);
        }

        /// <summary>Adds the elements of the list with the given name to the results, in the order they were added.</summary>
        static void AddNamed<T>(List<T> list, Dictionary<string, List<T>> groups, string name, List<T> results) where T : IScopeable
        {
            if (groups != null)
            {
                if (groups.TryGetValue(NameKey(name), out var group))
                    results.AddRange(group);
            }
            else
                foreach (var element in list)
                    if (element.Name == name)
                        results.Add(element);
        }

        /// <summary>The first element of the list with the given name, or null.</summary>
        static T FirstNamed<T>(List<T> list, Dictionary<string, List<T>> groups, string name) where T : class, IScopeable
        {
            if (groups != null)
                return groups.TryGetValue(NameKey(name), out var group) ? group[0] : null;
            foreach (var element in list)
                if (element.Name == name)
                    return element;
            return null;
        }

        /// <summary>Whether a variable directly in this scope has the given name.</summary>
        public bool HasVariableNamed(string name) => FirstNamed(_variables, _variablesByName, name) != null;

        /// <summary>The methods directly in this scope with the given name, in the order they were added.</summary>
        public IMethod[] MethodsNamed(string name)
        {
            var methods = new List<IMethod>();
            AddNamed(_methods, _methodsByName, name, methods);
            return methods.ToArray();
        }

        /// <summary>Whether a type directly in this scope has the given name.</summary>
        public bool HasTypeNamed(string name, bool kindsGiveWay = false)
        {
            // By index rather than foreach, in case reading a name adds a type to this scope.
            for (int i = 0, count = _types.Count; i < count; i++)
                if (_types[i].Name == name && !(kindsGiveWay && _types[i].BuiltInTypeMatches(typeof(KindType))))
                    return true;
            return false;
        }

        /// <summary>Adds the types directly in this scope with the given name to the results, in the order they were added.</summary>
        public void AddTypesNamed(string name, List<ICodeTypeInitializer> results)
        {
            for (int i = 0, count = _types.Count; i < count; i++)
                if (_types[i].Name == name)
                    results.Add(_types[i]);
        }

        public Scope Parent { get; }
        public string ErrorName { get; set; } = "current scope";
        public bool PrivateCatch { get; set; }
        public bool CompletionCatch { get; set; }
        public bool MethodContainer { get; set; }
        public bool CatchConflict { get; set; }
        public bool TagPlayerVariables { get; set; }

        /// <summary>A view of a namespace's names, seen from one file (Namespaces.cs): the names are the namespace's (what
        /// is added here is added to it), the scopes around are the file's.</summary>
        public NamespaceInfo Namespace { get; private init; }
        /// <summary>A namespace's view, a file's top level's or a using's: past one that found a name, the variables of
        /// another with that name are hidden, and their names don't conflict with what is declared before them.</summary>
        public bool NamespaceLayer { get; private init; }
        /// <summary>The view a using brings: its namespace's names, not its namespaces.</summary>
        public bool IsUsing { get; private init; }

        public Scope() { }
        private Scope(Scope parent)
        {
            Parent = parent;
        }

        /// <summary>A scope with the names of <paramref name="storage"/>, shared (both see what is added to either), around
        /// which is <paramref name="parent"/>.</summary>
        private Scope(Scope parent, Scope storage)
        {
            Parent = parent;
            // The groups by name are shared too, so they are made now (a view adding the first one would make its own).
            storage.GroupByName();
            _variables = storage._variables;
            _methods = storage._methods;
            _types = storage._types;
            _variablesByName = storage._variablesByName;
            _methodsByName = storage._methodsByName;
            ErrorName = storage.ErrorName;
            PrivateCatch = storage.PrivateCatch;
        }

        /// <summary>A namespace's names, seen from one file (Namespaces.cs).</summary>
        public static Scope View(Scope parent, Scope storage, NamespaceInfo info, bool isUsing = false, string errorName = null)
        {
            var view = new Scope(parent, storage) { Namespace = info, NamespaceLayer = true, IsUsing = isUsing };
            if (errorName is not null)
                view.ErrorName = errorName;
            return view;
        }

        void GroupByName()
        {
            if (_variablesByName is null)
            {
                _variablesByName = new Dictionary<string, List<IVariableInstance>>();
                foreach (var variable in _variables)
                    AddToGroup(_variablesByName, variable);
            }
            if (_methodsByName is null)
            {
                _methodsByName = new Dictionary<string, List<IMethod>>();
                foreach (var method in _methods)
                    AddToGroup(_methodsByName, method);
            }
        }
        public Scope(string name)
        {
            ErrorName = name;
        }

        public Scope Child() => new Scope(this);
        public Scope Child(string name) => new Scope(this) { ErrorName = name };
        public Scope Child(bool containConflicts) => new Scope(this) { CatchConflict = true };

        private void IterateElements(bool iterateVariables, bool iterateMethods, Func<ScopeIterate, ScopeIterateAction> element, Func<Scope, ScopeIterateAction> onEmpty = null)
        {
            Scope current = this;

            bool getPrivate = true;
            bool getProtected = true;

            while (current != null)
            {
                // The variables, then the methods, as they were when this scope was reached. The lists are only
                // appended to, so reading the first 'count' elements by index is the same as reading a copy.
                int variableCount = iterateVariables ? current._variables.Count : 0;
                int methodCount = iterateMethods ? current._methods.Count : 0;

                bool stopAfterScope = false;

                for (int i = 0; i < variableCount + methodCount; i++)
                {
                    IScopeable check = i < variableCount ? current._variables[i] : current._methods[i - variableCount];

                    // Check if the accessor is valid.
                    bool accessorMatches = check.AccessLevel == AccessLevel.Public ||
                        (getPrivate && check.AccessLevel == AccessLevel.Private) ||
                        (getProtected && check.AccessLevel == AccessLevel.Protected);

                    ScopeIterateAction action = element(new ScopeIterate(current, check, accessorMatches));
                    if (action == ScopeIterateAction.Stop) return;
                    if (action == ScopeIterateAction.StopAfterScope) stopAfterScope = true;
                }
                // If there are no scopeables and onEmpty is not null, invoke onEmpty. 
                if (variableCount + methodCount == 0 && onEmpty != null)
                {
                    ScopeIterateAction action = onEmpty.Invoke(current);
                    if (action != ScopeIterateAction.Continue) return;
                }

                if (current.PrivateCatch) getPrivate = false;
                if (stopAfterScope) return;

                current = current.Parent;
            }
        }

        public void IterateParents(Func<Scope, bool> iterate)
        {
            Scope current = this;
            while (current != null)
            {
                if (iterate(current)) return;
                current = current.Parent;
            }
        }

        public void CopyAll(Scope other)
        {
            other.IterateParents(scope =>
            {
                foreach (var method in scope._methods.ToArray())
                    AppendMethod(method);
                return true;
            });

            other.IterateElements(true, true, iterate =>
            {
                // Add the element.
                if (iterate.Element is IVariableInstance variable && !_variables.Contains(variable))
                    AppendVariable(variable);

                if (iterate.Container.PrivateCatch || iterate.Container.CompletionCatch) return ScopeIterateAction.StopAfterScope;
                return ScopeIterateAction.Continue;
            }, scope =>
            {
                // On empty scope.
                if (scope.PrivateCatch || scope.CompletionCatch) return ScopeIterateAction.StopAfterScope;
                return ScopeIterateAction.Continue;
            });
        }

        /// <summary>
        /// Adds a variable to the current scope.
        /// When handling variables added by the user, supply the diagnostics and range to show the syntax error at.
        /// When handling variables added internally, have the diagnostics and range parameters be null. An exception will be thrown instead if there is a syntax error.
        /// </summary>
        /// <param name="variable">The variable that will be added to the current scope. If the object reference is already in the direct scope, an exception will be thrown.</param>
        /// <param name="diagnostics">The file diagnostics to throw errors with. Should be null when adding variables internally.</param>
        /// <param name="range">The document range to throw errors at. Should be null when adding variables internally.</param>
        public void AddVariable(IVariableInstance variable, FileDiagnostics diagnostics, DocRange range)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            if (_variables.Contains(variable)) throw new Exception("variable reference is already in scope.");

            if (Conflicts(variable))
                diagnostics.Error(string.Format("A variable of the name {0} was already defined in this scope.", variable.Name), range);
            else
                AppendVariable(variable);
        }

        public void AddNativeVariable(IVariableInstance variable)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            if (_variables.Contains(variable)) throw new Exception("variable reference is already in scope.");
            AppendVariable(variable);
        }

        /// <summary>Adds a variable to the scope that already belongs to another scope.</summary>
        public void CopyVariable(IVariableInstance variable)
        {
            if (variable == null) throw new ArgumentNullException(nameof(variable));
            if (!_variables.Contains(variable))
                AppendVariable(variable);
        }

        public IEnumerable<IVariableInstance> GetAllVariables(string name, bool methodGroupsOnly)
        {
            var functions = new List<IMethod>();
            var variables = new List<IVariableInstance>();

            // Past a namespace (or a file's top level, or a using) that found the name, another namespace's variables with
            // it are hidden: the project's own pfHop is the one meant, not ambiguous with the library's (Namespaces.cs).
            bool passedLayer = false;

            Scope current = this;
            while (current != null)
            {
                bool hideVariables = current.NamespaceLayer && passedLayer && (variables.Count > 0 || functions.Count > 0);

                // Add functions with the same name.
                AddNamed(current._methods, current._methodsByName, name, functions);

                // Set the variable if it was not set yet.
                int firstNew = variables.Count;
                if (!hideVariables)
                    AddNamed(current._variables, current._variablesByName, name, variables);
                if (methodGroupsOnly)
                {
                    // Keep only method groups and lambdas, checking them in order.
                    int kept = firstNew;
                    for (int i = firstNew; i < variables.Count; i++)
                        if (variables[i] is MethodGroup || variables[i].CodeType is Lambda.PortableLambdaType)
                            variables[kept++] = variables[i];
                    variables.RemoveRange(kept, variables.Count - kept);
                }

                if (current.NamespaceLayer)
                    passedLayer = true;

                // Go to the parent scope.
                current = current.Parent;
            }

            // Variables take priority over method groups.
            if (variables.Count > 0 || functions.Count == 0) return variables;

            // If there were any functions that share the variable name, return the method group.
            return new[] { new MethodGroup(name, functions.ToArray()) };
        }

        public bool Conflicts(IScopeable scopeable, bool variables = true, bool functions = true)
        {
            // The first element with the same name decides, looking through each scope's variables and then its
            // methods (the order IterateElements visits them), and stopping after a scope that catches conflicts.
            string name = scopeable.Name;
            for (Scope current = this; current != null; current = current.Parent)
            {
                var firstVariable = variables ? FirstNamed(current._variables, current._variablesByName, name) : null;
                if (firstVariable != null)
                    return functions || firstVariable is MethodGroup == false;

                // Methods are only looked at when functions is true, so a method with the same name always conflicts.
                if (functions && FirstNamed(current._methods, current._methodsByName, name) != null)
                    return true;

                if (current.CatchConflict)
                    return false;
            }
            return false;
        }

        public void AddNativeMethod(IMethod method) => AppendMethod(method);

        public void AddType(ICodeTypeInitializer initializer) => _types.Add(initializer);

        public void AddNative(IScopeable scopeable)
        {
            if (scopeable is IMethod method) AddNativeMethod(method);
            if (scopeable is IVariableInstance variable) AddNativeVariable(variable);
            if (scopeable is ICodeTypeInitializer type) AddType(type);
        }

        public CompletionItem[] GetCompletion(DeltinScript deltinScript, DocPos pos, bool immediate, CodeType getter = null)
        {
            var completions = new List<CompletionItem>(); // The list of completion items in this scope.

            // Get the functions.
            var batches = new List<FunctionBatch>();
            bool namespaces = false;
            IterateParents(scope =>
            {
                namespaces |= scope.Namespace is not null;

                // Iterate through each function.
                foreach (var func in scope._methods)
                    // If the function is scoped at pos,
                    // add it to a batch.
                    if (scope.WasScopedAtPosition(func, pos, getter))
                    {
                        bool batchFound = false; // Determines if a batch was found for the function.

                        // Iterate through each existing batch.
                        foreach (var batch in batches)
                            // If the current batch's name is equal to the function's name, add it to the batch.
                            if (batch.Name == func.Name)
                            {
                                batch.Add();
                                batchFound = true;
                                break;
                            }

                        // If no batch was found for the function name, create a new batch.
                        if (!batchFound)
                            batches.Add(new FunctionBatch(func.Name, func));
                    }

                // Add the variables.
                foreach (var variable in scope._variables)
                    // Make sure the variable is not a method group and it is scoped at the current position.
                    if (variable is MethodGroup == false && scope.WasScopedAtPosition(variable, pos, getter))
                        // If TagPlayerVariables is true and the variable is a player variable, use a new completion item that highlights the variable.
                        if (TagPlayerVariables && variable.Provider.VariableType == VariableType.Player)
                            completions.Add(new CompletionItem()
                            {
                                Label = "★ " + variable.Name,
                                SortText = "!" + variable.Name, // Prepend '!' to the variable name so it shows up at the top of the completion list.
                                InsertText = variable.Name, // Override InsertText so that the star is not inserted with the variable name.
                                Kind = CompletionItemKind.Variable,
                                Detail = variable.CodeType.GetCodeType(deltinScript).GetName() + " " + variable.Name
                            });
                        else
                            completions.Add(variable.GetCompletion(deltinScript));

                // Add the types.
                foreach (var type in scope._types)
                {
                    var completion = type.GetCompletion();
                    if (completion != null)
                        completions.Add(completion);
                }

                return scope.CompletionCatch;
            });

            // Get the batch completion.
            foreach (var batch in batches)
                completions.Add(batch.GetCompletion(deltinScript));

            // The namespaces that can be named here (Namespaces.cs).
            if (namespaces)
                completions.AddRange(deltinScript.Namespaces.Completion(this));

            return completions.ToArray();
        }

        private bool WasScopedAtPosition(IVariableInstance variable, DocPos pos, CodeType getter) => WasScopedAtPosition(variable, pos, variable.Attributes.ContainingType, getter);
        private bool WasScopedAtPosition(IMethod method, DocPos pos, CodeType getter) => WasScopedAtPosition(method, pos, method.Attributes.ContainingType, getter);
        private bool WasScopedAtPosition(IScopeable element, DocPos pos, CodeType containingType, CodeType getter) =>
            (pos == null || element.DefinedAt == null || element.WholeContext || element.DefinedAt.range.Start <= pos) && SemanticsHelper.AccessLevelMatches(element.AccessLevel, containingType, getter);

        public bool ScopeContains(IScopeable element)
        {
            // Variable
            if (element is IVariableInstance variable) return ScopeContains(variable);
            // Function
            else if (element is IMethod function) return ScopeContains(function);
            else throw new NotImplementedException();
        }

        public bool ScopeContains(IVariableInstance variable)
        {
            bool found = false;
            IterateElements(true, true, iterate =>
            {
                if (iterate.Element == variable)
                {
                    found = true;
                    return ScopeIterateAction.Stop;
                }
                return ScopeIterateAction.Continue;
            });
            return found;
        }

        public bool ScopeContains(IMethod function)
        {
            bool found = false;
            IterateParents(scope =>
            {
                found = scope._methods.Contains(function);
                return found;
            });
            return found;
        }

        Scope IScopeProvider.GetObjectBasedScope() => this;
        Scope IScopeProvider.GetStaticBasedScope() => this;
        IMethod IScopeProvider.GetOverridenFunction(DeltinScript deltinScript, FunctionOverrideInfo functionOverrideInfo) => throw new NotImplementedException();
        IVariableInstance IScopeProvider.GetOverridenVariable(string variableName) => null;
        void IScopeAppender.AddObjectBasedScope(IMethod function) => AddNativeMethod(function);
        void IScopeAppender.AddStaticBasedScope(IMethod function) => AddNativeMethod(function);
        void IScopeAppender.AddObjectBasedScope(IVariableInstance variable) => AddNativeVariable(variable);
        void IScopeAppender.AddStaticBasedScope(IVariableInstance variable) => AddNativeVariable(variable);

        public void CheckConflict(ParseInfo parseInfo, CheckConflict identifier, DocRange range) => SemanticsHelper.ErrorIfConflicts(
            parseInfo: parseInfo,
            identifier: identifier,
            nameConflictMessage: "The definition '" + identifier.Name + "' already exists in the current scope",
            overloadConflictMessage: "The current scope already contains a definition '" + identifier.Name + "' with the same name and parameter types",
            range: range,
            this);
    }

    // A struct: one is made for every element visited.
    readonly struct ScopeIterate
    {
        public Scope Container { get; }
        public IScopeable Element { get; }
        public bool AccessorMatches { get; }

        public ScopeIterate(Scope container, IScopeable element, bool accessorMatches)
        {
            Container = container;
            Element = element;
            AccessorMatches = accessorMatches;
        }
    }

    enum ScopeIterateAction
    {
        Continue,
        Stop,
        StopAfterScope
    }

    class FunctionBatch
    {
        public string Name { get; }
        public IMethod Primary { get; }
        public int Overloads { get; private set; }

        public FunctionBatch(string name, IMethod primary)
        {
            Name = name;
            Primary = primary;
        }

        public void Add() => Overloads++;

        public CompletionItem GetCompletion(DeltinScript deltinScript) => new CompletionItem()
        {
            Label = Name,
            Kind = CompletionItemKind.Function,
            Documentation = Primary.Documentation,
            Detail = IMethod.DefaultLabel(deltinScript, LabelInfo.SignatureOverload, Primary).ToString(false)
            // Fancy label (similiar to what c# does)
            // Documentation = new MarkupBuilder()
            //     .StartCodeLine()
            //     .Add(
            //         (Primary.DoesReturnValue ? (Primary.ReturnType == null ? "define" : Primary.ReturnType.GetName()) : "void") + " " +
            //         Primary.GetLabel(false) + (Overloads == 0 ? "" : " (+" + Overloads + " overloads)")
            //     ).EndCodeLine().ToMarkup()
        };
    }
}