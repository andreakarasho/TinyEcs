using System.Globalization;
using System.Text;

namespace TaffySharp;

internal enum CssTokenKind : byte
{
    /// <summary>The end of the input, or of the block being parsed.</summary>
    End,
    Ident,
    /// <summary>A name directly followed by <c>(</c>; the reader is then inside the function's block.</summary>
    Function,
    Number,
    Percentage,
    Dimension,
    Comma,
    OpenSquare,
    /// <summary>Any token no style value accepts (strings, other delimiters, stray closing brackets).</summary>
    Other,
}

internal struct CssToken
{
    public CssTokenKind Kind;

    /// <summary>The name of an ident or function, or the unit of a dimension, with escapes resolved.</summary>
    public string Text;

    /// <summary>The value of a number or dimension, or of a percentage as a fraction (<c>50%</c> is 0.5).</summary>
    public float Value;

    /// <summary>The value of a number written without a fraction or exponent, saturated to <see cref="int"/>.</summary>
    public int? Int;
}

/// <summary>
/// A tokenizer for single CSS values, written from CSS Syntax Level 3 (section 4). It stands in for the
/// <c>cssparser</c> crate taffy uses, and gives the parsers in <see cref="Css"/> the same view of the input:
/// whitespace and comments are skipped, and a block ends at its closing bracket or at the end of the input.
/// </summary>
/// <remarks>A mutable struct: copy it to remember a position and assign the copy back to return to it.</remarks>
internal struct CssReader
{
    private readonly string _s;
    private int _pos;
    // closing bracket of the block being parsed, '\0' at the top level
    private char _closer;

    public CssReader(string s)
    {
        // CSS Syntax 3.3: a CR, FF or CRLF is one LF, and a NUL is U+FFFD
        if (s.IndexOfAny(Preprocessed) >= 0)
        {
            s = s.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\f', '\n').Replace('\0', '\uFFFD');
        }
        _s = s;
        _pos = 0;
        _closer = '\0';
    }

    /// <summary>Whether only whitespace and comments are left in the input or in the block being parsed.</summary>
    private static readonly char[] Preprocessed = { '\r', '\f', '\0' };

    public bool IsExhausted()
    {
        SkipWhitespace();
        return _pos >= _s.Length || (_closer != '\0' && _s[_pos] == _closer);
    }

    /// <summary>Starts parsing the contents of a function or of square brackets, after their opening token.</summary>
    /// <returns>The value to give back to <see cref="Leave"/>.</returns>
    public char Enter(char closer)
    {
        char outer = _closer;
        _closer = closer;
        return outer;
    }

    /// <summary>Ends a block: fails unless it was read to its end. A block the input does not close ends with the input.</summary>
    public bool Leave(char outer)
    {
        if (!IsExhausted())
        {
            return false;
        }
        if (_pos < _s.Length)
        {
            _pos++;
        }
        _closer = outer;
        return true;
    }

    public bool Ident(out string name)
    {
        CssToken token = Next();
        name = token.Text;
        return token.Kind == CssTokenKind.Ident;
    }

    public bool Comma() => Next().Kind == CssTokenKind.Comma;

    public CssToken Next()
    {
        if (IsExhausted())
        {
            return default;
        }
        char c = _s[_pos];
        if (IsDigit(c) || StartsNumber(_pos))
        {
            return Numeric();
        }
        if (StartsName(_pos))
        {
            string name = Name();
            if (Peek(0) == '(')
            {
                _pos++;
                return new CssToken { Kind = CssTokenKind.Function, Text = name };
            }
            return new CssToken { Kind = CssTokenKind.Ident, Text = name };
        }
        _pos++;
        switch (c)
        {
            case ',':
                return new CssToken { Kind = CssTokenKind.Comma };
            case '[':
                return new CssToken { Kind = CssTokenKind.OpenSquare };
            case '"':
            case '\'':
                // a string: no value accepts one, but its contents must not be read as tokens
                while (_pos < _s.Length && _s[_pos] != c && _s[_pos] != '\n')
                {
                    _pos += _s[_pos] == '\\' && _pos + 1 < _s.Length ? 2 : 1;
                }
                if (_pos < _s.Length)
                {
                    _pos++;
                }
                break;
        }
        return new CssToken { Kind = CssTokenKind.Other };
    }

    private void SkipWhitespace()
    {
        while (_pos < _s.Length)
        {
            char c = _s[_pos];
            if (c is ' ' or '\t' or '\n' or '\r' or '\f')
            {
                _pos++;
            }
            else if (c == '/' && Peek(1) == '*')
            {
                int end = _s.IndexOf("*/", _pos + 2, StringComparison.Ordinal);
                _pos = end < 0 ? _s.Length : end + 2;
            }
            else
            {
                break;
            }
        }
    }

    private readonly char Peek(int offset) => _pos + offset < _s.Length ? _s[_pos + offset] : '\0';

    private readonly char At(int index) => index < _s.Length ? _s[index] : '\0';

    private static bool IsDigit(char c) => c >= '0' && c <= '9';

    private static bool IsNameStart(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_' || c >= 0x80;

    private readonly bool IsEscape(int index) => At(index) == '\\' && At(index + 1) is not ('\n' or '\r' or '\f');

    // a sign or a point that begins a number
    private readonly bool StartsNumber(int index)
    {
        char c = At(index);
        if (c is '+' or '-')
        {
            c = At(++index);
        }
        return IsDigit(c) || (c == '.' && IsDigit(At(index + 1)));
    }

    private readonly bool StartsName(int index)
    {
        char c = At(index);
        if (c == '-')
        {
            char next = At(index + 1);
            // "-->" closes an HTML comment and is not a name
            return (IsNameStart(next) || IsEscape(index + 1) || next == '-') && !(next == '-' && At(index + 2) == '>');
        }
        return IsNameStart(c) || IsEscape(index);
    }

    private string Name()
    {
        int start = _pos;
        StringBuilder? unescaped = null;
        while (_pos < _s.Length)
        {
            char c = _s[_pos];
            if (IsNameStart(c) || IsDigit(c) || c == '-')
            {
                unescaped?.Append(c);
                _pos++;
            }
            else if (IsEscape(_pos))
            {
                unescaped ??= new StringBuilder(_s, start, _pos - start, 16);
                _pos++;
                Escape(unescaped);
            }
            else
            {
                break;
            }
        }
        return unescaped?.ToString() ?? _s.Substring(start, _pos - start);
    }

    // after the backslash
    private void Escape(StringBuilder to)
    {
        if (_pos >= _s.Length)
        {
            to.Append('\uFFFD');
            return;
        }
        int digits = 0;
        int code = 0;
        while (digits < 6 && _pos < _s.Length && Uri.IsHexDigit(_s[_pos]))
        {
            code = code * 16 + Convert.ToInt32(_s[_pos].ToString(), 16);
            digits++;
            _pos++;
        }
        if (digits == 0)
        {
            to.Append(_s[_pos++]);
            return;
        }
        if (_pos < _s.Length && _s[_pos] is ' ' or '\t' or '\n' or '\r' or '\f')
        {
            _pos++;
        }
        to.Append(code == 0 || code > 0x10FFFF || (code >= 0xD800 && code <= 0xDFFF) ? "\uFFFD" : char.ConvertFromUtf32(code));
    }

    private CssToken Numeric()
    {
        int start = _pos;
        if (_s[_pos] is '+' or '-')
        {
            _pos++;
        }
        Digits();
        bool isInteger = true;
        if (Peek(0) == '.' && IsDigit(Peek(1)))
        {
            isInteger = false;
            _pos++;
            Digits();
        }
        if (Peek(0) is 'e' or 'E' && (IsDigit(Peek(1)) || (Peek(1) is '+' or '-' && IsDigit(Peek(2)))))
        {
            isInteger = false;
            _pos += 2;
            Digits();
        }
        string text = _s.Substring(start, _pos - start);
        // .NET Framework fails on a number beyond the range of double where .NET gives infinity
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            value = text[0] == '-' ? double.NegativeInfinity : double.PositiveInfinity;
        }
        CssToken token = new() { Value = (float)value };
        if (isInteger)
        {
            token.Int = value >= int.MaxValue ? int.MaxValue : value <= int.MinValue ? int.MinValue : (int)value;
        }
        if (StartsName(_pos))
        {
            token.Kind = CssTokenKind.Dimension;
            token.Text = Name();
        }
        else if (Peek(0) == '%')
        {
            _pos++;
            token.Kind = CssTokenKind.Percentage;
            token.Value = (float)(value / 100.0);
        }
        else
        {
            token.Kind = CssTokenKind.Number;
        }
        return token;
    }

    private void Digits()
    {
        while (_pos < _s.Length && IsDigit(_s[_pos]))
        {
            _pos++;
        }
    }
}
