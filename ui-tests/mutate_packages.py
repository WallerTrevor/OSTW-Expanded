"""Mutation check for packages (#28: package.toml, ds.toml's [packages], versions, ds.lock, layers and costs,
Parse/Packages.cs, Parse/PackageUse.cs and their hooks): breaks one place of the compiler at a time, builds the tests,
runs PackagesTest, and reports whether the tests caught it. The files are put back after each, and at the end.
Usage: python3 mutate_packages.py [number...]   (--check: only say whether each place is there once)

Left out:
- The "measuring" checks of ReportResolution and Finish: the same text twice, and without them measuring a package
  would measure it again inside itself.
- PackageCost.Less's floor at 0: what a package's dependencies cost on their own is never more than the package with them.
- Imported's keeping of imports from a package to a plain file: nothing reads those.
- The importer's preload (PreloadImportedScripts): it only reads files early; the import itself is ImportResult's.
- Program.cs's --lock: tried by hand (it calls WriteLock, which the tests check).
The editor's parts (UiPackages.cs: the box, the page, setpackage, lock, statecost; the Imports page) are left to the
browser test, test_packages.py."""
import os, pathlib, subprocess, sys

ROOT = pathlib.Path('/home/trey/Documents/programming-stuff/workshop/OSTW-Expanded/Deltinteger')
SRC = ROOT / 'Deltinteger'
TESTS = ROOT / 'Deltinteger.Tests'
ENV = dict(os.environ, DOTNET_ROOT=os.path.expanduser('~/.dotnet'), PATH=os.path.expanduser('~/.dotnet') + ':' + os.environ['PATH'],
           DOTNET_CLI_TELEMETRY_OPTOUT='1', DOTNET_NOLOGO='1')
FILTER = 'FullyQualifiedName~PackagesTest'

P = 'Parse/Packages.cs'
U = 'Parse/PackageUse.cs'
I = 'Parse/Import/Importer.cs'
T = 'Parse/Translate.cs'
ST = 'Parse/Settings.cs'
VC = 'Parse/Variables/Workshop/VarCollection.cs'
SC = 'Parse/SubroutineCollection.cs'

# (label, file, old, new), or (label, file, [(old, new), ...]) for several places at once.
MUTATIONS = [
    # Versions and requirements.
    ('versions compare the minor part first', P,
     'Major != other.Major ? Major.CompareTo(other.Major) : Minor != other.Minor ? Minor.CompareTo(other.Minor) : Patch.CompareTo(other.Patch);',
     'Minor != other.Minor ? Minor.CompareTo(other.Minor) : Major != other.Major ? Major.CompareTo(other.Major) : Patch.CompareTo(other.Patch);'),
    ('a version may have a fourth part', P, 'if (parts.Length != 3 ||', 'if (parts.Length < 3 ||'),
    ("a version's number may be negative", P, 'text.Length is > 0 and <= 9 && text.All(char.IsAsciiDigit) && int.TryParse(text, out value);',
     'text.Length is > 0 and <= 9 && int.TryParse(text, out value);'),
    ('^0.2 takes every 0.x', P, 'to = major > 0 || minor is null ? new PackageVersion(major + 1, 0, 0)', 'to = major >= 0 || minor is null ? new PackageVersion(major + 1, 0, 0)'),
    ('^0.0.3 takes every 0.0.x', P, ': minor > 0 || patch is null ? new PackageVersion(0, minor.Value + 1, 0)', ': minor >= 0 || patch is null ? new PackageVersion(0, minor.Value + 1, 0)'),
    ('~1.2 takes every 1.x', P, 'to = minor is int tildeMinor ? new PackageVersion(major, tildeMinor + 1, 0) : new PackageVersion(major + 1, 0, 0);',
     'to = new PackageVersion(major + 1, 0, 0);'),
    ('>1.2 takes 1.2.0', P, 'case ">":\n                from = afterWritten;', 'case ">":\n                from = written;'),
    ('<=1.4 stops before 1.4.0', P, 'case "<=":\n                to = afterWritten;', 'case "<=":\n                to = written;'),
    ('=1.2 takes 1.2.0 alone', P, ': minor is int writtenMinor ? new PackageVersion(major, writtenMinor + 1, 0)', ': minor is int writtenMinor ? new PackageVersion(major, writtenMinor, 1)'),
    ('of several requirements, the last lowest wins', P,
     'if (from is PackageVersion fromVersion && (lowest is not PackageVersion currentLowest || fromVersion > currentLowest)) lowest = fromVersion;',
     'if (from is PackageVersion fromVersion) lowest = fromVersion;'),
    ('of several requirements, the last below wins', P,
     'if (to is PackageVersion toVersion && (below is not PackageVersion currentBelow || toVersion < currentBelow)) below = toVersion;',
     'if (to is PackageVersion toVersion) below = toVersion;'),
    ('a requirement stopping where it starts is taken', P, 'below is PackageVersion high && low >= high)', 'below is PackageVersion high && low > high)'),
    ('^1.* is read', P, ' || (wildcard && operation != ""))', ')'),
    ('a requirement takes the version it stops before', P, '(Below is not PackageVersion below || version < below);', '(Below is not PackageVersion below || version <= below);'),
    ('=1.2.3 is said as a range', P, 'next == new PackageVersion(exact.Major, exact.Minor, exact.Patch + 1))', 'next == new PackageVersion(exact.Major, exact.Minor + 1, 0))'),

    # package.toml.
    ('a name may have capitals', P,
     "name[0] is >= 'a' and <= 'z' && name.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');",
     "char.IsLetter(name[0]) && name.All(character => char.IsLetterOrDigit(character) || character is '-' or '_');"),
    ("a std package that doesn't state its cost has none", P, '            cost ??= PackageCost.Zero;\n', ''),
    ('a std package may state a cost', P, 'if (cost is not null && !cost.IsZero)', 'if (cost is null && !PackageCost.Zero.IsZero)'),
    ('a [cost] missing parts is taken', P, 'if (missing.Count > 0)', 'if (missing.Count > 3)'),
    ('a negative cost is taken', P, 'if (number is long whole && whole >= 0 && whole <= int.MaxValue)', 'if (number is long whole && whole <= int.MaxValue)'),
    ("an entry outside the package's folder is taken", P, 'if (!IsInside(entryPath, folder))\n                    problems.Add', 'if (entryPath is null)\n                    problems.Add'),
    ("an entry that isn't there is taken", P, 'else if (!System.IO.File.Exists(entryPath))', 'else if (entryPath is null)'),
    ('a package may list itself', P, 'else if (dependencyName == name)', 'else if (dependencyName == "")'),

    # Hashes.
    ('line endings count in the hash', P, r"if (!(bytes[index] == '\r' && index + 1 < bytes.Length && bytes[index + 1] == '\n'))", 'if (index >= 0)'),
    ('hidden files are hashed', P, "if (!Path.GetFileName(file).StartsWith('.'))", 'if (file.Length > 0)'),
    ('packages inside a package are hashed as its files', P, ' && !System.IO.File.Exists(Path.Combine(inner, PackageManifest.FileName)))', ')'),
    ("a file's name isn't in the hash", P, r"lines.Append(relative).Append('\n').Append(FileDigest(full))", 'lines.Append(FileDigest(full))'),
    ('a changed file keeps its digest', P, 'if (fileDigests.TryGetValue(path, out var cached) && cached.Length == info.Length && cached.Written == info.LastWriteTimeUtc)',
     'if (fileDigests.TryGetValue(path, out var cached))'),

    # ds.lock and choosing versions.
    ('ds.lock is in reverse order', P, 'foreach (var package in packages.OrderBy(package => package.Name, StringComparer.Ordinal))',
     'foreach (var package in packages.OrderByDescending(package => package.Name, StringComparer.Ordinal))'),
    ("ds.lock doesn't keep what a package uses", P, 'if (uses.Count > 0)', 'if (uses.Count > 5)'),
    ("the locked version isn't kept", P,
     'pick = suiting.FirstOrDefault(candidate => candidate.Version.ToString() == locked.Version && candidate.Hash == locked.Hash)\n'
     '                        ?? suiting.FirstOrDefault(candidate => candidate.Version.ToString() == locked.Version);', 'pick = null;'),
    ('the oldest version is chosen', P, 'pick ??= suiting.OrderByDescending(candidate => candidate.Version)', 'pick ??= suiting.OrderBy(candidate => candidate.Version)'),
    ('the bundled copy of a version is chosen over the project\'s', P, '.ThenBy(candidate => candidate.Source).FirstOrDefault();', '.ThenByDescending(candidate => candidate.Source).FirstOrDefault();'),
    ("ds.toml's folder for a package isn't the only one", P, 'if (fromPath.Count > 0) return fromPath;', 'if (fromPath.Count > 99) return fromPath;'),
    ('a folder whose package is another is used', P, 'candidate.Manifest.Problems.Count == 0 && candidate.Name != name) is FoundPackage misnamed',
     'candidate.Manifest.Problems.Count == 0 && candidate.Name != candidate.Name) is FoundPackage misnamed'),
    ("the packages a package uses aren't chosen", P, 'for (int round = 0; round < 32; round++)', 'for (int round = 0; round < 1; round++)'),
    ('a package may use one of a higher layer', P, 'if (used.Layer > package.Layer)', 'if (used.Layer > PackageLayer.Prefabs)'),
    ("a package can't use one of its own layer", P, 'if (used.Layer > package.Layer)', 'if (used.Layer >= package.Layer)'),
    ("a package.toml's notes aren't told", P, 'foreach (string note in package.Manifest.Notes)\n                package.Problems.Add((false, $"{package.Name}: {note}"));',
     'foreach (string note in package.Manifest.Notes)\n                _ = note;'),
    ("no lock isn't told", P, 'if (Declared.Count > 0)\n                problems.Add', 'if (Declared.Count > 99)\n                problems.Add'),
    ("a package whose files changed isn't noticed", P, 'if (entry.Hash == package.Found.Hash)', 'if (entry.Hash is not null)'),
    ("a locked version that's gone is said to be here", P, 'bool lockedIsHere = Candidates(package.Name).Any(candidate => candidate.Version.ToString() == entry.Version);',
     'bool lockedIsHere = true;'),
    ("lock entries the project doesn't use aren't told", P, 'if (!chosen.ContainsKey(entry.Name) && !failures.ContainsKey(entry.Name))',
     'if (!chosen.ContainsKey(entry.Name) && failures.ContainsKey(entry.Name))'),
    ("a package ds.lock lacks isn't told", P, 'if (package.Declared || package.RequiredBy.Any(required => required.By != "an import"))',
     'if (package.Declared && package.RequiredBy.Count > 9)'),
    ("an undeclared import's absence from ds.lock is told too", P, 'if (package.Declared || package.RequiredBy.Any(required => required.By != "an import"))',
     'if (package.RequiredBy.Count > 0)'),
    ('every package is in ds.toml', P, 'ToList(), declaredNames.Contains(name));', 'ToList(), true);'),
    ('an import with no requirement takes no version', P, 'list.All(required => required.Requirement is null || required.Requirement.Matches(candidate.Version))',
     'list.All(required => required.Requirement is not null && required.Requirement.Matches(candidate.Version))'),

    # Finding packages.
    ("the bundled packages aren't found", P, '        available.AddRange(Bundled());\n', ''),
    ("the project's packages folder isn't looked in", P,
     '        available.AddRange(FindIn(Path.Combine(projectFolder, FolderName), PackageSource.Project, relative => FolderName + "/" + relative));\n', ''),
    ('packages in hidden folders are found', P, "if (relative == \".\" || relative.Split('/').Any(part => part.StartsWith('.'))) continue;", 'if (relative == ".") continue;'),
    ('a ds.toml folder without a package.toml is taken', P, 'if (!System.IO.File.Exists(Path.Combine(fullPath, PackageManifest.FileName)))', 'if (fullPath is null)'),
    ("ds.toml's path is ignored", P, 'else if (key == "path" && field is string pathText) path = pathText;', 'else if (key == "path" && field is string pathText) path = null;'),

    # Imports.
    ('"@name/file" imports the entry', P, 'if (string.IsNullOrEmpty(inside))', 'if (inside is not null || inside is null)'),
    ("an import may leave the package's folder", P, 'if (!PackageManifest.IsInside(full, package.Folder))', 'if (full is null)'),
    ("an import of a package ds.toml doesn't list fails", P, 'if (!chosen.ContainsKey(name) && !failures.ContainsKey(name))\n            RequireUndeclared(name);',
     'if (!chosen.ContainsKey(name) && !failures.ContainsKey(name))\n            _ = name;'),
    ("the innermost package isn't a file's", P, '(found is null || package.Folder.Length > found.Folder.Length)', '(found is null)'),
    ("a file of another copy is the build's", P, 'chosen.TryGetValue(found.Name, out var package) && package.Found == found ? package : null;',
     'chosen.TryGetValue(found.Name, out var package) ? package : null;'),
    ("an import of a package ds.toml doesn't list isn't told", U, 'if (byName && fromPackage is null && package is not null && !package.Declared)',
     'if (byName && fromPackage is null && package is not null && package.Name == "")'),
    ("a package importing a higher one it doesn't list isn't an error", U, 'if (package.Layer > fromPackage.Layer)\n                from.Diagnostics.Error',
     'if (package.Layer > PackageLayer.Prefabs)\n                from.Diagnostics.Error'),
    ('the listed imports are checked at the import, the unlisted not', U, '!fromPackage.Manifest.Dependencies.Any(dependency => dependency.Name == package.Name))',
     'fromPackage.Manifest.Dependencies.Any(dependency => dependency.Name == package.Name))'),
    ("another copy's file isn't told", U, '&& used.Found != other)', '&& used.Found == other)'),
    ('the versions suggested are the major\'s', U, 'static string Suggested(ChosenPackage package) => $"^{package.Version.Major}.{package.Version.Minor}";',
     'static string Suggested(ChosenPackage package) => $"^{package.Version.Major}.0";'),
    ("a package's problems are told at the top of the entry file", U, 'return import is null ? (entryDiagnostics, DocRange.Zero) : (import.From.Diagnostics, import.Range);',
     'return (entryDiagnostics, DocRange.Zero);'),

    # Costs.
    ('a package with errors is measured', U, 'if (entries.Count == 0 || HasErrors(package)) continue;', 'if (entries.Count == 0) continue;'),
    ('a measured cost is kept for every build', U, '.Append("build:" + Newtonsoft.Json.JsonConvert.SerializeObject(script.Settings.ForPackageCost()))', '.Append("build:")'),
    ('what a package uses is in its cost', U, 'return (cost.Less(usedCost), null);', 'return (cost, null);'),
    ("a package is measured without the build's settings", U, 'SourcedSettings = new(script.SettingsSource, script.Settings.ForPackageCost()),',
     'SourcedSettings = new(script.SettingsSource, new Settings.DsTomlSettings()),'),
    ("player variables aren't counted", U, 'players = alone.VarCollection.Count(false);', 'players = 0;'),
    ("a package adding more than it states isn't told", U, 'if (cost.Over(stated) is { Count: > 0 } over)', 'if (cost.Over(stated) is { Count: > 9 } over)'),
    ("a std package adding something isn't told", U, 'return cost.IsZero ? null : $"{package.Name} is a std package', 'return !cost.IsZero ? null : $"{package.Name} is a std package'),
    ("a package that doesn't state its cost isn't told", U, 'if (package.Manifest.Cost is not PackageCost stated)\n            return $"{package.Name} doesn\'t state its cost',
     'if (package.Manifest.Cost is not PackageCost stated)\n            return null;\n        _ = $"{package.Name} doesn\'t state its cost'),
    ("the hover doesn't say what calls cost", U, 'in this build.{stated} Calls to its code cost what they compile to, where they are."', 'in this build.{stated}"'),
    ('costs are written without thousands', P, 'count.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)', 'count.ToString(System.Globalization.CultureInfo.InvariantCulture)'),
    ('a cost of nothing is said as 0 elements', P, 'if (Elements > 0) parts.Add(Count(Elements, "element"));', 'parts.Add(Count(Elements, "element"));'),
    ('global and player variables count the same', VC, 'public int Count(bool isGlobal) => variableList(isGlobal).Count;', 'public int Count(bool isGlobal) => variableList(true).Count;'),
    ("subroutines aren't counted", SC, 'public int Count => Subroutines.Count;', 'public int Count => 0;'),

    # The hooks.
    ("a package's import has the file path's hover too", I, "if (!importText.StartsWith('@'))\n            script.AddHover", 'if (importText.Length >= 0)\n            script.AddHover'),
    ("the packages' problems aren't told", T, '            PackageUse.ReportResolution(entryPoint);\n', ''),
    ("packages aren't measured", T, '            PackageUse.Finish(translateSettings, entryPoint);\n', ''),
    ("a package's cost is measured with the project's [packages]", ST, '            copy.Packages = null;\n', ''),
]


def run(command, cwd):
    return subprocess.run(command, cwd=cwd, env=ENV, capture_output=True, text=True)


def places(number):
    entry = MUTATIONS[number - 1]
    return entry[2] if len(entry) == 3 else [(entry[2], entry[3])]


def mutated(number):
    """The file's path, its bytes, and its text with the mutation made (None when a place is not there once), and the
    counts of each place."""
    label, relative = MUTATIONS[number - 1][:2]
    path = SRC / relative
    original = path.read_bytes()
    text = original.decode()
    # The files may be CRLF: match either.
    crlf = '\r\n' in text
    counts = []
    for old, new in places(number):
        old_text, new_text = (old.replace('\n', '\r\n'), new.replace('\n', '\r\n')) if crlf else (old, new)
        counts.append(text.count(old_text))
        text = text.replace(old_text, new_text)
    return path, original, (text if all(count == 1 for count in counts) else None), counts


def main():
    args = [arg for arg in sys.argv[1:] if arg != '--check']
    chosen = [int(arg) for arg in args] or range(1, len(MUTATIONS) + 1)
    if '--check' in sys.argv:
        for number in chosen:
            counts = mutated(number)[3]
            if any(count != 1 for count in counts):
                print(f'{number:2} {MUTATIONS[number - 1][0]}: the place is there {counts} times', flush=True)
        print('checked', len(chosen), flush=True)
        return
    survived = []
    for number in chosen:
        label = MUTATIONS[number - 1][0]
        path, original, text, counts = mutated(number)
        if text is None:
            print(f'{number:2} {label}: the place is not there once ({counts})', flush=True)
            survived.append(number)
            continue
        try:
            path.write_bytes(text.encode())
            build = run(['dotnet', 'build'], TESTS)
            if build.returncode != 0:
                print(f'{number:2} {label}: KILLED (does not build)', flush=True)
                continue
            test = run(['dotnet', 'test', '--no-build', '--filter', FILTER], TESTS)
            failed = [line.strip() for line in test.stdout.splitlines() if line.strip().startswith('Failed ')]
            if test.returncode != 0:
                print(f'{number:2} {label}: KILLED by {len(failed)}: {"; ".join(failed)[:300]}', flush=True)
            else:
                print(f'{number:2} {label}: SURVIVED', flush=True)
                survived.append(number)
        finally:
            path.write_bytes(original)
    print('survived:', survived or 'none', flush=True)
    run(['dotnet', 'build'], TESTS)


if __name__ == '__main__':
    main()
