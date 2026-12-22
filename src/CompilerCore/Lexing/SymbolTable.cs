namespace CompilerCore.Lexing;

public sealed class SymbolEntry
{
    public int Index { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "?";
    public string Kind { get; set; } = "variable";
    public string Scope { get; set; } = "global";
    public int Size { get; set; }
    public int Offset { get; set; }
    public int DeclaredLine { get; set; }
    public List<int> UsedLines { get; } = new();
    /// <summary>Created by the compiler (e.g. 'result', 'paren1_pairs'), so it has no declaration line in the source.</summary>
    public bool Generated { get; set; }
    public bool Declared => DeclaredLine > 0 || Generated;
    public string UsedLinesText => UsedLines.Count == 0 ? "-" : string.Join(", ", UsedLines.Distinct());
}

/// <summary>
/// Symbol table filled while scanning: every identifier gets an entry; a declaration pattern
/// "type id {, id} ;" records the declared type, size and memory offset.
/// </summary>
public sealed class SymbolTable
{
    private readonly Dictionary<string, SymbolEntry> _map = new();
    private int _nextOffset;

    public List<SymbolEntry> Entries { get; } = new();

    public static int SizeOf(string type) => type switch { "int" => 4, "float" => 4, "char" => 1, _ => 4 };

    public SymbolEntry? Lookup(string name) => _map.TryGetValue(name, out var e) ? e : null;

    public SymbolEntry GetOrAdd(string name)
    {
        if (_map.TryGetValue(name, out var e)) return e;
        e = new SymbolEntry { Index = Entries.Count + 1, Name = name };
        _map[name] = e;
        Entries.Add(e);
        return e;
    }

    /// <summary>Declares a name. Returns false if it was already declared.</summary>
    public bool Declare(string name, string type, int line, bool generated = false)
    {
        var e = GetOrAdd(name);
        if (e.Declared) return false;
        e.Type = type;
        e.DeclaredLine = line;
        e.Generated = generated;
        e.Size = SizeOf(type);
        e.Offset = _nextOffset;
        _nextOffset += e.Size;
        return true;
    }

    public void AddTemp(string name, string type)
    {
        if (_map.ContainsKey(name)) return;
        var e = GetOrAdd(name);
        e.Kind = "temporary";
        e.Type = type;
        e.Size = SizeOf(type);
        e.Offset = _nextOffset;
        _nextOffset += e.Size;
    }

    /// <summary>Builds the table straight from the token stream (lexical-phase view).</summary>
    public static SymbolTable FromTokens(IReadOnlyList<Token> tokens)
    {
        var st = new SymbolTable();
        string? declType = null;
        bool expectId = false;
        foreach (var t in tokens)
        {
            switch (t.Type)
            {
                case TokenType.Keyword:
                    declType = t.Lexeme; expectId = true; break;
                case TokenType.Identifier:
                    if (declType != null && expectId)
                    {
                        if (!st.Declare(t.Lexeme, declType, t.Line))
                            st.GetOrAdd(t.Lexeme).UsedLines.Add(t.Line);
                        expectId = false;
                    }
                    else
                    {
                        st.GetOrAdd(t.Lexeme).UsedLines.Add(t.Line);
                        if (declType == null) expectId = false;
                    }
                    break;
                case TokenType.Comma:
                    expectId = declType != null; break;
                case TokenType.Semicolon:
                    declType = null; expectId = false; break;
                default:
                    if (declType != null) { declType = null; expectId = false; }
                    break;
            }
        }
        return st;
    }
}
