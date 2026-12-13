#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.LanguageServer;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;

namespace Deltin.Deltinteger.Parse;

// Namespaces:
//   namespace Shapes { struct Circle { ... } void Draw() { ... } }   names kept apart from the rest of the project:
//   Shapes.Draw(); new Shapes.Circle(); Shapes.Circle c;             reached with the namespace's name before them,
//   using Shapes;  Draw();                                           or without it in a file that has using Shapes;.
//   namespace Shapes;                                                the rest of the file is in Shapes.
//
// The bundled OSTW library (Modules/OSTW library, imported with "!OSTW library/...") is in a namespace of its own,
// Library, without any change to its files. A project sees the library's names as before, but its own names come first:
// its own Set, Clamp or Timer is the one its code means, Library.Set the library's. The library's code can't see the
// project's names at all, so they can't change what it does.
//
// How: each namespace keeps its names in one scope (its Storage, RulesetScope for a project's top level), and each file
// reads them through views of its own (Scope.View): scopes that share the namespace's names but not its parent. A file's
// chain, innermost first, is
//
//   the namespace it is in > the namespaces around that > the project's top level > its usings > the library > the
//   workshop's own names (GlobalScope)
//
// (for a library file: Library > its usings > GlobalScope). What is added through any view is added to the namespace,
// so the project declares its names into its files' views as it did into RulesetScope. Every view is a NamespaceLayer:
//   - Scope.GetAllVariables: once a name is found, a later layer's variables with that name are hidden (the project's
//     pfHop is the project's, not ambiguous with the library's). Functions still gather from every layer, so overloads
//     add up; the nearer one wins between two with the same parameters (the overload chooser takes the first).
//   - Types: the nearer one already wins (TypeFromContext takes the first found).
//   - Conflicts: a later layer's names don't conflict with what is declared (a project's Clamp next to the library's).
// GlobalScope is not a layer, so all of this is as it was for a project without namespaces or the library.
//
// Player variables stay global (EventPlayer().x finds the x of any namespace): they are read on players, not by name.

/// <summary>A namespace: <c>Shapes</c>, <c>Shapes.Round</c>, a project's top level (no name) or the library's.</summary>
public class NamespaceInfo : IDeclarationKey
{
    /// <summary>The last part of the name: Round in Shapes.Round. Empty for a project's top level.</summary>
    public string Name { get; }
    /// <summary>The whole name: Shapes.Round. Empty for a project's top level.</summary>
    public string FullName { get; }
    public NamespaceInfo? Parent { get; }
    /// <summary>The scope its names are kept in. Files read it through views (Scope.View).</summary>
    public Scope Storage { get; }
    /// <summary>The library's namespace, or one in it.</summary>
    public bool IsLibrary { get; }
    public Dictionary<string, NamespaceInfo> Children { get; } = new();
    /// <summary>Where it is written: each part of the name in <c>namespace Shapes.Round</c> declares one.</summary>
    public List<Location> DeclaredAt { get; } = new();
    /// <summary>From a doc comment on one of its namespace lines.</summary>
    public MarkupBuilder? Description { get; set; }

    public NamespaceInfo(string name, NamespaceInfo? parent, Scope storage, bool isLibrary)
    {
        Name = name;
        Parent = parent;
        FullName = parent is null || parent.FullName.Length == 0 ? name : parent.FullName + "." + name;
        Storage = storage;
        IsLibrary = isLibrary;
    }

    Scope? _members;
    /// <summary>Its names alone, without anything around it: what <c>Shapes.</c> reads.</summary>
    public Scope Members => _members ??= Scope.View(null, Storage, this, errorName: "namespace " + FullName);

    public bool IsEmpty => Storage.Types.Length == 0 && Storage.Variables.Length == 0 && Storage.Methods.Length == 0 && Children.Count == 0;

    public MarkupBuilder Hover()
    {
        var builder = new MarkupBuilder().StartCodeLine().Add("namespace " + FullName).EndCodeLine();
        if (Description is not null)
            builder.NewSection().Add(Description);
        else if (IsLibrary && Parent is null)
            builder.NewSection().Add("The bundled OSTW library. Its names can be written without Library. unless the project has one of the same name.");
        return builder;
    }

    public CompletionItem GetCompletion() => new()
    {
        Label = Name,
        Kind = CompletionItemKind.Module,
        Detail = "namespace " + FullName
    };
}

/// <summary>The namespaces of a project, and the scopes each file sees them through.</summary>
public class NamespacesComponent : IComponent
{
    DeltinScript _deltinScript = null!;

    /// <summary>A project's top level: its names are in RulesetScope.</summary>
    public NamespaceInfo ProjectRoot { get; private set; } = null!;
    /// <summary>The bundled library's namespace, Library.</summary>
    public NamespaceInfo LibraryRoot { get; private set; } = null!;

    /// <summary>The namespace of each namespace written.</summary>
    readonly Dictionary<NamespaceSyntax, NamespaceInfo> _bySyntax = new();
    /// <summary>Each file's usings, with the namespace each names (null when there is no such namespace).</summary>
    readonly Dictionary<ScriptFile, List<(UsingSyntax Syntax, NamespaceInfo? Namespace)>> _usings = new();
    readonly Dictionary<(ScriptFile, NamespaceInfo), Scope> _views = new();
    readonly Dictionary<Scope, NamespaceScopeHandler> _handlers = new();
    Scope? _libraryView;
    int _libraryFiles;
    readonly List<ScriptFile> _scripts = new();
    Dictionary<object, NamespaceInfo>? _itemNamespaces;

    public void Init(DeltinScript deltinScript)
    {
        _deltinScript = deltinScript;
        ProjectRoot = new NamespaceInfo("", null, deltinScript.RulesetScope, false);
        LibraryRoot = new NamespaceInfo("Library", null, new Scope() { PrivateCatch = true }, true);
    }

    /// <summary>The bundled library's folder: Modules/OSTW library next to the compiler.</summary>
    public static readonly string LibraryFolder = Path.GetFullPath(Path.Combine(Program.ExeFolder, "Modules", "OSTW library")) + Path.DirectorySeparatorChar;

    public static bool IsLibraryFile(Uri uri) => uri.IsFile && uri.LocalPath.StartsWith(LibraryFolder, StringComparison.Ordinal);

    /// <summary>The namespace a file's top level is in: Library for the bundled library's files.</summary>
    public NamespaceInfo RootOf(ScriptFile script) => IsLibraryFile(script.Uri) ? LibraryRoot : ProjectRoot;

    /// <summary>Whether the project imports any of the bundled library.</summary>
    public bool UsesLibrary => _libraryFiles > 0;

    /// <summary>Makes the namespaces written in every file, and works out each file's usings. Before anything is
    /// declared.</summary>
    public void Build(IEnumerable<ScriptFile> scripts)
    {
        _scripts.AddRange(scripts);
        foreach (var script in scripts)
        {
            var root = RootOf(script);
            if (root.IsLibrary)
                _libraryFiles++;

            foreach (var syntax in script.Context.Namespaces)
            {
                script.AddToken(syntax.Keyword.Range, SemanticTokenType.Keyword);
                // The parts written around it (the blocks it is in) were made by those blocks.
                var current = syntax.Parent is not null && _bySyntax.TryGetValue(syntax.Parent, out var outer) ? outer : root;
                foreach (var part in syntax.Name)
                {
                    if (!current.Children.TryGetValue(part.Text, out var child))
                    {
                        child = new NamespaceInfo(part.Text, current, new Scope(), current.IsLibrary);
                        // A project's Library is still made (what is in it is still checked), but Library. means the
                        // library's.
                        if (current == ProjectRoot && part.Text == LibraryRoot.Name)
                            script.Diagnostics.Error("Library is the bundled OSTW library's namespace: pick another name", part.Range);
                        else
                            current.Children.Add(part.Text, child);
                    }
                    current = child;

                    var location = script.GetLocation(part.Range);
                    current.DeclaredAt.Add(location);
                    script.AddToken(part.Range, SemanticTokenType.Namespace, TokenModifier.Declaration);
                    script.Elements.AddDeclarationCall(current, new DeclarationCall(part.Range, true));
                }
                _bySyntax[syntax] = current;

                if (syntax.MetaComment is not null && current.Description is null)
                    current.Description = ParsedMetaComment.FromMetaComment(syntax.MetaComment)?.Description;
            }
        }

        // The hovers once every namespace is made (a description can be written on any of its namespace lines).
        foreach (var script in scripts)
            foreach (var syntax in script.Context.Namespaces)
            {
                var current = _bySyntax[syntax];
                for (int i = syntax.Name.Count - 1; i >= 0 && current is not null; i--, current = current.Parent)
                    script.AddHover(syntax.Name[i].Range, current.Hover());
            }

        // Usings, once every namespace is made.
        foreach (var script in scripts)
        {
            var usings = new List<(UsingSyntax, NamespaceInfo?)>();
            foreach (var syntax in script.Context.Usings)
            {
                script.AddToken(syntax.Keyword.Range, SemanticTokenType.Keyword);
                var found = Resolve(script, RootOf(script), null, syntax.Name);
                // A namespace used twice counts once, where it is first.
                if (found is null || !usings.Any(earlier => earlier.Item2 == found))
                    usings.Add((syntax, found));
            }
            _usings[script] = usings;
        }
    }

    /// <summary>The namespace a dotted name means, from a file's top level (<paramref name="from"/> null) or from a
    /// scope: the first part is looked for around <paramref name="from"/>, each next one in the last. Colors each part,
    /// links it to its namespace and gives an error at the first part there is no namespace for.</summary>
    public NamespaceInfo? Resolve(ScriptFile script, NamespaceInfo root, Scope? from, IReadOnlyList<Token> parts)
    {
        NamespaceInfo? current = null;
        for (int i = 0; i < parts.Count; i++)
        {
            var part = parts[i];
            var next = i == 0
                ? (from is null ? FindFromRoot(root, part.Text) : Find(from, part.Text))
                : current!.Children.GetValueOrDefault(part.Text);
            if (next is null)
            {
                script.Diagnostics.Error(NotFound(i == 0 ? null : current, part.Text), part.Range);
                return null;
            }
            current = next;
            Reference(script, current, part.Range);
        }
        return current;
    }

    /// <summary>The error for a namespace that isn't there.</summary>
    public string NotFound(NamespaceInfo? inside, string name)
    {
        if (inside is not null)
            return $"There's no namespace called {name} in {inside.FullName}";
        if (name == LibraryRoot.Name && !UsesLibrary)
            return "There's no namespace called Library: the bundled library's names are there once it is imported (import \"!OSTW library/library.ostw\";)";
        return $"There's no namespace called {name}";
    }

    /// <summary>Colors a namespace's name where it is used, and links it to where it is written.</summary>
    public void Reference(ScriptFile script, NamespaceInfo info, DocRange range)
    {
        script.AddToken(range, SemanticTokenType.Namespace);
        script.AddHover(range, info.Hover());
        if (info.DeclaredAt.Count > 0)
            script.AddDefinitionLink(range, info.DeclaredAt[0]);
        script.Elements.AddDeclarationCall(info, new DeclarationCall(range, false));
    }

    /// <summary>The namespace with a name, from a file's top level: one of its own, or Library.</summary>
    NamespaceInfo? FindFromRoot(NamespaceInfo root, string name)
    {
        if (root.Children.TryGetValue(name, out var child))
            return child;
        if (!root.IsLibrary && LibraryRoot.Children.TryGetValue(name, out child))
            return child;
        return name == LibraryRoot.Name && (UsesLibrary || root.IsLibrary) ? LibraryRoot : null;
    }

    /// <summary>The namespace with a name, as code in <paramref name="from"/> sees it: one in a namespace around it
    /// (the nearest first), one at the file's top level, or Library. A using doesn't bring its namespace's namespaces.</summary>
    public NamespaceInfo? Find(Scope from, string name)
    {
        for (var scope = from; scope is not null; scope = scope.Parent)
            if (scope.Namespace is NamespaceInfo info && !scope.IsUsing && info.Children.TryGetValue(name, out var child))
                return child;
        return name == LibraryRoot.Name && UsesLibrary ? LibraryRoot : null;
    }

    /// <summary>The namespaces whose names complete at the top of an expression in <paramref name="from"/>.</summary>
    public IEnumerable<CompletionItem> Completion(Scope from)
    {
        var names = new HashSet<string>();
        // Library completes in a file, not after "Library." or "Shapes." (whose views have nothing around them).
        bool inFile = false;
        for (var scope = from; scope is not null; scope = scope.Parent)
            if (scope.Namespace is NamespaceInfo info && !scope.IsUsing)
            {
                inFile |= info.Parent is null && scope.Parent is not null;
                foreach (var child in info.Children.Values)
                    if (names.Add(child.Name))
                        yield return child.GetCompletion();
            }
        if (inFile && UsesLibrary && names.Add(LibraryRoot.Name))
            yield return LibraryRoot.GetCompletion();
    }

    /// <summary>The scope code written in a namespace of a file is in, and declares its names into.</summary>
    public Scope ScopeFor(ScriptFile script, NamespaceSyntax? syntax) =>
        ScopeFor(script, syntax is not null && _bySyntax.TryGetValue(syntax, out var info) ? info : RootOf(script));

    public Scope ScopeFor(ScriptFile script, NamespaceInfo info)
    {
        if (_views.TryGetValue((script, info), out var view))
            return view;

        view = info.Parent is null
            ? FileTop(script, info)
            : Scope.View(ScopeFor(script, info.Parent), info.Storage, info);
        _views.Add((script, info), view);
        return view;
    }

    /// <summary>A file's top level: around it, its usings (the first nearest), then the library (for a project's file),
    /// then the workshop's own names.</summary>
    Scope FileTop(ScriptFile script, NamespaceInfo root)
    {
        Scope around = root.IsLibrary ? _deltinScript.GlobalScope : LibraryView;
        if (_usings.TryGetValue(script, out var usings))
            for (int i = usings.Count - 1; i >= 0; i--)
                if (usings[i].Namespace is NamespaceInfo used && used != root)
                    around = Scope.View(around, used.Storage, used, isUsing: true);
        return Scope.View(around, root.Storage, root);
    }

    /// <summary>The library's names, as a project's files see them.</summary>
    Scope LibraryView => _libraryView ??= Scope.View(_deltinScript.GlobalScope, LibraryRoot.Storage, LibraryRoot);

    /// <summary>What declares a function or a property's set written in a namespace of a file.</summary>
    public IScopeHandler HandlerFor(ScriptFile script, NamespaceSyntax? syntax)
    {
        var scope = ScopeFor(script, syntax);
        if (!_handlers.TryGetValue(scope, out var handler))
            _handlers.Add(scope, handler = new NamespaceScopeHandler(scope));
        return handler;
    }

    /// <summary>The namespace an item at the top of a file (an event, a function...) is written in, by its syntax: the
    /// file's top level when it isn't in one. Null for anything else (a class's method).</summary>
    public NamespaceInfo? NamespaceOf(object syntax)
    {
        if (_itemNamespaces is null)
        {
            _itemNamespaces = new(ReferenceEqualityComparer.Instance);
            foreach (var script in _scripts)
                foreach (var item in script.Context.RootItems)
                    if (item.Syntax is object node)
                        _itemNamespaces[node] = item.Namespace is not null && _bySyntax.TryGetValue(item.Namespace, out var info) ? info : RootOf(script);
        }
        return _itemNamespaces.GetValueOrDefault(syntax);
    }

    /// <summary>
    /// For the editor: the namespace an item is in, as code writes it before the item's name ("Shapes"), or null for one
    /// written by its name alone anywhere: at a project's top level, or the library's (whose names a project sees without
    /// Library. unless it has its own).
    /// </summary>
    public string? EditorNamespace(object syntax) => NamespaceOf(syntax) is NamespaceInfo info && info.FullName.Length > 0 && info != LibraryRoot
        ? info.FullName : null;

    /// <summary>For the editor: whether an item is the library's.</summary>
    public bool InLibrary(object syntax) => NamespaceOf(syntax)?.IsLibrary == true;

    /// <summary>Every namespace of the project and the library, by its whole name, with the file and line of where it is
    /// first written: for the editor's using dialog and its wording of Shapes.Name.</summary>
    public IEnumerable<(string Name, string? File, int Line, bool Library)> AllNamespaces()
    {
        var found = new List<(string, string?, int, bool)>();
        void Add(NamespaceInfo info)
        {
            var at = info.DeclaredAt.FirstOrDefault();
            found.Add((info.FullName, at?.uri.LocalPath, at?.range.Start.Line ?? 0, info.IsLibrary));
            foreach (var child in info.Children.Values)
                Add(child);
        }
        foreach (var child in ProjectRoot.Children.Values)
            Add(child);
        if (UsesLibrary)
        {
            found.Add((LibraryRoot.FullName, null, 0, true));
            foreach (var child in LibraryRoot.Children.Values)
                Add(child);
        }
        return found;
    }

    /// <summary>The namespace whose names <paramref name="scope"/> declares into (for a name with its namespace).</summary>
    public static string QualifiedName(Scope scope, string name)
    {
        for (var current = scope; current is not null; current = current.Parent)
            if (current.Namespace is NamespaceInfo info)
                return info.FullName.Length == 0 ? name : info.FullName + "." + name;
        return name;
    }

    /// <summary>
    /// Once everything is declared: warns about usings of a file that bring the same name (the first using's wins), and
    /// namespaces whose name is also a type's, a variable's or a function's around them (Shapes.X would read that).
    /// </summary>
    public void CheckNames(IEnumerable<ScriptFile> scripts)
    {
        foreach (var script in scripts)
        {
            if (_usings.TryGetValue(script, out var usings))
                for (int later = 1; later < usings.Count; later++)
                {
                    if (usings[later].Namespace is not NamespaceInfo laterNamespace)
                        continue;
                    for (int earlier = 0; earlier < later; earlier++)
                    {
                        if (usings[earlier].Namespace is not NamespaceInfo earlierNamespace || earlierNamespace == laterNamespace)
                            continue;
                        var shared = SharedNames(earlierNamespace, laterNamespace);
                        if (shared.Count == 0)
                            continue;
                        string first = shared[0];
                        script.Diagnostics.Warning(
                            $"{Join(shared)} {(shared.Count == 1 ? "is" : "are")} in both {earlierNamespace.FullName} and {laterNamespace.FullName}: " +
                            $"here {(shared.Count == 1 ? "it means" : "they mean")} {earlierNamespace.FullName}'s (its using comes first). Write {laterNamespace.FullName}.{first} for the other",
                            usings[later].Syntax.Range);
                    }
                }

            foreach (var syntax in script.Context.Namespaces)
            {
                if (!_bySyntax.TryGetValue(syntax, out var info) || info.Parent is null || syntax.Name.Count == 0)
                    continue;
                var around = ScopeFor(script, info.Parent);
                string? kind = around.TypesFromName(info.Name).Length > 0 ? "a type"
                    : around.GetAllVariables(info.Name, false).FirstOrDefault() switch
                    {
                        null => null,
                        MethodGroup => "a function",
                        _ => "a variable"
                    };
                if (kind is not null)
                    script.Diagnostics.Warning($"{info.Name} is also the name of {kind} here, so {info.Name}.Something reads that {kind[2..]}: pick another name for the namespace", syntax.Name[^1].Range);
            }
        }
    }

    /// <summary>The names two namespaces both have: types, variables, and functions with the same parameter types.</summary>
    List<string> SharedNames(NamespaceInfo first, NamespaceInfo second)
    {
        var shared = new List<string>();
        void Add(string name) { if (!shared.Contains(name)) shared.Add(name); }

        foreach (var type in first.Storage.Types)
            if (second.Storage.HasTypeNamed(type.Name))
                Add(type.Name);
        foreach (var variable in first.Storage.Variables)
            if (second.Storage.HasVariableNamed(variable.Name))
                Add(variable.Name);
        foreach (var method in first.Storage.Methods)
            foreach (var other in second.Storage.MethodsNamed(method.Name))
                if (SameParameters(method, other))
                    Add(method.Name);
        return shared;
    }

    bool SameParameters(IMethod method, IMethod other)
    {
        if (method.Parameters.Length != other.Parameters.Length)
            return false;
        for (int i = 0; i < method.Parameters.Length; i++)
            if (!CodeTypeHelpers.AreEqual(method.Parameters[i].GetCodeType(_deltinScript), other.Parameters[i].GetCodeType(_deltinScript)))
                return false;
        return true;
    }

    static string Join(List<string> names) => names.Count switch
    {
        1 => names[0],
        2 => names[0] + " and " + names[1],
        3 => names[0] + ", " + names[1] + " and " + names[2],
        _ => names[0] + ", " + names[1] + " and " + (names.Count - 2) + " more"
    };
}

/// <summary>Declares a file's functions and properties into the namespace they are written in, as DeltinScript did into
/// RulesetScope.</summary>
class NamespaceScopeHandler(Scope scope) : IScopeHandler
{
    public Scope GetObjectBasedScope() => scope;
    public Scope GetStaticBasedScope() => scope;
    public void AddObjectBasedScope(IMethod function) => scope.AddNativeMethod(function);
    public void AddStaticBasedScope(IMethod function) => scope.AddNativeMethod(function);
    public void AddObjectBasedScope(IVariableInstance variable) => scope.AddNativeVariable(variable);
    public void AddStaticBasedScope(IVariableInstance variable) => scope.AddNativeVariable(variable);
    public IMethod? GetOverridenFunction(DeltinScript deltinScript, FunctionOverrideInfo functionOverloadInfo) => null;
    public IVariableInstance? GetOverridenVariable(string variableName) => null;
    public void CheckConflict(ParseInfo parseInfo, CheckConflict identifier, DocRange range) => scope.CheckConflict(parseInfo, identifier, range);
}

/// <summary>A namespace's name in an expression, before a dot: Shapes in <c>Shapes.Draw()</c>. Not a value: what comes
/// after the dot is read in the namespace's names.</summary>
public class NamespaceExpression(NamespaceInfo info) : IExpression
{
    public NamespaceInfo Namespace { get; } = info;
    public Scope ReturningScope() => Namespace.Members;
    public CodeType? Type() => null;
    public IWorkshopTree? Parse(ActionSet actionSet) => null;
}
