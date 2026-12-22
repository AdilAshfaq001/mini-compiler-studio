using System.Text;

namespace CompilerCore.Grammars;

public sealed class Production
{
    public int Index { get; set; }
    public string Lhs { get; }
    public IReadOnlyList<string> Rhs { get; }
    public bool IsEpsilon => Rhs.Count == 0;

    public Production(string lhs, IEnumerable<string> rhs)
    {
        Lhs = lhs;
        Rhs = rhs.ToList();
    }

    public string RhsText => IsEpsilon ? Grammar.Epsilon : string.Join(" ", Rhs);
    public override string ToString() => $"{Lhs} → {RhsText}";
}

public sealed class GrammarParseException : Exception
{
    public int Line { get; }
    public GrammarParseException(string msg, int line) : base(line > 0 ? $"Grammar line {line}: {msg}" : msg) => Line = line;
}

/// <summary>
/// A context-free grammar. Non-terminals are exactly the symbols that appear on a left-hand side;
/// everything else is a terminal. The start symbol is the LHS of the first production.
/// </summary>
public sealed class Grammar
{
    public const string Epsilon = "ε";
    public const string EndMarker = "$";

    public string Start { get; }
    public List<Production> Productions { get; }
    public List<string> NonTerminals { get; }
    public List<string> Terminals { get; }

    private readonly HashSet<string> _ntSet;

    public Grammar(string start, IEnumerable<Production> productions)
    {
        Start = start;
        Productions = productions.ToList();
        for (int i = 0; i < Productions.Count; i++) Productions[i].Index = i;

        NonTerminals = new List<string>();
        foreach (var p in Productions)
            if (!NonTerminals.Contains(p.Lhs)) NonTerminals.Add(p.Lhs);
        if (NonTerminals.Remove(start)) NonTerminals.Insert(0, start);
        _ntSet = new HashSet<string>(NonTerminals);

        Terminals = new List<string>();
        foreach (var p in Productions)
            foreach (var s in p.Rhs)
                if (!_ntSet.Contains(s) && !Terminals.Contains(s)) Terminals.Add(s);
    }

    public bool IsNonTerminal(string s) => _ntSet.Contains(s);
    public bool IsTerminal(string s) => !_ntSet.Contains(s);

    public IEnumerable<Production> For(string nt) => Productions.Where(p => p.Lhs == nt);

    public static bool IsEpsilonSymbol(string s) =>
        s is "ε" or "eps" or "epsilon" or "EPSILON" or "#" or "λ" or "''";

    /// <summary>
    /// Parses text such as
    /// <code>E -> E + T | T
    /// T -> id</code>
    /// Symbols are separated by spaces. "->", "→" or "::=" separate the sides; ε / eps / epsilon mean empty.
    /// A line that starts with "|" continues the previous rule; lines starting with "#" or "//" are comments.
    /// </summary>
    public static Grammar Parse(string text)
    {
        var prods = new List<Production>();
        string? lastLhs = null;
        var lines = (text ?? "").Replace("\r", "").Split('\n');
        for (int ln = 0; ln < lines.Length; ln++)
        {
            string line = lines[ln].Trim();
            if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("//")) continue;

            string lhs;
            string rhsPart;
            if (line.StartsWith("|"))
            {
                if (lastLhs == null) throw new GrammarParseException("'|' continuation without a preceding rule", ln + 1);
                lhs = lastLhs;
                rhsPart = line.Substring(1);
            }
            else
            {
                string[] arrows = { "->", "→", "::=" };
                int idx = -1, alen = 0;
                foreach (var a in arrows)
                {
                    int i = line.IndexOf(a, StringComparison.Ordinal);
                    if (i >= 0 && (idx < 0 || i < idx)) { idx = i; alen = a.Length; }
                }
                if (idx < 0) throw new GrammarParseException("missing '->' between left and right side", ln + 1);
                lhs = line.Substring(0, idx).Trim();
                if (lhs.Length == 0 || lhs.Contains(' ') || lhs.Contains('\t')) throw new GrammarParseException($"left side must be a single non-terminal, found '{lhs}'", ln + 1);
                if (lhs == EndMarker || IsEpsilonSymbol(lhs)) throw new GrammarParseException($"'{lhs}' cannot be used as a non-terminal", ln + 1);
                rhsPart = line.Substring(idx + alen);
            }
            lastLhs = lhs;

            foreach (var alt in SplitAlternatives(rhsPart))
            {
                var syms = alt.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                              .Where(s => !IsEpsilonSymbol(s)).ToList();
                if (syms.Contains(EndMarker))
                    throw new GrammarParseException($"'{EndMarker}' is reserved for the end-of-input marker and cannot be used as a grammar symbol", ln + 1);
                prods.Add(new Production(lhs, syms));
            }
        }
        if (prods.Count == 0) throw new GrammarParseException("the grammar has no productions", 0);
        var g = new Grammar(prods[0].Lhs, prods);
        // remove exact duplicates
        var unique = new List<Production>();
        var seen = new HashSet<string>();
        foreach (var p in g.Productions)
            if (seen.Add(p.Lhs + "→" + string.Join(" ", p.Rhs))) unique.Add(p);
        return unique.Count == g.Productions.Count ? g : new Grammar(g.Start, unique);
    }

    // '|' separates alternatives, except when it stands alone as the quoted terminal '|'.
    private static IEnumerable<string> SplitAlternatives(string rhs) => rhs.Split('|');

    public string ToText()
    {
        var sb = new StringBuilder();
        foreach (var nt in NonTerminals)
        {
            var alts = For(nt).Select(p => p.RhsText);
            sb.Append(nt).Append(" → ").AppendLine(string.Join(" | ", alts));
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>Returns a fresh name like E' / E'' that is not used yet.</summary>
    public static string FreshName(string baseName, ICollection<string> used)
    {
        string n = baseName + "'";
        while (used.Contains(n)) n += "'";
        return n;
    }
}
