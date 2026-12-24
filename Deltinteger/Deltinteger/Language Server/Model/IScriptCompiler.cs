namespace Deltin.Deltinteger.LanguageServer;

using System;
using Deltin.Deltinteger.Parse;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.LanguageServer.Model;

interface IScriptCompiler
{
    void Compile(Document triggerDocument);
    DeltinScript Current();
}

class ScriptCompiler : IScriptCompiler
{
    readonly IDocumentEvent documentEvent;
    readonly IDsSettingsProvider projectSettings;
    readonly OstwLangServer languageServer;
    DeltinScript deltinScript;

    public ScriptCompiler(LanguageServerBuilder builder, IDocumentEvent documentEvent)
    {
        this.documentEvent = documentEvent;
        projectSettings = builder.ProjectSettings;
        languageServer = builder.Server;
    }

    public void Compile(Document triggerDocument)
    {
        try
        {
            var settings = projectSettings.GetProjectSettings(triggerDocument.Uri);

            Diagnostics diagnostics = new Diagnostics();
            deltinScript = new DeltinScript(new TranslateSettings(triggerDocument.Uri, diagnostics, languageServer.FileGetter)
            {
                OutputLanguage = languageServer.ConfigurationHandler.OutputLanguage,
                SourcedSettings = settings
            });

            if (!deltinScript.Importer.DidImport(triggerDocument.Uri))
                diagnostics.FromUri(triggerDocument.Uri).Warning($"{triggerDocument.Uri.LocalPath} is not compiled from any path to the entry_point", DocRange.Zero);

            LeftOutHints.Add(deltinScript, diagnostics);

            // Publish result.
            var publishDiagnostics = diagnostics.GetPublishDiagnostics();

            if (deltinScript.WorkshopCode != null)
            {
                documentEvent.Publish(deltinScript.WorkshopCode, deltinScript.ElementCount, publishDiagnostics);
            }
            else
            {
                documentEvent.Publish(diagnostics.OutputDiagnostics(), -1, publishDiagnostics);
            }
        }
        catch (Exception ex)
        {
            documentEvent.CompilationException(ex);
        }
    }

    public DeltinScript Current() => deltinScript;
}

/// <summary>Lines an #if leaves out of this build (Directives.cs), and the game's asserts a build without DEBUG leaves out
/// (Asserts.cs), get a hint marked unnecessary, which VS Code shows faded.</summary>
public static class LeftOutHints
{
    public const string Message = "Left out of this build by an #if: the symbols it tests are set in ds.toml's symbols";

    public static void Add(DeltinScript script, Diagnostics diagnostics)
    {
        foreach (var file in script.Importer.ScriptFiles)
            if (file.Document.ParseResult?.Directives is Compiler.Parse.DirectiveResult directives)
                foreach (var leftOut in directives.LeftOut)
                    diagnostics.FromUri(file.Uri).AddDiagnostic(new Diagnostic(Message, leftOut, Diagnostic.Hint) { unnecessary = true });
        if (script.IsComponent<AssertsComponent>(out var asserts))
            foreach (var (file, range) in asserts.LeftOutRanges())
                diagnostics.FromUri(file.Uri).AddDiagnostic(new Diagnostic(AssertsComponent.LeftOutHint, range, Diagnostic.Hint) { unnecessary = true });
        // Dead code (DeadCode.cs): what the workshop code leaves out is faded. A variable always 0 isn't: its uses still
        // are what the code says.
        foreach (var finding in script.DeadCode.Findings())
            diagnostics.FromUri(finding.Location.uri).AddDiagnostic(new Diagnostic(DeadCode.HintOf(finding), (finding.Whole ?? finding.Location).range, Diagnostic.Hint)
            {
                unnecessary = finding.Kind != "unset"
            });
    }
}
