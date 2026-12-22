namespace CompilerCore.Grammars;

/// <summary>Grammar rewrites needed before LL(1) parsing.</summary>
public static class GrammarTransforms
{
    /// <summary>
    /// Removes direct and indirect left recursion (Dragon book Algorithm 4.19), then left-factors.
    /// <paramref name="log"/> receives a human-readable description of each step.
    /// </summary>
    public static Grammar PrepareForLL1(Grammar g, List<string> log)
    {
        var noLr = RemoveLeftRecursion(g, log);
        var factored = LeftFactor(noLr, log);
        var cleaned = RemoveUnreachable(factored, log);
        if (log.Count == 0) log.Add("Grammar is already free of left recursion and common prefixes — no changes needed.");
        return cleaned;
    }

    public static Grammar RemoveLeftRecursion(Grammar g, List<string> log)
    {
        var order = g.NonTerminals.ToList();
        var rules = order.ToDictionary(nt => nt, nt => g.For(nt).Select(p => p.Rhs.ToList()).ToList());
        var used = new HashSet<string>(g.NonTerminals.Concat(g.Terminals));
        var newOrder = new List<string>();

        for (int i = 0; i < order.Count; i++)
        {
            string ai = order[i];
            // substitute Aj (j < i) at the front of Ai's alternatives, only when that creates left recursion
            for (int j = 0; j < i; j++)
            {
                string aj = order[j];
                if (!CanReachLeft(aj, ai, rules)) continue;
                var replaced = new List<List<string>>();
                bool any = false;
                foreach (var alt in rules[ai])
                {
                    if (alt.Count > 0 && alt[0] == aj)
                    {
                        any = true;
                        foreach (var d in rules[aj])
                            replaced.Add(d.Concat(alt.Skip(1)).ToList());
                    }
                    else replaced.Add(alt);
                }
                if (any)
                {
                    rules[ai] = replaced;
                    log.Add($"Indirect left recursion: substituted {aj} into {ai}.");
                }
            }

            var rec = rules[ai].Where(a => a.Count > 0 && a[0] == ai).ToList();
            newOrder.Add(ai);
            if (rec.Count == 0) continue;

            var nonRec = rules[ai].Where(a => !(a.Count > 0 && a[0] == ai)).ToList();
            string aPrime = Grammar.FreshName(ai, used);
            used.Add(aPrime);
            rules[ai] = nonRec.Select(b => b.Concat(new[] { aPrime }).ToList()).ToList();
            if (nonRec.Count == 0) rules[ai].Add(new List<string> { aPrime });
            var primeAlts = rec.Select(a => a.Skip(1).Concat(new[] { aPrime }).ToList()).ToList();
            primeAlts.Add(new List<string>()); // ε
            rules[aPrime] = primeAlts;
            newOrder.Add(aPrime);
            log.Add($"Removed left recursion in {ai}: {ai} → β {aPrime},  {aPrime} → α {aPrime} | ε");
        }

        var prods = new List<Production>();
        foreach (var nt in newOrder)
            foreach (var alt in rules[nt])
                prods.Add(new Production(nt, alt));
        return new Grammar(g.Start, prods);
    }

    // true if 'from' can derive a sentential form beginning with 'target' using leftmost symbols
    private static bool CanReachLeft(string from, string target, Dictionary<string, List<List<string>>> rules)
    {
        var seen = new HashSet<string>();
        var stack = new Stack<string>();
        stack.Push(from);
        while (stack.Count > 0)
        {
            var x = stack.Pop();
            if (!seen.Add(x)) continue;
            if (!rules.TryGetValue(x, out var alts)) continue;
            foreach (var a in alts)
            {
                if (a.Count == 0) continue;
                if (a[0] == target) return true;
                if (rules.ContainsKey(a[0])) stack.Push(a[0]);
            }
        }
        return false;
    }

    public static Grammar LeftFactor(Grammar g, List<string> log)
    {
        var order = g.NonTerminals.ToList();
        var rules = order.ToDictionary(nt => nt, nt => g.For(nt).Select(p => p.Rhs.ToList()).ToList());
        var used = new HashSet<string>(g.NonTerminals.Concat(g.Terminals));

        bool changed = true;
        int guard = 0;
        while (changed && guard++ < 100)
        {
            changed = false;
            foreach (var nt in order.ToList())
            {
                var alts = rules[nt];
                var groups = alts.Where(a => a.Count > 0).GroupBy(a => a[0]).Where(gr => gr.Count() > 1).ToList();
                if (groups.Count == 0) continue;
                var grp = groups[0].ToList();
                // longest common prefix
                int len = grp.Min(a => a.Count);
                int k = 0;
                while (k < len && grp.All(a => a[k] == grp[0][k])) k++;
                var prefix = grp[0].Take(k).ToList();

                string ntPrime = Grammar.FreshName(nt, used);
                used.Add(ntPrime);
                var newAlts = alts.Where(a => !grp.Contains(a)).ToList();
                int insertAt = alts.Take(alts.IndexOf(grp[0])).Count(a => !grp.Contains(a));
                newAlts.Insert(insertAt, prefix.Concat(new[] { ntPrime }).ToList());
                rules[nt] = newAlts;
                rules[ntPrime] = grp.Select(a => a.Skip(k).ToList()).ToList();
                order.Insert(order.IndexOf(nt) + 1, ntPrime);
                log.Add($"Left factoring {nt}: common prefix '{string.Join(" ", prefix)}' → {nt} → {string.Join(" ", prefix)} {ntPrime}");
                changed = true;
                break;
            }
        }

        var prods = new List<Production>();
        foreach (var nt in order)
            foreach (var alt in rules[nt])
                prods.Add(new Production(nt, alt));
        return new Grammar(g.Start, prods);
    }

    private static Grammar RemoveUnreachable(Grammar g, List<string> log)
    {
        var reach = new HashSet<string> { g.Start };
        var q = new Queue<string>();
        q.Enqueue(g.Start);
        while (q.Count > 0)
        {
            var x = q.Dequeue();
            foreach (var p in g.For(x))
                foreach (var s in p.Rhs)
                    if (g.IsNonTerminal(s) && reach.Add(s)) q.Enqueue(s);
        }
        var unreachable = g.NonTerminals.Where(n => !reach.Contains(n)).ToList();
        if (unreachable.Count == 0) return g;
        log.Add("Removed unreachable non-terminals: " + string.Join(", ", unreachable));
        return new Grammar(g.Start, g.Productions.Where(p => reach.Contains(p.Lhs)).Select(p => new Production(p.Lhs, p.Rhs)));
    }
}
