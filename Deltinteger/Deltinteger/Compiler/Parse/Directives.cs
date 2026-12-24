#nullable enable

using System.Collections.Generic;
using System.Linq;

namespace Deltin.Deltinteger.Compiler.Parse;

/// <summary>
/// Conditional compilation: lines starting with #if, #elif, #else and #endif choose the code a build compiles.
/// <code>
/// #if DEBUG
/// rule: "Show the debug HUD" { ... }
/// #endif
/// </code>
/// A condition tests the build's symbols (ds.toml's <c>symbols</c>, the editor's Build bar, a test's), with !, &amp;&amp;,
/// || and parentheses. Before a file is lexed, its directive lines and the lines of the parts the build leaves out are
/// blanked with spaces: the parser never sees them, and every position in the file stays where it was. Any line can be
/// left out, so a part can hold code that only makes sense in other builds.
/// <para>A directive is a '#' with only spaces before it on its line and one of the four words right after it. Anything
/// else stays an action comment: <c># if the player dies</c> (with a space) is a comment. A directive inside a /* */
/// comment is part of the comment.</para>
/// </summary>
public static class Directives
{
    /// <summary>The text has a directive line: a quick check made before every parse. Files without one are lexed as
    /// they are, and incrementally while typing.</summary>
    public static bool AnyIn(string text)
    {
        for (int hash = text.IndexOf('#'); hash != -1; hash = text.IndexOf('#', hash + 1))
            if (KindAt(text, hash, out _) is not null)
                return true;
        return false;
    }

    /// <summary>The kind of directive the '#' at <paramref name="hash"/> starts, or null when it doesn't start one.</summary>
    static DirectiveKind? KindAt(string text, int hash, out int wordEnd)
    {
        wordEnd = hash + 1;
        for (int before = hash - 1; before >= 0 && text[before] != '\n'; before--)
            if (!IsSpace(text[before]))
                return null;

        while (wordEnd < text.Length && char.IsAsciiLetter(text[wordEnd])) wordEnd++;
        // #if2 and #if_x are comments, as is #ifdef.
        if (wordEnd < text.Length && (char.IsAsciiDigit(text[wordEnd]) || text[wordEnd] == '_'))
            return null;
        return text[(hash + 1)..wordEnd] switch
        {
            "if" => DirectiveKind.If,
            "elif" => DirectiveKind.Elif,
            "else" => DirectiveKind.Else,
            "endif" => DirectiveKind.Endif,
            _ => null
        };
    }

    static bool IsSpace(char character) => character is ' ' or '\t' or '﻿';

    /// <summary>Finds the text's directives, works out which parts the build with <paramref name="symbols"/> compiles,
    /// and blanks the rest.</summary>
    public static DirectiveResult Process(string text, IReadOnlyCollection<string> symbols)
    {
        var blanked = text.ToCharArray();
        var lines = new List<DirectiveLine>();
        var leftOut = new List<DocRange>();
        var errors = new List<IParserError>();
        var open = new Stack<OpenIf>();
        bool building = true;
        bool inBlockComment = false;
        // The first line of the part being left out, when one is.
        int leftOutFrom = -1;

        void Blank(int from, int to)
        {
            for (int i = from; i < to; i++)
                blanked[i] = ' ';
        }

        int line = 0, lineStart = 0;
        var lineEnds = new List<int>();
        while (true)
        {
            int lineEnd = text.IndexOf('\n', lineStart);
            if (lineEnd == -1) lineEnd = text.Length;
            int contentEnd = lineEnd > lineStart && text[lineEnd - 1] == '\r' ? lineEnd - 1 : lineEnd;
            lineEnds.Add(contentEnd - lineStart);

            int first = lineStart;
            while (first < contentEnd && IsSpace(text[first])) first++;

            // A directive in a /* */ comment of built code is part of the comment.
            int wordEnd = 0;
            DirectiveKind? kind = null;
            if (first < contentEnd && text[first] == '#' && !(building && inBlockComment))
                kind = KindAt(text, first, out wordEnd);
            if (kind is DirectiveKind directive)
            {
                var range = new DocRange(new DocPos(line, first - lineStart), new DocPos(line, contentEnd - lineStart));
                string rest = AfterWord(text, wordEnd, contentEnd);
                bool wasBuilding = building;
                var names = new List<string>();
                // An #elif, #else or #endif counts when its #if does; a stray one where it is.
                bool live = directive == DirectiveKind.If || open.Count == 0 ? wasBuilding : open.Peek().Live;
                int depth = directive == DirectiveKind.If || directive == DirectiveKind.Endif || open.Count == 0 ? open.Count : open.Count - 1;
                if (directive == DirectiveKind.Endif && open.Count > 0) depth--;

                switch (directive)
                {
                    case DirectiveKind.If:
                        {
                            bool holds = Holds(rest, directive, symbols, names, range, errors);
                            building = building && holds;
                            open.Push(new(range, wasBuilding) { AnyTaken = building });
                            break;
                        }

                    case DirectiveKind.Elif:
                        {
                            bool holds = Holds(rest, directive, symbols, names, range, errors);
                            if (open.Count == 0)
                                errors.Add(IParserError.New(range, "This #elif has no #if before it"));
                            else
                            {
                                var openIf = open.Peek();
                                if (openIf.SawElse)
                                    errors.Add(IParserError.New(range, "#elif can't come after #else: put it before the #else"));
                                building = openIf.Live && !openIf.AnyTaken && !openIf.SawElse && holds;
                                openIf.AnyTaken |= building;
                            }
                            break;
                        }

                    case DirectiveKind.Else:
                        if (rest.Length > 0)
                            errors.Add(IParserError.New(range, rest.StartsWith("if") && (rest.Length == 2 || !char.IsAsciiLetterOrDigit(rest[2]))
                                ? "Write #elif for another condition: #else takes none"
                                : "Nothing goes after #else"));
                        if (open.Count == 0)
                            errors.Add(IParserError.New(range, "This #else has no #if before it"));
                        else
                        {
                            var openIf = open.Peek();
                            if (openIf.SawElse)
                                errors.Add(IParserError.New(range, "This #if already has an #else"));
                            building = openIf.Live && !openIf.AnyTaken;
                            openIf.AnyTaken = true;
                            openIf.SawElse = true;
                        }
                        break;

                    case DirectiveKind.Endif:
                        if (rest.Length > 0)
                            errors.Add(IParserError.New(range, "Nothing goes after #endif"));
                        if (open.Count == 0)
                            errors.Add(IParserError.New(range, "This #endif has no #if before it"));
                        else
                            building = open.Pop().Live;
                        break;
                }

                lines.Add(new(directive, rest, range, live, building, depth, names));
                Blank(first, contentEnd);
                inBlockComment = false;

                // Where a left-out part starts and ends: the lines between the directives, the directives not included.
                if (wasBuilding && !building)
                    leftOutFrom = line + 1;
                else if (!wasBuilding && building)
                {
                    if (line > leftOutFrom)
                        leftOut.Add(new(new DocPos(leftOutFrom, 0), new DocPos(line - 1, lineEnds[line - 1])));
                    leftOutFrom = -1;
                }
            }
            else if (!building)
                Blank(lineStart, contentEnd);
            else
                FollowComments(text, first, contentEnd, ref inBlockComment);

            if (lineEnd == text.Length) break;
            lineStart = lineEnd + 1;
            line++;
        }

        // A part left out to the end of the file.
        if (!building && leftOutFrom <= line)
            leftOut.Add(new(new DocPos(leftOutFrom, 0), new DocPos(line, lineEnds[line])));

        foreach (var unclosed in open)
            errors.Add(IParserError.New(unclosed.Range, "This #if has no #endif"));

        return new(new string(blanked), lines, leftOut, errors);
    }

    /// <summary>What follows a directive's word: its condition, without spaces around it or a // comment after it.</summary>
    static string AfterWord(string text, int from, int to)
    {
        int comment = text.IndexOf("//", from, to - from, System.StringComparison.Ordinal);
        return text[from..(comment == -1 ? to : comment)].Trim();
    }

    /// <summary>Reads an #if's or #elif's condition and says whether it holds for the symbols. A mistake is reported
    /// and makes it false.</summary>
    static bool Holds(string condition, DirectiveKind kind, IReadOnlyCollection<string> symbols, List<string> names, DocRange range, List<IParserError> errors)
    {
        var reader = new ConditionReader(condition, symbols, names);
        bool holds = reader.Read();
        if (reader.Error is string error)
        {
            // '#if the player dies' was a comment before directives existed.
            if (reader.TwoNames)
                error += ". A comment that starts with '" + (kind == DirectiveKind.If ? "if" : "elif") + "' needs a space after the #";
            errors.Add(IParserError.New(range, error));
            return false;
        }
        return holds;
    }

    /// <summary>Follows /* */ comments through a line of built code, so a directive inside one is left alone.</summary>
    static void FollowComments(string text, int from, int to, ref bool inBlockComment)
    {
        for (int i = from; i < to; i++)
        {
            if (inBlockComment)
            {
                int close = text.IndexOf("*/", i, to - i, System.StringComparison.Ordinal);
                if (close == -1) return;
                inBlockComment = false;
                i = close + 1;
                continue;
            }
            char character = text[i];
            // A // comment, or an action comment: the rest of the line.
            if (character == '#' || (character == '/' && i + 1 < to && text[i + 1] == '/'))
                return;
            if (character == '/' && i + 1 < to && text[i + 1] == '*')
            {
                inBlockComment = true;
                i++;
            }
            else if (character is '"' or '\'')
            {
                // Past the string, so a /* inside it doesn't count.
                for (i++; i < to && text[i] != character; i++)
                    if (text[i] == '\\') i++;
            }
        }
    }

    sealed class OpenIf(DocRange range, bool live)
    {
        public DocRange Range { get; } = range;
        /// <summary>The #if is in built code, so one of its parts can be built.</summary>
        public bool Live { get; } = live;
        public bool AnyTaken { get; set; }
        public bool SawElse { get; set; }
    }

    /// <summary>Reads a condition: names, true, false, !, &amp;&amp;, || and parentheses, like C#'s.</summary>
    sealed class ConditionReader(string text, IReadOnlyCollection<string> symbols, List<string> names)
    {
        int position;
        public string? Error { get; private set; }
        /// <summary>The mistake was a name right after another, as in an old comment.</summary>
        public bool TwoNames { get; private set; }

        public bool Read()
        {
            if (text.Length == 0)
            {
                Error = "Give the condition a symbol to test, as in #if DEBUG";
                return false;
            }
            bool value = Or();
            SkipSpaces();
            if (Error is null && position < text.Length)
            {
                TwoNames = char.IsAsciiLetter(text[position]) || text[position] == '_';
                Error = "Expected && or || before '" + text[position..] + "'";
            }
            return value;
        }

        // Both sides are always read, so a mistake on either is found.
        bool Or()
        {
            bool value = And();
            while (Error is null && Take("||"))
                value = And() | value;
            return value;
        }

        bool And()
        {
            bool value = Not();
            while (Error is null && Take("&&"))
                value = Not() & value;
            return value;
        }

        bool Not() => Take("!") ? !Not() : Primary();

        bool Primary()
        {
            SkipSpaces();
            if (Take("("))
            {
                bool value = Or();
                if (Error is null && !Take(")"))
                    Error = "Expected ) to close the (";
                return value;
            }
            int start = position;
            while (position < text.Length && (char.IsAsciiLetterOrDigit(text[position]) || text[position] == '_') &&
                (position > start || !char.IsAsciiDigit(text[position])))
                position++;
            if (position == start)
            {
                Error ??= position < text.Length
                    ? "'" + text[position] + "' can't be in a condition: use symbol names, !, &&, || and parentheses"
                    : "Expected a symbol at the end of the condition";
                return false;
            }
            string name = text[start..position];
            if (name == "true") return true;
            if (name == "false") return false;
            if (!names.Contains(name)) names.Add(name);
            return symbols.Contains(name);
        }

        bool Take(string symbol)
        {
            SkipSpaces();
            if (string.CompareOrdinal(text, position, symbol, 0, symbol.Length) != 0)
                return false;
            position += symbol.Length;
            return true;
        }

        void SkipSpaces()
        {
            while (position < text.Length && IsSpace(text[position])) position++;
        }
    }
}

public enum DirectiveKind { If, Elif, Else, Endif }

/// <summary>A file's directives for one build: the text the lexer reads (the left-out lines and the directives blanked),
/// the directive lines, the parts left out (whole lines) and the mistakes.</summary>
public sealed record DirectiveResult(string Text, IReadOnlyList<DirectiveLine> Lines, IReadOnlyList<DocRange> LeftOut, IReadOnlyList<IParserError> Errors)
{
    /// <summary>Every symbol the file's conditions test, in the order they're first written.</summary>
    public IEnumerable<string> Symbols => Lines.SelectMany(line => line.Names).Distinct();
}

/// <summary>A directive line. <paramref name="Live"/>: it is in built code, so it counts (one inside a left-out part
/// doesn't). <paramref name="Building"/>: the lines after it are built. <paramref name="Depth"/>: how many #ifs it is
/// inside, 0 for one at the outside. <paramref name="Names"/>: the symbols its condition tests.</summary>
public sealed record DirectiveLine(DirectiveKind Kind, string Condition, DocRange Range, bool Live, bool Building, int Depth, IReadOnlyList<string> Names);
