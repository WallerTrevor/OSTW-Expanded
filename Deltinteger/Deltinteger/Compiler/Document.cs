#nullable enable
using System;
using System.Linq;
using Deltin.Deltinteger.Compiler.Parse;
using Deltin.Deltinteger.LanguageServer;
using Deltin.Deltinteger.Cache;
using TextDocumentItem = OmniSharp.Extensions.LanguageServer.Protocol.Models.TextDocumentItem;
using Deltin.Deltinteger.Compiler.Parse.Lexing;
using System.Diagnostics;
using Deltin.Deltinteger.Compiler.File;

namespace Deltin.Deltinteger.Compiler;

public class Document
{
    public Uri Uri { get; }
    public int? Version { get; private set; }
    public ParserSettings ParserSettings { get; private set; } = ParserSettings.Default;
    public CacheWatcher Cache { get; } = new CacheWatcher();
    public DocumentParseResult? ParseResult { get; private set; }

    private VersionInstance content;

    public Document(Uri uri, string initialContent) : this(uri, initialContent, ParserSettings.Default) { }

    /// <summary>Creates a document and parses it once, with the given settings.</summary>
    public Document(Uri uri, string initialContent, ParserSettings parserSettings)
    {
        Uri = uri;
        ParserSettings = parserSettings;
        content = new(initialContent);
        Parse(content);
    }

    public Document(TextDocumentItem document) : this(document.Uri.ToUri(), document.Text)
    {
        Version = document.Version;
    }

    private void Parse(VersionInstance newContent, IncrementalParse? incrementalParse = null)
    {
        content = newContent;
        try
        {
            var parser = new Parser(newContent, ParserSettings, incrementalParse);
            ParseResult = parser.Parse();
        }
        catch (Exception ex)
        {
            ErrorReport.Add(ex.ToString());
            ParseResult = DocumentParseResult.Default;
        }
    }

    public void Update(DocumentUpdateRange updateRange, ParserSettings parserSettings)
    {
        var newContent = new VersionInstance(updateRange.ApplyChangeToString(content.Text));

        if (!parserSettings.Equals(ParserSettings))
        {
            ParserSettings = parserSettings;
            Parse(newContent);
        }
        // Lines an #if left out have no tokens to update from (Directives.cs).
        else if (ParseResult is not null && ParseResult.Directives is null)
        {
            var change = ParseResult.Update(newContent, updateRange);
            Parse(newContent, change);
        }
        else
        {
            Parse(newContent);
        }
    }

    public void UpdateIfChanged(string newContent, ParserSettings parserSettings)
    {
        if (newContent is null || (newContent == content.Text && parserSettings.Equals(ParserSettings))) return;
        Update(newContent, parserSettings);
    }

    public void Update(string newContent, ParserSettings parserSettings)
    {
        ParserSettings = parserSettings;
        Parse(new(newContent));
    }

    /// <summary>Makes sure the document is parsed the way a build with these settings parses it. Only #if lines
    /// depend on them (Directives.cs), so a file without any is left as it is.</summary>
    public void ParseFor(ParserSettings parserSettings)
    {
        if (parserSettings.Equals(ParserSettings) || ParseResult is { Directives: null })
            return;
        Update(content.Text, parserSettings);
    }

    public Diagnostic[] GetDiagnostics()
    {
        if (ParseResult is not null)
        {
            return ParseResult.ParserErrors.Select(e => e.GetDiagnostic()).ToArray();
        }
        return Array.Empty<Diagnostic>();
    }

    public TextDocumentItem AsItem() => new TextDocumentItem()
    {
        Uri = Uri,
        Text = content.Text,
        LanguageId = "ostw"
    };

    public void Remove()
    {
        Cache.Unregister();
    }

    public string GetContent() => content.Text;
}
