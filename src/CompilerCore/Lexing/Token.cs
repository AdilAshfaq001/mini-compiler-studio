namespace CompilerCore.Lexing;

public enum TokenType
{
    Keyword,
    Identifier,
    IntLiteral,
    FloatLiteral,
    CharLiteral,
    Operator,
    Assign,
    LParen,
    RParen,
    Comma,
    Semicolon,
    EndOfInput,
    Error
}

public sealed class Token
{
    public TokenType Type { get; }
    public string Lexeme { get; }
    public int Line { get; }
    public int Column { get; }
    /// <summary>Absolute character offset in the source text.</summary>
    public int Offset { get; }
    public int Length => Lexeme.Length;

    public Token(TokenType type, string lexeme, int line, int column, int offset)
    {
        Type = type;
        Lexeme = lexeme;
        Line = line;
        Column = column;
        Offset = offset;
    }

    public bool IsNumber => Type is TokenType.IntLiteral or TokenType.FloatLiteral or TokenType.CharLiteral;

    /// <summary>
    /// The terminal name this token matches in a grammar. Identifiers become "id" and literals
    /// become "num", unless the grammar uses the lexeme itself as a terminal (e.g. S -> a S b).
    /// </summary>
    public string ToTerminal(ICollection<string>? grammarTerminals = null)
    {
        if (Type == TokenType.EndOfInput) return "$";
        if (grammarTerminals != null && grammarTerminals.Contains(Lexeme)) return Lexeme;
        return Type switch
        {
            TokenType.Identifier => "id",
            TokenType.IntLiteral or TokenType.FloatLiteral or TokenType.CharLiteral => "num",
            _ => Lexeme
        };
    }

    public string Category => Type switch
    {
        TokenType.Keyword => "KEYWORD",
        TokenType.Identifier => "IDENTIFIER",
        TokenType.IntLiteral => "INT_LITERAL",
        TokenType.FloatLiteral => "FLOAT_LITERAL",
        TokenType.CharLiteral => "CHAR_LITERAL",
        TokenType.Operator => "ARITH_OPERATOR",
        TokenType.Assign => "ASSIGN_OP",
        TokenType.LParen => "LEFT_PAREN",
        TokenType.RParen => "RIGHT_PAREN",
        TokenType.Comma => "COMMA",
        TokenType.Semicolon => "SEMICOLON",
        TokenType.EndOfInput => "EOF",
        _ => "ERROR"
    };

    public override string ToString() => $"<{Category}, {Lexeme}>";
}

public sealed class CompilerError
{
    public string Phase { get; }
    public string Message { get; }
    public int Line { get; }
    public int Column { get; }
    public int Offset { get; }
    public int Length { get; }
    public bool IsWarning { get; }

    public CompilerError(string phase, string message, int line = 0, int column = 0, int offset = -1, int length = 0, bool isWarning = false)
    {
        Phase = phase;
        Message = message;
        Line = line;
        Column = column;
        Offset = offset;
        Length = length;
        IsWarning = isWarning;
    }

    public static CompilerError At(string phase, string message, Token? t, bool warning = false) =>
        t == null || t.Type == TokenType.EndOfInput
            ? new CompilerError(phase, message, t?.Line ?? 0, t?.Column ?? 0, t?.Offset ?? -1, 0, warning)
            : new CompilerError(phase, message, t.Line, t.Column, t.Offset, t.Length, warning);

    public string Location => Line > 0 ? $"Ln {Line}, Col {Column}" : "";

    public override string ToString() => $"[{Phase}] {(IsWarning ? "Warning" : "Error")} {Location}: {Message}";
}
