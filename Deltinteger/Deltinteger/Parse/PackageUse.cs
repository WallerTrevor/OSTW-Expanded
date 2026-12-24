#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Deltin.Deltinteger.Compiler;

namespace Deltin.Deltinteger.Parse;

/// <summary>
/// A build's use of packages (Packages.cs). The imports of "@name" are found through the project's packages; each import
/// of a package's file is kept, and a package's import of another package's is checked: a package uses only packages
/// of its own layer or below, and lists those it uses in its [dependencies]. After the build, each package imported is
/// measured: the files of it the build imports, compiled on their own with the build's symbols and maps, less what the
/// files of other packages they import cost on their own. That is what importing it adds, checked against the [cost]
/// its package.toml states and shown on the import's hover. A project without packages has none of this: nothing is
/// read and nothing changes.
/// </summary>
public sealed class PackageUse
{
    readonly DeltinScript script;
    readonly string? dsToml;
    readonly IDictionary<string, object>? table;
    readonly string projectFolder;
    readonly bool measuring;
    ProjectPackages? packages;
    readonly HashSet<string> failedImports = new(StringComparer.Ordinal);

    /// <summary>An import that reaches a package's file, or is in one.</summary>
    public sealed record PackageImport(ScriptFile From, DocRange Range, string Path, ChosenPackage? FromPackage, ChosenPackage? Package, bool ByName);

    /// <summary>The project's packages: none until ds.toml lists some or a file imports one with @.</summary>
    public ProjectPackages? Packages => packages;
    /// <summary>Each import that reaches a package's file or is in one, in the order the compiler read them.</summary>
    public List<PackageImport> Imports { get; } = new();
    /// <summary>What importing each package adds (by name), or why it couldn't be measured.</summary>
    public Dictionary<string, (PackageCost? Cost, string? Problem)> Costs { get; } = new(StringComparer.Ordinal);
    /// <summary>What is wrong with what each package costs in this build (told on its import too), by name.</summary>
    public Dictionary<string, string> CostProblems { get; } = new(StringComparer.Ordinal);

    public PackageUse(DeltinScript script, TranslateSettings settings, Uri entry)
    {
        this.script = script;
        dsToml = script.SettingsSource?.LocalPath;
        table = script.Settings.Packages;
        projectFolder = dsToml is not null ? Path.GetDirectoryName(dsToml)! : Path.GetDirectoryName(entry.LocalPath) ?? Directory.GetCurrentDirectory();
        // A package's cost is measured, and its problems told, by the build that makes the workshop code only.
        measuring = settings.MeasuringPackage || settings.TestBuild;
        packages = settings.Packages ?? (table is not null ? ProjectPackages.For(dsToml, table, projectFolder) : null);
    }

    /// <summary>The file an import names: a package's for "@…", else the path as it always was. Null, with the problem
    /// when there is one, when it names none.</summary>
    public string? Resolve(string text, string referencingPath, out string? problem)
    {
        problem = null;
        if (!text.StartsWith('@'))
            return Extras.CombinePathWithDotNotation(referencingPath, text);
        packages ??= ProjectPackages.For(dsToml, table, projectFolder);
        string? path = packages.ImportPath(text, out problem, out _);
        if (path is null)
        {
            int slash = text.IndexOfAny(['/', '\\']);
            failedImports.Add(slash < 0 ? text[1..] : text[1..slash]);
        }
        return path;
    }

    /// <summary>After an import is read: kept when it reaches a package or is in one, and checked.</summary>
    public void Imported(ScriptFile from, DocRange range, string text, string path)
    {
        if (packages is null) return;
        var fromPackage = packages.PackageOf(from.Uri.LocalPath);
        var package = packages.PackageOf(path);
        bool byName = text.StartsWith('@');
        if (fromPackage is not null || package is not null)
            Imports.Add(new PackageImport(from, range, path, fromPackage, package, byName));

        if (byName && fromPackage is null && package is not null && !package.Declared)
            from.Diagnostics.Warning($"{package.Name} isn't in ds.toml's [packages], so its version isn't checked or locked: add {package.Name} = \"{Suggested(package)}\" there", range);
        if (fromPackage is not null && package is not null && fromPackage != package && !fromPackage.Manifest.Dependencies.Any(dependency => dependency.Name == package.Name))
        {
            // One it lists is checked where the package is imported (ProjectPackages.Resolve); one it doesn't, here.
            if (package.Layer > fromPackage.Layer)
                from.Diagnostics.Error(ProjectPackages.LayerProblem(fromPackage, package), range);
            else
                from.Diagnostics.Warning($"{fromPackage.Name} uses {package.Name} without listing it in its package.toml's [dependencies], so the version it needs isn't checked: add {package.Name} = \"{Suggested(package)}\" there", range);
        }
        // A file of another copy of a package the build uses: both copies would be compiled.
        if (package is null && !byName && packages.FoundPackageOf(path) is FoundPackage other && packages.Chosen.TryGetValue(other.Name, out var used) && used.Found != other)
            from.Diagnostics.Warning($"This is a file of {other.Title} ({other.WhereInWords}), but the project builds with {used.Title} ({used.Found.WhereInWords}): import it as \"@{other.Name}/{Path.GetRelativePath(other.Folder, path).Replace('\\', '/')}\"", range);
    }

    /// <summary>The versions to suggest asking for: those that keep the one used, "^1.4".</summary>
    static string Suggested(ChosenPackage package) => $"^{package.Version.Major}.{package.Version.Minor}";

    /// <summary>After the imports are read: the problems of the project's packages, each on the line importing it from the
    /// project (else a package), else at the top of the entry file.</summary>
    public void ReportResolution(Uri entry)
    {
        if (packages is null || measuring) return;
        var entryDiagnostics = script.Diagnostics.FromUri(entry);
        foreach (var (error, message) in packages.Problems)
            Report(entryDiagnostics, error, message, DocRange.Zero);
        foreach (var (name, failure) in packages.Failures)
            if (!failedImports.Contains(name))
                entryDiagnostics.Error(failure, DocRange.Zero);
        foreach (var package in packages.Chosen.Values.OrderBy(package => package.Name, StringComparer.Ordinal))
        {
            var (diagnostics, range) = Where(package, entryDiagnostics);
            foreach (var (error, message) in package.Problems)
                Report(diagnostics, error, message, range);
        }
    }

    (FileDiagnostics Diagnostics, DocRange Range) Where(ChosenPackage package, FileDiagnostics entryDiagnostics)
    {
        var import = Imports.FirstOrDefault(found => found.Package == package && found.FromPackage is null)
            ?? Imports.FirstOrDefault(found => found.Package == package && found.FromPackage != package);
        return import is null ? (entryDiagnostics, DocRange.Zero) : (import.From.Diagnostics, import.Range);
    }

    static void Report(FileDiagnostics diagnostics, bool error, string message, DocRange range)
    {
        if (error) diagnostics.Error(message, range);
        else diagnostics.Warning(message, range);
    }

    static readonly ConcurrentDictionary<string, (PackageCost? Cost, string? Problem)> measured = new();

    /// <summary>After the build: measures what importing each package adds, checks it against what it states, and puts
    /// what each package is and costs on the hover of its imports.</summary>
    public void Finish(TranslateSettings settings, Uri entry)
    {
        if (packages is null || measuring) return;
        if (!settings.AnalyzeOnly)
        {
            var entryDiagnostics = script.Diagnostics.FromUri(entry);
            foreach (var package in packages.Chosen.Values.OrderBy(package => package.Name, StringComparer.Ordinal))
            {
                var entries = Imports.Where(import => import.Package == package && import.FromPackage != package).Select(import => import.Path)
                    .Distinct().OrderBy(path => path, StringComparer.Ordinal).ToList();
                // Not imported, or with errors of its own in this build, which are told already.
                if (entries.Count == 0 || HasErrors(package)) continue;
                var outside = Imports.Where(import => import.FromPackage == package && import.Package != package).Select(import => import.Path)
                    .Distinct().OrderBy(path => path, StringComparer.Ordinal).ToList();
                string key = string.Join("\n", new[] { package.Title, package.Found.Hash, "imports:" }.Concat(entries).Append("outside:").Concat(outside)
                    .Append("build:" + Newtonsoft.Json.JsonConvert.SerializeObject(script.Settings.ForPackageCost()))
                    .Concat(packages.Chosen.Values.OrderBy(other => other.Name, StringComparer.Ordinal).Select(other => other.Title + " " + other.Found.Hash)));
                var result = measured.GetOrAdd(key, _ => Measure(entries, outside));
                Costs[package.Name] = result;
                if (CostProblem(package, result) is string problem)
                {
                    CostProblems[package.Name] = problem;
                    var (diagnostics, range) = Where(package, entryDiagnostics);
                    diagnostics.Warning(problem, range);
                }
            }
        }
        foreach (var import in Imports.Where(import => import.ByName && import.Package is not null))
            import.From.AddHover(import.Range, Hover(import.Package!));
    }

    /// <summary>Whether a package has errors in this build: its own (a layer it can't use), or in its files.</summary>
    bool HasErrors(ChosenPackage package) =>
        package.Problems.Any(problem => problem.Error) || script.Diagnostics.GetPublishDiagnostics().Any(file =>
            file.Diagnostics.Any(diagnostic => diagnostic.Severity == OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity.Error) &&
            packages!.PackageOf(file.Uri.ToUri().LocalPath) == package);

    (PackageCost? Cost, string? Problem) Measure(List<string> entries, List<string> outside)
    {
        var (cost, problem) = CompileAlone(entries);
        if (cost is null || outside.Count == 0) return (cost, problem);
        var (usedCost, usedProblem) = CompileAlone(outside);
        if (usedCost is null) return (null, "the files of other packages it imports have errors when compiled on their own: " + usedProblem);
        return (cost.Less(usedCost), null);
    }

    /// <summary>Compiles files on their own, with the build's settings and packages, and counts what they add.</summary>
    (PackageCost? Cost, string? Problem) CompileAlone(List<string> files)
    {
        if (files.Any(file => file.Contains('"')))
            return (null, "a path of its files has a \" in it, which an import can't name");
        var uri = new Uri(Path.Combine(Path.GetTempPath(), "ostw-package-cost", "measure.ostw"));
        string text = string.Concat(files.Select(file => "import \"" + file + "\";\n"));
        var diagnostics = new Diagnostics();
        DeltinScript alone;
        try
        {
            alone = new DeltinScript(new TranslateSettings(uri, diagnostics, new MultiSourceFileGetter([new StaticFileGetter(uri, text), script.Files]))
            {
                SourcedSettings = new(script.SettingsSource, script.Settings.ForPackageCost()),
                Packages = packages,
                MeasuringPackage = true
            });
        }
        catch (Exception ex)
        {
            return (null, "compiling it on its own failed: " + ex.Message);
        }
        foreach (var file in diagnostics.GetPublishDiagnostics())
            foreach (var diagnostic in file.Diagnostics)
                if (diagnostic.Severity == OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity.Error)
                    return (null, $"its files have errors when compiled on their own: {diagnostic.Message} ({Path.GetFileName(file.Uri.ToUri().LocalPath)}, line {diagnostic.Range.Start.Line + 1})");
        if (alone.WorkshopCode is null || alone.WorkshopCode.StartsWith("An exception was thrown"))
            return (null, "compiling it on its own failed");
        int globals = alone.VarCollection.Count(true), players = alone.VarCollection.Count(false);
        return (new PackageCost(alone.WorkshopRules.Count, globals + players, alone.SubroutineCollection.Count, alone.ElementCount)
        {
            GlobalVariables = globals,
            PlayerVariables = players
        }, null);
    }

    /// <summary>What is wrong with what a package costs: it can't be measured, a std package adds something, it doesn't
    /// state its cost, or it adds more than it states. None when it is as it states.</summary>
    static string? CostProblem(ChosenPackage package, (PackageCost? Cost, string? Problem) result)
    {
        if (result.Cost is not PackageCost cost)
            return $"What {package.Name} costs can't be measured: {result.Problem}";
        if (package.Layer == PackageLayer.Std)
            return cost.IsZero ? null : $"{package.Name} is a std package, which adds nothing until its code is used, but importing it adds {cost.Describe()} in this build: a package with rules or variables of its own is a systems package";
        if (package.Manifest.Cost is not PackageCost stated)
            return $"{package.Name} doesn't state its cost: add [cost] to its package.toml. Importing it adds {cost.Describe()} in this build: rules = {cost.Rules}, variables = {cost.Variables}, subroutines = {cost.Subroutines}, elements = {cost.Elements}";
        if (cost.Over(stated) is { Count: > 0 } over)
            return $"{package.Name} states it adds at most {stated.Describe()}, but importing it adds {string.Join(", ", over)} in this build: update [cost] in its package.toml";
        return null;
    }

    MarkupBuilder Hover(ChosenPackage package)
    {
        var hover = new MarkupBuilder().Add($"**{package.Name}** {package.Version} · {PackageLayers.Name(package.Layer)} package: {PackageLayers.Meaning(package.Layer)}");
        if (package.Manifest.Description is string description && description.Length > 0)
            hover.NewSection().Add(description);
        string lockState = package.LockState switch
        {
            PackageLockState.Locked => "locked in ds.lock",
            PackageLockState.Changed => "changed since it was locked in ds.lock",
            PackageLockState.OtherVersion => $"ds.lock has {package.LockedVersion}",
            PackageLockState.NotLocked => "not in ds.lock yet",
            _ => "not locked"
        };
        hover.NewSection().Add($"{char.ToUpperInvariant(package.Found.WhereInWords[0])}{package.Found.WhereInWords[1..]} · {lockState}");
        if (Costs.TryGetValue(package.Name, out var result))
        {
            string stated = package.Manifest.Cost is PackageCost statedCost ? $" It states at most {statedCost.Describe()}." : " It doesn't state its cost.";
            hover.NewSection().Add(result.Cost is PackageCost cost
                ? $"Importing it adds {cost.Describe()} in this build.{stated} Calls to its code cost what they compile to, where they are."
                : $"What it costs can't be measured: {result.Problem}");
        }
        else if (package.Manifest.Cost is PackageCost statedOnly)
            hover.NewSection().Add($"It states it adds at most {statedOnly.Describe()}.");
        if (package.Uses.Count > 0)
            hover.NewSection().Add("Uses " + string.Join(", ", package.Uses.Select(used => used.Title)) + ".");
        return hover;
    }
}
