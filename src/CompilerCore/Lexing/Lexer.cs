using System.Text;

namespace CompilerCore.Lexing;

public sealed class LexerResult
{
    public List<Token> Tokens { get; } = new();
    public List<CompilerError> Errors { get; } = new();
    public bool Success => Errors.Count == 0;
}

/// <summary>
/// Hand-written DFA scanner for the mini C-like language.
/// Recognises keywords (int, float, char), identifiers, int/float/char literals,
/// operators + - * /, '=', parentheses, ',', ';' and // or /* */ comments.
/// </summary>
public sealed class Lexer
{
    public static readonly HashSet<string> Keywords = new() { "int", "float", "char" };
    private const string Phase = "Lexer";

    private readonly string _src;
    private int _pos;
    private int _line = 1;
    private int _col = 1;

    public Lexer(string source) => _src = source ?? "";

    public static LexerResult Tokenize(string source) => new Lexer(source).Run();

    private char Cur => _pos < _src.Length ? _src[_pos] : '\0';
    private char Peek(int k = 1) => _pos + k < _src.Length ? _src[_pos + k] : '\0';

    private void Advance()
    {
        if (_pos >= _src.Length) return;
        if (_src[_pos] == '\n') { _line++; _col = 1; } else _col++;
        _pos++;
    }

    private LexerResult Run()
    {
        var res = new LexerResult();
        while (true)
        {
            SkipWhitespaceAndComments(res);
            if (_pos >= _src.Length) break;

            int startPos = _pos, startLine = _line, startCol = _col;
            char c = Cur;

            if (char.IsLetter(c) || c == '_')
            {
                var sb = new StringBuilder();
                while (char.IsLetterOrDigit(Cur) || Cur == '_') { sb.Append(Cur); Advance(); }
                string word = sb.ToString();
                res.Tokens.Add(new Token(Keywords.Contains(word) ? TokenType.Keyword : TokenType.Identifier, word, startLine, startCol, startPos));
            }
            else if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(Peek())))
            {
                ScanNumber(res, startPos, startLine, startCol);
            }
            else if (c == '\'')
            {
                ScanChar(res, startPos, startLine, startCol);
            }
            else
            {
                TokenType? type = c switch
                {
                    '+' or '-' or '*' or '/' => TokenType.Operator,
                    '=' => TokenType.Assign,
                    '(' => TokenType.LParen,
                    ')' => TokenType.RParen,
                    ',' => TokenType.Comma,
                    ';' => TokenType.Semicolon,
                    _ => null
                };
                Advance();
                if (type is { } tt)
                    res.Tokens.Add(new Token(tt, c.ToString(), startLine, startCol, startPos));
                else
                {
                    var bad = new Token(TokenType.Error, c.ToString(), startLine, startCol, startPos);
                    res.Errors.Add(CompilerError.At(Phase, $"Invalid character '{Printable(c)}' is not part of the language", bad));
                }
            }
        }
        res.Tokens.Add(new Token(TokenType.EndOfInput, "$", _line, _col, _src.Length));
        return res;
    }

    private static string Printable(char c) => c switch { '\t' => "\\t", '\r' => "\\r", _ => c.ToString() };

    private void SkipWhitespaceAndComments(LexerResult res)
    {
        while (_pos < _src.Length)
        {
            if (char.IsWhiteSpace(Cur)) { Advance(); continue; }
            if (Cur == '/' && Peek() == '/')
            {
                while (_pos < _src.Length && Cur != '\n') Advance();
                continue;
            }
            if (Cur == '/' && Peek() == '*')
            {
                int sp = _pos, sl = _line, sc = _col;
                Advance(); Advance();
                bool closed = false;
                while (_pos < _src.Length)
                {
                    if (Cur == '*' && Peek() == '/') { Advance(); Advance(); closed = true; break; }
                    Advance();
                }
                if (!closed)
                    res.Errors.Add(new CompilerError(Phase, "Unterminated block comment '/*'", sl, sc, sp, 2));
                continue;
            }
            break;
        }
    }

    private void ScanNumber(LexerResult res, int startPos, int startLine, int startCol)
    {
        var sb = new StringBuilder();
        int dots = 0;
        while (char.IsAsciiDigit(Cur) || Cur == '.')
        {
            if (Cur == '.') dots++;
            sb.Append(Cur);
            Advance();
        }
        // a number immediately followed by letters, e.g. 12abc, is a malformed token
        bool badSuffix = false;
        while (char.IsLetterOrDigit(Cur) || Cur == '_' || Cur == '.') { sb.Append(Cur); Advance(); badSuffix = true; }

        string text = sb.ToString();
        if (badSuffix)
        {
            var t = new Token(TokenType.Error, text, startLine, startCol, startPos);
            res.Errors.Add(CompilerError.At(Phase, $"Malformed number '{text}' (identifiers cannot start with a digit)", t));
        }
        else if (dots > 1 || text.EndsWith('.'))
        {
            var t = new Token(TokenType.Error, text, startLine, startCol, startPos);
            res.Errors.Add(CompilerError.At(Phase, $"Malformed floating point literal '{text}'", t));
        }
        else if (dots == 0 && !int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            var t = new Token(TokenType.Error, text, startLine, startCol, startPos);
            res.Errors.Add(CompilerError.At(Phase, $"Integer literal '{text}' is too large for int (maximum {int.MaxValue})", t));
        }
        else if (dots == 1 && !float.IsFinite(float.Parse(text, System.Globalization.CultureInfo.InvariantCulture)))
        {
            var t = new Token(TokenType.Error, text, startLine, startCol, startPos);
            res.Errors.Add(CompilerError.At(Phase, $"Floating point literal '{text}' is out of range", t));
        }
        else
        {
            res.Tokens.Add(new Token(dots == 1 ? TokenType.FloatLiteral : TokenType.IntLiteral, text, startLine, startCol, startPos));
        }
    }

    private void ScanChar(LexerResult res, int startPos, int startLine, int startCol)
    {
        Advance(); // opening quote
        if (Cur != '\0' && Cur != '\n' && Cur != '\'' && Peek() == '\'')
        {
            string text = "'" + Cur + "'";
            Advance(); Advance();
            res.Tokens.Add(new Token(TokenType.CharLiteral, text, startLine, startCol, startPos));
            return;
        }
        var sb = new StringBuilder("'");
        while (_pos < _src.Length && Cur != '\n' && Cur != '\'' && Cur != ';') { sb.Append(Cur); Advance(); }
        if (Cur == '\'') { sb.Append('\''); Advance(); }
        var t = new Token(TokenType.Error, sb.ToString(), startLine, startCol, startPos);
        res.Errors.Add(CompilerError.At(Phase, $"Invalid character literal {sb} (must hold exactly one character)", t));
    }
}
