#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Deltin.Deltinteger.Parse;

namespace Deltin.Deltinteger.Ui;

/// <summary>
/// The editor's packages (Parse/Packages.cs): the packages found, what ds.toml's [packages] asks for and how ds.lock
/// stands, with what a compile measured; and the changes the editor makes: a package added to ds.toml, the versions it
/// takes changed or it taken out, the packages locked in ds.lock, and what importing a package adds written into its
/// package.toml's [cost] (a package in the project folder only). Everything else in those files is kept as it is.
/// </summary>
static class UiPackages
{
    /// <summary>The project's packages as ds.toml and the folders have them now, for the Packages box and its dialogs.</summary>
    public static object Export(string dsToml, string projectRoot)
    {
        var packages = ProjectPackages.ForDsToml(dsToml);
        return new
        {
            file = dsToml,
            exists = File.Exists(dsToml),
            lockFile = packages.LockPath,
            lockExists = packages.Lock is not null,
            folder = Path.Combine(packages.ProjectFolder, ProjectPackages.FolderName),
            declared = packages.Declared.Select(declared => new
            {
                name = declared.Name,
                requirement = declared.RequirementText,
                path = declared.Path,
                problem = declared.Problem
            }).ToArray(),
            available = packages.Available.GroupBy(found => found.Name).OrderBy(group => group.Key, StringComparer.Ordinal).Select(group => new
            {
                name = group.Key,
                versions = group.OrderByDescending(found => found.Version).ThenBy(found => found.Source).Select(found => new
                {
                    version = found.Version.ToString(),
                    layer = PackageLayers.Name(found.Manifest.Layer),
                    description = found.Manifest.Description,
                    where = found.Where,
                    whereInWords = found.WhereInWords,
                    problems = found.Manifest.Problems,
                    editable = PackageManifest.IsInside(found.Folder, projectRoot) ? true : (bool?)null
                }).ToArray()
            }).Where(group => group.name.Length > 0).ToArray(),
            failures = packages.Failures.Select(failure => new { name = failure.Key, problem = failure.Value }).ToArray()
        };
    }

    /// <summary>A compile's packages: the version of each the build uses, where it is, how it stands with ds.lock, and
    /// what importing it adds against what it states. None for a project without packages.</summary>
    public static object? OfCompile(DeltinScript script)
    {
        try
        {
            if (script.PackageUse?.Packages is not ProjectPackages packages) return null;
            var use = script.PackageUse;
            return new
            {
                file = packages.DsToml,
                lockFile = packages.LockPath,
                lockExists = packages.Lock is not null,
                problems = packages.Problems.Select(problem => problem.Message).ToArray(),
                // With the versions ds.toml takes, for changing them.
                failures = packages.Failures.Select(failure => new
                {
                    name = failure.Key,
                    problem = failure.Value,
                    declared = packages.Declared.Any(declared => declared.Name == failure.Key) ? true : (bool?)null,
                    requirement = packages.Declared.FirstOrDefault(declared => declared.Name == failure.Key)?.RequirementText,
                    path = packages.Declared.FirstOrDefault(declared => declared.Name == failure.Key)?.Path
                }).ToArray(),
                list = packages.Chosen.Values.OrderBy(package => package.Name, StringComparer.Ordinal).Select(package =>
                {
                    use.Costs.TryGetValue(package.Name, out var measured);
                    var declared = packages.Declared.FirstOrDefault(found => found.Name == package.Name);
                    return new
                    {
                        name = package.Name,
                        version = package.Version.ToString(),
                        layer = PackageLayers.Name(package.Layer),
                        meaning = PackageLayers.Meaning(package.Layer),
                        description = package.Manifest.Description,
                        where = package.Found.Where,
                        whereInWords = package.Found.WhereInWords,
                        source = package.Found.Source.ToString().ToLowerInvariant(),
                        manifest = package.Manifest.File,
                        entry = package.Manifest.Entry,
                        declared = package.Declared ? true : (bool?)null,
                        requirement = declared?.RequirementText,
                        // The versions it takes, in the compiler's words: "1.2.0 or later, before 2.0.0".
                        requirementWords = declared?.Requirement?.Describe(),
                        path = declared?.Path,
                        requiredBy = package.RequiredBy.Select(required => new { by = required.By, requirement = required.Requirement }).ToArray(),
                        uses = package.Uses.Select(used => used.Title).ToArray(),
                        stated = Cost(package.Manifest.Cost),
                        measured = Cost(measured.Cost),
                        measureProblem = measured.Problem,
                        lockState = package.LockState switch
                        {
                            PackageLockState.Locked => "locked",
                            PackageLockState.Changed => "changed",
                            PackageLockState.OtherVersion => "other",
                            PackageLockState.NotLocked => "missing",
                            _ => "none"
                        },
                        lockedVersion = package.LockedVersion,
                        imported = use.Imports.Any(import => import.Package == package && import.FromPackage != package) ? true : (bool?)null,
                        // Its own problems (a layer it can't use), then what is wrong with what it costs.
                        problems = package.Problems.Select(problem => new { severity = problem.Error ? "error" : "warning", message = problem.Message })
                            .Concat(use.CostProblems.TryGetValue(package.Name, out var costProblem) ? [new { severity = "warning", message = costProblem }] : [])
                            .ToArray()
                    };
                }).ToArray()
            };
        }
        catch (Exception)
        {
            return null;
        }
    }

    static object? Cost(PackageCost? cost) => cost is null ? null : new
    {
        rules = cost.Rules,
        variables = cost.Variables,
        subroutines = cost.Subroutines,
        elements = cost.Elements,
        globals = cost.GlobalVariables,
        players = cost.PlayerVariables,
        words = cost.Describe()
    };

    /// <summary>Writes ds.lock for the project.</summary>
    public static (bool Written, string Message) Lock(string dsToml)
    {
        if (!File.Exists(dsToml))
            return (false, "The project has no ds.toml: packages are locked for a project whose ds.toml lists them under [packages]");
        return ProjectPackages.ForDsToml(dsToml).WriteLock();
    }

    /// <summary>
    /// Sets the versions a package takes in ds.toml's [packages] (none: takes it out). A package written with its
    /// folder (<c>{ path = "…" }</c>) keeps it, and one in a table of its own (<c>[packages.name]</c>) keeps its table.
    /// Makes [packages], and ds.toml, when there are none.
    /// </summary>
    public static void SetPackage(string dsToml, string name, string? requirement)
    {
        if (!ProjectPackages.IsName(name))
            throw new ArgumentException($"\"{name}\" can't be a package's name: " + ProjectPackages.NameRule);
        if (requirement is not null && VersionRequirement.Parse(requirement, out string? problem) is null)
            throw new ArgumentException(problem);
        requirement = requirement?.Trim();

        string text = "";
        bool bom = false;
        if (File.Exists(dsToml))
            (text, bom) = UiSymbols.ReadText(dsToml);
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Length == 0 ? new List<string>() : text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();

        var anyTable = new Regex(@"^\s*\[");
        var ownTable = new Regex(@"^\s*\[\s*packages\s*\.\s*(""?)" + Regex.Escape(name) + @"\1\s*\]\s*(#.*)?$");
        var packagesTable = new Regex(@"^\s*\[\s*packages\s*\]\s*(#.*)?$");
        var keyLine = new Regex(@"^\s*(""?)" + Regex.Escape(name) + @"\1\s*=");
        int TableEnd(int header)
        {
            int next = lines.FindIndex(header + 1, line => anyTable.IsMatch(line));
            return next < 0 ? lines.Count : next;
        }

        int own = lines.FindIndex(line => ownTable.IsMatch(line));
        if (own >= 0)
        {
            int end = TableEnd(own);
            if (requirement is null)
                lines.RemoveRange(own, end - own);
            else
            {
                int version = lines.FindIndex(own + 1, end - own - 1, line => Regex.IsMatch(line, @"^\s*version\s*="));
                if (version >= 0) lines[version] = "version = " + PackageLock.Quote(requirement);
                else lines.Insert(own + 1, "version = " + PackageLock.Quote(requirement));
            }
        }
        else
        {
            int table = lines.FindIndex(line => packagesTable.IsMatch(line));
            string written = name + " = " + PackageLock.Quote(requirement ?? "");
            if (table < 0)
            {
                if (requirement is null) return;
                while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
                if (lines.Count > 0) lines.Add("");
                lines.Add("[packages]");
                lines.Add(written);
            }
            else
            {
                int end = TableEnd(table);
                int at = lines.FindIndex(table + 1, end - table - 1, line => keyLine.IsMatch(line));
                if (at >= 0 && requirement is null)
                    lines.RemoveAt(at);
                else if (at >= 0)
                    lines[at] = InlineVersion(lines[at], requirement!) ?? written;
                else if (requirement is not null)
                {
                    int insertAt = end;
                    while (insertAt > table + 1 && lines[insertAt - 1].Trim().Length == 0) insertAt--;
                    lines.Insert(insertAt, written);
                }
            }
        }

        string result = string.Join(newline, lines);
        if (result.Length > 0 && !result.EndsWith(newline)) result += newline;
        Save(dsToml, result, bom);
    }

    /// <summary>A line giving a package as an inline table, <c>radar = { path = "…" }</c>, with its version set; none when
    /// the line isn't one.</summary>
    static string? InlineVersion(string line, string requirement)
    {
        int equals = line.IndexOf('=');
        int open = line.IndexOf('{', equals + 1);
        int close = line.LastIndexOf('}');
        if (open < 0 || close < open || line[(equals + 1)..open].Trim().Length != 0) return null;
        string inside = line[(open + 1)..close];
        var version = new Regex(@"(\bversion\s*=\s*)(""(?:[^""\\]|\\.)*""|'[^']*')");
        string changed = version.IsMatch(inside)
            ? version.Replace(inside, match => match.Groups[1].Value + PackageLock.Quote(requirement), 1)
            : inside.Trim().Length == 0 ? " version = " + PackageLock.Quote(requirement) + " " : inside.TrimEnd() + ", version = " + PackageLock.Quote(requirement) + " ";
        return line[..(open + 1)] + changed + line[close..];
    }

    /// <summary>Writes what importing a package adds into its package.toml's [cost], keeping everything else. Only a
    /// package whose folder is in the project folder.</summary>
    public static void StateCost(string dsToml, string projectRoot, string name, PackageCost cost)
    {
        var packages = ProjectPackages.ForDsToml(dsToml);
        if (!packages.Chosen.TryGetValue(name, out var package))
            throw new ArgumentException($"The project doesn't use a package called {name}.");
        if (!PackageManifest.IsInside(package.Folder, projectRoot))
            throw new InvalidOperationException($"{package.Title} {package.Found.WhereInWords}, outside the project folder: the editor only changes the project's own packages.");
        if (package.Layer == PackageLayer.Std && !cost.IsZero)
            throw new InvalidOperationException($"{package.Name} is a std package, which adds nothing until its code is used: a package with rules or variables of its own is a systems package (its layer in package.toml).");

        string file = package.Manifest.File;
        var (text, bom) = UiSymbols.ReadText(file);
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Length == 0 ? new List<string>() : text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        var values = new (string Key, int Value)[] { ("rules", cost.Rules), ("variables", cost.Variables), ("subroutines", cost.Subroutines), ("elements", cost.Elements) };

        int header = lines.FindIndex(line => Regex.IsMatch(line, @"^\s*\[\s*cost\s*\]\s*(#.*)?$"));
        if (header < 0)
        {
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            lines.Add("");
            lines.Add("[cost]");
            lines.AddRange(values.Select(value => $"{value.Key} = {value.Value}"));
        }
        else
        {
            int end = lines.FindIndex(header + 1, line => Regex.IsMatch(line, @"^\s*\["));
            if (end < 0) end = lines.Count;
            int insertAt = header + 1;
            foreach (var (key, value) in values)
            {
                int at = lines.FindIndex(header + 1, end - header - 1, line => Regex.IsMatch(line, @"^\s*" + key + @"\s*="));
                if (at >= 0)
                {
                    lines[at] = $"{key} = {value}";
                    insertAt = Math.Max(insertAt, at + 1);
                }
                else
                {
                    lines.Insert(insertAt, $"{key} = {value}");
                    insertAt++;
                    end++;
                }
            }
        }
        string result = string.Join(newline, lines);
        if (!result.EndsWith(newline)) result += newline;
        Save(file, result, bom);
    }

    static void Save(string file, string text, bool bom)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = file + ".ostw-ui-save";
        File.WriteAllText(temporary, text, new UTF8Encoding(bom));
        File.Move(temporary, file, true);
    }
}
