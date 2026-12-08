using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.LanguageServer.Settings;
using Deltin.Deltinteger.Compiler;
using Deltin.Deltinteger.Compiler.Parse;
using System.IO;
using System.Threading.Tasks;

#nullable enable

namespace Deltin.Deltinteger.Parse;

public interface IFileGetter
{
    /// <summary>Gets an OSTW document from the specified uri.</summary>
    Document? GetScript(Uri uri);

    /// <summary>Gets the content of a file via its uri.</summary>
    string? GetContent(Uri uri);

    bool Exists(Uri uri);

    /// <summary>Gets several scripts at once, so that files which still need to be read and parsed can be done in parallel.
    /// Only a head start: the importer still calls GetScript for every file afterwards.</summary>
    IReadOnlyList<Document?> PreloadScripts(IReadOnlyList<Uri> uris) => uris.Select(GetScript).ToArray();
}

class MultiSourceFileGetter(IFileGetter[] sources) : IFileGetter
{
    public bool Exists(Uri uri) => sources.Any(s => s.Exists(uri));
    public string? GetContent(Uri uri)
    {
        foreach (var source in sources)
        {
            var content = source.GetContent(uri);
            if (content is not null)
                return content;
        }
        return null;
    }
    public Document? GetScript(Uri uri)
    {
        foreach (var source in sources)
        {
            var script = source.GetScript(uri);
            if (script is not null)
                return script;
        }
        return null;
    }
    public IReadOnlyList<Document?> PreloadScripts(IReadOnlyList<Uri> uris)
    {
        // Same priority as GetScript: each uri is taken from the first source that has it.
        var results = new Document?[uris.Count];
        foreach (var source in sources)
        {
            var missing = Enumerable.Range(0, uris.Count).Where(i => results[i] is null).ToArray();
            if (missing.Length == 0)
                break;
            var loaded = source.PreloadScripts(missing.Select(i => uris[i]).ToArray());
            for (int i = 0; i < missing.Length; i++)
                results[missing[i]] = loaded[i];
        }
        return results;
    }
}

class StaticFileGetter : IFileGetter
{
    readonly Dictionary<Uri, Document> items = [];
    public StaticFileGetter(Uri uri, string content) => items.Add(uri, new Document(uri, content));
    public bool Exists(Uri uri) => items.ContainsKey(uri);
    public string? GetContent(Uri uri) => null;
    public Document? GetScript(Uri uri) => items.GetValueOrDefault(uri);
}


class LsFileGetter : IFileGetter
{
    readonly DocumentHandler? _documentHandler;
    readonly IParserSettingsResolver _settingsResolver;
    // Importing scripts not being edited.
    readonly List<ImportedScript> _importedFiles = new List<ImportedScript>();

    public LsFileGetter(DocumentHandler? documentHandler, IParserSettingsResolver settingsResolver)
    {
        _documentHandler = documentHandler;
        _settingsResolver = settingsResolver;
    }

    public Document? GetScript(Uri uri)
    {
        // Get the content of the script being obtained.
        var doc = _documentHandler?.GetDocuments().FirstOrDefault(td => td.Uri.Compare(uri));
        if (doc != null) return doc;

        var importedFile = GetImportedFile(uri);
        importedFile?.Update();
        return importedFile?.Document;
    }

    public string? GetContent(Uri uri)
    {
        var file = GetImportedFile(uri);
        file?.Update();
        return file?.Content;
    }

    public bool Exists(Uri uri)
    {
        return _importedFiles.Any(f => f.Uri.Compare(uri)) || File.Exists(uri.LocalPath);
    }

    public IReadOnlyList<Document?> PreloadScripts(IReadOnlyList<Uri> uris)
    {
        var results = new Document?[uris.Count];
        var openDocuments = _documentHandler?.GetDocuments();

        // Decide what to load on this thread: the open documents, the cache and the settings resolver are not
        // thread-safe, so only reading and parsing the files themselves happens in parallel.
        var filesToLoad = new List<(Uri Uri, ParserSettings Settings, List<int> Indexes)>();
        for (int i = 0; i < uris.Count; i++)
        {
            var uri = uris[i];
            var openDocument = openDocuments?.FirstOrDefault(document => document.Uri.Compare(uri));
            if (openDocument is not null)
            {
                results[i] = openDocument;
                continue;
            }
            var cachedFile = _importedFiles.FirstOrDefault(file => file.Uri == uri);
            if (cachedFile is not null)
            {
                results[i] = cachedFile.Document;
                continue;
            }
            var sameFile = filesToLoad.FindIndex(file => file.Uri == uri);
            if (sameFile != -1)
                filesToLoad[sameFile].Indexes.Add(i);
            else if (File.Exists(uri.LocalPath))
                filesToLoad.Add((uri, _settingsResolver.GetParserSettings(uri), new List<int> { i }));
        }

        var loadedFiles = new ImportedScript?[filesToLoad.Count];
        Parallel.For(0, filesToLoad.Count, i =>
        {
            try
            {
                loadedFiles[i] = new ImportedScript(filesToLoad[i].Uri, _settingsResolver, filesToLoad[i].Settings);
            }
            catch (Exception)
            {
                // Left for GetScript, which reports the problem the same way it always has.
            }
        });

        // Cache them in a fixed order, on this thread.
        for (int i = 0; i < filesToLoad.Count; i++)
            if (loadedFiles[i] is ImportedScript loadedFile)
            {
                _importedFiles.Add(loadedFile);
                foreach (int index in filesToLoad[i].Indexes)
                    results[index] = loadedFile.Document;
            }
        return results;
    }

    private ImportedScript? GetImportedFile(Uri uri)
    {
        foreach (ImportedScript importedFile in _importedFiles)
            if (importedFile.Uri == uri)
                return importedFile;
        try
        {
            var newImportedFile = new ImportedScript(uri, _settingsResolver);
            _importedFiles.Add(newImportedFile);
            return newImportedFile;
        }
        catch (IOException)
        {
            return null;
        }
    }
}

class WebFileGetter : IFileGetter
{
    // Unlike LsFileGetter, WebFileGetter has all of the scripts available
    // right away. Since no scripts need to be created here we do not need
    // an IParserSettingsResolver
    readonly DocumentHandler _documentHandler;

    public WebFileGetter(DocumentHandler documentHandler)
    {
        _documentHandler = documentHandler;
    }

    public string? GetContent(Uri uri) => _documentHandler.TextDocumentFromUri(uri)?.GetContent();

    public Document? GetScript(Uri uri) => _documentHandler.TextDocumentFromUri(uri);

    public bool Exists(Uri uri)
    {
        bool result = _documentHandler.TextDocumentFromUri(uri) is not null;

        if (!result)
        {
            OstwJavascript.ConsoleLog($"Uri '{uri}' doesn't exists (available: {string.Join(", ", _documentHandler.GetDocuments().Select(d => d.Uri.ToString()))})");
        }

        return result;
    }
}