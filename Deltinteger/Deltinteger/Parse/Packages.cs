#nullable enable

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Tomlyn;
using Tomlyn.Model;

namespace Deltin.Deltinteger.Parse;

// Packages (backlog #28): a package is a folder of OSTW code with a package.toml giving its name, its version, its
// layer and what it costs:
//
//     name = "turret-kit"
//     version = "1.4.0"
//     layer = "prefabs"              # std, systems or prefabs
//     entry = "turrets.ostw"         # what import "@turret-kit"; imports
//
//     [dependencies]
//     ostw-library = "^1.0"
//
//     [cost]                         # the most importing it adds: rules, variables, subroutines, elements
//     rules = 4
//     variables = 3
//     subroutines = 1
//     elements = 220
//
// The layers go std, then systems, then prefabs, and a package uses only packages of its own layer or below. A std
// package adds nothing until its code is used (macros, methods, structs: the OSTW library); a systems package runs on
// its own, with rules and variables of its own (pathfinding); a prefab is a ready-made piece of a game built on them.
//
// A project lists the packages it uses in ds.toml, with the versions it takes:
//
//     [packages]
//     ostw-library = "^1.0"                                      # 1.0.0 or later, before 2.0.0
//     turret-kit = { path = "../shared/turret-kit", version = "~1.4" }
//
// and its files import them by name: import "@turret-kit"; (the entry), import "@turret-kit/extra.ostw"; (a file of it).
// There is no registry and nothing is downloaded: packages are found in ds.toml's paths, in the project's packages
// folder (packages/<any folder>/package.toml, so several versions can sit side by side) and in the packages that come
// with OSTW-Expanded (Modules/OSTW library is ostw-library, its pathfinding folder pathfinding). Of the versions there,
// the newest that every requirement on it takes is used, one version of each package for the whole project.
//
// ds.lock, next to ds.toml, keeps the exact packages a build used: each one's version, where it was, and a hash of its
// files. A build takes the locked versions while they are still there and still suit ds.toml, and says when a package
// changed since it was locked, or when the lock is out of date. It is written only when asked (the editor's Packages box,
// or Deltinteger --lock): compiling never writes it.
//
// What a package costs is measured by compiling the files of it a project imports on their own, with the project's build,
// and taking away what its dependencies cost on their own (PackageUse.cs): the rules, workshop variables, subroutines and
// elements importing it adds. That is checked against the [cost] its package.toml states, which is the most it may add.

/// <summary>A package's version, major.minor.patch, compared part by part.</summary>
public readonly record struct PackageVersion(int Major, int Minor, int Patch) : IComparable<PackageVersion>
{
    public int CompareTo(PackageVersion other) =>
        Major != other.Major ? Major.CompareTo(other.Major) : Minor != other.Minor ? Minor.CompareTo(other.Minor) : Patch.CompareTo(other.Patch);

    public static bool operator <(PackageVersion left, PackageVersion right) => left.CompareTo(right) < 0;
    public static bool operator >(PackageVersion left, PackageVersion right) => left.CompareTo(right) > 0;
    public static bool operator <=(PackageVersion left, PackageVersion right) => left.CompareTo(right) <= 0;
    public static bool operator >=(PackageVersion left, PackageVersion right) => left.CompareTo(right) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}";

    /// <summary>A whole version, as a package.toml gives it: 1.4.0.</summary>
    public static PackageVersion? Parse(string text)
    {
        var parts = text.Trim().Split('.');
        if (parts.Length != 3 || !VersionRequirement.Number(parts[0], out int major) || !VersionRequirement.Number(parts[1], out int minor) ||
            !VersionRequirement.Number(parts[2], out int patch))
            return null;
        return new PackageVersion(major, minor, patch);
    }
}

/// <summary>
/// The versions a package may be: "^1.2" (also written "1.2": 1.2.0 or later, before 2.0.0), "~1.2" (before 1.3.0),
/// "=1.2.3", ">=1.2", "<2", "1.*", "*", or several of them joined by commas, all of which must hold. They work as in
/// Cargo: before 1.0.0, a new minor version is a breaking one, so "^0.3" is before 0.4.0.
/// </summary>
public sealed class VersionRequirement
{
    /// <summary>The requirement as it is written.</summary>
    public string Text { get; }
    /// <summary>The lowest version it takes, if any.</summary>
    public PackageVersion? Lowest { get; }
    /// <summary>The version it stops before, if any.</summary>
    public PackageVersion? Below { get; }

    VersionRequirement(string text, PackageVersion? lowest, PackageVersion? below)
    {
        Text = text;
        Lowest = lowest;
        Below = below;
    }

    public static readonly VersionRequirement Any = new("*", null, null);

    public bool Matches(PackageVersion version) => (Lowest is not PackageVersion lowest || version >= lowest) && (Below is not PackageVersion below || version < below);

    /// <summary>The versions it takes, in words: "1.2.0 or later, before 2.0.0".</summary>
    public string Describe()
    {
        if (Lowest is PackageVersion exact && Below is PackageVersion next && next == new PackageVersion(exact.Major, exact.Minor, exact.Patch + 1))
            return exact.ToString();
        if (Lowest is PackageVersion from && Below is PackageVersion to)
            return $"{from} or later, before {to}";
        if (Lowest is PackageVersion only)
            return $"{only} or later";
        if (Below is PackageVersion before)
            return $"any before {before}";
        return "any version";
    }

    public override string ToString() => Text;

    /// <summary>Reads a requirement, or says what is wrong with it.</summary>
    public static VersionRequirement? Parse(string text, out string? problem)
    {
        problem = null;
        string trimmed = text.Trim();
        PackageVersion? lowest = null, below = null;
        foreach (string part in trimmed.Split(','))
        {
            if (!TryRange(part.Trim(), out var from, out var to))
            {
                problem = $"\"{text}\" isn't a version requirement: write one like \"^1.2\" (1.2.0 or later, before 2.0.0), \"~1.2\" (before 1.3.0), \"=1.2.3\" or \">=1.2, <2\"";
                return null;
            }
            if (from is PackageVersion fromVersion && (lowest is not PackageVersion currentLowest || fromVersion > currentLowest)) lowest = fromVersion;
            if (to is PackageVersion toVersion && (below is not PackageVersion currentBelow || toVersion < currentBelow)) below = toVersion;
        }
        if (lowest is PackageVersion low && below is PackageVersion high && low >= high)
        {
            problem = $"\"{text}\" takes no version at all: it asks for {low} or later, but before {high}";
            return null;
        }
        return new VersionRequirement(trimmed, lowest, below);
    }

    /// <summary>The versions one comparator takes: from (included) up to before to.</summary>
    static bool TryRange(string comparator, out PackageVersion? from, out PackageVersion? to)
    {
        from = null;
        to = null;
        if (comparator == "*") return true;
        string operation = "";
        foreach (string candidate in new[] { ">=", "<=", "^", "~", "=", ">", "<" })
            if (comparator.StartsWith(candidate, StringComparison.Ordinal))
            {
                operation = candidate;
                comparator = comparator[candidate.Length..].Trim();
                break;
            }
        if (!TryPartial(comparator, out int major, out int? minor, out int? patch, out bool wildcard) || (wildcard && operation != ""))
            return false;

        var written = new PackageVersion(major, minor ?? 0, patch ?? 0);
        // The version after the last part written: 1 is followed by 2.0.0, 1.2 by 1.3.0, 1.2.3 by 1.2.4.
        var afterWritten = patch is int writtenPatch ? new PackageVersion(major, minor!.Value, writtenPatch + 1)
            : minor is int writtenMinor ? new PackageVersion(major, writtenMinor + 1, 0)
            : new PackageVersion(major + 1, 0, 0);
        switch (operation)
        {
            case "" when wildcard:
            case "=":
                from = written;
                to = afterWritten;
                return true;
            case "":
            case "^":
                // Up to the next change of the first part that isn't 0.
                from = written;
                to = major > 0 || minor is null ? new PackageVersion(major + 1, 0, 0)
                    : minor > 0 || patch is null ? new PackageVersion(0, minor.Value + 1, 0)
                    : new PackageVersion(0, 0, patch.Value + 1);
                return true;
            case "~":
                from = written;
                to = minor is int tildeMinor ? new PackageVersion(major, tildeMinor + 1, 0) : new PackageVersion(major + 1, 0, 0);
                return true;
            case ">=":
                from = written;
                return true;
            case ">":
                from = afterWritten;
                return true;
            case "<":
                to = written;
                return true;
            case "<=":
                to = afterWritten;
                return true;
        }
        return false;
    }

    /// <summary>1, 1.2, 1.2.3, 1.* or 1.2.*.</summary>
    static bool TryPartial(string text, out int major, out int? minor, out int? patch, out bool wildcard)
    {
        major = 0;
        minor = null;
        patch = null;
        wildcard = false;
        var parts = text.Split('.');
        if (parts.Length > 3) return false;
        if (parts[^1] is "*" or "x" or "X")
        {
            wildcard = true;
            parts = parts[..^1];
            if (parts.Length is 0 or > 2) return false;
        }
        if (!Number(parts[0], out major)) return false;
        if (parts.Length > 1)
        {
            if (!Number(parts[1], out int minorNumber)) return false;
            minor = minorNumber;
        }
        if (parts.Length > 2)
        {
            if (!Number(parts[2], out int patchNumber)) return false;
            patch = patchNumber;
        }
        return true;
    }

    internal static bool Number(string text, out int value)
    {
        value = 0;
        return text.Length is > 0 and <= 9 && text.All(char.IsAsciiDigit) && int.TryParse(text, out value);
    }
}

/// <summary>What a package is, from what it is built on to what it builds: a package uses only packages of its own layer
/// or below.</summary>
public enum PackageLayer
{
    /// <summary>Adds nothing until its code is used: macros, methods, structs.</summary>
    Std,
    /// <summary>Runs on its own, with rules and variables of its own.</summary>
    Systems,
    /// <summary>A ready-made piece of a game, built on the others.</summary>
    Prefabs
}

public static class PackageLayers
{
    public static string Name(PackageLayer layer) => layer switch
    {
        PackageLayer.Std => "std",
        PackageLayer.Systems => "systems",
        _ => "prefabs"
    };

    public static PackageLayer? Parse(string text) => text.Trim().ToLowerInvariant() switch
    {
        "std" => PackageLayer.Std,
        "systems" => PackageLayer.Systems,
        "prefabs" => PackageLayer.Prefabs,
        _ => null
    };

    /// <summary>What a layer is, in a few words.</summary>
    public static string Meaning(PackageLayer layer) => layer switch
    {
        PackageLayer.Std => "adds nothing until its code is used",
        PackageLayer.Systems => "runs on its own, with rules and variables of its own",
        _ => "a ready-made piece of a game"
    };
}

/// <summary>What importing a package adds to the workshop code. Variables are workshop variables, global and player.</summary>
public sealed record PackageCost(int Rules, int Variables, int Subroutines, int Elements)
{
    public static readonly PackageCost Zero = new(0, 0, 0, 0);

    /// <summary>The global and player variables among Variables, when it was measured.</summary>
    public int GlobalVariables { get; init; }
    public int PlayerVariables { get; init; }

    public bool IsZero => Rules == 0 && Variables == 0 && Subroutines == 0 && Elements == 0;

    /// <summary>"4 rules, 3 variables, 1 subroutine and 220 elements", or "nothing".</summary>
    public string Describe()
    {
        var parts = new List<string>();
        if (Rules > 0) parts.Add(Count(Rules, "rule"));
        if (Variables > 0) parts.Add(Count(Variables, "variable"));
        if (Subroutines > 0) parts.Add(Count(Subroutines, "subroutine"));
        if (Elements > 0) parts.Add(Count(Elements, "element"));
        return parts.Count == 0 ? "nothing" : parts.Count == 1 ? parts[0] : string.Join(", ", parts.Take(parts.Count - 1)) + " and " + parts[^1];
    }

    /// <summary>The parts of a measured cost over a stated one, as "51 rules (it states 40)".</summary>
    public List<string> Over(PackageCost stated)
    {
        var over = new List<string>();
        if (Rules > stated.Rules) over.Add($"{Count(Rules, "rule")} (it states {stated.Rules})");
        if (Variables > stated.Variables) over.Add($"{Count(Variables, "variable")} (it states {stated.Variables})");
        if (Subroutines > stated.Subroutines) over.Add($"{Count(Subroutines, "subroutine")} (it states {stated.Subroutines})");
        if (Elements > stated.Elements) over.Add($"{Count(Elements, "element")} (it states {stated.Elements})");
        return over;
    }

    /// <summary>This cost less another, each part no lower than 0.</summary>
    public PackageCost Less(PackageCost other) => new(
        Math.Max(0, Rules - other.Rules), Math.Max(0, Variables - other.Variables), Math.Max(0, Subroutines - other.Subroutines), Math.Max(0, Elements - other.Elements))
    {
        GlobalVariables = Math.Max(0, GlobalVariables - other.GlobalVariables),
        PlayerVariables = Math.Max(0, PlayerVariables - other.PlayerVariables)
    };

    internal static string Count(int count, string word) => count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " " + word + (count == 1 ? "" : "s");
}

/// <summary>A package a package uses, with the versions it takes.</summary>
public sealed record PackageDependency(string Name, VersionRequirement Requirement);

/// <summary>A package's package.toml.</summary>
public sealed class PackageManifest
{
    public const string FileName = "package.toml";

    /// <summary>The package's folder, as a full path.</summary>
    public string Folder { get; }
    public string File => Path.Combine(Folder, FileName);
    public string Name { get; }
    public PackageVersion Version { get; }
    public PackageLayer Layer { get; }
    /// <summary>The file import "@name"; imports, from the package's folder.</summary>
    public string? Entry { get; }
    public string? Description { get; }
    public IReadOnlyList<PackageDependency> Dependencies { get; }
    /// <summary>The most importing it adds, as it states it. A std package's is zero when it doesn't write one; none for
    /// another package that doesn't state it.</summary>
    public PackageCost? Cost { get; }
    /// <summary>What is wrong with it: a package with problems can't be used.</summary>
    public IReadOnlyList<string> Problems { get; }
    /// <summary>What it has that OSTW doesn't use: told, but the package can be used.</summary>
    public IReadOnlyList<string> Notes { get; }

    PackageManifest(string folder, string name, PackageVersion version, PackageLayer layer, string? entry, string? description,
        IReadOnlyList<PackageDependency> dependencies, PackageCost? cost, IReadOnlyList<string> problems, IReadOnlyList<string> notes)
    {
        Folder = folder;
        Name = name;
        Version = version;
        Layer = layer;
        Entry = entry;
        Description = description;
        Dependencies = dependencies;
        Cost = cost;
        Problems = problems;
        Notes = notes;
    }

    static readonly ConcurrentDictionary<string, (long Length, DateTime Written, PackageManifest Manifest)> cache = new();

    /// <summary>The package.toml in a folder, read again only when it changed.</summary>
    public static PackageManifest Read(string folder)
    {
        folder = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string file = Path.Combine(folder, FileName);
        FileInfo info;
        string text;
        try
        {
            info = new FileInfo(file);
            if (cache.TryGetValue(file, out var cached) && cached.Length == info.Length && cached.Written == info.LastWriteTimeUtc)
                return cached.Manifest;
            text = ReadText(file);
        }
        catch (Exception ex)
        {
            return Broken(folder, "its package.toml can't be read: " + ex.Message);
        }
        var manifest = Parse(folder, text);
        cache[file] = (info.Length, info.LastWriteTimeUtc, manifest);
        return manifest;
    }

    static PackageManifest Broken(string folder, string problem) =>
        new(folder, "", default, PackageLayer.Std, null, null, [], null, [problem], []);

    static readonly string[] Keys = ["name", "version", "layer", "entry", "description", "dependencies", "cost"];
    static readonly string[] CostKeys = ["rules", "variables", "subroutines", "elements"];

    /// <summary>Reads a package.toml's text.</summary>
    public static PackageManifest Parse(string folder, string text)
    {
        TomlTable model;
        try
        {
            model = Toml.ToModel(text);
        }
        catch (TomlException ex)
        {
            return Broken(folder, "its package.toml isn't valid TOML: " + FirstLine(ex.Message));
        }

        var problems = new List<string>();
        var notes = new List<string>();

        string name = model.TryGetValue("name", out var nameValue) && nameValue is string nameText ? nameText.Trim() : "";
        if (name.Length == 0)
            problems.Add("its package.toml has no name: write name = \"my-package\"");
        else if (!ProjectPackages.IsName(name))
            problems.Add($"\"{name}\" can't be a package's name: " + ProjectPackages.NameRule);

        PackageVersion version = default;
        if (!model.TryGetValue("version", out var versionValue) || versionValue is not string versionText)
            problems.Add("its package.toml has no version: write version = \"1.0.0\"");
        else if (PackageVersion.Parse(versionText) is PackageVersion parsedVersion)
            version = parsedVersion;
        else
            problems.Add($"\"{versionText}\" isn't a version: write it as major.minor.patch, like \"1.0.0\"");

        PackageLayer layer = PackageLayer.Std;
        if (!model.TryGetValue("layer", out var layerValue) || layerValue is not string layerText)
            problems.Add("its package.toml has no layer: write layer = \"std\", \"systems\" or \"prefabs\"");
        else if (PackageLayers.Parse(layerText) is PackageLayer parsedLayer)
            layer = parsedLayer;
        else
            problems.Add($"\"{layerText}\" isn't a layer: a package is std (adds nothing until its code is used), systems (runs on its own, with rules and variables of its own) or prefabs (a ready-made piece of a game)");

        string? entry = null;
        if (model.TryGetValue("entry", out var entryValue))
        {
            if (entryValue is not string entryText || entryText.Trim().Length == 0)
                problems.Add("its entry is the file import \"@name\"; imports, from the package's folder: write entry = \"main.ostw\"");
            else
            {
                entry = entryText.Trim().Replace('\\', '/');
                string entryPath = Path.GetFullPath(Path.Combine(folder, entry));
                if (!IsInside(entryPath, folder))
                    problems.Add($"its entry, {entry}, is outside the package's folder");
                else if (!System.IO.File.Exists(entryPath))
                    problems.Add($"its entry, {entry}, isn't there");
            }
        }

        string? description = model.TryGetValue("description", out var descriptionValue) && descriptionValue is string descriptionText ? descriptionText.Trim() : null;

        var dependencies = new List<PackageDependency>();
        if (model.TryGetValue("dependencies", out var dependenciesValue))
        {
            if (dependenciesValue is not TomlTable dependencyTable)
                problems.Add("its [dependencies] is a table of the packages it uses: ostw-library = \"^1.0\"");
            else
                foreach (var (dependencyName, requirementValue) in dependencyTable)
                {
                    if (!ProjectPackages.IsName(dependencyName))
                        problems.Add($"\"{dependencyName}\" in its [dependencies] can't be a package's name: " + ProjectPackages.NameRule);
                    else if (dependencyName == name)
                        problems.Add($"it lists itself in its [dependencies]");
                    else if (requirementValue is not string requirementText)
                        problems.Add($"{dependencyName} in its [dependencies] needs the versions it takes, as a string: {dependencyName} = \"^1.0\"");
                    else if (VersionRequirement.Parse(requirementText, out string? requirementProblem) is VersionRequirement requirement)
                        dependencies.Add(new PackageDependency(dependencyName, requirement));
                    else
                        problems.Add($"{dependencyName} in its [dependencies]: {requirementProblem}");
                }
        }

        PackageCost? cost = null;
        if (model.TryGetValue("cost", out var costValue))
        {
            if (costValue is not TomlTable costTable)
                problems.Add("its [cost] is a table: rules, variables, subroutines and elements");
            else
            {
                var missing = CostKeys.Where(key => !costTable.ContainsKey(key)).ToList();
                var numbers = new Dictionary<string, int>();
                foreach (string key in CostKeys)
                    if (costTable.TryGetValue(key, out var number))
                    {
                        if (number is long whole && whole >= 0 && whole <= int.MaxValue) numbers[key] = (int)whole;
                        else problems.Add($"its [cost]'s {key} is a whole number, 0 or more");
                    }
                foreach (var key in costTable.Keys.Where(key => !CostKeys.Contains(key)))
                    notes.Add($"its [cost] has {key}, which OSTW doesn't use: it reads rules, variables, subroutines and elements");
                if (missing.Count > 0)
                    problems.Add($"its [cost] needs rules, variables, subroutines and elements (it has no {string.Join(" or ", missing)})");
                else if (numbers.Count == CostKeys.Length)
                    cost = new PackageCost(numbers["rules"], numbers["variables"], numbers["subroutines"], numbers["elements"]);
            }
        }
        if (layer == PackageLayer.Std && problems.Count == 0)
        {
            if (cost is not null && !cost.IsZero)
                problems.Add("a std package adds nothing until its code is used, so its [cost] is all 0 (one with rules or variables of its own is a systems package)");
            cost ??= PackageCost.Zero;
        }

        foreach (var key in model.Keys.Where(key => !Keys.Contains(key)))
            notes.Add($"its package.toml has {key}, which OSTW doesn't use: it reads name, version, layer, entry, description, [dependencies] and [cost]");

        return new PackageManifest(folder, name, version, layer, entry, description, dependencies, cost, problems, notes);
    }

    internal static string FirstLine(string text)
    {
        string line = text.Split('\n')[0].Trim();
        return line.Length > 200 ? line[..200] + "…" : line;
    }

    internal static string ReadText(string file)
    {
        byte[] bytes = System.IO.File.ReadAllBytes(file);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        return bom ? Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3) : Encoding.UTF8.GetString(bytes);
    }

    public static bool IsInside(string fullPath, string folder)
    {
        string withSeparator = folder.EndsWith(Path.DirectorySeparatorChar) ? folder : folder + Path.DirectorySeparatorChar;
        return fullPath.StartsWith(withSeparator, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }
}

/// <summary>Where a package was found.</summary>
public enum PackageSource
{
    /// <summary>The folder ds.toml gives for it.</summary>
    Path,
    /// <summary>The project's packages folder.</summary>
    Project,
    /// <summary>The packages that come with OSTW-Expanded, in Modules next to the compiler.</summary>
    Bundled
}

/// <summary>A package found where packages are looked for: one version of one package.</summary>
public sealed class FoundPackage
{
    public PackageManifest Manifest { get; }
    public PackageSource Source { get; }
    /// <summary>Where it is, as ds.lock and the editor say it: "bundled", "packages/turret-kit", or ds.toml's path.</summary>
    public string Where { get; }
    string? hash;

    public FoundPackage(PackageManifest manifest, PackageSource source, string where)
    {
        Manifest = manifest;
        Source = source;
        Where = where;
    }

    public string Name => Manifest.Name;
    public PackageVersion Version => Manifest.Version;
    public string Folder => Manifest.Folder;
    /// <summary>The hash of its files (PackageHash).</summary>
    public string Hash => hash ??= PackageHash.Of(Manifest.Folder);

    /// <summary>"turret-kit 1.4.0 (packages/turret-kit)".</summary>
    public string Title => $"{Name} {Version}";

    /// <summary>Where it is, in words.</summary>
    public string WhereInWords => Source switch
    {
        PackageSource.Bundled => "comes with OSTW-Expanded",
        PackageSource.Project => "in " + Where,
        _ => "at " + Where + ", as ds.toml gives"
    };
}

/// <summary>
/// A hash of a package's files, so a package that changed is noticed. Its files are everything in its folder but hidden
/// files and folders and other packages inside it. Line endings don't count (a copy checked out on Windows has the same
/// hash), and each file is read again only when its size or time changed.
/// </summary>
public static class PackageHash
{
    static readonly ConcurrentDictionary<string, (long Length, DateTime Written, string Digest)> fileDigests = new();

    public static string Of(string folder)
    {
        var lines = new StringBuilder();
        foreach (var (relative, full) in Files(folder).OrderBy(file => file.Relative, StringComparer.Ordinal))
            lines.Append(relative).Append('\n').Append(FileDigest(full)).Append('\n');
        return "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lines.ToString()))).ToLowerInvariant();
    }

    /// <summary>A package's files: their paths from its folder, with / between folders, and their full paths.</summary>
    public static List<(string Relative, string Full)> Files(string folder)
    {
        var found = new List<(string, string)>();
        var pending = new Stack<string>();
        pending.Push(folder);
        while (pending.Count > 0)
        {
            string current = pending.Pop();
            try
            {
                foreach (string file in Directory.EnumerateFiles(current))
                    if (!Path.GetFileName(file).StartsWith('.'))
                        found.Add((Path.GetRelativePath(folder, file).Replace('\\', '/'), file));
                foreach (string inner in Directory.EnumerateDirectories(current))
                    if (!Path.GetFileName(inner).StartsWith('.') && !System.IO.File.Exists(Path.Combine(inner, PackageManifest.FileName)))
                        pending.Push(inner);
            }
            catch (Exception)
            {
                // A folder that can't be read has no files to hash.
            }
        }
        return found;
    }

    static string FileDigest(string path)
    {
        var info = new FileInfo(path);
        if (fileDigests.TryGetValue(path, out var cached) && cached.Length == info.Length && cached.Written == info.LastWriteTimeUtc)
            return cached.Digest;
        byte[] bytes;
        try { bytes = System.IO.File.ReadAllBytes(path); }
        catch (Exception) { return "unreadable"; }
        // \r\n as \n.
        var normalized = new List<byte>(bytes.Length);
        for (int index = 0; index < bytes.Length; index++)
            if (!(bytes[index] == '\r' && index + 1 < bytes.Length && bytes[index + 1] == '\n'))
                normalized.Add(bytes[index]);
        string digest = Convert.ToHexString(SHA256.HashData(normalized.ToArray())).ToLowerInvariant();
        fileDigests[path] = (info.Length, info.LastWriteTimeUtc, digest);
        return digest;
    }
}

/// <summary>ds.lock: the exact packages a build used.</summary>
public sealed class PackageLock
{
    public const string FileName = "ds.lock";

    public sealed record Entry(string Name, string Version, string? Layer, string? Where, string? Hash, IReadOnlyList<string> Dependencies);

    public IReadOnlyList<Entry> Entries { get; }
    /// <summary>Why it can't be read, when it can't.</summary>
    public string? Problem { get; }

    PackageLock(IReadOnlyList<Entry> entries, string? problem)
    {
        Entries = entries;
        Problem = problem;
    }

    public Entry? Find(string name) => Entries.FirstOrDefault(entry => entry.Name == name);

    /// <summary>The lock file at a path, or none when there is no file.</summary>
    public static PackageLock? Read(string path)
    {
        if (!System.IO.File.Exists(path)) return null;
        string text;
        try { text = PackageManifest.ReadText(path); }
        catch (Exception ex) { return new PackageLock([], ex.Message); }
        return Parse(text);
    }

    public static PackageLock Parse(string text)
    {
        TomlTable model;
        try { model = Toml.ToModel(text); }
        catch (TomlException ex) { return new PackageLock([], "it isn't valid TOML: " + PackageManifest.FirstLine(ex.Message)); }

        var entries = new List<Entry>();
        if (model.TryGetValue("package", out var packagesValue))
        {
            if (packagesValue is not TomlTableArray packages)
                return new PackageLock([], "its packages are written [[package]]");
            foreach (var package in packages)
            {
                if (package.TryGetValue("name", out var name) && name is string nameText && package.TryGetValue("version", out var version) && version is string versionText)
                    entries.Add(new Entry(nameText, versionText,
                        package.TryGetValue("layer", out var layer) ? layer as string : null,
                        package.TryGetValue("source", out var source) ? source as string : null,
                        package.TryGetValue("hash", out var hash) ? hash as string : null,
                        package.TryGetValue("dependencies", out var dependencies) && dependencies is TomlArray list ? list.OfType<string>().ToList() : []));
                else
                    return new PackageLock([], "a [[package]] in it has no name or version");
            }
        }
        return new PackageLock(entries, null);
    }

    /// <summary>The lock file's text for packages.</summary>
    public static string Text(IEnumerable<ChosenPackage> packages)
    {
        var text = new StringBuilder();
        text.Append("# ds.lock: the exact packages this project builds with, written by OSTW-Expanded.\n");
        text.Append("# Keep it with the project, so every build uses these versions and a package whose files changed is noticed.\n");
        text.Append("# Lock again (the editor's Packages box, or Deltinteger --lock) after changing [packages] in ds.toml.\n");
        foreach (var package in packages.OrderBy(package => package.Name, StringComparer.Ordinal))
        {
            text.Append("\n[[package]]\n");
            text.Append("name = ").Append(Quote(package.Name)).Append('\n');
            text.Append("version = ").Append(Quote(package.Version.ToString())).Append('\n');
            text.Append("layer = ").Append(Quote(PackageLayers.Name(package.Layer))).Append('\n');
            text.Append("source = ").Append(Quote(package.Found.Where)).Append('\n');
            text.Append("hash = ").Append(Quote(package.Found.Hash)).Append('\n');
            var uses = package.Uses.Select(used => used.Name + " " + used.Version).ToList();
            if (uses.Count > 0)
                text.Append("dependencies = [").Append(string.Join(", ", uses.Select(Quote))).Append("]\n");
        }
        return text.ToString();
    }

    internal static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}

/// <summary>A package ds.toml's [packages] lists.</summary>
public sealed class DeclaredPackage
{
    public string Name { get; }
    /// <summary>The versions it takes, as written; none when only a path is given (any version there).</summary>
    public string? RequirementText { get; }
    public VersionRequirement? Requirement { get; }
    /// <summary>The folder it is in, as written, when ds.toml gives one.</summary>
    public string? Path { get; }
    /// <summary>That folder as a full path.</summary>
    public string? FullPath { get; }
    /// <summary>What is wrong with how it is written.</summary>
    public string? Problem { get; }

    public DeclaredPackage(string name, string? requirementText, VersionRequirement? requirement, string? path, string? fullPath, string? problem)
    {
        Name = name;
        RequirementText = requirementText;
        Requirement = requirement;
        Path = path;
        FullPath = fullPath;
        Problem = problem;
    }
}

/// <summary>How a package used by a build stands with ds.lock.</summary>
public enum PackageLockState
{
    /// <summary>There is no ds.lock (or no ds.toml to keep one next to).</summary>
    NoLock,
    /// <summary>ds.lock has this version, with these files.</summary>
    Locked,
    /// <summary>ds.lock has this version, but its files changed since.</summary>
    Changed,
    /// <summary>ds.lock has another version.</summary>
    OtherVersion,
    /// <summary>ds.lock doesn't have it.</summary>
    NotLocked
}

/// <summary>The version of a package a build uses.</summary>
public sealed class ChosenPackage
{
    public FoundPackage Found { get; }
    public PackageManifest Manifest => Found.Manifest;
    public string Name => Manifest.Name;
    public PackageVersion Version => Manifest.Version;
    public PackageLayer Layer => Manifest.Layer;
    public string Folder => Manifest.Folder;
    /// <summary>Who asks for it, and for which versions: ("the project", "^1.0"), ("turret-kit 1.4.0", "^1.0").</summary>
    public IReadOnlyList<(string By, string Requirement)> RequiredBy { get; }
    /// <summary>Whether ds.toml lists it.</summary>
    public bool Declared { get; }
    /// <summary>The packages it uses, as the build has them.</summary>
    public List<ChosenPackage> Uses { get; } = new();
    public PackageLockState LockState { get; internal set; } = PackageLockState.NoLock;
    /// <summary>The version ds.lock has, when it has one.</summary>
    public string? LockedVersion { get; internal set; }
    /// <summary>What is wrong with it in this build (error) or should be looked at (warning), apart from its imports.</summary>
    public List<(bool Error, string Message)> Problems { get; } = new();

    public ChosenPackage(FoundPackage found, IReadOnlyList<(string By, string Requirement)> requiredBy, bool declared)
    {
        Found = found;
        RequiredBy = requiredBy;
        Declared = declared;
    }

    /// <summary>"turret-kit 1.4.0".</summary>
    public string Title => Found.Title;
}

/// <summary>
/// A project's packages: what ds.toml asks for, what is found, the version of each the build uses, and how that stands
/// with ds.lock. Made for each compile; the package.toml files and hashes it reads are kept between compiles until they
/// change.
/// </summary>
public sealed class ProjectPackages
{
    public const string NameRule = "a package's name is lowercase letters, digits, - and _, starting with a letter, like turret-kit";
    /// <summary>The project's packages folder, in its folder: packages/&lt;any folder&gt;/package.toml.</summary>
    public const string FolderName = "packages";

    public static bool IsName(string name) =>
        name.Length is > 0 and <= 64 && name[0] is >= 'a' and <= 'z' && name.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    /// <summary>The project's ds.toml, when it has one.</summary>
    public string? DsToml { get; }
    /// <summary>The project's folder: ds.toml's, else the entry file's.</summary>
    public string ProjectFolder { get; }
    /// <summary>Where ds.lock is, next to ds.toml.</summary>
    public string? LockPath => DsToml is null ? null : Path.Combine(Path.GetDirectoryName(DsToml)!, PackageLock.FileName);
    public IReadOnlyList<DeclaredPackage> Declared { get; }
    /// <summary>Every package found, every version of each.</summary>
    public IReadOnlyList<FoundPackage> Available { get; }
    public PackageLock? Lock { get; }
    /// <summary>The version of each package the build uses, by name.</summary>
    public IReadOnlyDictionary<string, ChosenPackage> Chosen => chosen;
    /// <summary>Why no version of a package could be used, by name.</summary>
    public IReadOnlyDictionary<string, string> Failures => failures;
    /// <summary>Problems about the project's packages as a whole: the lock.</summary>
    public IReadOnlyList<(bool Error, string Message)> Problems => problems;
    /// <summary>The packages imported with @ that ds.toml doesn't list.</summary>
    public IReadOnlyCollection<string> Undeclared => undeclared;

    Dictionary<string, ChosenPackage> chosen = new(StringComparer.Ordinal);
    Dictionary<string, string> failures = new(StringComparer.Ordinal);
    readonly List<(bool Error, string Message)> problems = new();
    readonly HashSet<string> undeclared = new(StringComparer.Ordinal);

    ProjectPackages(string? dsToml, string projectFolder, IReadOnlyList<DeclaredPackage> declared, IReadOnlyList<FoundPackage> available, PackageLock? packageLock)
    {
        DsToml = dsToml;
        ProjectFolder = projectFolder;
        Declared = declared;
        Available = available;
        Lock = packageLock;
        Resolve();
    }

    /// <summary>The packages of a project: ds.toml's [packages] (none when it doesn't have them) and those found.</summary>
    public static ProjectPackages For(string? dsToml, IDictionary<string, object>? table, string projectFolder)
    {
        dsToml = dsToml is null ? null : Path.GetFullPath(dsToml);
        projectFolder = Path.GetFullPath(projectFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string tomlFolder = dsToml is null ? projectFolder : Path.GetDirectoryName(dsToml)!;

        var declared = new List<DeclaredPackage>();
        var available = new List<FoundPackage>();
        if (table is not null)
            foreach (var (name, value) in table)
                declared.Add(Declare(name, value, tomlFolder));
        foreach (var package in declared)
            if (package.FullPath is string folder && package.Problem is null)
                available.Add(new FoundPackage(PackageManifest.Read(folder), PackageSource.Path, package.Path!));
        available.AddRange(FindIn(Path.Combine(projectFolder, FolderName), PackageSource.Project, relative => FolderName + "/" + relative));
        available.AddRange(Bundled());

        var packageLock = dsToml is null ? null : PackageLock.Read(Path.Combine(tomlFolder, PackageLock.FileName));
        return new ProjectPackages(dsToml, projectFolder, declared, available, packageLock);
    }

    /// <summary>The packages of the project a ds.toml is for, read from it.</summary>
    public static ProjectPackages ForDsToml(string dsToml)
    {
        var settings = Settings.DsTomlSettings.Default;
        if (System.IO.File.Exists(dsToml))
            settings = Toml.ToModel<Settings.DsTomlSettings>(PackageManifest.ReadText(dsToml), dsToml, new TomlModelOptions { IgnoreMissingProperties = true });
        return For(dsToml, settings.Packages, Path.GetDirectoryName(Path.GetFullPath(dsToml))!);
    }

    static DeclaredPackage Declare(string name, object value, string tomlFolder)
    {
        string example = $"write {(IsName(name) ? name : "turret-kit")} = \"^1.0\", or {(IsName(name) ? name : "turret-kit")} = {{ path = \"../{(IsName(name) ? name : "turret-kit")}\", version = \"^1.0\" }}";
        if (!IsName(name))
            return new DeclaredPackage(name, null, null, null, null, $"\"{name}\" in ds.toml's [packages] can't be a package's name: " + NameRule);
        string? requirementText = null, path = null;
        if (value is string text)
            requirementText = text;
        else if (value is IDictionary<string, object> fields)
        {
            foreach (var (key, field) in fields)
            {
                if (key == "version" && field is string versionText) requirementText = versionText;
                else if (key == "path" && field is string pathText) path = pathText;
                else return new DeclaredPackage(name, null, null, null, null, $"{name} in ds.toml's [packages] has {key}, which OSTW doesn't use: " + example);
            }
            if (requirementText is null && path is null)
                return new DeclaredPackage(name, null, null, null, null, $"{name} in ds.toml's [packages] needs the versions it takes or the folder it is in: " + example);
        }
        else
            return new DeclaredPackage(name, null, null, null, null, $"{name} in ds.toml's [packages] isn't written as OSTW reads it: " + example);

        VersionRequirement? requirement = null;
        if (requirementText is not null)
        {
            requirement = VersionRequirement.Parse(requirementText, out string? problem);
            if (requirement is null)
                return new DeclaredPackage(name, requirementText, null, path, null, $"{name} in ds.toml's [packages]: {problem}");
        }
        string? fullPath = null;
        if (path is not null)
        {
            try { fullPath = Path.GetFullPath(Path.Combine(tomlFolder, path)).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch (Exception) { return new DeclaredPackage(name, requirementText, requirement, path, null, $"{name} in ds.toml's [packages]: \"{path}\" isn't a folder's path"); }
            if (!System.IO.File.Exists(Path.Combine(fullPath, PackageManifest.FileName)))
                return new DeclaredPackage(name, requirementText, requirement, path, fullPath, $"ds.toml gives {name}'s folder as {path}, but there's no package.toml in {fullPath}");
        }
        return new DeclaredPackage(name, requirementText, requirement, path, fullPath, null);
    }

    /// <summary>The packages in a folder and the folders in it (hidden ones left out), each package.toml one.</summary>
    static IEnumerable<FoundPackage> FindIn(string root, PackageSource source, Func<string, string> where)
    {
        if (!Directory.Exists(root)) return [];
        var found = new List<FoundPackage>();
        try
        {
            foreach (string manifest in Directory.EnumerateFiles(root, PackageManifest.FileName, SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal))
            {
                string folder = Path.GetDirectoryName(manifest)!;
                string relative = Path.GetRelativePath(root, folder).Replace('\\', '/');
                if (relative == "." || relative.Split('/').Any(part => part.StartsWith('.'))) continue;
                found.Add(new FoundPackage(PackageManifest.Read(folder), source, where(relative)));
            }
        }
        catch (Exception)
        {
            // A packages folder that can't be read has no packages.
        }
        return found;
    }

    /// <summary>The folder the packages that come with OSTW-Expanded are in: Modules, next to the compiler.</summary>
    public static string BundledFolder => Path.Combine(Program.ExeFolder, "Modules");

    static List<FoundPackage>? bundled;
    static readonly object bundledLock = new();

    /// <summary>The packages that come with OSTW-Expanded. They don't change while it runs.</summary>
    static List<FoundPackage> Bundled()
    {
        lock (bundledLock)
            return bundled ??= FindIn(BundledFolder, PackageSource.Bundled, _ => "bundled").ToList();
    }

    /// <summary>Chooses the version of each package the build uses: the project's packages, then the packages they use,
    /// until nothing changes. A locked version is kept while every requirement takes it; otherwise the newest that does.</summary>
    void Resolve()
    {
        var declaredNames = Declared.Where(package => package.Problem is null).Select(package => package.Name).ToHashSet(StringComparer.Ordinal);
        for (int round = 0; round < 32; round++)
        {
            var requirements = new SortedDictionary<string, List<(VersionRequirement? Requirement, string By)>>(StringComparer.Ordinal);
            void Add(string name, VersionRequirement? requirement, string by)
            {
                if (!requirements.TryGetValue(name, out var list)) requirements[name] = list = new();
                list.Add((requirement, by));
            }
            foreach (var package in Declared)
                if (package.Problem is null) Add(package.Name, package.Requirement, "the project");
            foreach (string name in undeclared)
                Add(name, null, "an import");
            foreach (var package in chosen.Values)
                foreach (var dependency in package.Manifest.Dependencies)
                    Add(dependency.Name, dependency.Requirement, package.Title);

            var next = new Dictionary<string, ChosenPackage>(StringComparer.Ordinal);
            var nextFailures = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var package in Declared)
                if (package.Problem is not null) nextFailures[package.Name] = package.Problem;
            foreach (var (name, list) in requirements)
            {
                if (nextFailures.ContainsKey(name)) continue;
                var candidates = Candidates(name);
                if (candidates.FirstOrDefault(candidate => candidate.Source == PackageSource.Path && candidate.Manifest.Problems.Count == 0 && candidate.Name != name) is FoundPackage misnamed)
                {
                    nextFailures[name] = $"ds.toml gives {name}'s folder as {misnamed.Where}, but the package there is {misnamed.Name}: its package.toml names it";
                    continue;
                }
                var usable = candidates.Where(candidate => candidate.Manifest.Problems.Count == 0).ToList();
                var suiting = usable.Where(candidate => list.All(required => required.Requirement is null || required.Requirement.Matches(candidate.Version))).ToList();
                FoundPackage? pick = null;
                if (Lock?.Find(name) is PackageLock.Entry locked)
                    pick = suiting.FirstOrDefault(candidate => candidate.Version.ToString() == locked.Version && candidate.Hash == locked.Hash)
                        ?? suiting.FirstOrDefault(candidate => candidate.Version.ToString() == locked.Version);
                pick ??= suiting.OrderByDescending(candidate => candidate.Version).ThenBy(candidate => candidate.Source).FirstOrDefault();
                if (pick is null)
                {
                    nextFailures[name] = Failure(name, list, candidates, usable);
                    continue;
                }
                next[name] = new ChosenPackage(pick, list.Select(required => (required.By, required.Requirement?.Text ?? "*")).ToList(), declaredNames.Contains(name));
            }

            bool settled = next.Count == chosen.Count && next.All(pair => chosen.TryGetValue(pair.Key, out var before) && before.Found == pair.Value.Found);
            chosen = next;
            failures = nextFailures;
            if (settled) break;
        }

        foreach (var package in chosen.Values)
        {
            foreach (var dependency in package.Manifest.Dependencies)
                if (chosen.TryGetValue(dependency.Name, out var used))
                {
                    package.Uses.Add(used);
                    if (used.Layer > package.Layer)
                        package.Problems.Add((true, LayerProblem(package, used)));
                }
            foreach (string note in package.Manifest.Notes)
                package.Problems.Add((false, $"{package.Name}: {note}"));
        }
        CompareWithLock();
    }

    /// <summary>"turret-kit is a systems package, so it can't use arena-kit, a prefabs package: …"</summary>
    public static string LayerProblem(ChosenPackage user, ChosenPackage used) =>
        $"{user.Name} is a {PackageLayers.Name(user.Layer)} package, so it can't use {used.Name}, a {PackageLayers.Name(used.Layer)} package: a package uses only packages of its own layer or below (std, then systems, then prefabs)";

    /// <summary>Every version of a package found, ds.toml's folder for it alone when it gives one.</summary>
    List<FoundPackage> Candidates(string name)
    {
        var fromPath = Available.Where(package => package.Source == PackageSource.Path && Declared.Any(declared => declared.Name == name && declared.FullPath == package.Folder)).ToList();
        if (fromPath.Count > 0) return fromPath;
        return Available.Where(package => package.Source != PackageSource.Path && package.Name == name).ToList();
    }

    string Failure(string name, List<(VersionRequirement? Requirement, string By)> requirements, List<FoundPackage> candidates, List<FoundPackage> usable)
    {
        if (candidates.Count == 0)
        {
            var names = Available.Where(package => package.Manifest.Problems.Count == 0).Select(package => package.Name).Distinct().OrderBy(found => found, StringComparer.Ordinal).ToList();
            return $"There's no package called {name}: OSTW looks in the project's {FolderName} folder ({Path.Combine(ProjectFolder, FolderName)}) and the packages that come with OSTW-Expanded."
                + (names.Count > 0 ? $" Found: {string.Join(", ", names)}." : "")
                + $" For one elsewhere, give its folder in ds.toml: {name} = {{ path = \"../{name}\" }}";
        }
        if (usable.Count == 0)
            return $"{name} can't be used: " + string.Join("; ", candidates.SelectMany(candidate => candidate.Manifest.Problems.Select(problem => $"{candidate.Manifest.File}: {problem}")));
        var asked = requirements.Where(required => required.Requirement is not null)
            .Select(required => $"{required.By} asks for {required.Requirement!.Text} ({required.Requirement.Describe()})");
        var here = usable.OrderByDescending(candidate => candidate.Version).Select(candidate => $"{candidate.Version} ({candidate.WhereInWords})");
        return $"No version of {name} here suits every package that uses it: {string.Join("; ", asked)}. Here: {string.Join(", ", here)}";
    }

    void CompareWithLock()
    {
        problems.Clear();
        if (DsToml is null) return;
        if (Lock is null)
        {
            if (Declared.Count > 0)
                problems.Add((false, "The project's packages aren't locked yet: lock them (the editor's Packages box, or Deltinteger --lock) so every build uses these versions and a package whose files change is noticed"));
            return;
        }
        if (Lock.Problem is not null)
        {
            problems.Add((false, $"ds.lock can't be read ({Lock.Problem}): lock again to write it anew"));
            return;
        }
        foreach (var package in chosen.Values)
        {
            var entry = Lock.Find(package.Name);
            if (entry is null)
            {
                package.LockState = PackageLockState.NotLocked;
                // An import of a package ds.toml doesn't list is told about at the import.
                if (package.Declared || package.RequiredBy.Any(required => required.By != "an import"))
                    package.Problems.Add((false, $"{package.Name} isn't in ds.lock yet: lock again to add it"));
                continue;
            }
            package.LockedVersion = entry.Version;
            if (entry.Version == package.Version.ToString())
            {
                if (entry.Hash == package.Found.Hash)
                    package.LockState = PackageLockState.Locked;
                else
                {
                    package.LockState = PackageLockState.Changed;
                    package.Problems.Add((false, $"{package.Title}'s files changed since it was locked: it isn't the {package.Name} ds.lock has. Lock again if the change is meant"));
                }
                continue;
            }
            package.LockState = PackageLockState.OtherVersion;
            bool lockedIsHere = Candidates(package.Name).Any(candidate => candidate.Version.ToString() == entry.Version);
            package.Problems.Add((false, lockedIsHere
                ? $"ds.lock has {package.Name} {entry.Version}, but it doesn't suit what is asked for now ({string.Join("; ", package.RequiredBy.Select(required => required.By + ": " + required.Requirement))}): this build uses {package.Version}. Lock again to keep it"
                : $"ds.lock has {package.Name} {entry.Version}, which isn't here any more: this build uses {package.Version} ({package.Found.WhereInWords}). Lock again to keep it, or bring {entry.Version} back"));
        }
        foreach (var entry in Lock.Entries)
            if (!chosen.ContainsKey(entry.Name) && !failures.ContainsKey(entry.Name))
                problems.Add((false, $"ds.lock has {entry.Name} {entry.Version}, which the project doesn't use any more: lock again to take it out"));
    }

    /// <summary>Adds a package imported with @ that ds.toml doesn't list, and chooses again.</summary>
    public void RequireUndeclared(string name)
    {
        if (Declared.Any(package => package.Name == name) || !undeclared.Add(name)) return;
        Resolve();
    }

    /// <summary>
    /// The file an import of a package names: "@turret-kit" its entry, "@turret-kit/extra.ostw" a file in it. Null, with
    /// the problem, when it can't be imported.
    /// </summary>
    public string? ImportPath(string text, out string? problem, out ChosenPackage? package)
    {
        package = null;
        string rest = text.StartsWith('@') ? text[1..] : text;
        int slash = rest.IndexOfAny(['/', '\\']);
        string name = slash < 0 ? rest : rest[..slash];
        string? inside = slash < 0 ? null : rest[(slash + 1)..];
        if (!IsName(name))
        {
            problem = $"\"{text}\" isn't a package's import: write \"@name\" for a package's entry, or \"@name/file.ostw\" for a file of it (" + NameRule + ")";
            return null;
        }
        if (!chosen.ContainsKey(name) && !failures.ContainsKey(name))
            RequireUndeclared(name);
        if (!chosen.TryGetValue(name, out package))
        {
            problem = failures.GetValueOrDefault(name) ?? $"There's no package called {name}";
            return null;
        }
        if (string.IsNullOrEmpty(inside))
        {
            if (package.Manifest.Entry is null)
            {
                string? example = PackageHash.Files(package.Folder).Select(file => file.Relative)
                    .Where(file => Path.GetExtension(file).ToLowerInvariant() is ".ostw" or ".del").OrderBy(file => file, StringComparer.Ordinal).FirstOrDefault();
                problem = $"{package.Name} has no entry to import it as a whole: import a file of it, like \"@{package.Name}/{example ?? "file.ostw"}\"";
                return null;
            }
            inside = package.Manifest.Entry;
        }
        string full;
        try { full = Path.GetFullPath(Path.Combine(package.Folder, inside)); }
        catch (Exception)
        {
            problem = $"\"{text}\" isn't a file's path";
            return null;
        }
        if (!PackageManifest.IsInside(full, package.Folder))
        {
            problem = $"\"{text}\" is outside {package.Name}'s folder";
            return null;
        }
        problem = null;
        return full;
    }

    /// <summary>The package the build uses that a file is part of: the innermost package folder holding it, when that is
    /// the version the build uses. None for the project's own files (and the files of a package the build doesn't use,
    /// like pathfinding's in the library's folder when only the library is used).</summary>
    public ChosenPackage? PackageOf(string path) =>
        FoundPackageOf(path) is FoundPackage found && chosen.TryGetValue(found.Name, out var package) && package.Found == found ? package : null;

    /// <summary>Any package found whose folder has a file (the innermost one), used by the build or not.</summary>
    public FoundPackage? FoundPackageOf(string path)
    {
        FoundPackage? found = null;
        foreach (var package in Available)
            if (PackageManifest.IsInside(path, package.Folder) && (found is null || package.Folder.Length > found.Folder.Length))
                found = package;
        return found;
    }

    /// <summary>Writes ds.lock with the version of each package the build uses. Says why not when it can't: the
    /// project needs a ds.toml, and every package it lists must be found.</summary>
    public (bool Written, string Message) WriteLock()
    {
        if (LockPath is not string lockPath)
            return (false, "The project has no ds.toml to keep ds.lock next to: packages are locked for a project with a ds.toml");
        if (failures.Count > 0)
            return (false, "The packages can't be locked until every one is found: " + string.Join(" ", failures.Values));
        string text = PackageLock.Text(chosen.Values);
        string temporary = lockPath + ".ostw-save";
        System.IO.File.WriteAllText(temporary, text, new UTF8Encoding(false));
        System.IO.File.Move(temporary, lockPath, true);
        return (true, chosen.Count == 0 ? $"Wrote {lockPath}: the project uses no packages"
            : $"Locked {PackageCost.Count(chosen.Count, "package")} in {lockPath}: " + string.Join(", ", chosen.Values.OrderBy(package => package.Name, StringComparer.Ordinal).Select(package => package.Title)));
    }
}
