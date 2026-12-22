namespace CompilerCore.Grammars;

/// <summary>Computes FIRST and FOLLOW sets by fixed-point iteration.</summary>
public sealed class FirstFollow
{
    public Grammar Grammar { get; }
    public Dictionary<string, HashSet<string>> First { get; } = new();
    public Dictionary<string, HashSet<string>> Follow { get; } = new();

    public FirstFollow(Grammar g)
    {
        Grammar = g;
        ComputeFirst();
        ComputeFollow();
    }

    private void ComputeFirst()
    {
        foreach (var t in Grammar.Terminals) First[t] = new HashSet<string> { t };
        foreach (var nt in Grammar.NonTerminals) First[nt] = new HashSet<string>();

        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var p in Grammar.Productions)
            {
                var f = FirstOfSequence(p.Rhs);
                foreach (var s in f)
                    if (First[p.Lhs].Add(s)) changed = true;
            }
        }
    }

    /// <summary>FIRST of a symbol string; contains ε if the whole string can derive ε.</summary>
    public HashSet<string> FirstOfSequence(IEnumerable<string> symbols)
    {
        var result = new HashSet<string>();
        foreach (var s in symbols)
        {
            if (!First.TryGetValue(s, out var fs)) fs = new HashSet<string> { s };
            foreach (var x in fs) if (x != Grammar.Epsilon) result.Add(x);
            if (!fs.Contains(Grammar.Epsilon)) return result;
        }
        result.Add(Grammar.Epsilon);
        return result;
    }

    private void ComputeFollow()
    {
        foreach (var nt in Grammar.NonTerminals) Follow[nt] = new HashSet<string>();
        Follow[Grammar.Start].Add(Grammar.EndMarker);

        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (var p in Grammar.Productions)
            {
                for (int i = 0; i < p.Rhs.Count; i++)
                {
                    string b = p.Rhs[i];
                    if (!Grammar.IsNonTerminal(b)) continue;
                    var beta = FirstOfSequence(p.Rhs.Skip(i + 1));
                    foreach (var x in beta)
                        if (x != Grammar.Epsilon && Follow[b].Add(x)) changed = true;
                    if (beta.Contains(Grammar.Epsilon))
                        foreach (var x in Follow[p.Lhs].ToList())
                            if (Follow[b].Add(x)) changed = true;
                }
            }
        }
    }

    public static string SetText(IEnumerable<string> set, IList<string> order)
    {
        var list = set.OrderBy(s => s == Grammar.Epsilon ? int.MaxValue - 1 : s == Grammar.EndMarker ? int.MaxValue : Math.Max(order.IndexOf(s), 0)).ToList();
        return "{ " + string.Join(", ", list) + " }";
    }
}
