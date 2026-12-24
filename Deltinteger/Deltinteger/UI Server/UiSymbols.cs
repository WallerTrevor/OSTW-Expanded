#nullable enable
using System;
using Deltin.Deltinteger.Parse.Settings;
using Deltin.Deltinteger.Compiler.Parse;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Deltin.Deltinteger.LanguageServer.Settings;
using Deltin.Deltinteger.Parse;

namespace Deltin.Deltinteger.Ui;

/// <summary>
/// Finds everything that refers to a name (a variable, an enum or one of its values...), for the editor's rename
/// and its "used in" checks. It asks the compiler, not a text search, so only real uses are found.
/// <para>A file can be part of several modes: a shared core imported by every map. A name in it is looked up in
/// every mode of the project folder that imports the file, so a rename made from one map does not break another.</para>
/// </summary>
static class UiSymbols
{
    static readonly string[] ScriptExtensions = [".ostw", ".del", ".workshop"];

    public static bool IsScript(string path) => ScriptExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    /// <summary>Import lists already worked out, by file. Reused while the file's text is unchanged.</summary>
    static readonly Dictionary<string, (string text, ParserSettings parser, string[] imports)> importCache = new();

    /// <param name="file">The file the name is in.</param>
    /// <param name="line">Where the name is (counted from 0).</param>
    /// <param name="character">Where the name is on its line (counted from 0).</param>
    /// <param name="buffers">The editor's text for the files it has open (full path to text), used instead of the files on disk.</param>
    /// <param name="preferredEntry">The file the editor compiles, picked first to stand for its mode.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="projectFiles">Every file in the project folder.</param>
    public static object Find(string file, int line, int character, Dictionary<string, string> buffers, string? preferredEntry,
        string projectRoot, IEnumerable<string> projectFiles, DsTomlSettings build, Uri? buildSource = null)
    {
        var stopwatch = Stopwatch.StartNew();
        var (entries, fileGetter) = Modes(file, buffers, preferredEntry, projectFiles, build);

        string? name = null;
        var links = new Dictionary<string, (string path, DocRange range, bool declaration)>();
        var searched = new List<string>();
        foreach (var entry in entries)
        {
            var script = new DeltinScript(new TranslateSettings(new Uri(entry), new Diagnostics(), fileGetter) { AnalyzeOnly = true, SourcedSettings = new(buildSource, build) });
            searched.Add(entry);
            var key = script.ScriptFromUri(new Uri(file))?.Elements.KeyFromPosition(new DocPos(line, character)).key;
            if (key is null) continue;
            name ??= key.Name;
            foreach (var link in script.GetComponent<SymbolLinkComponent>().CallsFromDeclaration(key))
            {
                string path = link.Location.uri.LocalPath;
                var range = link.Location.range;
                string id = $"{path}\n{range.Start.Line}:{range.Start.Character}-{range.End.Line}:{range.End.Character}";
                bool declaration = link.IsDeclaration || (links.TryGetValue(id, out var known) && known.declaration);
                links[id] = (path, range, declaration);
            }
        }

        // Check each place really is the name: a rename must only ever replace the name itself.
        var result = new List<object>();
        var files = new Dictionary<string, object>();
        var outside = new SortedSet<string>();
        var unexpected = new List<string>();
        foreach (var (path, range, declaration) in links.Values.OrderBy(link => link.path, StringComparer.Ordinal)
            .ThenBy(link => link.range.Start.Line).ThenBy(link => link.range.Start.Character))
        {
            string text;
            if (!IsInside(path, projectRoot)) outside.Add(path);
            if (buffers.TryGetValue(path, out var bufferText)) text = bufferText;
            else
            {
                var read = ReadText(path);
                text = read.text;
                if (IsInside(path, projectRoot) && !files.ContainsKey(path)) files[path] = new { text = read.text, bom = read.bom };
            }
            string? found = Slice(text, range);
            if (found != name) unexpected.Add($"{Path.GetFileName(path)} line {range.Start.Line + 1}: \"{found}\"");
            result.Add(new
            {
                path,
                r = new[] { range.Start.Line, range.Start.Character, range.End.Line, range.End.Character },
                decl = declaration ? true : (bool?)null,
                line = LineText(text, range.Start.Line)
            });
        }

        return new
        {
            found = name is not null,
            name,
            links = result,
            files,
            outside,
            unexpected,
            searched,
            milliseconds = stopwatch.ElapsedMilliseconds
        };
    }

    /// <summary>
    /// The compiler's errors and warnings in every mode of the project that imports <paramref name="file"/>, reading
    /// the editor's open files (<paramref name="buffers"/>) instead of the files on disk. The editor uses it to check
    /// a change before making it: adding a field to a struct finds every value of the struct that then lacks it.
    /// <para>A project file that is not open and has a problem comes back in <c>files</c> with its text, so the
    /// editor can change it.</para>
    /// </summary>
    public static object Diagnose(string file, Dictionary<string, string> buffers, string? preferredEntry,
        string projectRoot, IEnumerable<string> projectFiles, DsTomlSettings build, Uri? buildSource = null)
    {
        var stopwatch = Stopwatch.StartNew();
        var (entries, fileGetter) = Modes(file, buffers, preferredEntry, projectFiles, build);

        // A problem in a shared file shows up once per mode that imports it: keep one.
        var problems = new Dictionary<string, (string path, DocRange range, string message, string severity)>();
        foreach (var entry in entries)
        {
            var diagnostics = new Diagnostics();
            _ = new DeltinScript(new TranslateSettings(new Uri(entry), diagnostics, fileGetter) { AnalyzeOnly = true, SourcedSettings = new(buildSource, build) });
            foreach (var published in diagnostics.GetPublishDiagnostics())
            {
                string path = published.Uri.ToUri().LocalPath;
                foreach (var diagnostic in published.Diagnostics)
                {
                    var range = diagnostic.Range;
                    string id = $"{path}\n{range.Start.Line}:{range.Start.Character}-{range.End.Line}:{range.End.Character}\n{diagnostic.Message}";
                    problems.TryAdd(id, (path, range, diagnostic.Message, (diagnostic.Severity?.ToString() ?? "Error").ToLowerInvariant()));
                }
            }
        }

        var files = new Dictionary<string, object>();
        foreach (var path in problems.Values.Select(problem => problem.path).Distinct())
        {
            if (buffers.ContainsKey(path) || !IsInside(path, projectRoot) || !File.Exists(path)) continue;
            var read = ReadText(path);
            files[path] = new { text = read.text, bom = read.bom };
        }

        return new
        {
            diagnostics = problems.Values.OrderBy(problem => problem.path, StringComparer.Ordinal)
                .ThenBy(problem => problem.range.Start.Line).ThenBy(problem => problem.range.Start.Character)
                .Select(problem => new
                {
                    file = problem.path,
                    message = problem.message,
                    severity = problem.severity,
                    r = new[] { problem.range.Start.Line, problem.range.Start.Character, problem.range.End.Line, problem.range.End.Character }
                }),
            files,
            searched = entries,
            milliseconds = stopwatch.ElapsedMilliseconds
        };
    }

    /// <summary>
    /// The modes to look in (every starting point of the project whose imports reach <paramref name="file"/>), and
    /// a file reader that gives the editor's open files before the files on disk.
    /// </summary>
    static (List<string> entries, IFileGetter fileGetter) Modes(string file, Dictionary<string, string> buffers,
        string? preferredEntry, IEnumerable<string> projectFiles, DsTomlSettings build)
    {
        string Text(string path) => buffers.TryGetValue(path, out var text) ? text : ReadText(path).text;
        var scripts = projectFiles.Where(IsScript).ToList();
        if (!scripts.Contains(file)) scripts.Add(file);
        var entries = EntriesReaching(file, scripts, Text, preferredEntry, ParserSettings.ForSymbols(build.Symbols));

        var sources = new List<IFileGetter>();
        foreach (var buffer in buffers)
            sources.Add(new StaticFileGetter(new Uri(buffer.Key), buffer.Value));
        sources.Add(new LsFileGetter(null, new DefaultSettingsResolver()));
        return (entries, new MultiSourceFileGetter(sources.ToArray()));
    }

    /// <summary>
    /// The files to compile so that every mode containing <paramref name="file"/> is covered. Files that import each
    /// other in a circle (a map's index imports its files, and they import the index back) count as one mode; a mode
    /// is a group that no other project file imports. One file stands for each group that reaches the file.
    /// </summary>
    public static List<string> EntriesReaching(string file, List<string> scripts, Func<string, string> text, string? preferredEntry, ParserSettings? parser = null)
    {
        var known = new HashSet<string>(scripts);
        var imports = scripts.ToDictionary(path => path, path => Imports(path, text(path), parser).Where(known.Contains).ToArray());

        // Group files that reach each other (Tarjan's strongly connected components).
        var group = new Dictionary<string, int>();
        var order = new Dictionary<string, int>();
        var low = new Dictionary<string, int>();
        var stack = new Stack<string>();
        var onStack = new HashSet<string>();
        int counter = 0, groups = 0;
        void Visit(string start)
        {
            // Iterative, so a long chain of imports cannot overflow the call stack.
            var work = new Stack<(string path, int next)>();
            work.Push((start, 0));
            order[start] = low[start] = counter++;
            stack.Push(start);
            onStack.Add(start);
            while (work.Count > 0)
            {
                var (path, next) = work.Pop();
                if (next < imports[path].Length)
                {
                    work.Push((path, next + 1));
                    string target = imports[path][next];
                    if (!order.ContainsKey(target))
                    {
                        order[target] = low[target] = counter++;
                        stack.Push(target);
                        onStack.Add(target);
                        work.Push((target, 0));
                    }
                    else if (onStack.Contains(target)) low[path] = Math.Min(low[path], order[target]);
                    continue;
                }
                if (low[path] == order[path])
                {
                    string member;
                    do
                    {
                        member = stack.Pop();
                        onStack.Remove(member);
                        group[member] = groups;
                    } while (member != path);
                    groups++;
                }
                if (work.Count > 0)
                {
                    var parent = work.Peek().path;
                    low[parent] = Math.Min(low[parent], low[path]);
                }
            }
        }
        foreach (var path in scripts)
            if (!order.ContainsKey(path)) Visit(path);

        // Groups that another group imports are not modes of their own.
        var imported = new HashSet<int>();
        foreach (var (path, targets) in imports)
            foreach (var target in targets)
                if (group[target] != group[path]) imported.Add(group[target]);

        // The groups whose imports reach the file.
        var reaches = new Dictionary<string, bool>();
        bool Reaches(string start)
        {
            var seen = new HashSet<string> { start };
            var pending = new Stack<string>();
            pending.Push(start);
            while (pending.Count > 0)
            {
                var path = pending.Pop();
                if (path == file) return true;
                foreach (var target in imports[path])
                    if (seen.Add(target)) pending.Push(target);
            }
            return false;
        }

        var entries = new List<string>();
        foreach (var members in scripts.GroupBy(path => group[path]))
        {
            if (imported.Contains(members.Key)) continue;
            var candidates = members.ToList();
            if (!Reaches(candidates[0])) continue;
            // The file the editor compiles, else an index or main file, else the shortest path.
            string pick = candidates.FirstOrDefault(path => path == preferredEntry)
                ?? candidates.Where(path => Path.GetFileNameWithoutExtension(path).ToLowerInvariant() is "index" or "main")
                    .OrderBy(path => path.Length).FirstOrDefault()
                ?? candidates.OrderBy(path => path.Length).ThenBy(path => path, StringComparer.Ordinal).First();
            entries.Add(pick);
        }
        // The editor's own entry first, so its answer comes first.
        return entries.OrderBy(path => path == preferredEntry ? 0 : 1).ToList();
    }

    /// <summary>The file a package's import names ("@name", Parse/Packages.cs): set by the server, for its project.</summary>
    public static Func<string, string?>? PackageImports;

    /// <summary>The scripts a file imports, as full paths, the way the compiler resolves them.</summary>
    public static string[] Imports(string path, string text, ParserSettings? parser = null)
    {
        // An import inside an #if counts in the builds that compile it (Directives.cs).
        parser ??= ParserSettings.Default;
        lock (importCache)
            if (importCache.TryGetValue(path, out var cached) && cached.text == text && cached.parser.Equals(parser))
                return cached.imports;

        var found = new List<string>();
        var document = new Document(new Uri(path), text, parser);
        var rootItems = document.ParseResult?.Syntax?.RootItems;
        if (rootItems is not null)
            RootElement.Iter(rootItems, import: import =>
            {
                if (!import.File || import.Identifier is not null) return;
                string written = import.File.Text.RemoveQuotes();
                string? resolved = written.StartsWith('@') ? PackageImports?.Invoke(written) : Extras.CombinePathWithDotNotation(path, written);
                if (resolved is not null && ScriptExtensions.Contains(Path.GetExtension(resolved).ToLowerInvariant()))
                    found.Add(resolved);
            });

        var imports = found.ToArray();
        lock (importCache)
            importCache[path] = (text, parser, imports);
        return imports;
    }

    /// <summary>A file's text without a UTF-8 byte order mark, and whether it had one.</summary>
    public static (string text, bool bom) ReadText(string file)
    {
        byte[] bytes = File.ReadAllBytes(file);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return (bom ? Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3) : Encoding.UTF8.GetString(bytes), bom);
    }

    static bool IsInside(string fullPath, string folder)
    {
        string folderWithSeparator = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(folderWithSeparator, StringComparison.Ordinal);
    }

    /// <summary>The text a range covers, or null when the range is not in the text.</summary>
    static string? Slice(string text, DocRange range)
    {
        int? start = Offset(text, range.Start.Line, range.Start.Character);
        int? end = Offset(text, range.End.Line, range.End.Character);
        return start is null || end is null || end < start ? null : text[start.Value..end.Value];
    }

    static int? Offset(string text, int line, int character)
    {
        int offset = 0;
        for (int i = 0; i < line; i++)
        {
            int next = text.IndexOf('\n', offset);
            if (next < 0) return null;
            offset = next + 1;
        }
        int lineEnd = text.IndexOf('\n', offset);
        if (lineEnd < 0) lineEnd = text.Length;
        return offset + character <= lineEnd ? offset + character : null;
    }

    static string LineText(string text, int line)
    {
        int? start = Offset(text, line, 0);
        if (start is null) return "";
        int end = text.IndexOf('\n', start.Value);
        string lineText = (end < 0 ? text[start.Value..] : text[start.Value..end]).TrimEnd('\r').Trim();
        return lineText.Length > 160 ? lineText[..160] + "…" : lineText;
    }
}
