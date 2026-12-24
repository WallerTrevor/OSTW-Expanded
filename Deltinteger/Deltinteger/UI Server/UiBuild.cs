#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Deltin.Deltinteger.Compiler.Parse;
using Deltin.Deltinteger.Elements;
using Deltin.Deltinteger.Parse;
using Deltin.Deltinteger.Parse.Settings;

namespace Deltin.Deltinteger.Ui;

/// <summary>
/// The build the editor compiles: the symbols #if tests (Directives.cs) and the maps it is for (MapBuilds.cs). They live
/// in the project's ds.toml, as <c>symbols = ["DEBUG"]</c> and <c>maps = ["Hanamura"]</c>, which the language server
/// reads too, so VS Code and the editor build the same thing. So do the settings that decide what dead code is left out
/// (DeadCode.cs): optimize_output, remove_dead_code and reset_nonpersistent. Read again for every request, so a change
/// made to the file elsewhere counts at once.
/// </summary>
static class UiBuild
{
    /// <summary>The build in a ds.toml (none: no symbols, every map). A ds.toml that can't be read gives that too.</summary>
    public static (List<string> symbols, List<string> maps) Read(string? dsToml)
    {
        if (dsToml is null || !File.Exists(dsToml))
            return (new(), new());
        try
        {
            var model = Tomlyn.Toml.ToModel<DsTomlSettings>(UiSymbols.ReadText(dsToml).text, options: new() { IgnoreMissingProperties = true });
            return (model.Symbols ?? new(), model.Maps ?? new());
        }
        catch (Exception)
        {
            return (new(), new());
        }
    }

    /// <summary>Settings for a compile of the build, with the project's packages (Parse/Packages.cs).</summary>
    public static DsTomlSettings Settings(string? dsToml)
    {
        var (symbols, maps) = Read(dsToml);
        var settings = new DsTomlSettings { Symbols = symbols, Maps = maps, Packages = Packages(dsToml) };
        // What decides the dead code left out (DeadCode.cs), as VS Code builds it.
        if (Model(dsToml) is DsTomlSettings model)
        {
            settings.OptimizeOutput = model.OptimizeOutput;
            settings.RemoveDeadCode = model.RemoveDeadCode;
            settings.ResetNonpersistent = model.ResetNonpersistent;
        }
        return settings;
    }

    /// <summary>All of a ds.toml's settings, or null when there is none or it can't be read.</summary>
    static DsTomlSettings? Model(string? dsToml)
    {
        if (dsToml is null || !File.Exists(dsToml))
            return null;
        try
        {
            return Tomlyn.Toml.ToModel<DsTomlSettings>(UiSymbols.ReadText(dsToml).text, options: new() { IgnoreMissingProperties = true });
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>ds.toml's [packages] (none when it has none, or can't be read).</summary>
    public static Dictionary<string, object>? Packages(string? dsToml)
    {
        if (dsToml is null || !File.Exists(dsToml))
            return null;
        try
        {
            return Tomlyn.Toml.ToModel<DsTomlSettings>(UiSymbols.ReadText(dsToml).text, options: new() { IgnoreMissingProperties = true }).Packages;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The ds.toml a compile's settings come from, when there is one: its packages are found from its folder,
    /// and ds.lock is next to it.</summary>
    public static Uri? Source(string? dsToml) => dsToml is not null && File.Exists(dsToml) ? new Uri(dsToml) : null;

    /// <summary>How files are parsed in the build.</summary>
    public static ParserSettings Parser(string? dsToml) => ParserSettings.ForSymbols(Read(dsToml).symbols);

    /// <summary>The build for the editor: its symbols and maps, every symbol the project's #if lines test, and the
    /// ds.toml they are kept in.</summary>
    public static object Export(string dsToml, IEnumerable<string> projectFiles)
    {
        var (symbols, maps) = Read(dsToml);
        var used = new List<string>();
        foreach (var file in projectFiles)
        {
            if (Path.GetExtension(file).ToLowerInvariant() is not (".ostw" or ".del"))
                continue;
            string text;
            try { text = UiSymbols.ReadText(file).text; }
            catch (Exception) { continue; }
            if (!Directives.AnyIn(text))
                continue;
            foreach (var symbol in Directives.Process(text, Array.Empty<string>()).Symbols)
                if (!used.Contains(symbol)) used.Add(symbol);
        }
        used.Sort(StringComparer.Ordinal);
        var model = Model(dsToml);
        return new
        {
            symbols,
            maps = maps.Select(name => MapBuild.FindMap(name)?.CodeName() ?? name).ToArray(),
            used,
            // Whether dead code is left out (remove_dead_code, on unless ds.toml says false), and whether the output is
            // optimized, which it needs.
            deadCode = model?.RemoveDeadCode ?? true,
            optimize = model?.OptimizeOutput ?? true,
            file = dsToml,
            exists = File.Exists(dsToml)
        };
    }

    /// <summary>Writes the build's symbols and maps into the ds.toml, keeping everything else in it: each is replaced
    /// where it is, added before the first [table] when new, and removed when empty. Makes the file when there is none.
    /// <paramref name="deadCode"/>, when given: false writes remove_dead_code = false; true takes the key out, as it is on
    /// without it.</summary>
    public static void Write(string dsToml, IEnumerable<string> symbols, IEnumerable<string> maps, bool? deadCode = null)
    {
        string text = "";
        bool bom = false;
        if (File.Exists(dsToml))
            (text, bom) = UiSymbols.ReadText(dsToml);
        string newline = text.Contains("\r\n") ? "\r\n" : "\n";

        text = SetList(text, "symbols", Clean(symbols), newline);
        text = SetList(text, "maps", Clean(maps).Select(name => MapBuild.FindMap(name)?.CodeName() ?? name).ToList(), newline);
        if (deadCode is bool on)
            text = SetLine(text, "remove_dead_code", on ? "" : "remove_dead_code = false", newline);

        string temporary = dsToml + ".ostw-ui-save";
        File.WriteAllText(temporary, text, new UTF8Encoding(bom));
        File.Move(temporary, dsToml, true);
    }

    static List<string> Clean(IEnumerable<string> names) =>
        names.Select(name => name.Trim()).Where(name => name.Length > 0).Distinct().ToList();

    /// <summary>Sets a top-level key to a list of strings in TOML text.</summary>
    static string SetList(string text, string key, List<string> values, string newline) =>
        SetLine(text, key, values.Count == 0 ? "" : key + " = [" + string.Join(", ", values.Select(value => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"")) + "]", newline);

    /// <summary>Sets a top-level key in TOML text to what is <paramref name="written"/> (its whole line), or takes it out
    /// (empty).</summary>
    static string SetLine(string text, string key, string written, string newline)
    {
        var lines = text.Length == 0 ? new List<string>() : text.Split('\n').Select(line => line.TrimEnd('\r')).ToList();
        // A trailing newline leaves an empty last line: kept as it is.
        int firstTable = lines.FindIndex(line => Regex.IsMatch(line, @"^\s*\["));
        int end = firstTable == -1 ? lines.Count : firstTable;
        var keyLine = new Regex(@"^\s*" + Regex.Escape(key) + @"\s*=");
        int at = lines.FindIndex(0, end, line => keyLine.IsMatch(line));
        if (at != -1)
        {
            // The list may go on over several lines, to its ].
            int last = at;
            while (last < end - 1 && !ClosesList(lines, at, last)) last++;
            lines.RemoveRange(at, last - at + 1);
            if (written.Length > 0) lines.Insert(at, written);
        }
        else if (written.Length > 0)
        {
            // After the last key before the first table, else at the top.
            int insertAt = end;
            while (insertAt > 0 && lines[insertAt - 1].Trim().Length == 0) insertAt--;
            lines.Insert(insertAt, written);
        }
        string result = string.Join(newline, lines);
        return result.Length > 0 && !result.EndsWith(newline) ? result + newline : result;
    }

    /// <summary>The lines from the key's line to this one hold the whole list (its brackets match, strings left out).</summary>
    static bool ClosesList(List<string> lines, int from, int to)
    {
        int depth = 0;
        for (int line = from; line <= to; line++)
        {
            bool inString = false;
            foreach (char character in lines[line])
            {
                if (character == '"') inString = !inString;
                else if (!inString && character == '#') break;
                else if (!inString && character == '[') depth++;
                else if (!inString && character == ']') depth--;
            }
        }
        return depth <= 0;
    }
}
