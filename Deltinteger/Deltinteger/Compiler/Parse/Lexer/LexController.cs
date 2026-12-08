#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Deltin.Deltinteger.Compiler.Parse.Vanilla;
using Deltin.Deltinteger.Model;

namespace Deltin.Deltinteger.Compiler.Parse.Lexing;

public class LexController
{
    // Inputs
    readonly ParserSettings parserSettings;
    readonly string content;
    readonly VanillaSymbols vanillaSymbols;
    readonly int relexAt;
    readonly int initialTokenCount;

    // State
    readonly LexerStateManager stateManager;
    readonly TokenList tokens;
    // Reused for every token: a controller matches one token at a time.
    LexMatcher? matcher;

    public LexController(
        ParserSettings parserSettings,
        string content,
        VanillaSymbols vanillaSymbols,
        LexerIncrementalChange? incrementalChange)
    {
        this.parserSettings = parserSettings;
        this.content = content;
        this.vanillaSymbols = vanillaSymbols;

        tokens = incrementalChange?.Tokens ?? new();
        relexAt = incrementalChange?.ChangeStartToken ?? 0;
        stateManager = new(tokens, incrementalChange?.StopLexingAtIndex ?? int.MaxValue);
        initialTokenCount = incrementalChange?.InitialTokenCount ?? 0;
    }

    public Token? ScanTokenAt(int token, LexerContextKind contextKind)
    {
        // Token is already known but the context was changed.
        if (IsTokenReady(token) && contextKind != GetTokenAt(token).ContextKind)
        {
            stateManager.DiscardCurrentState();
        }

        // Scan tokens until requested position.
        while (!IsTokenReady(token))
        {
            var nextTokens = MatchTokensAtIndex(token, contextKind);

            if (nextTokens is null)
                return null;

            stateManager.AddState(CreateStateForMatchedToken(token, contextKind, nextTokens));
        }

        return GetTokenAt(token).Token;
    }

    bool IsTokenReady(int token)
    {
        return token < stateManager.TokenCount && (
            token < relexAt || // Before change
            relexAt + stateManager.CurrentState.RelexSpan > token || // Lexer progress past this point
            (token != 0 && GetTokenAt(token - 1).EndPosition.Index >= stateManager.CurrentState.StopRelexingAt));
    }

    LexerStateModification CreateStateForMatchedToken(int token, LexerContextKind contextKind, Match[] matchedTokens)
    {
        var addedTokens = new List<TokenNode>();
        int? startOverwritingAt = null;
        int overwriteCount = 0;
        var newState = stateManager.CurrentState;

        for (int i = 0; i < matchedTokens.Length; i++)
        {
            int ti = token + i;
            var add = matchedTokens[i];
            TokenNode node = new(add.MatchedToken, add.StartPosition, add.NewPosition, contextKind, add.Error);

            // Before change range
            if (add.NewPosition.Index <= newState.StopRelexingAt)
            {
                // Ok, add token.
                addedTokens.Add(node);
                newState.RelexSpan++;
            }
            // At change
            else
            {
                // Resync
                var resync = GetTokenAt(token);
                if (resync.Token.TokenType == add.MatchedToken.TokenType &&
                    resync.Token.Text == add.MatchedToken.Text &&
                    resync.Token.Range == add.MatchedToken.Range)
                {
                    newState.RelexSpan++;
                    newState.LexCompleted = true;
                    newState.ResyncToken = ti;
                }
                else
                {
                    // Ok, add token.
                    addedTokens.Add(node);
                    newState.RelexSpan++;

                    // Collision
                    for (int c = ti; c < stateManager.TokenCount; c++)
                    {
                        var collision = GetTokenAt(c);

                        if (add.NewPosition.Index <= collision.StartPosition.Index)
                            break;
                        else
                        {
                            startOverwritingAt ??= i;
                            overwriteCount++;
                            newState.StopRelexingAt = Math.Max(
                                newState.StopRelexingAt,
                                GetTokenAtOrNull(c + 1)?.StartPosition.Index ?? int.MaxValue
                            );
                        }
                    }
                }
            }
        }

        return new LexerStateModification(token, newState, startOverwritingAt, overwriteCount, addedTokens);
    }

    public Token ScanTokenAtOrLast(int token, LexerContextKind contextKind)
    {
        return ScanTokenAt(token, contextKind) ?? GetTokenAt(stateManager.TokenCount - 1).Token;
    }

    public void ProgressTo(int tokenIndex) => stateManager.ProgressTo(tokenIndex);
    private TokenNode GetTokenAt(int index) => stateManager.GetTokenAt(index);

    public TokenNode? GetTokenAtOrLast(int index)
    {
        var count = stateManager.TokenCount;
        if (count == 0) return null;
        return GetTokenAt(Math.Min(count - 1, index));
    }

    public TokenNode? GetTokenAtOrNull(int index)
    {
        var count = stateManager.TokenCount;
        if (index >= count) return null;
        return GetTokenAt(index);
    }

    LexPosition GetScanPositionForToken(int token)
    {
        if (token == 0)
        {
            return LexPosition.Zero;
        }
        else
        {
            return GetTokenAt(token - 1).EndPosition;
        }
    }

    private Match[]? MatchTokensAtPosition(LexPosition position, LexerContextKind contextKind)
    {
        if (matcher is null)
            matcher = new LexMatcher(parserSettings, content, vanillaSymbols, contextKind, position);
        else
            matcher.Reset(contextKind, position);
        return matcher.MatchOne();
    }

    private Match[]? MatchTokensAtIndex(int index, LexerContextKind contextKind)
    {
        return MatchTokensAtPosition(GetScanPositionForToken(index), contextKind);
    }

    public int GetTokenDelta()
    {
        if (!IsLexCompleted())
            throw new Exception("Cannot get the token delta before the lex is completed");
        return tokens.Count - initialTokenCount;
    }

    public bool IsLexCompleted() => stateManager.CurrentState.LexCompleted;

    public int? LexResyncedAt() => stateManager.CurrentState.ResyncToken;

    public TokenList GetTokenList() => tokens;
}

public class LexMatcher
{
    private readonly ParserSettings _settings;
    private readonly string _content;
    private readonly VanillaSymbols _vanillaSymbols;
    private LexerContextKind _contextKind;
    private LexPosition _position;

    public LexMatcher(
        ParserSettings settings,
        string content,
        VanillaSymbols vanillaSymbols,
        LexerContextKind contextKind,
        LexPosition position)
    {
        _settings = settings;
        _content = content;
        _vanillaSymbols = vanillaSymbols;
        _contextKind = contextKind;
        _position = position;
    }

    /// <summary>Gets the matcher ready to match a token in another context or position.</summary>
    public void Reset(LexerContextKind contextKind, LexPosition position)
    {
        _contextKind = contextKind;
        _position = position;
    }

    public Match[]? MatchOne()
    {
        _position = Skip(null);

        if (_position.Index >= _content.Length)
            return null;

        Match[]? matched = _contextKind switch
        {
            LexerContextKind.Workshop => MatchWorkshopContext(),
            LexerContextKind.LobbySettings => MatchLobbySettingsContext(),
            LexerContextKind.InterpolatedStringSingle => One(MatchString(true, true)),
            LexerContextKind.InterpolatedStringDouble => One(MatchString(true, false)),
            LexerContextKind.Normal or _ => One(MatchDefault())
        };

        if (matched is not null)
            return matched;
        else
            return One(Unknown());
    }

    Match? MatchDefault() => Match(DefaultMatchers);

    // Built once: the matchers are tried in this order for every token.
    static readonly Func<LexMatcher, Match?>[] DefaultMatchers = {
        matcher => matcher.MatchActionComment(),
        matcher => matcher.MatchNumber(),
        matcher => matcher.MatchSymbol("..", TokenType.Spread),
        matcher => matcher.MatchCSymbol(),
        matcher => matcher.MatchSymbol('~', TokenType.Squiggle),
        matcher => matcher.MatchSymbol("|", TokenType.Pipe),
        matcher => matcher.MatchSymbol('@', TokenType.At),
        matcher => matcher.MatchKeyword("is", TokenType.Is),
        matcher => matcher.MatchKeyword("import", TokenType.Import),
        matcher => matcher.MatchKeyword("for", TokenType.For),
        matcher => matcher.MatchKeyword("while", TokenType.While),
        matcher => matcher.MatchKeyword("foreach", TokenType.Foreach),
        matcher => matcher.MatchKeyword("in", TokenType.In),
        matcher => matcher.MatchKeyword("rule", TokenType.Rule),
        matcher => matcher.MatchKeyword("disabled", TokenType.Disabled),
        matcher => matcher.MatchKeyword("true", TokenType.True),
        matcher => matcher.MatchKeyword("false", TokenType.False),
        matcher => matcher.MatchKeyword("null", TokenType.Null),
        matcher => matcher.MatchKeyword("if", TokenType.If),
        matcher => matcher.MatchKeyword("else", TokenType.Else),
        matcher => matcher.MatchKeyword("break", TokenType.Break),
        matcher => matcher.MatchKeyword("continue", TokenType.Continue),
        matcher => matcher.MatchKeyword("return", TokenType.Return),
        matcher => matcher.MatchKeyword("switch", TokenType.Switch),
        matcher => matcher.MatchKeyword("case", TokenType.Case),
        matcher => matcher.MatchKeyword("default", TokenType.Default),
        matcher => matcher.MatchKeyword("class", TokenType.Class),
        matcher => matcher.MatchKeyword("struct", TokenType.Struct),
        matcher => matcher.MatchKeyword("enum", TokenType.Enum),
        matcher => matcher.MatchKeyword("new", TokenType.New),
        matcher => matcher.MatchKeyword("delete", TokenType.Delete),
        matcher => matcher.MatchKeyword("define", TokenType.Define),
        matcher => matcher.MatchKeyword("void", TokenType.Void),
        matcher => matcher.MatchKeyword("public", TokenType.Public),
        matcher => matcher.MatchKeyword("private", TokenType.Private),
        matcher => matcher.MatchKeyword("protected", TokenType.Protected),
        matcher => matcher.MatchKeyword("static", TokenType.Static),
        matcher => matcher.MatchKeyword("override", TokenType.Override),
        matcher => matcher.MatchKeyword("virtual", TokenType.Virtual),
        matcher => matcher.MatchKeyword("recursive", TokenType.Recursive),
        matcher => matcher.MatchKeyword("globalvar", TokenType.GlobalVar),
        matcher => matcher.MatchKeyword("playervar", TokenType.PlayerVar),
        matcher => matcher.MatchKeyword("persist", TokenType.Persist),
        matcher => matcher.MatchKeyword("ref", TokenType.Ref),
        matcher => matcher.MatchKeyword("this", TokenType.This),
        matcher => matcher.MatchKeyword("root", TokenType.Root),
        matcher => matcher.MatchKeyword("async", TokenType.Async),
        matcher => matcher.MatchKeyword("constructor", TokenType.Constructor),
        matcher => matcher.MatchKeyword("as", TokenType.As),
        matcher => matcher.MatchKeyword("type", TokenType.Type),
        matcher => matcher.MatchKeyword("single", TokenType.Single),
        matcher => matcher.MatchKeyword("const", TokenType.Const),
        matcher => matcher.MatchKeyword("json", TokenType.Json),
        matcher => matcher.MatchKeyword("variables", TokenType.WorkshopVariablesEn),
        matcher => matcher.MatchKeyword("subroutines", TokenType.WorkshopSubroutinesEn),
        matcher => matcher.MatchKeyword("settings", TokenType.WorkshopSettingsEn),
        matcher => matcher.MatchVanillaKeyword(matcher._vanillaSymbols.Variables, TokenType.WorkshopVariables),
        matcher => matcher.MatchVanillaKeyword(matcher._vanillaSymbols.Variables, TokenType.WorkshopSubroutines),
        matcher => matcher.MatchVanillaKeyword(matcher._vanillaSymbols.Variables, TokenType.WorkshopSettings),
        matcher => matcher.MatchIdentifier(),
        matcher => matcher.MatchString()
    };

    Match[]? MatchWorkshopContext() => MatchMany(WorkshopContextMatchers);

    // Built once: the matchers are tried in this order for every token.
    static readonly Func<LexMatcher, Match[]?>[] WorkshopContextMatchers = {
        matcher => One(matcher.MatchNumber()),
        matcher => One(matcher.MatchCSymbol()),
        matcher => One(matcher.MatchString()),
        matcher => One(matcher.MatchVanillaKeyword(matcher._vanillaSymbols.AllTeams, TokenType.AllTeams)),
        matcher => One(matcher.MatchVanillaKeyword(matcher._vanillaSymbols.Team1, TokenType.Team1)),
        matcher => One(matcher.MatchVanillaKeyword(matcher._vanillaSymbols.Team2, TokenType.Team2)),
        matcher => matcher.MatchVanillaConstantWithDisabledMoniker(matcher._vanillaSymbols.ScriptSymbols),
        matcher => One(matcher.MatchVanillaKeyword(matcher._vanillaSymbols.Actions, TokenType.WorkshopActions)),
        matcher => One(matcher.MatchVanillaKeyword(matcher._vanillaSymbols.Conditions, TokenType.WorkshopConditions)),
        matcher => One(matcher.MatchVanillaKeyword(matcher._vanillaSymbols.Event, TokenType.WorkshopEvent)),
        matcher => One(matcher.MatchVanillaKeyword(VanillaInfo.LowercaseDisabled, TokenType.DisabledWorkshopItem)),
        matcher => One(matcher.MatchVanillaSymbol())
    };

    Match[]? MatchLobbySettingsContext()
    {
        var disabledSettingMatch = MatchVanillaConstantWithDisabledMoniker(_vanillaSymbols.LobbySettings);
        if (disabledSettingMatch is not null)
            return disabledSettingMatch;

        var match = Match(LobbySettingsMatchers);
        return One(match);
    }

    static readonly Func<LexMatcher, Match?>[] LobbySettingsMatchers = {
        matcher => matcher.MatchNumber(),
        matcher => matcher.MatchString(),
        matcher => matcher.MatchCSymbol(),
        matcher => matcher.MatchVanillaSymbol()
    };

    Match? MatchCSymbol() => Match(CSymbolMatchers);

    // Built once: the matchers are tried in this order for every token.
    static readonly Func<LexMatcher, Match?>[] CSymbolMatchers = {
        matcher => matcher.MatchSymbol('{', TokenType.CurlyBracket_Open),
        matcher => matcher.MatchSymbol('}', TokenType.CurlyBracket_Close),
        matcher => matcher.MatchSymbol('(', TokenType.Parentheses_Open),
        matcher => matcher.MatchSymbol(')', TokenType.Parentheses_Close),
        matcher => matcher.MatchSymbol('[', TokenType.SquareBracket_Open),
        matcher => matcher.MatchSymbol(']', TokenType.SquareBracket_Close),
        matcher => matcher.MatchSymbol(':', TokenType.Colon),
        matcher => matcher.MatchSymbol("??", TokenType.NullCoalesce),
        matcher => matcher.MatchSymbol('?', TokenType.QuestionMark),
        matcher => matcher.MatchSymbol(';', TokenType.Semicolon),
        matcher => matcher.MatchSymbol('.', TokenType.Dot),
        matcher => matcher.MatchSymbol("=>", TokenType.Arrow),
        matcher => matcher.MatchSymbol("!=", TokenType.NotEqual),
        matcher => matcher.MatchSymbol("==", TokenType.EqualEqual),
        matcher => matcher.MatchSymbol("<=", TokenType.LessThanOrEqual),
        matcher => matcher.MatchSymbol(">=", TokenType.GreaterThanOrEqual),
        matcher => matcher.MatchSymbol('!', TokenType.Exclamation),
        matcher => matcher.MatchSymbol("^=", TokenType.HatEqual),
        matcher => matcher.MatchSymbol("*=", TokenType.MultiplyEqual),
        matcher => matcher.MatchSymbol("/=", TokenType.DivideEqual),
        matcher => matcher.MatchSymbol("%=", TokenType.ModuloEqual),
        matcher => matcher.MatchSymbol("+=", TokenType.AddEqual),
        matcher => matcher.MatchSymbol("-=", TokenType.SubtractEqual),
        matcher => matcher.MatchSymbol('=', TokenType.Equal),
        matcher => matcher.MatchSymbol('<', TokenType.LessThan),
        matcher => matcher.MatchSymbol('>', TokenType.GreaterThan),
        matcher => matcher.MatchSymbol(',', TokenType.Comma),
        matcher => matcher.MatchSymbol('^', TokenType.Hat),
        matcher => matcher.MatchSymbol('*', TokenType.Multiply),
        matcher => matcher.MatchSymbol('/', TokenType.Divide),
        matcher => matcher.MatchSymbol('%', TokenType.Modulo),
        matcher => matcher.MatchSymbol("++", TokenType.PlusPlus),
        matcher => matcher.MatchSymbol('+', TokenType.Add),
        matcher => matcher.MatchSymbol("--", TokenType.MinusMinus),
        matcher => matcher.MatchSymbol('-', TokenType.Subtract),
        matcher => matcher.MatchSymbol("&&", TokenType.And),
        matcher => matcher.MatchSymbol("||", TokenType.Or)
    };

    static Match[]? One(Match? match) => match is null ? null : new[] { match.Value };

    static Match? Match(params Func<Match?>[] matchers)
    {
        foreach (var match in matchers)
        {
            var m = match();
            if (m is not null)
                return m;
        }
        return null;
    }

    Match? Match(Func<LexMatcher, Match?>[] matchers)
    {
        foreach (var match in matchers)
        {
            var m = match(this);
            if (m is not null)
                return m;
        }
        return null;
    }

    Match[]? MatchMany(Func<LexMatcher, Match[]?>[] matchers)
    {
        foreach (var match in matchers)
        {
            var m = match(this);
            if (m is not null)
                return m;
        }
        return null;
    }

    static Match[]? MatchMany(params Func<Match[]?>[] matchers)
    {
        foreach (var match in matchers)
        {
            var m = match();
            if (m is not null)
                return m;
        }
        return null;
    }

    private LexScanner MakeScanner(LexPosition? position = default) => new(position ?? _position, _content);

    /// <summary>Whether the character at the current position is the given one.</summary>
    bool IsAt(char character) => _position.Index < _content.Length && _content[_position.Index] == character;

    /// <summary>Whether the character at the current position is one of the given ones.</summary>
    bool IsAtAny(char[] characters) => _position.Index < _content.Length && characters.Contains(_content[_position.Index]);

    /// <summary>Whether the text at the current position starts with the given text.</summary>
    bool IsAtText(string text) => text.Length == 0 ||
        (_position.Index + text.Length <= _content.Length && string.CompareOrdinal(_content, _position.Index, text, 0, text.Length) == 0);
    private WhitespaceLexScanner MakeWsLexScanner(LexPosition? position = default) => new(position ?? _position, _content);

    // * Matchers *

    /// <summary>Matches a keyword.</summary>
    /// <param name="keyword">The name of the keyword that will be matched.</param>
    /// <param name="tokenType">The type of the created token.</param>
    /// <returns>Whether the keyword was matched.</returns>
    Match? MatchKeyword(string keyword, TokenType tokenType)
    {
        if (!IsAtText(keyword))
            return null;
        LexScanner scanner = MakeScanner();
        if (scanner.Match(keyword) && !scanner.AtIdentifierChar())
        {
            return GetMatch(scanner, tokenType);
        }
        return null;
    }

    /// <summary>Matches a symbol.</summary>
    /// <returns>Whether a symbol was matched.</returns>
    Match? MatchSymbol(string symbol, TokenType tokenType)
    {
        if (!IsAtText(symbol))
            return null;
        LexScanner scanner = MakeScanner();
        if (scanner.Match(symbol))
        {
            return GetMatch(scanner, tokenType);
        }
        return null;
    }

    /// <summary>Matches a symbol.</summary>
    /// <returns>Whether a symbol was matched.</returns>
    Match? MatchSymbol(char symbol, TokenType tokenType)
    {
        if (!IsAt(symbol))
            return null;
        LexScanner scanner = MakeScanner();
        if (scanner.Match(symbol))
        {
            return GetMatch(scanner, tokenType);
        }
        return null;
    }

    /// <summary>Matches an identifier.</summary>
    /// <returns>Whether an identifier was matched.</returns>
    Match? MatchIdentifier()
    {
        if (!IsAtAny(CharData.IdentifierCharacters))
            return null;
        LexScanner scanner = MakeScanner();

        // Advance while the current character is an identifier.
        while (!scanner.ReachedEnd && scanner.AtIdentifierChar()) scanner.Advance();

        // Push the token if it is accepted.
        return scanner.WasAdvanced ? GetMatch(scanner, TokenType.Identifier) : null;
    }

    /// <summary>Matches a string. Works with single or double quotes and escaping.</summary>
    /// <returns>Whether a string was matched.</returns>
    Match? MatchString(bool continueInterpolatedString = false, bool single = false)
    {
        // A new string starts with $, ' or ".
        if (!continueInterpolatedString && !IsAt('$') && !IsAt('\'') && !IsAt('"'))
            return null;
        LexScanner scanner = MakeScanner();

        // Interpolated string.
        bool interpolated = continueInterpolatedString || scanner.Match('$');

        if (!continueInterpolatedString)
        {
            // single will be true for single quotes, false for double quotes.
            single = scanner.Match('\'');

            // Not a string.
            if (!single && !scanner.Match('\"')) return null;
        }
        else
        {
            Skip(scanner);
            if (!scanner.Match('}'))
                return null;
        }

        char lookingFor = single ? '\'' : '\"';

        //escaped will be 0 whenever it's not escaped
        bool escaped = false;
        // Look for end of string.
        while (!scanner.ReachedEnd && (escaped || !scanner.Match(lookingFor)))
        {
            var progressCheck = scanner.Position.Index;

            // If this is an interpolated string, look for a '{' that is not followed by another '{'.
            if (interpolated && scanner.Match('{') && !scanner.Match('{'))
            {
                var result = GetMatch(
                    scanner,
                    continueInterpolatedString ? TokenType.InterpolatedStringMiddle : TokenType.InterpolatedStringTail,
                    single ? TokenFlags.StringSingleQuotes : TokenFlags.None);

                return result;
            }

            escaped = !escaped && scanner.Match('\\');

            // If the scanner did not progress, advance.
            if (progressCheck == scanner.Position.Index)
                scanner.Advance();
        }

        return GetMatch(scanner, interpolated ? TokenType.InterpolatedStringHead : TokenType.String);
    }

    /// <summary>Matches a number.</summary>
    /// <returns>Whether a number was matched.</returns>
    Match? MatchNumber()
    {
        // A number starts with a digit or a decimal point.
        if (!IsAtAny(CharData.NumericalCharacters) && !IsAt('.'))
            return null;
        LexScanner scanner = MakeScanner();

        // Get the number.
        bool foundLeftNumber = false;
        while (scanner.AtNumeric())
        {
            scanner.Advance();
            foundLeftNumber = true;
        }

        // At decimal
        if (scanner.At('.'))
        {
            scanner.Advance();

            // Get the decimal.
            bool decimalFound = false;
            while (scanner.AtNumeric())
            {
                scanner.Advance();
                decimalFound = true;
            }

            if (!decimalFound && !foundLeftNumber)
                return null;
        }
        // No decimal and no left number.
        else if (!foundLeftNumber)
            return null;

        // Done.
        return GetMatch(scanner, TokenType.Number);
    }

    Match? MatchActionComment()
    {
        if (!IsAt('#')) return null;
        LexScanner scanner = MakeScanner();
        // Action comment.
        if (!scanner.At('#')) return null;

        // Match every character to the end of the line.
        scanner.Advance();
        while (!scanner.ReachedEnd && !scanner.At('\n')) scanner.Advance();

        // Done.
        return GetMatch(scanner, TokenType.ActionComment);
    }

    Match? MatchLineComment(LexScanner? scanner = null)
    {
        if (scanner is null && !IsAt('/')) return null;
        scanner ??= MakeScanner();
        if (!scanner.At('/') || !scanner.At('/', 1)) return null;

        scanner.Advance();
        scanner.Advance();

        // Match every character to the end of the line.
        while (!scanner.ReachedEnd && !scanner.At('\n')) scanner.Advance();

        // Done.
        return GetMatch(scanner, TokenType.LineComment);
    }

    Match? MatchBlockComment(LexScanner? scanner = null)
    {
        if (scanner is null && !IsAt('/')) return null;
        scanner ??= MakeScanner();
        if (!scanner.At('/') || !scanner.At('*', 1)) return null;

        scanner.Advance();
        scanner.Advance();

        // Match every character to the end of the line.
        while (!scanner.ReachedEnd)
        {
            if (scanner.At('*') && scanner.At('/', 1))
            {
                scanner.Advance();
                scanner.Advance();
                break;
            }
            scanner.Advance();
        }

        return GetMatch(scanner, TokenType.BlockComment);
    }

    Match[]? MatchVanillaConstantWithDisabledMoniker(WorkshopSymbolTrie symbolSet)
    {
        // Try to match the entire constant at the current position.
        // ie: "[disabled heroes]"
        var tryWholeWord = MatchVanillaConstant(symbolSet);

        // Match the 'disabled' keyword.
        // ie: "[disabled] heroes"
        var disabledKw = MatchVanillaKeyword(VanillaInfo.LowercaseDisabled, TokenType.DisabledWorkshopItem);
        if (disabledKw is null) return One(tryWholeWord);

        // Try to match a workshop setting after the disabled keyword.
        // ie: "disabled [heroes]"
        var disabling = MatchVanillaConstant(symbolSet, NextWhitespace(disabledKw.Value.NewPosition));
        if (disabling is null) return One(tryWholeWord);

        // Choose between the ambiguous "[disabled heroes]" or "[disabled] [heroes]"
        if (tryWholeWord is not null && tryWholeWord.Value.NewPosition.Index >= disabling.Value.NewPosition.Index)
            return One(tryWholeWord);
        else
            return new[] {
                disabledKw.Value,
                disabling.Value
            };
    }

    Match? MatchVanillaConstant(WorkshopSymbolTrie symbolSet, LexPosition? at = default)
    {
        var scanner = MakeWsLexScanner(at);
        WhitespaceLexScanner? lastValidState = null;

        var symbolTraveller = symbolSet.Travel();
        // Feed incoming characters into the symbol traveller
        while (scanner.Next(out char current))
        {
            var (valid, newWord) = symbolTraveller.Next(char.ToLower(current));
            if (valid)
            {
                scanner.Advance();
                if (newWord)
                    lastValidState = scanner;
            }
            else break;
        }

        if (lastValidState is null) return null;

        // Do not create a workshop symbol in the middle of a word,
        // ex: "[Small Message]s()"
        bool isAtEndOfTerm = !lastValidState.Value.Next(out char value) ||
            CharData.WhitespaceCharacters.Contains(value) ||
            VanillaInfo.StructureCharacters.Contains(value);

        var word = symbolTraveller.Word();
        if (isAtEndOfTerm && word.HasValue)
            return GetMatch(lastValidState.Value, TokenType.WorkshopConstant, word.Value.LinkedItems);

        return null;
    }

    Match? MatchVanillaSymbol()
    {
        var scanner = MakeWsLexScanner();

        while (scanner.Next(out char current) &&
            !VanillaInfo.StructureCharacters.Contains(current))
            scanner.Advance();

        if (scanner.DidAdvance())
            return GetMatch(scanner, TokenType.WorkshopSymbol);

        return null;
    }

    Match? MatchVanillaKeyword(VanillaKeyword keyword, TokenType tokenType) => MatchSymbol(keyword.EnUs, tokenType);

    Match? MatchVanillaDouble()
    {
        var scanner = MakeWsLexScanner();

        MatchError? error = null;

        // Negative number
        bool isNegative = scanner.Next() is '-';
        if (isNegative)
            scanner.Advance();

        // First number
        bool gotIntegerPart = false;
        while (scanner.Next(out char next) && CharData.NumericalCharacters.Contains(next))
        {
            gotIntegerPart = true;
            scanner.Advance();
        }

        // Not a number
        if (!isNegative && !gotIntegerPart)
        {
            return null;
        }
        // Float
        else if (scanner.Next() is '.')
        {
            scanner.Advance(); // consume '.'
            bool gotFractionalPart = false;
            while (scanner.Next(out char next) && CharData.NumericalCharacters.Contains(next))
            {
                gotFractionalPart = true;
                scanner.Advance();
            }

            if (!gotFractionalPart)
            {
                error = new("Number is missing decimal");
            }
        }
        // - with no number.
        else if (isNegative && !gotIntegerPart)
        {
            error = new("Number is missing integer");
        }

        return GetMatch(scanner, TokenType.Number, error);
    }

    /// <summary>The current character is unknown.</summary>
    Match Unknown()
    {
        LexScanner scanner = MakeScanner();
        scanner.Advance();
        return GetMatch(scanner, TokenType.Unknown);
    }

    /// <summary>Skips whitespace.</summary>
    LexPosition Skip(LexScanner? scanner = default)
    {
        // Nothing to skip unless the text continues with whitespace or a comment.
        if (scanner is null && !IsAtAny(CharData.WhitespaceCharacters) && !IsAt('/'))
            return _position;
        scanner ??= MakeScanner();

        do
        {
            while (scanner.AtWhitespace())
                scanner.Advance();
        } while (MatchLineComment(scanner).Or(MatchBlockComment(scanner)).HasValue);

        return scanner.Position;
    }

    LexPosition NextWhitespace(LexPosition from) => Skip(MakeScanner(from));

    static Match GetMatch(LexScanner scanner, TokenType tokenType) => new(scanner.AsToken(tokenType), scanner.StartPos, scanner.Position);
    static Match GetMatch(LexScanner scanner, TokenType tokenType, TokenFlags flags)
    {
        var token = scanner.AsToken(tokenType);
        token.Flags = flags;
        return new(token, scanner.StartPos, scanner.Position);
    }
    static Match GetMatch(WhitespaceLexScanner scanner, TokenType tokenType) => new(scanner.AsToken(tokenType), scanner.CurrentPosition(), scanner.CurrentPosition());
    static Match GetMatch(WhitespaceLexScanner scanner, TokenType tokenType, MatchError? error) => new(scanner.AsToken(tokenType), scanner.StartPosition(), scanner.CurrentPosition(), error);
    static Match GetMatch(WhitespaceLexScanner scanner, TokenType tokenType, IReadOnlySet<LanguageLinkedWorkshopItem> workshopItems) => new(
        scanner.AsToken(tokenType, workshopItems),
        scanner.StartPosition(),
        scanner.CurrentPosition());
}

public record struct Match(
    Token MatchedToken,
    LexPosition StartPosition,
    LexPosition NewPosition,
    MatchError? Error = null)
{
    public void JumpTo(LexPosition position)
    {
        NewPosition = position;
    }
}