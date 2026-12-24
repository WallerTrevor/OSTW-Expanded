using Deltin.Deltinteger.Parse;
using Deltin.Deltinteger.Parse.Settings;

namespace Deltinteger.Tests;

/// <summary>Packages (backlog #28): package.toml, ds.toml's [packages], versions, ds.lock, layers and costs.</summary>
[TestClass]
public class PackagesTest
{
    // ~ Versions and requirements ~

    [TestMethod("Packages: versions are major.minor.patch, compared part by part")]
    public void Versions()
    {
        Assert.AreEqual(new PackageVersion(1, 4, 0), PackageVersion.Parse("1.4.0"));
        Assert.AreEqual(new PackageVersion(10, 0, 23), PackageVersion.Parse(" 10.0.23 "));
        foreach (var wrong in new[] { "1.4", "1", "1.4.0.2", "v1.4.0", "1.-4.0", "1.4.x", "", "1..0" })
            Assert.IsNull(PackageVersion.Parse(wrong), wrong);
        Assert.IsTrue(new PackageVersion(1, 10, 0) > new PackageVersion(1, 9, 9));
        Assert.IsTrue(new PackageVersion(2, 0, 0) > new PackageVersion(1, 99, 99));
        Assert.IsTrue(new PackageVersion(1, 4, 1) > new PackageVersion(1, 4, 0));
        Assert.IsTrue(new PackageVersion(1, 4, 0) >= new PackageVersion(1, 4, 0));
        Assert.IsTrue(new PackageVersion(1, 4, 0) <= new PackageVersion(1, 4, 0));
        Assert.IsFalse(new PackageVersion(1, 4, 0) < new PackageVersion(1, 4, 0));
        Assert.AreEqual("3.0.12", new PackageVersion(3, 0, 12).ToString());
    }

    static VersionRequirement Requirement(string text)
    {
        var requirement = VersionRequirement.Parse(text, out string? problem);
        Assert.IsNotNull(requirement, problem);
        return requirement;
    }

    static void Takes(string requirement, string from, string? below)
    {
        var parsed = Requirement(requirement);
        Assert.AreEqual(from, parsed.Lowest?.ToString(), requirement);
        Assert.AreEqual(below, parsed.Below?.ToString(), requirement);
    }

    [TestMethod("Packages: version requirements take the versions Cargo's do")]
    public void Requirements()
    {
        // ^ (and a version alone): up to the next change of the first part that isn't 0.
        Takes("^1.2.3", "1.2.3", "2.0.0");
        Takes("1.2.3", "1.2.3", "2.0.0");
        Takes("^1.2", "1.2.0", "2.0.0");
        Takes("^1", "1.0.0", "2.0.0");
        Takes("^0.2.3", "0.2.3", "0.3.0");
        Takes("^0.2", "0.2.0", "0.3.0");
        Takes("^0.0.3", "0.0.3", "0.0.4");
        Takes("^0.0", "0.0.0", "0.1.0");
        Takes("^0", "0.0.0", "1.0.0");
        // ~: the same minor version.
        Takes("~1.2.3", "1.2.3", "1.3.0");
        Takes("~1.2", "1.2.0", "1.3.0");
        Takes("~1", "1.0.0", "2.0.0");
        // =: that version.
        Takes("=1.2.3", "1.2.3", "1.2.4");
        Takes("=1.2", "1.2.0", "1.3.0");
        // Comparisons, with the parts not written as 0 (or the version after them).
        Takes(">=1.2", "1.2.0", null);
        Takes(">1.2", "1.3.0", null);
        Takes(">1.2.3", "1.2.4", null);
        Takes(">1", "2.0.0", null);
        Takes("<2", null, "2.0.0");
        Takes("<=1.4", null, "1.5.0");
        Takes("<=1.4.2", null, "1.4.3");
        // Wildcards and any.
        Takes("1.*", "1.0.0", "2.0.0");
        Takes("1.2.*", "1.2.0", "1.3.0");
        Takes("*", null, null);
        // All of several.
        Takes(">=1.2, <1.5", "1.2.0", "1.5.0");
        Takes("^1.2, <1.4", "1.2.0", "1.4.0");
        Takes(" >= 1.2 ,  < 1.5 ", "1.2.0", "1.5.0");
        Takes("<1.4, ^1.2", "1.2.0", "1.4.0");
        Takes(">=1.3, ^1.2", "1.3.0", "2.0.0");

        Assert.IsTrue(Requirement("^1.2").Matches(new PackageVersion(1, 9, 0)));
        Assert.IsTrue(Requirement("^1.2").Matches(new PackageVersion(1, 2, 0)));
        Assert.IsFalse(Requirement("^1.2").Matches(new PackageVersion(1, 1, 9)));
        Assert.IsFalse(Requirement("^1.2").Matches(new PackageVersion(2, 0, 0)));
        Assert.IsTrue(Requirement("*").Matches(new PackageVersion(0, 0, 1)));
        Assert.IsTrue(Requirement("<2").Matches(new PackageVersion(0, 0, 0)));
        Assert.IsFalse(Requirement("<2").Matches(new PackageVersion(2, 0, 0)));
        Assert.IsTrue(Requirement(">1.2").Matches(new PackageVersion(1, 3, 0)));
        Assert.IsFalse(Requirement(">1.2").Matches(new PackageVersion(1, 2, 9)));
    }

    [TestMethod("Packages: a requirement says in words what it takes, and what is wrong with one that can't be read")]
    public void RequirementWords()
    {
        Assert.AreEqual("1.2.0 or later, before 2.0.0", Requirement("^1.2").Describe());
        Assert.AreEqual("1.2.3", Requirement("=1.2.3").Describe());
        Assert.AreEqual("1.2.0 or later", Requirement(">=1.2").Describe());
        Assert.AreEqual("any before 2.0.0", Requirement("<2").Describe());
        Assert.AreEqual("any version", Requirement("*").Describe());
        Assert.AreEqual("^1.2", Requirement(" ^1.2 ").Text);

        foreach (var wrong in new[] { "", "latest", "^1.x.2", "^1.*", "1.2.3.4", ">=", "v1", "1.2,", "~", "1.-2" })
        {
            Assert.IsNull(VersionRequirement.Parse(wrong, out string? problem), wrong);
            StringAssert.Contains(problem, "isn't a version requirement", wrong);
            StringAssert.Contains(problem, "\"^1.2\" (1.2.0 or later, before 2.0.0)");
        }
        Assert.IsNull(VersionRequirement.Parse(">=2, <1.5", out string? none));
        Assert.AreEqual("\">=2, <1.5\" takes no version at all: it asks for 2.0.0 or later, but before 1.5.0", none);
        Assert.IsNull(VersionRequirement.Parse(">=1.5, <1.5", out _));
    }

    // ~ ds.toml ~

    [TestMethod("Packages: ds.toml's [packages] is read as names and versions, or tables")]
    public void DsToml()
    {
        var model = Tomlyn.Toml.ToModel<DsTomlSettings>("""
            symbols = ["DEBUG"]

            [packages]
            ostw-library = "^1.0"
            turret-kit = { path = "../turret-kit", version = "~1.4" }
            """);
        Assert.IsNotNull(model.Packages);
        Assert.AreEqual("^1.0", model.Packages["ostw-library"]);
        var turretKit = (IDictionary<string, object>)model.Packages["turret-kit"];
        Assert.AreEqual("../turret-kit", turretKit["path"]);
        Assert.AreEqual("~1.4", turretKit["version"]);
        Assert.IsNull(Tomlyn.Toml.ToModel<DsTomlSettings>("").Packages);
        // A table of its own works too.
        var table = Tomlyn.Toml.ToModel<DsTomlSettings>("[packages.turret-kit]\npath = \"../turret-kit\"\n");
        Assert.AreEqual("../turret-kit", ((IDictionary<string, object>)table.Packages!["turret-kit"])["path"]);
        // Offered while typing in ds.toml.
        var completion = DsTomlSettings.SettingsCompletionList.Single(item => item.Label == "packages");
        Assert.AreEqual("packages = { ostw-library = \"^1.0\" }", completion.InsertText);
        // The settings a package's cost is measured with: the build's, without what is only the project's.
        var settings = new DsTomlSettings { EntryPoint = "main.ostw", OutFile = "out.txt", Symbols = ["DEBUG"], Packages = new() { ["ostw-library"] = "^1.0" } };
        var forCost = settings.ForPackageCost();
        Assert.IsNull(forCost.EntryPoint);
        Assert.IsNull(forCost.OutFile);
        Assert.IsNull(forCost.Packages);
        CollectionAssert.AreEqual(new[] { "DEBUG" }, forCost.Symbols);
        Assert.AreEqual("main.ostw", settings.EntryPoint);
    }

    // ~ package.toml ~

    const string Systems = "name = \"kit\"\nversion = \"1.0.0\"\nlayer = \"systems\"\n";

    [TestMethod("Packages: package.toml gives a package's name, version, layer, entry, dependencies and cost")]
    public void Manifest()
    {
        using var project = new Project();
        project.Write("kit/main.ostw", "");
        var manifest = PackageManifest.Parse(project.At("kit"), """
            name = "turret-kit"
            version = "1.4.0"
            layer = "prefabs"
            entry = "main.ostw"
            description = "Turrets that track the nearest enemy."

            [dependencies]
            ostw-library = "^1.0"
            radar = "~0.3"

            [cost]
            rules = 4
            variables = 3
            subroutines = 1
            elements = 220
            """);
        Assert.AreEqual(0, manifest.Problems.Count, string.Join(" | ", manifest.Problems));
        Assert.AreEqual(0, manifest.Notes.Count, string.Join(" | ", manifest.Notes));
        Assert.AreEqual("turret-kit", manifest.Name);
        Assert.AreEqual(new PackageVersion(1, 4, 0), manifest.Version);
        Assert.AreEqual(PackageLayer.Prefabs, manifest.Layer);
        Assert.AreEqual("main.ostw", manifest.Entry);
        Assert.AreEqual("Turrets that track the nearest enemy.", manifest.Description);
        Assert.AreEqual(project.At("kit/package.toml"), manifest.File);
        CollectionAssert.AreEqual(new[] { "ostw-library ^1.0", "radar ~0.3" }, manifest.Dependencies.Select(dependency => dependency.Name + " " + dependency.Requirement.Text).ToArray());
        Assert.AreEqual(new PackageCost(4, 3, 1, 220), manifest.Cost);

        // A std package that doesn't state its cost costs nothing; another doesn't state one.
        Assert.AreEqual(PackageCost.Zero, PackageManifest.Parse(project.At("kit"), "name = \"kit\"\nversion = \"1.0.0\"\nlayer = \"std\"\n").Cost);
        Assert.IsNull(PackageManifest.Parse(project.At("kit"), Systems).Cost);
        Assert.AreEqual(PackageLayer.Systems, PackageManifest.Parse(project.At("kit"), Systems).Layer);
    }

    [TestMethod("Packages: what is wrong with a package.toml is said, and what OSTW doesn't use is noted")]
    public void ManifestProblems()
    {
        using var project = new Project();
        project.Write("kit/main.ostw", "");
        project.Write("outside.ostw", "");
        string Problems(string text) => string.Join(" | ", PackageManifest.Parse(project.At("kit"), text).Problems);
        string Notes(string text) => string.Join(" | ", PackageManifest.Parse(project.At("kit"), text).Notes);

        Assert.AreEqual("its package.toml has no name: write name = \"my-package\" | its package.toml has no version: write version = \"1.0.0\" | its package.toml has no layer: write layer = \"std\", \"systems\" or \"prefabs\"", Problems(""));
        Assert.AreEqual("\"Turret Kit\" can't be a package's name: a package's name is lowercase letters, digits, - and _, starting with a letter, like turret-kit",
            Problems("name = \"Turret Kit\"\nversion = \"1.0.0\"\nlayer = \"std\""));
        Assert.AreEqual("\"1.0\" isn't a version: write it as major.minor.patch, like \"1.0.0\"", Problems("name = \"kit\"\nversion = \"1.0\"\nlayer = \"std\""));
        StringAssert.StartsWith(Problems("name = \"kit\"\nversion = \"1.0.0\"\nlayer = \"core\""), "\"core\" isn't a layer: a package is std (adds nothing until its code is used), systems");
        Assert.AreEqual("its entry, missing.ostw, isn't there", Problems(Systems + "entry = \"missing.ostw\""));
        Assert.AreEqual("its entry, ../outside.ostw, is outside the package's folder", Problems(Systems + "entry = \"../outside.ostw\""));
        StringAssert.StartsWith(Problems(Systems + "entry = 3"), "its entry is the file import \"@name\"; imports");
        Assert.AreEqual("its [dependencies] is a table of the packages it uses: ostw-library = \"^1.0\"", Problems(Systems + "dependencies = 3"));
        StringAssert.StartsWith(Problems(Systems + "[dependencies]\nRadar = \"^1.0\""), "\"Radar\" in its [dependencies] can't be a package's name");
        Assert.AreEqual("it lists itself in its [dependencies]", Problems(Systems + "[dependencies]\nkit = \"^1.0\""));
        Assert.AreEqual("radar in its [dependencies] needs the versions it takes, as a string: radar = \"^1.0\"", Problems(Systems + "[dependencies]\nradar = 1"));
        StringAssert.StartsWith(Problems(Systems + "[dependencies]\nradar = \"latest\""), "radar in its [dependencies]: \"latest\" isn't a version requirement");
        Assert.AreEqual("its [cost] is a table: rules, variables, subroutines and elements", Problems(Systems + "cost = 5"));
        Assert.AreEqual("its [cost] needs rules, variables, subroutines and elements (it has no variables or subroutines or elements)", Problems(Systems + "[cost]\nrules = 1"));
        Assert.AreEqual("its [cost]'s rules is a whole number, 0 or more", Problems(Systems + Cost(-1, 0, 0, 0)));
        Assert.AreEqual("its [cost]'s elements is a whole number, 0 or more", Problems(Systems + Cost(0, 0, 0, 0).Replace("elements = 0", "elements = \"220\"")));
        Assert.AreEqual("a std package adds nothing until its code is used, so its [cost] is all 0 (one with rules or variables of its own is a systems package)",
            Problems("name = \"kit\"\nversion = \"1.0.0\"\nlayer = \"std\"\n" + Cost(0, 1, 0, 0)));
        Assert.AreEqual("", Problems("name = \"kit\"\nversion = \"1.0.0\"\nlayer = \"std\"\n" + Cost(0, 0, 0, 0)));
        StringAssert.StartsWith(Problems("name = "), "its package.toml isn't valid TOML: ");

        Assert.AreEqual("its package.toml has author, which OSTW doesn't use: it reads name, version, layer, entry, description, [dependencies] and [cost]", Notes(Systems + "author = \"me\""));
        Assert.AreEqual("its [cost] has load, which OSTW doesn't use: it reads rules, variables, subroutines and elements", Notes(Systems + Cost(1, 0, 0, 5) + "load = 3\n"));
        Assert.AreEqual("", Problems(Systems + Cost(1, 0, 0, 5) + "load = 3\n"));
    }

    // ~ The packages that come with OSTW-Expanded ~

    [TestMethod("Packages: ostw-library (std) and pathfinding (systems) come with OSTW-Expanded")]
    public void Bundled()
    {
        using var project = new Project();
        var packages = ProjectPackages.For(null, null, project.Folder);
        var library = packages.Available.Single(package => package.Name == "ostw-library");
        var pathfinding = packages.Available.Single(package => package.Name == "pathfinding");
        foreach (var package in new[] { library, pathfinding })
        {
            Assert.AreEqual(PackageSource.Bundled, package.Source);
            Assert.AreEqual("bundled", package.Where);
            Assert.AreEqual("comes with OSTW-Expanded", package.WhereInWords);
            Assert.AreEqual(0, package.Manifest.Problems.Count, string.Join(" | ", package.Manifest.Problems));
            Assert.AreEqual(0, package.Manifest.Notes.Count, string.Join(" | ", package.Manifest.Notes));
        }
        Assert.AreEqual(PackageLayer.Std, library.Manifest.Layer);
        Assert.AreEqual("library.ostw", library.Manifest.Entry);
        Assert.AreEqual(PackageCost.Zero, library.Manifest.Cost);
        Assert.AreEqual(PackageLayer.Systems, pathfinding.Manifest.Layer);
        Assert.AreEqual("maps/all-maps.ostw", pathfinding.Manifest.Entry);
        Assert.AreEqual(new PackageCost(51, 6, 5, 5733), pathfinding.Manifest.Cost);
        // Pathfinding's folder is in the library's, but its files aren't the library's.
        Assert.IsTrue(PackageManifest.IsInside(pathfinding.Folder, library.Folder));
        Assert.IsFalse(PackageHash.Files(library.Folder).Any(file => file.Relative.StartsWith("pathfinding/")));
        Assert.IsTrue(PackageHash.Files(library.Folder).Any(file => file.Relative == "library.ostw"));
        Assert.IsTrue(PackageHash.Files(pathfinding.Folder).Any(file => file.Relative == "pathfinding.ostw"));
        Assert.AreEqual(pathfinding, packages.FoundPackageOf(Path.Combine(pathfinding.Folder, "maps", "hanamura.ostw")));
        Assert.AreEqual(library, packages.FoundPackageOf(Path.Combine(library.Folder, "core", "core.ostw")));
        StringAssert.StartsWith(library.Hash, "sha256:");

        // A copy in the project's packages folder, of the same version, is used over the bundled one.
        project.Package("packages/ostw-library", "ostw-library", "1.0.0", "std");
        project.Write("ds.toml", "[packages]\nostw-library = \"^1.0\"\n");
        Assert.AreEqual(PackageSource.Project, project.Packages().Chosen["ostw-library"].Found.Source);
    }

    [TestMethod("Packages: importing ostw-library adds nothing, and pathfinding no more than it states")]
    public void BundledCosts()
    {
        using var project = new Project();
        project.Write("ds.toml", "[packages]\nostw-library = \"^1.0\"\npathfinding = \"^1.0\"\n");
        project.Write("main.ostw", """
            import "@ostw-library";
            import "@pathfinding";
            rule: "Distance" { define distance = FlatDistanceBetween(Vector(0, 0, 0), Vector(3, 0, 4)); }
            """);
        project.Lock();
        foreach (bool optimize in new[] { false, true })
        {
            var compiled = project.Compile(optimize: optimize).AssertNoProblems();
            Assert.AreEqual(PackageCost.Zero, compiled.Cost("ostw-library"));
            var pathfinding = compiled.Cost("pathfinding");
            Assert.AreEqual((51, 6, 5, 1, 5), (pathfinding.Rules, pathfinding.Variables, pathfinding.Subroutines, pathfinding.PlayerVariables, pathfinding.GlobalVariables));
            Assert.AreEqual(optimize ? 5715 : 5733, pathfinding.Elements);
            StringAssert.Contains(compiled.Hover(project.At("main.ostw"), 0), "Importing it adds nothing in this build. It states at most nothing.");
        }
        // One map's file, or a build for one map, adds less.
        project.Write("main.ostw", "import \"@pathfinding/maps/hanamura.ostw\";\n");
        Assert.AreEqual(11, project.Compile(optimize: true).Cost("pathfinding").Rules);
        project.Write("main.ostw", "import \"@pathfinding\";\n");
        var hanamura = project.Compile(optimize: true, maps: ["Hanamura"]);
        Assert.AreEqual(11, hanamura.Cost("pathfinding").Rules);
        string hover = hanamura.Hover(project.At("main.ostw"), 0);
        StringAssert.Contains(hover, "**pathfinding** 1.0.0 · systems package: runs on its own, with rules and variables of its own");
        StringAssert.Contains(hover, "Comes with OSTW-Expanded · locked in ds.lock");
        StringAssert.Contains(hover, "Importing it adds 11 rules, 6 variables, 5 subroutines and 1,800 elements in this build. It states at most 51 rules, 6 variables, 5 subroutines and 5,733 elements.");
    }

    // ~ Versions, ds.lock ~

    [TestMethod("Packages: each package is the newest version every requirement takes, and the locked one while it suits")]
    public void Choosing()
    {
        using var project = new Project();
        foreach (var version in new[] { "1.4.0", "1.5.2", "2.0.0" })
            project.Package($"packages/turret-kit-{version}", "turret-kit", version, "systems", more: Cost(0, 0, 0, 0), code: $"// {version}\n");
        // Hidden folders are left out.
        project.Package("packages/.trash/turret-kit-1.9.0", "turret-kit", "1.9.0", "systems", more: Cost(0, 0, 0, 0), code: "// 1.9.0\n");
        project.Write("ds.toml", "[packages]\nturret-kit = \"^1.4\"\n");
        project.Write("main.ostw", "import \"@turret-kit\";\n");

        var chosen = project.Packages().Chosen["turret-kit"];
        Assert.AreEqual("1.5.2", chosen.Version.ToString());
        Assert.AreEqual("packages/turret-kit-1.5.2", chosen.Found.Where);
        Assert.AreEqual(PackageSource.Project, chosen.Found.Source);
        Assert.IsTrue(chosen.Declared);
        CollectionAssert.AreEqual(new[] { ("the project", "^1.4") }, chosen.RequiredBy.ToArray());
        Assert.AreEqual(PackageLockState.NoLock, chosen.LockState);
        project.Compile().AssertProblem("Warning", "main.ostw", 0, "The project's packages aren't locked yet: lock them (the editor's Packages box, or Deltinteger --lock)");

        project.Lock();
        var locked = project.Compile().AssertNoProblems();
        Assert.AreEqual(PackageLockState.Locked, locked.Script.PackageUse.Packages!.Chosen["turret-kit"].LockState);
        StringAssert.Contains(locked.Hover(project.At("main.ostw"), 0), "In packages/turret-kit-1.5.2 · locked in ds.lock");

        // A newer version that the requirement takes: the locked one is kept.
        project.Package("packages/turret-kit-1.6.0", "turret-kit", "1.6.0", "systems", more: Cost(0, 0, 0, 0), code: "// 1.6.0\n");
        Assert.AreEqual("1.5.2", project.Packages().Chosen["turret-kit"].Version.ToString());
        project.Compile().AssertNoProblems();

        // The locked version is gone: the newest is used, and that is said.
        Directory.Delete(project.At("packages/turret-kit-1.5.2"), true);
        project.Compile().AssertProblem("Warning", "main.ostw", 0,
            "ds.lock has turret-kit 1.5.2, which isn't here any more: this build uses 1.6.0 (in packages/turret-kit-1.6.0). Lock again to keep it, or bring 1.5.2 back");
        Assert.AreEqual(PackageLockState.OtherVersion, project.Packages().Chosen["turret-kit"].LockState);
        project.Lock();
        project.Compile().AssertNoProblems();

        // ds.toml asks for versions the locked one isn't.
        project.Write("ds.toml", "[packages]\nturret-kit = \"^2.0\"\n");
        project.Compile().AssertProblem("Warning", "main.ostw", 0,
            "ds.lock has turret-kit 1.6.0, but it doesn't suit what is asked for now (the project: ^2.0): this build uses 2.0.0. Lock again to keep it");
        project.Lock();
        project.Compile().AssertNoProblems();

        // The locked version's files changed.
        project.Write("packages/turret-kit-2.0.0/main.ostw", "// changed since\n");
        project.Compile().AssertProblem("Warning", "main.ostw", 0, "turret-kit 2.0.0's files changed since it was locked: it isn't the turret-kit ds.lock has. Lock again if the change is meant");
        Assert.AreEqual(PackageLockState.Changed, project.Packages().Chosen["turret-kit"].LockState);
        project.Lock();

        // A package ds.lock doesn't have yet, and one the project doesn't use any more.
        project.Package("packages/radar", "radar", "0.3.1", "std");
        project.Write("ds.toml", "[packages]\nradar = \"~0.3\"\n");
        project.Write("main.ostw", "import \"@radar\";\n");
        var changed = project.Compile();
        changed.AssertProblem("Warning", "main.ostw", 0, "radar isn't in ds.lock yet: lock again to add it");
        changed.AssertProblem("Warning", "main.ostw", 0, "ds.lock has turret-kit 2.0.0, which the project doesn't use any more: lock again to take it out");
        Assert.AreEqual(2, changed.Problems.Count);
        project.Lock();
        project.Compile().AssertNoProblems();
    }

    [TestMethod("Packages: ds.lock keeps each package's version, layer, source, hash and the packages it uses")]
    public void LockFile()
    {
        using var project = new Project();
        project.Package("packages/radar", "radar", "1.2.0", "systems", more: Cost(9, 9, 9, 999));
        project.Package("packages/radar-hud", "radar-hud", "0.1.0", "prefabs", more: "\n[dependencies]\nradar = \"^1.0\"\nostw-library = \"^1.0\"\n" + Cost(9, 9, 9, 999));
        project.Write("ds.toml", "[packages]\nradar-hud = \"^0.1\"\n");
        var packages = project.Packages();
        CollectionAssert.AreEquivalent(new[] { "ostw-library", "radar", "radar-hud" }, packages.Chosen.Keys.ToArray());
        CollectionAssert.AreEqual(new[] { ("radar-hud 0.1.0", "^1.0") }, packages.Chosen["radar"].RequiredBy.ToArray());
        Assert.IsFalse(packages.Chosen["radar"].Declared);
        var (written, message) = packages.WriteLock();
        Assert.IsTrue(written);
        Assert.AreEqual($"Locked 3 packages in {project.At("ds.lock")}: ostw-library 1.0.0, radar 1.2.0, radar-hud 0.1.0", message);

        string text = File.ReadAllText(project.At("ds.lock"));
        StringAssert.StartsWith(text, "# ds.lock: the exact packages this project builds with, written by OSTW-Expanded.\n");
        StringAssert.Contains(text, $"\n[[package]]\nname = \"ostw-library\"\nversion = \"1.0.0\"\nlayer = \"std\"\nsource = \"bundled\"\nhash = \"{packages.Chosen["ostw-library"].Found.Hash}\"\n");
        StringAssert.Contains(text, $"\n[[package]]\nname = \"radar\"\nversion = \"1.2.0\"\nlayer = \"systems\"\nsource = \"packages/radar\"\nhash = \"{packages.Chosen["radar"].Found.Hash}\"\n");
        StringAssert.Contains(text, $"\n[[package]]\nname = \"radar-hud\"\nversion = \"0.1.0\"\nlayer = \"prefabs\"\nsource = \"packages/radar-hud\"\nhash = \"{packages.Chosen["radar-hud"].Found.Hash}\"\ndependencies = [\"radar 1.2.0\", \"ostw-library 1.0.0\"]\n");
        Assert.IsTrue(text.IndexOf("name = \"ostw-library\"") < text.IndexOf("name = \"radar\"") && text.IndexOf("name = \"radar\"") < text.IndexOf("name = \"radar-hud\""));

        var read = PackageLock.Parse(text);
        Assert.IsNull(read.Problem);
        Assert.AreEqual(3, read.Entries.Count);
        Assert.AreEqual(new[] { "radar 1.2.0", "ostw-library 1.0.0" }.Length, read.Find("radar-hud")!.Dependencies.Count);
        Assert.AreEqual("packages/radar", read.Find("radar")!.Where);
        Assert.AreEqual(packages.Chosen["radar"].Found.Hash, read.Find("radar")!.Hash);
        Assert.IsTrue(project.Packages().Chosen.Values.All(package => package.LockState == PackageLockState.Locked));

        StringAssert.StartsWith(PackageLock.Parse("name = ").Problem, "it isn't valid TOML: ");
        Assert.AreEqual("a [[package]] in it has no name or version", PackageLock.Parse("[[package]]\nversion = \"1.0.0\"\n").Problem);
        Assert.AreEqual("its packages are written [[package]]", PackageLock.Parse("package = 3\n").Problem);
        Assert.AreEqual(0, PackageLock.Parse("").Entries.Count);

        // A ds.lock that can't be read.
        project.Write("ds.lock", "[[package]\n");
        project.Write("main.ostw", "import \"@radar-hud\";\n");
        StringAssert.Contains(project.Compile().AssertProblem("Warning", "main.ostw", 0, "ds.lock can't be read ("), "): lock again to write it anew");

        // Locking needs a ds.toml, and every package found.
        Assert.AreEqual((false, "The project has no ds.toml to keep ds.lock next to: packages are locked for a project with a ds.toml"),
            ProjectPackages.For(null, null, project.Folder).WriteLock());
        project.Write("ds.toml", "[packages]\nghost = \"^1.0\"\n");
        var (refused, why) = project.Packages().WriteLock();
        Assert.IsFalse(refused);
        StringAssert.StartsWith(why, "The packages can't be locked until every one is found: There's no package called ghost");
    }

    [TestMethod("Packages: a hash of a package's files, line endings aside, hidden files and packages inside it left out")]
    public void Hashes()
    {
        using var project = new Project();
        project.Package("one", "one", "1.0.0", "std", code: "rule: \"A\" {\n}\n");
        project.Package("two", "one", "1.0.0", "std", code: "rule: \"A\" {\r\n}\r\n");
        Assert.AreEqual(PackageHash.Of(project.At("one")), PackageHash.Of(project.At("two")));
        string before = PackageHash.Of(project.At("one"));
        project.Write("one/.hidden/notes.txt", "x");
        project.Write("one/.editorconfig", "x");
        project.Package("one/inner", "inner", "1.0.0", "std", code: "// inner\n");
        Assert.AreEqual(before, PackageHash.Of(project.At("one")));
        CollectionAssert.AreEqual(new[] { "main.ostw", "package.toml" }, PackageHash.Files(project.At("one")).Select(file => file.Relative).OrderBy(file => file).ToArray());
        project.Write("one/extra/more.ostw", "// more\n");
        Assert.AreNotEqual(before, PackageHash.Of(project.At("one")));
        CollectionAssert.Contains(PackageHash.Files(project.At("one")).Select(file => file.Relative).ToArray(), "extra/more.ostw");
        // A file changed to as many bytes is read again (its time changed).
        string beforeChange = PackageHash.Of(project.At("one"));
        Thread.Sleep(20);
        project.Write("one/main.ostw", "rule: \"B\" {\n}\n");
        Assert.AreNotEqual(beforeChange, PackageHash.Of(project.At("one")));
        Assert.AreNotEqual(PackageHash.Of(project.At("two")), PackageHash.Of(project.At("one")));
        // The same files under other names.
        project.Package("three", "one", "1.0.0", "std", code: "rule: \"A\" {\n}\n");
        File.Move(project.At("three/main.ostw"), project.At("three/main2.ostw"));
        Assert.AreNotEqual(PackageHash.Of(project.At("two")), PackageHash.Of(project.At("three")));
    }

    // ~ Finding packages ~

    [TestMethod("Packages: a package that isn't found, or has no version every requirement takes, is told where it is imported")]
    public void NotFound()
    {
        using var project = new Project();
        project.Write("ds.toml", "[packages]\nghost = \"^1.0\"\n");
        project.Write("main.ostw", "rule: \"Main\" { }\nimport \"@ghost\";\n");
        var missing = project.Compile();
        string message = missing.AssertProblem("Error", "main.ostw", 1, "There's no package called ghost");
        Assert.AreEqual($"There's no package called ghost: OSTW looks in the project's packages folder ({project.At("packages")}) and the packages that come with OSTW-Expanded. Found: ostw-library, pathfinding. For one elsewhere, give its folder in ds.toml: ghost = {{ path = \"../ghost\" }}", message);
        // Not imported: at the top of the entry file.
        project.Write("main.ostw", "rule: \"Main\" { }\n");
        project.Compile().AssertProblem("Error", "main.ostw", 0, "There's no package called ghost");

        // Two packages that want versions no one version is.
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: Cost(0, 0, 0, 0));
        project.Package("packages/arena", "arena", "1.0.0", "prefabs", more: "\n[dependencies]\nradar = \"^2.0\"\n" + Cost(0, 0, 0, 0));
        project.Write("ds.toml", "[packages]\nradar = \"^1.0\"\narena = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@radar\";\n");
        Assert.AreEqual("No version of radar here suits every package that uses it: the project asks for ^1.0 (1.0.0 or later, before 2.0.0); arena 1.0.0 asks for ^2.0 (2.0.0 or later, before 3.0.0). Here: 1.0.0 (in packages/radar)",
            project.Compile().AssertProblem("Error", "main.ostw", 0, "No version of radar"));

        // ds.toml's own problems.
        project.Write("main.ostw", "rule: \"Main\" { }\n");
        void Declared(string entry, string expected)
        {
            project.Write("ds.toml", "[packages]\n" + entry + "\n");
            project.Compile().AssertProblem("Error", "main.ostw", 0, expected);
        }
        Declared("radar = 5", "radar in ds.toml's [packages] isn't written as OSTW reads it: write radar = \"^1.0\", or radar = { path = \"../radar\", version = \"^1.0\" }");
        Declared("radar = { tag = \"x\" }", "radar in ds.toml's [packages] has tag, which OSTW doesn't use");
        Declared("radar = { }", "radar in ds.toml's [packages] needs the versions it takes or the folder it is in");
        Declared("Radar = \"^1.0\"", "\"Radar\" in ds.toml's [packages] can't be a package's name");
        Declared("radar = \"newest\"", "radar in ds.toml's [packages]: \"newest\" isn't a version requirement");
        Declared("radar = { path = \"vendor/none\" }", $"ds.toml gives radar's folder as vendor/none, but there's no package.toml in {project.At("vendor/none")}");
        project.Package("vendor/other", "other", "1.0.0", "std");
        Declared("radar = { path = \"vendor/other\" }", "ds.toml gives radar's folder as vendor/other, but the package there is other: its package.toml names it");
        project.Write("packages/broken/package.toml", "name = \"broken\"\nversion = \"1\"\nlayer = \"std\"\n");
        Declared("broken = \"^1.0\"", $"broken can't be used: {project.At("packages/broken/package.toml")}: \"1\" isn't a version: write it as major.minor.patch, like \"1.0.0\"");
    }

    [TestMethod("Packages: a package in a folder ds.toml gives is that folder's, whatever else is found")]
    public void PathPackages()
    {
        using var project = new Project();
        project.Package("vendor/radar", "radar", "1.1.0", "systems", more: Cost(1, 0, 0, 3), code: "rule: \"Vendor radar\" { Wait(1); }\n");
        project.Package("packages/radar", "radar", "1.9.0", "systems", more: Cost(1, 0, 0, 3), code: "rule: \"Project radar\" { Wait(1); }\n");
        project.Write("ds.toml", "[packages]\nradar = { path = \"vendor/radar\", version = \"^1.0\" }\n");
        project.Write("main.ostw", "import \"@radar\";\n");
        project.Lock();
        var compiled = project.Compile().AssertNoProblems();
        StringAssert.Contains(compiled.Code, "Vendor radar");
        Assert.IsFalse(compiled.Code.Contains("Project radar"));
        var chosen = compiled.Script.PackageUse.Packages!.Chosen["radar"];
        Assert.AreEqual((PackageSource.Path, "vendor/radar", "at vendor/radar, as ds.toml gives"), (chosen.Found.Source, chosen.Found.Where, chosen.Found.WhereInWords));
        StringAssert.Contains(File.ReadAllText(project.At("ds.lock")), "source = \"vendor/radar\"");
        // Its version must still suit.
        project.Write("ds.toml", "[packages]\nradar = { path = \"vendor/radar\", version = \"^2.0\" }\n");
        project.Compile().AssertProblem("Error", "main.ostw", 0, "No version of radar here suits every package that uses it: the project asks for ^2.0 (2.0.0 or later, before 3.0.0). Here: 1.1.0 (at vendor/radar, as ds.toml gives)");
    }

    // ~ Imports ~

    [TestMethod("Packages: \"@name\" imports a package's entry, \"@name/file\" a file of it")]
    public void Imports()
    {
        using var project = new Project();
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: Cost(2, 0, 0, 6), code: "rule: \"Radar entry\" { Wait(1); }\n");
        project.Write("packages/radar/extra/sweep.ostw", "rule: \"Radar sweep\" { Wait(1); }\n");
        project.Package("packages/noentry", "noentry", "1.0.0", "std", entry: null);
        project.Write("packages/noentry/b.ostw", "");
        project.Write("packages/noentry/a.del", "");
        project.Write("ds.toml", "[packages]\nradar = \"^1.0\"\nnoentry = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@radar\";\nimport \"@radar/extra/sweep.ostw\";\n");
        project.Lock();
        var compiled = project.Compile().AssertNoProblems();
        StringAssert.Contains(compiled.Code, "Radar entry");
        StringAssert.Contains(compiled.Code, "Radar sweep");
        Assert.AreEqual(2, compiled.Cost("radar").Rules);

        void Wrong(string import, string expected)
        {
            project.Write("main.ostw", "rule: \"Main\" { }\nimport \"" + import + "\";\n");
            Assert.AreEqual(expected, project.Compile().AssertProblem("Error", "main.ostw", 1, expected));
        }
        Wrong("@noentry", "noentry has no entry to import it as a whole: import a file of it, like \"@noentry/a.del\"");
        Wrong("@radar/../noentry/b.ostw", "\"@radar/../noentry/b.ostw\" is outside radar's folder");
        Wrong("@Radar", "\"@Radar\" isn't a package's import: write \"@name\" for a package's entry, or \"@name/file.ostw\" for a file of it (a package's name is lowercase letters, digits, - and _, starting with a letter, like turret-kit)");
        Wrong("@", "\"@\" isn't a package's import: write \"@name\" for a package's entry, or \"@name/file.ostw\" for a file of it (a package's name is lowercase letters, digits, - and _, starting with a letter, like turret-kit)");
        Wrong("@radar/extra/none.ostw", $"The file '{project.At("packages/radar/extra/none.ostw")}' does not exist.");
    }

    [TestMethod("Packages: a package imported without being in ds.toml is used, and said")]
    public void Undeclared()
    {
        using var project = new Project();
        project.Package("packages/radar", "radar", "1.3.0", "systems", more: Cost(1, 0, 0, 3), code: "rule: \"Radar\" { Wait(1); }\n");
        // With no ds.toml, packages are looked for next to the entry file.
        project.Write("main.ostw", "import \"@radar\";\n");
        var compiled = project.Compile();
        StringAssert.Contains(compiled.Code, "Radar");
        Assert.AreEqual("radar isn't in ds.toml's [packages], so its version isn't checked or locked: add radar = \"^1.3\" there",
            compiled.AssertProblem("Warning", "main.ostw", 0, "isn't in ds.toml's [packages]"));
        Assert.AreEqual(1, compiled.Problems.Count);
        Assert.AreEqual(1, compiled.Cost("radar").Rules);
        // With a ds.toml and a lock: only that is said, not that the lock lacks it.
        project.Write("ds.toml", "[packages]\nostw-library = \"^1.0\"\n");
        project.Lock();
        compiled = project.Compile();
        compiled.AssertProblem("Warning", "main.ostw", 0, "radar isn't in ds.toml's [packages]");
        Assert.AreEqual(1, compiled.Problems.Count);
        CollectionAssert.AreEqual(new[] { "radar" }, compiled.Script.PackageUse.Packages!.Undeclared.ToArray());
    }

    [TestMethod("Packages: a file of another copy of a package the build uses is said")]
    public void OtherCopy()
    {
        using var project = new Project();
        project.Package("packages/radar-1.0.0", "radar", "1.0.0", "systems", more: Cost(0, 0, 0, 0), code: "// 1.0.0\n");
        project.Package("packages/radar-1.1.0", "radar", "1.1.0", "systems", more: Cost(0, 0, 0, 0), code: "// 1.1.0\n");
        project.Write("ds.toml", "[packages]\nradar = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@radar\";\nimport \"packages/radar-1.0.0/main.ostw\";\n");
        project.Lock();
        Assert.AreEqual("This is a file of radar 1.0.0 (in packages/radar-1.0.0), but the project builds with radar 1.1.0 (in packages/radar-1.1.0): import it as \"@radar/main.ostw\"",
            project.Compile().AssertProblem("Warning", "main.ostw", 1, "This is a file of radar 1.0.0"));
        // The build's own copy imported by its path is fine.
        project.Write("main.ostw", "import \"packages/radar-1.1.0/main.ostw\";\n");
        project.Compile().AssertNoProblems();
    }

    // ~ Layers ~

    [TestMethod("Packages: a package uses only packages of its own layer or below, and lists those it uses")]
    public void Layers()
    {
        using var project = new Project();
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: "\n[dependencies]\narena = \"^1.0\"\n" + Cost(0, 0, 0, 0));
        project.Package("packages/arena", "arena", "1.0.0", "prefabs", more: Cost(0, 0, 0, 0));
        project.Write("ds.toml", "[packages]\nradar = \"^1.0\"\n");
        project.Write("main.ostw", "rule: \"Main\" { }\nimport \"@radar\";\n");
        project.Lock();
        var higher = project.Compile();
        Assert.AreEqual("radar is a systems package, so it can't use arena, a prefabs package: a package uses only packages of its own layer or below (std, then systems, then prefabs)",
            higher.AssertProblem("Error", "main.ostw", 1, "radar is a systems package"));
        // A package with errors isn't measured: they are told already.
        Assert.IsFalse(higher.Script.PackageUse.Costs.ContainsKey("radar"));

        // A package listing one of a higher layer: said where the package is imported, once.
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: Cost(0, 0, 0, 0));
        project.Package("packages/mathx", "mathx", "1.0.0", "std", more: "\n[dependencies]\nradar = \"^1.0\"\n", code: "import \"@radar\";\n");
        project.Write("ds.toml", "[packages]\nmathx = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@mathx\";\n");
        project.Lock();
        var listed = project.Compile();
        Assert.AreEqual(1, listed.Problems.Count, string.Join(" | ", listed.Problems));
        listed.AssertProblem("Error", "main.ostw", 0, "mathx is a std package, so it can't use radar, a systems package");
        // Not listing it: said at its import of it.
        project.Package("packages/mathx", "mathx", "1.0.0", "std", code: "import \"@radar\";\n");
        project.Write("ds.toml", "[packages]\nmathx = \"^1.0\"\nradar = \"^1.0\"\n");
        project.Lock();
        var unlistedHigher = project.Compile();
        Assert.AreEqual(1, unlistedHigher.Problems.Count, string.Join(" | ", unlistedHigher.Problems));
        unlistedHigher.AssertProblem("Error", "packages/mathx/main.ostw", 0, "mathx is a std package, so it can't use radar, a systems package");

        // A package that imports another without listing it.
        project.Package("packages/arena", "arena", "1.0.0", "prefabs", more: Cost(0, 0, 0, 0), code: "import \"@radar\";\n");
        project.Write("ds.toml", "[packages]\narena = \"^1.0\"\nradar = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@arena\";\n");
        project.Lock();
        var unlisted = project.Compile();
        Assert.AreEqual(1, unlisted.Problems.Count, string.Join(" | ", unlisted.Problems));
        Assert.AreEqual("arena uses radar without listing it in its package.toml's [dependencies], so the version it needs isn't checked: add radar = \"^1.0\" there",
            unlisted.AssertProblem("Warning", "packages/arena/main.ostw", 0, "arena uses radar"));

        // One of its own layer is fine.
        project.Package("packages/sonar", "sonar", "1.0.0", "systems", more: "\n[dependencies]\nradar = \"^1.0\"\n" + Cost(0, 0, 0, 0), code: "import \"@radar\";\n");
        project.Write("ds.toml", "[packages]\nsonar = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@sonar\";\n");
        project.Lock();
        project.Compile().AssertNoProblems();
    }

    // ~ Costs ~

    const string RadarCode = """
        globalvar define radarTargets = [];
        playervar define radarPing;
        rule: "Radar sweep"
        {
            radarTargets = AllPlayers();
            Sweep();
        }
        void Sweep() "Radar sweep"
        {
            radarTargets = FilteredArray(radarTargets, IsAlive(ArrayElement()));
        }
        """;

    [TestMethod("Packages: what importing a package adds is measured and checked against what it states")]
    public void Costs()
    {
        using var project = new Project();
        project.Write("ds.toml", "[packages]\nradar = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@radar\";\nrule: \"Mine\" { radarTargets = []; }\n");

        // Not stated.
        project.Package("packages/radar", "radar", "1.0.0", "systems", code: RadarCode);
        project.Lock();
        var unstated = project.Compile();
        Assert.AreEqual("radar doesn't state its cost: add [cost] to its package.toml. Importing it adds 3 rules, 2 variables, 1 subroutine and 13 elements in this build: rules = 3, variables = 2, subroutines = 1, elements = 13",
            unstated.AssertProblem("Warning", "main.ostw", 0, "doesn't state its cost"));
        var cost = unstated.Cost("radar");
        Assert.AreEqual((3, 2, 1, 13, 1, 1), (cost.Rules, cost.Variables, cost.Subroutines, cost.Elements, cost.GlobalVariables, cost.PlayerVariables));
        StringAssert.Contains(unstated.Hover(project.At("main.ostw"), 0), "Importing it adds 3 rules, 2 variables, 1 subroutine and 13 elements in this build. It doesn't state its cost.");

        // Stated as it is, or more: fine.
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: Cost(3, 2, 1, 13), code: RadarCode);
        project.Lock();
        project.Compile().AssertNoProblems();
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: Cost(5, 4, 3, 100), code: RadarCode);
        project.Lock();
        var more = project.Compile().AssertNoProblems();
        string hover = more.Hover(project.At("main.ostw"), 0);
        StringAssert.Contains(hover, "**radar** 1.0.0 · systems package: runs on its own, with rules and variables of its own");
        StringAssert.Contains(hover, "In packages/radar · locked in ds.lock");
        StringAssert.Contains(hover, "Importing it adds 3 rules, 2 variables, 1 subroutine and 13 elements in this build. It states at most 5 rules, 4 variables, 3 subroutines and 100 elements. Calls to its code cost what they compile to, where they are.");
        Assert.AreEqual(1, more.HoverCount(project.At("main.ostw"), 0), "the package's hover, not the file path's too");

        // Stated as less.
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: Cost(2, 2, 1, 10), code: RadarCode);
        project.Lock();
        Assert.AreEqual("radar states it adds at most 2 rules, 2 variables, 1 subroutine and 10 elements, but importing it adds 3 rules (it states 2), 13 elements (it states 10) in this build: update [cost] in its package.toml",
            project.Compile().AssertProblem("Warning", "main.ostw", 0, "states it adds at most"));

        // A std package must add nothing.
        project.Package("packages/radar", "radar", "1.0.0", "std", code: RadarCode);
        project.Lock();
        Assert.AreEqual("radar is a std package, which adds nothing until its code is used, but importing it adds 3 rules, 2 variables, 1 subroutine and 13 elements in this build: a package with rules or variables of its own is a systems package",
            project.Compile().AssertProblem("Warning", "main.ostw", 0, "is a std package"));
    }

    [TestMethod("Packages: a package's cost leaves out what the packages it uses cost")]
    public void CostOfLayers()
    {
        using var project = new Project();
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: Cost(3, 2, 1, 13), code: RadarCode);
        project.Package("packages/radar-hud", "radar-hud", "1.0.0", "prefabs", more: "\n[dependencies]\nradar = \"^1.0\"\n" + Cost(1, 0, 0, 10), code: """
            import "@radar";
            rule: "Radar HUD"
            {
                radarTargets = [];
                Wait(1);
            }
            """);
        project.Write("ds.toml", "[packages]\nradar-hud = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@radar-hud\";\n");
        project.Lock();
        var compiled = project.Compile().AssertNoProblems();
        var hud = compiled.Cost("radar-hud");
        Assert.AreEqual((1, 0, 0), (hud.Rules, hud.Variables, hud.Subroutines));
        Assert.IsTrue(hud.Elements is > 0 and <= 10, hud.Elements.ToString());
        var radar = compiled.Cost("radar");
        Assert.AreEqual((3, 2, 1, 13), (radar.Rules, radar.Variables, radar.Subroutines, radar.Elements));
        StringAssert.Contains(compiled.Hover(project.At("main.ostw"), 0), "Uses radar 1.0.0.");
    }

    [TestMethod("Packages: a package that doesn't compile on its own can't be measured, and that is said")]
    public void CostNotMeasured()
    {
        using var project = new Project();
        project.Package("packages/scoreboard", "scoreboard", "1.0.0", "prefabs", more: Cost(1, 0, 0, 10), code: "rule: \"Score\" { projectScore = 5; }\n");
        project.Write("ds.toml", "[packages]\nscoreboard = \"^1.0\"\n");
        project.Write("main.ostw", "globalvar define projectScore;\nimport \"@scoreboard\";\n");
        project.Lock();
        var compiled = project.Compile();
        string message = compiled.AssertProblem("Warning", "main.ostw", 1, "What scoreboard costs can't be measured");
        StringAssert.StartsWith(message, "What scoreboard costs can't be measured: its files have errors when compiled on their own: ");
        StringAssert.EndsWith(message, "(main.ostw, line 1)");
        Assert.AreEqual(1, compiled.Problems.Count);
        StringAssert.Contains(compiled.Hover(project.At("main.ostw"), 1), "What it costs can't be measured: its files have errors when compiled on their own");
    }

    [TestMethod("Packages: a project without packages has none of this, and a rename's compile measures nothing")]
    public void NoPackages()
    {
        using var project = new Project();
        project.Write("ds.toml", "symbols = [\"DEBUG\"]\n");
        project.Write("other.ostw", "rule: \"Other\" { }\n");
        project.Write("main.ostw", "import \"other.ostw\";\nimport \"!OSTW library/core/core.ostw\";\n");
        var compiled = project.Compile().AssertNoProblems();
        Assert.IsNull(compiled.Script.PackageUse.Packages);
        Assert.AreEqual(0, compiled.Script.PackageUse.Imports.Count);
        Assert.IsFalse(File.Exists(project.At("ds.lock")));

        project.Package("packages/radar", "radar", "1.0.0", "systems", more: Cost(3, 2, 1, 13), code: RadarCode);
        project.Write("ds.toml", "[packages]\nradar = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@radar\";\n");
        project.Lock();
        var analyzed = project.Compile(analyzeOnly: true).AssertNoProblems();
        Assert.AreEqual(0, analyzed.Script.PackageUse.Costs.Count);
        StringAssert.Contains(analyzed.Hover(project.At("main.ostw"), 0), "It states it adds at most 3 rules, 2 variables, 1 subroutine and 13 elements.");
        // Compiling never writes ds.lock.
        File.Delete(project.At("ds.lock"));
        project.Compile();
        Assert.IsFalse(File.Exists(project.At("ds.lock")));
    }

    [TestMethod("Packages: what a package.toml has that OSTW doesn't use is said at its import")]
    public void ManifestNotes()
    {
        using var project = new Project();
        project.Package("packages/radar", "radar", "1.0.0", "systems", more: "author = \"me\"\n" + Cost(0, 0, 0, 0));
        project.Write("ds.toml", "[packages]\nradar = \"^1.0\"\n");
        project.Write("main.ostw", "rule: \"Main\" { }\nimport \"@radar\";\n");
        project.Lock();
        Assert.AreEqual("radar: its package.toml has author, which OSTW doesn't use: it reads name, version, layer, entry, description, [dependencies] and [cost]",
            project.Compile().AssertProblem("Warning", "main.ostw", 1, "has author"));
    }

    [TestMethod("Packages: a package's tests are its own: a project using it neither analyzes nor runs them")]
    public void OwnTests()
    {
        using var project = new Project();
        project.Package("packages/kit", "kit", "1.0.0", "std", more: Cost(0, 0, 0, 0),
            code: "Number Twice(Number value): value * 2;\ntest \"Kit's own\" { assert(Twice(2) == 5); }\n");
        project.Write("ds.toml", "[packages]\nkit = \"^1.0\"\n");
        project.Write("main.ostw", "import \"@kit\";\ntest \"Mine\" { assert(Twice(2) == 4); }\n");
        project.Lock();
        var compiled = project.Compile().AssertNoProblems();
        var test = compiled.Script.GetComponent<TestsComponent>().All.Single();
        Assert.AreEqual("Mine", test.Name);
        Assert.AreEqual(TestStatus.Passed, test.Result!.Status, test.Result.Message);
    }

    // ~ Projects on disk ~

    /// <summary>A project in a folder of its own, deleted afterwards.</summary>
    sealed class Project : IDisposable
    {
        public string Folder { get; } = Directory.CreateTempSubdirectory("ostw-packages-").FullName;

        public string At(string relative) => Path.Combine(Folder, relative);

        public string Write(string relative, string text)
        {
            string path = At(relative);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return path;
        }

        /// <summary>A package.toml, and an entry file when it has one.</summary>
        public void Package(string folder, string name, string version, string layer, string? entry = "main.ostw", string more = "", string? code = "")
        {
            Write(folder + "/package.toml", $"name = \"{name}\"\nversion = \"{version}\"\nlayer = \"{layer}\"\n" + (entry is null ? "" : $"entry = \"{entry}\"\n") + more);
            if (entry is not null && code is not null) Write(folder + "/" + entry, code);
        }

        public ProjectPackages Packages() => ProjectPackages.ForDsToml(At("ds.toml"));

        public void Lock() => Assert.IsTrue(Packages().WriteLock().Written);

        public Compiled Compile(string entry = "main.ostw", bool optimize = false, bool analyzeOnly = false, string[]? maps = null)
        {
            TestUtils.Setup();
            string dsToml = At("ds.toml");
            bool hasToml = File.Exists(dsToml);
            var settings = hasToml ? Tomlyn.Toml.ToModel<DsTomlSettings>(File.ReadAllText(dsToml), dsToml, new() { IgnoreMissingProperties = true }) : new DsTomlSettings();
            settings.CStyleWorkshopOutput = true;
            settings.OptimizeOutput = optimize;
            settings.CompileMiscellaneousComments = false;
            settings.Maps = maps?.ToList();
            var translate = new TranslateSettings(new Uri(At(entry))) { SourcedSettings = new(hasToml ? new Uri(dsToml) : null, settings), AnalyzeOnly = analyzeOnly };
            return new Compiled(new DeltinScript(translate), translate.Diagnostics, Folder);
        }

        public void Dispose()
        {
            try { Directory.Delete(Folder, true); } catch (IOException) { }
        }
    }

    sealed record Compiled(DeltinScript Script, Diagnostics Diagnostics, string Folder)
    {
        /// <summary>Every error and warning: the file's path from the project folder, the line (from 0) and the message.</summary>
        public List<(string File, int Line, string Severity, string Message)> Problems => Diagnostics.GetPublishDiagnostics()
            .SelectMany(file => file.Diagnostics
                .Where(diagnostic => diagnostic.Severity is OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity.Error or OmniSharp.Extensions.LanguageServer.Protocol.Models.DiagnosticSeverity.Warning)
                .Select(diagnostic => (Path.GetRelativePath(Folder, file.Uri.ToUri().LocalPath).Replace('\\', '/'), diagnostic.Range.Start.Line, diagnostic.Severity!.Value.ToString(), diagnostic.Message)))
            .ToList();

        public Compiled AssertNoProblems()
        {
            Assert.AreEqual(0, Problems.Count, "Unexpected problems: " + string.Join(" | ", Problems.Select(problem => $"{problem.File}:{problem.Line + 1} {problem.Message}")));
            return this;
        }

        /// <summary>A problem with this text, at this file and line (from 0): returns its message.</summary>
        public string AssertProblem(string severity, string file, int line, string containing)
        {
            var found = Problems.Where(problem => problem.Message.Contains(containing)).ToList();
            Assert.AreEqual(1, found.Count, $"Expected one problem with \"{containing}\"; problems: " + string.Join(" | ", Problems.Select(problem => $"{problem.File}:{problem.Line + 1} {problem.Severity} {problem.Message}")));
            Assert.AreEqual((file, line, severity), (found[0].File, found[0].Line, found[0].Severity), found[0].Message);
            return found[0].Message;
        }

        public string Code => Script.WorkshopCode;

        public PackageCost Cost(string package)
        {
            Assert.IsTrue(Script.PackageUse.Costs.TryGetValue(package, out var result), "Not measured: " + package);
            Assert.IsNotNull(result.Cost, result.Problem);
            return result.Cost;
        }

        /// <summary>The hover of the import on a line (from 0) of a file, by its full path.</summary>
        public string Hover(string path, int line)
        {
            var script = Script.Importer.ScriptFiles.Single(found => found.Uri.LocalPath == path);
            return script.GetHoverRanges().Last(range => range.Range.Start.Line == line).Content.ToString(false);
        }

        public int HoverCount(string path, int line) =>
            Script.Importer.ScriptFiles.Single(found => found.Uri.LocalPath == path).GetHoverRanges().Count(range => range.Range.Start.Line == line);
    }

    static string Cost(int rules, int variables, int subroutines, int elements) =>
        $"\n[cost]\nrules = {rules}\nvariables = {variables}\nsubroutines = {subroutines}\nelements = {elements}\n";
}
