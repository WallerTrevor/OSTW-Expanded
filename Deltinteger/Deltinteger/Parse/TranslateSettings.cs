using System;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse.Settings;
using Deltin.Deltinteger.LanguageServer.Settings;

#nullable enable

namespace Deltin.Deltinteger.Parse;

public class TranslateSettings
{
    public Diagnostics Diagnostics { get; }
    public IFileGetter FileGetter { get; }
    public Func<VarCollection, Rule[]>? AdditionalRules { get; set; }
    public SourcedSettings<DsTomlSettings> SourcedSettings { get; set; }
    public OutputLanguage OutputLanguage { get; set; } = OutputLanguage.enUS;
    public Uri EntryPoint { get; set; }
    /// <summary>Stops after the script is analyzed, without making workshop code: enough for finding where
    /// things are used (the editor's rename), and much faster.</summary>
    public bool AnalyzeOnly { get; set; }
    /// <summary>The project's packages, already found and chosen (Packages.cs): given to the compiles that measure what a
    /// package costs, which import them as the project does.</summary>
    public ProjectPackages? Packages { get; set; }
    /// <summary>A compile that measures what a package costs (PackageUse.cs): it doesn't measure packages itself or tell
    /// the project's package problems.</summary>
    public bool MeasuringPackage { get; set; }
    /// <summary>The build the tests run in (Tests.cs): the project, with each test as a rule. It doesn't run tests or
    /// measure packages itself, and its workshop code is never shown.</summary>
    public bool TestBuild { get; set; }

    public TranslateSettings(Uri entryPoint, Diagnostics diagnostics, IFileGetter fileGetter)
    {
        EntryPoint = entryPoint;
        Diagnostics = diagnostics;
        FileGetter = fileGetter;
    }

    public TranslateSettings(Uri entryPoint) : this(entryPoint, new Diagnostics(), new LsFileGetter(null, new DefaultSettingsResolver()))
    {
    }

    public TranslateSettings(Diagnostics diagnostics, string content)
    {
        var uri = new Uri("inmemory://temp.ostw");
        EntryPoint = uri;
        Diagnostics = diagnostics;
        FileGetter = new MultiSourceFileGetter([
            new StaticFileGetter(uri, content),
            new LsFileGetter(null, new DefaultSettingsResolver())
        ]);
    }
}