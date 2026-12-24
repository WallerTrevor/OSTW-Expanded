using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Lobby;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Json;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.SyntaxTree;
using Newtonsoft.Json.Linq;
using CompletionItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItem;
using CompletionItemKind = OmniSharp.Extensions.LanguageServer.Protocol.Models.CompletionItemKind;
using Deltin.Deltinteger.Lobby2.Legacy;

namespace Deltin.Deltinteger.Parse;

public class Importer
{
    public List<Uri> ImportedFiles { get; } = new List<Uri>();
    public List<ScriptFile> ScriptFiles { get; } = new List<ScriptFile>();
    public IFileGetter FileGetter { get; }
    private readonly Diagnostics _diagnostics;
    private readonly DeltinScript _deltinScript;

    public Importer(DeltinScript deltinScript, IFileGetter fileGetter)
    {
        _deltinScript = deltinScript;
        _diagnostics = deltinScript.Diagnostics;
        FileGetter = fileGetter;
    }

    /// <summary>Begin importing from the entry point.</summary>
    public void FromEntryPoint(DeltinScript deltinScript, Uri entryPoint)
    {
        var rootDocument = FileGetter.GetScript(entryPoint);
        if (rootDocument is not null)
        {
            // Every file is parsed with the build's symbols, which its #if lines test (Directives.cs).
            rootDocument.ParseFor(_deltinScript.ParserSettings);
            PreloadImportedScripts(rootDocument);
            var rootScript = new ScriptFile(_diagnostics, rootDocument);
            ImportedFiles.Add(rootScript.Uri);
            CollectScriptFiles(deltinScript, rootScript);
        }
    }

    /// <summary>
    /// Reads and parses every script the project imports, many files at a time, before the import walk below runs.
    /// Only the parsing happens early: CollectScriptFiles still visits the files one by one in the same order as
    /// before, so the import order, diagnostics and compiled output stay the same.
    /// </summary>
    void PreloadImportedScripts(Document rootDocument)
    {
        var seenPaths = new HashSet<string> { rootDocument.Uri.LocalPath };
        var currentLevel = new List<Document> { rootDocument };
        while (currentLevel.Count > 0)
        {
            // The scripts the current level imports, in the order they're written.
            var nextUris = new List<Uri>();
            foreach (var document in currentLevel)
            {
                var rootItems = document.ParseResult?.Syntax?.RootItems;
                if (rootItems is null)
                    continue;
                RootElement.Iter(rootItems, import: importContext =>
                {
                    // Same path rules as GetImportedFile, for scripts imported as a whole.
                    if (!importContext.File || importContext.Identifier is not null)
                        return;
                    string path = ResolveImport(importContext.File.Text.RemoveQuotes(), document.Uri.LocalPath, out _);
                    if (path is null || Path.GetExtension(path).ToLower() is not (".del" or ".ostw" or ".workshop"))
                        return;
                    if (seenPaths.Add(path))
                        nextUris.Add(new Uri(path));
                });
            }
            if (nextUris.Count == 0)
                break;
            currentLevel = FileGetter.PreloadScripts(nextUris).OfType<Document>().ToList();
            foreach (var document in currentLevel)
                document.ParseFor(_deltinScript.ParserSettings);
        }
    }

    /// <summary>Includes all import statements in the project.</summary>
    public void CollectScriptFiles(DeltinScript deltinScript, ScriptFile scriptFile)
    {
        ScriptFiles.Add(scriptFile);

        FileImporter importer = new(scriptFile.Diagnostics, this);

        // Get the imported files.
        RootElement.Iter(scriptFile.Context.RootItems, import: importFileContext =>
        {
            if (importFileContext.File)
            {
                string directory = GetImportedFile(deltinScript, scriptFile, importer, importFileContext);
                if (Directory.Exists(directory))
                    AddImportCompletion(deltinScript, scriptFile, directory, importFileContext.File.Range);
            }
        });
    }

    public static void AddImportCompletion(DeltinScript deltinScript, ScriptFile script, string directory, DocRange range)
    {
        List<CompletionItem> completionItems = new List<CompletionItem>();
        var directories = Directory.GetDirectories(directory);
        var files = Directory.GetFiles(directory);

        var parent = Directory.GetParent(directory);
        if (parent is not null)
        {
            completionItems.Add(new CompletionItem()
            {
                Label = "../",
                Detail = parent.FullName,
                Kind = CompletionItemKind.Folder
            });
        }

        foreach (var dir in directories)
            completionItems.Add(new CompletionItem()
            {
                Label = Path.GetFileName(dir),
                Detail = dir,
                Kind = CompletionItemKind.Folder
            });

        foreach (var file in files)
            completionItems.Add(new CompletionItem()
            {
                Label = Path.GetFileName(file),
                Detail = file,
                Kind = CompletionItemKind.File
            });

        script.AddCompletionRange(new CompletionRange(deltinScript, completionItems.ToArray(), range, CompletionRangeKind.ClearRest));
    }

    string GetImportedFile(DeltinScript deltinScript, ScriptFile script, FileImporter importer, Import importFileContext)
    {
        // If the file being imported is being imported as an object, get the variable name.
        string variableName = importFileContext.Identifier?.Text;

        DocRange stringRange = importFileContext.File.Range;

        ImportResult importResult = importer.Import(
            stringRange,
            importFileContext.File.Text.RemoveQuotes(),
            script.Uri
        );
        if (!importResult.SuccessfulReference) return importResult.Directory;

        // Add hover and definition info. A package's import gets what the package is and costs (PackageUse.cs).
        script.AddDefinitionLink(stringRange, new Location(importResult.Uri, DocRange.Zero));
        string importText = importFileContext.File.Text.RemoveQuotes();
        if (!importText.StartsWith('@'))
            script.AddHover(stringRange, importResult.FilePath);
        Imported(script, stringRange, importText, importResult.FilePath);

        if (importResult.ShouldImport)
        {
            // Import the file if it should be imported.
            if (variableName == null)
                switch (importResult.FileType)
                {
                    // Get script file.
                    case ".del":
                    case ".ostw":
                    case ".workshop":
                        var importedDocument = FileGetter.GetScript(importResult.Uri);
                        importedDocument?.ParseFor(_deltinScript.ParserSettings);
                        ScriptFile importedScript = new ScriptFile(_diagnostics, importedDocument);
                        CollectScriptFiles(deltinScript, importedScript);
                        break;

                    // Get lobby settings.
                    case ".json":
                    case ".lobby":
                        var json = FileGetter.GetContent(importResult.Uri);
                        deltinScript.WorkshopSettings.Merge(ParseLegacySettingsJson.ParseJson(json, script, stringRange));
                        break;

                }
            else
                switch (importResult.FileType)
                {
                    case ".json":
                        string json = FileGetter.GetContent(importResult.Uri);

                        JObject jsonData = JObject.Parse(json);
                        InternalVar jsonVar = new InternalVar(variableName, new JsonType(jsonData));

                        if (((JsonType)jsonVar.CodeType).ContainsDeepArrays())
                            script.Diagnostics.Error("JSON Arrays cannot include objects or arrays.", stringRange);

                        // At the top level of the file's project, or of the library for a library file (Namespaces.cs).
                        _deltinScript.Namespaces.RootOf(script).Storage.AddVariable(jsonVar, script.Diagnostics, importFileContext.Identifier.Range);
                        _deltinScript.DefaultIndexAssigner.Add(jsonVar, Element.Null());
                        break;
                }

        }
        return importResult.Directory;
    }

    public bool DidImport(Uri uri) => ImportedFiles.Contains(uri);

    /// <summary>The file an import names: "@name" a package's (Packages.cs), anything else a path from the importing
    /// file, as always. Null when it names none, with the problem when there is one.</summary>
    public string ResolveImport(string text, string referencingPath, out string problem) =>
        _deltinScript.PackageUse.Resolve(text, referencingPath, out problem);

    /// <summary>After an import is read: the packages check it and keep it.</summary>
    internal void Imported(ScriptFile script, DocRange range, string text, string path) =>
        _deltinScript.PackageUse.Imported(script, range, text, path);
}

class FileImporter
{
    public Importer Importer { get; }
    public List<Uri> ImportedInThisScope { get; } = new List<Uri>();
    public FileDiagnostics Diagnostics { get; }

    public FileImporter(FileDiagnostics diagnostics, Importer importer)
    {
        Diagnostics = diagnostics;
        Importer = importer;
    }

    public ImportResult Import(DocRange errorRange, string relativePath, Uri referencePath)
    {
        return new ImportResult(this, errorRange, relativePath, referencePath);
    }
}

class ImportResult
{
    public Uri Uri { get; }
    public bool SuccessfulReference { get; }
    public bool ShouldImport { get; }
    public string Directory { get; }
    public string FilePath { get; }
    public string FileType { get; }

    public ImportResult(FileImporter fileImporter, DocRange importRange, string relativePath, Uri referencingFile)
    {
        string resultingPath = fileImporter.Importer.ResolveImport(relativePath, referencingFile.LocalPath, out string problem);

        // Syntax error if the filename has invalid characters, or a package's import names no file (Packages.cs).
        if (resultingPath == null)
        {
            fileImporter.Diagnostics.Error(problem ?? "File path contains invalid characters.", importRange);
            return;
        }
        Uri = new Uri(resultingPath);
        Directory = Path.GetDirectoryName(resultingPath);
        FilePath = resultingPath;
        FileType = Path.GetExtension(FilePath).ToLower();

        // Syntax error if the file does not exist.
        if (!fileImporter.Importer.FileGetter.Exists(Uri))
        {
            fileImporter.Diagnostics.Error($"The file '{resultingPath}' does not exist.", importRange);
            return;
        }

        // Syntax error if the file is importing itself.
        if (Uri.Compare(referencingFile))
        {
            fileImporter.Diagnostics.Warning("File is importing itself.", importRange);
            return;
        }

        SuccessfulReference = true;

        // Warning if the file was already imported.
        if (fileImporter.ImportedInThisScope.Any(u => u.Compare(Uri)))
        {
            fileImporter.Diagnostics.Warning("This file was already imported.", importRange);
            return;
        }

        // Silently fail if another file already imported the file being imported.
        if (fileImporter.Importer.ImportedFiles.Any(u => u.Compare(Uri))) return;

        ShouldImport = true;
        fileImporter.ImportedInThisScope.Add(Uri);
        fileImporter.Importer.ImportedFiles.Add(Uri);
    }
}