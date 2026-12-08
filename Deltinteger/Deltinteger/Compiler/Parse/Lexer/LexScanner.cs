#nullable enable

using System.Linq;

namespace Deltin.Deltinteger.Compiler.Parse.Lexing;

public class LexScanner
{
    public bool WasAdvanced { get; private set; }
    public bool ReachedEnd => _position.Index >= _content.Length;
    public LexPosition Position => _position;
    public LexPosition StartPos { get; }

    private LexPosition _position;
    private readonly string _content;

    public LexScanner(LexPosition position, string content)
    {
        _position = position;
        _content = content;
        StartPos = position;
    }

    public void Advance()
    {
        if (ReachedEnd) return;

        WasAdvanced = true;
        if (_content[_position.Index] == '\n')
        {
            _position.Line++;
            _position.Column = 0;
        }
        else _position.Column++;
        _position.Index++;
    }

    public bool Match(string content)
    {
        for (int i = 0; i < content.Length; i++)
            if (!Match(content[i]))
                return false;
        return true;
    }

    public bool Match(char character)
    {
        if (!ReachedEnd && _content[_position.Index] == character)
        {
            Advance();
            return true;
        }
        return false;
    }

    public char? Current() => _content.ElementAtOrDefault(_position.Index);
    public bool At(char chr) => !ReachedEnd && _content[_position.Index] == chr;
    public bool At(char chr, int lookahead) => _position.Index + lookahead < _content.Length && _content[_position.Index + lookahead] == chr;
    public bool AtIdentifierChar() => !ReachedEnd && CharData.IdentifierCharacters.Contains(_content[_position.Index]);
    public bool AtWhitespace() => !ReachedEnd && CharData.WhitespaceCharacters.Contains(_content[_position.Index]);
    public bool AtNumeric() => !ReachedEnd && CharData.NumericalCharacters.Contains(_content[_position.Index]);
    // The scanner only moves forward one character at a time, so what it passed over is exactly this slice of the text.
    public Token AsToken(TokenType tokenType) => new Token(_content.Substring(StartPos.Index, _position.Index - StartPos.Index), new(StartPos, new(_position.Line, _position.Column)), tokenType);
}