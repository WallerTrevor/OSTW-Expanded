using System;
using System.IO;
using System.Collections.Generic;
using Deltin.Deltinteger.Compiler.Parse;
using Newtonsoft.Json;

namespace Deltin.Deltinteger.LanguageServer.Settings
{
    using TomlSettings;

    // Gets the parser settings for the provided uri.
    public interface IParserSettingsResolver
    {
        ParserSettings GetParserSettings(Uri uri);
    }

    // An IParserSettingsResolver implementation that returns the default settings no matter which uri is provided.
    public struct DefaultSettingsResolver : IParserSettingsResolver
    {
        public ParserSettings GetParserSettings(Uri uri) => ParserSettings.Default;
    }

    // Watches ostw module files.
    public class ParserSettingsResolver : AbstractSettingsHandler<TomlFile<ParserSettingsResolver.ModuleSettingFileImport>>, IParserSettingsResolver
    {
        readonly LanguageServerBuilder _builder;

        // Watch for changes to files named module.json.
        public ParserSettingsResolver(LanguageServerBuilder builder) : base(builder, "**/module.json") { _builder = builder; }

        // Gets the ParserSettings for the specified uri: the symbols of the project's ds.toml, which #if lines test
        // (Directives.cs). The compile parses with the same, so a file is parsed once a change.
        public ParserSettings GetParserSettings(Uri uri) =>
            ParserSettings.ForSymbols(_builder.ProjectSettings?.GetProjectSettings(uri).Settings?.Symbols);

        protected override IEnumerable<string> GetFilesInWorkspaceFolder(string workspaceFolder) =>
            Directory.GetFiles(workspaceFolder, "module.json", SearchOption.AllDirectories);
        public override bool IsMatch(Uri uri) => GetFileName(uri) == "module.json";
        protected override TomlFile<ModuleSettingFileImport> Create(Uri uri, ITomlDiagnosticReporter reporter) => new TomlFile<ModuleSettingFileImport>(uri, reporter);


        public class ModuleSettingFileImport
        {
        }
    }
}