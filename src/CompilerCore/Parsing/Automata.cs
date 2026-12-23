using CompilerCore.Grammars;

namespace CompilerCore.Parsing;

/// <summary>One state of a finite automaton drawn by the GUI. Col/Row are layout hints (Row may be fractional).</summary>
public sealed class FaState
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    /// <summary>Text shown inside the state; lines starting with "↩" are reductions, "+" are notes.</summary>
    public List<string> Lines { get; init; } = new();
    public string Tip { get; set; } = "";
    public bool IsStart { get; set; }
    public bool IsAccept { get; set; }
    public bool Conflict { get; set; }
    public int Col { get; set; }
    public double Row { get; set; }
    /// <summary>Non-terminal whose diagram the state belongs to (LL(1) views).</summary>
    public string Group { get; init; } = "";
}

public sealed class FaEdge
{
    public int From { get; init; }
    public int To { get; init; }
    public string Label { get; init; } = "";
    public bool Epsilon { get; init; }
    public bool Terminal { get; init; }
    public bool Conflict { get; set; }
    /// <summary>Extra caption under the label (e.g. LL(1) look-ahead set).</summary>
    public string? Note { get; set; }
}

public sealed record FaBand(string Name, double FirstRow, double RowCount, string? Caption = null);

public sealed class Automaton
{
    public string Title { get; init; } = "";
    /// <summary>Circles (classic NFA/DFA drawing) or boxes with item text.</summary>
    public bool Boxes { get; init; }
    /// <summary>Draw "$ → accept" under accepting states (LR views).</summary>
    public bool AcceptArrow { get; init; }
    public List<FaState> States { get; } = new();
    public List<FaEdge> Edges { get; } = new();
    public List<FaBand> Bands { get; } = new();
    public int TotalStates { get; set; }
    public bool Truncated => TotalStates > States.Count;
    public int EpsilonCount => Edges.Count(e => e.Epsilon);
}

/// <summary>Builds the NFA / DFA views of both parsers.</summary>
public static class Automata
{
    public const int MaxNfaStates = 1500;
    public const int MaxDfaStates = 600;

    // ------------------------------------------------------------------ LL(1)

    /// <summary>
    /// Transition diagrams of the predictive parser (Dragon Book §4.4), written as an NFA: one diagram per
    /// non-terminal A of the transformed grammar, an ε-move from A's initial state into every alternative,
    /// a path labelled X1 … Xn for A → X1 … Xn, and an ε-move to A's final state. A non-terminal edge means
    /// "run that non-terminal's diagram".
    /// </summary>
    public static Automaton LL1Nfa(LL1Result ll)
    {
        var g = ll.Grammar;
        var fa = new Automaton { Title = "LL(1) transition-diagram NFA", Boxes = true };
        double row = 0;
        int id = 0;
        foreach (var nt in g.NonTerminals)
        {
            var prods = g.For(nt).ToList();
            if (prods.Count == 0) continue;
            int maxLen = prods.Max(p => Math.Max(1, p.Rhs.Count));
            var start = Add(fa, ref id, $"q{id}", row, 0, $"Initial state of {nt}'s diagram", nt);
            start.IsStart = true;
            start.Lines.Add("• " + nt);
            var final = Add(fa, ref id, $"q{id}", row, maxLen + 2, $"Final state of {nt}'s diagram: {nt} has been recognised", nt);
            final.IsAccept = true;
            final.Lines.Add(nt + " •");
            for (int i = 0; i < prods.Count; i++)
            {
                var p = prods[i];
                double r = row + i;
                var s0 = Add(fa, ref id, $"q{id}", r, 1, $"Start of {p}", nt);
                s0.Lines.Add(Dotted(p, 0));
                fa.Edges.Add(new FaEdge { From = start.Id, To = s0.Id, Label = "ε", Epsilon = true, Note = null });
                var prev = s0;
                for (int j = 0; j < p.Rhs.Count; j++)
                {
                    var sym = p.Rhs[j];
                    var nx = Add(fa, ref id, $"q{id}", r, j + 2, $"{Dotted(p, j + 1)}", nt);
                    nx.Lines.Add(Dotted(p, j + 1));
                    fa.Edges.Add(new FaEdge { From = prev.Id, To = nx.Id, Label = sym, Terminal = g.IsTerminal(sym) });
                    prev = nx;
                }
                s0.Tip = Dotted(p, 0);
                fa.Edges.Add(new FaEdge { From = prev.Id, To = final.Id, Label = "ε", Epsilon = true });
            }
            fa.Bands.Add(new FaBand(nt, row, prods.Count, string.Join("  |  ", prods.Select(p => p.RhsText))));
            row += prods.Count;
        }
        fa.TotalStates = fa.States.Count;
        return fa;
    }

    /// <summary>
    /// The DFA obtained from <see cref="LL1Nfa"/> by subset construction (one DFA per diagram). The moves out of
    /// each initial state are annotated with the look-ahead tokens that select them (the LL(1) predict sets);
    /// look-aheads claimed by two moves are LL(1) conflicts.
    /// </summary>
    public static Automaton LL1Dfa(LL1Result ll)
    {
        var g = ll.Grammar;
        var nfa = LL1Nfa(ll);
        var dfa = new Automaton { Title = "LL(1) DFA (subset construction)", Boxes = true };
        var nfaById = nfa.States.ToDictionary(s => s.Id);
        var outEdges = nfa.Edges.GroupBy(e => e.From).ToDictionary(x => x.Key, x => x.ToList());
        var finals = nfa.States.Where(s => s.IsAccept).Select(s => s.Id).ToHashSet();
        var order = g.Terminals.Concat(g.NonTerminals).ToList();
        double row = 0;
        int id = 0;
        int band = 0;
        foreach (var start in nfa.States.Where(s => s.IsStart))
        {
            string nt = start.Group;
            var prods = g.For(nt).ToList();
            var sets = new List<SortedSet<int>>();
            var index = new Dictionary<string, int>();
            var depth = new List<int>();
            var parentRow = new List<double>();
            var local = new List<FaState>();

            SortedSet<int> Closure(IEnumerable<int> seed)
            {
                var set = new SortedSet<int>(seed);
                var work = new Stack<int>(set);
                while (work.Count > 0)
                    foreach (var e in outEdges.GetValueOrDefault(work.Pop()) ?? new())
                        if (e.Epsilon && set.Add(e.To)) work.Push(e.To);
                return set;
            }
            string Key(SortedSet<int> s) => string.Join(",", s);

            FaState Make(SortedSet<int> set, int d)
            {
                var st = new FaState
                {
                    Id = id++, Name = $"D{id - 1}", Group = nt,
                    Lines = new[] { "{" + string.Join(",", set.Select(x => "q" + x)) + "}" }.Concat(set.Select(x => nfaById[x].Lines[0])).ToList(),
                    IsAccept = set.Overlaps(finals),
                    Col = d
                };
                st.Tip = $"DFA state D{st.Id} = ε-closure of NFA states {{{string.Join(", ", set.Select(x => "q" + x))}}}" +
                         (st.IsAccept ? $"\nAccepting: contains {nt}'s final state" : "");
                index[Key(set)] = local.Count;
                sets.Add(set);
                depth.Add(d);
                local.Add(st);
                dfa.States.Add(st);
                return st;
            }

            var first = Make(Closure(new[] { start.Id }), 0);
            first.IsStart = true;
            var pending = new List<(int From, string Sym, SortedSet<int> To)>();
            for (int k = 0; k < sets.Count && dfa.States.Count < MaxDfaStates; k++)
            {
                foreach (var sym in order)
                {
                    var moved = new List<int>();
                    foreach (var q in sets[k])
                        foreach (var e in outEdges.GetValueOrDefault(q) ?? new())
                            if (!e.Epsilon && e.Label == sym) moved.Add(e.To);
                    if (moved.Count == 0) continue;
                    var to = Closure(moved);
                    if (!index.TryGetValue(Key(to), out int t)) { Make(to, depth[k] + 1); t = local.Count - 1; }
                    var edge = new FaEdge { From = local[k].Id, To = local[t].Id, Label = sym, Terminal = g.IsTerminal(sym) };
                    if (k == 0)
                    {
                        // look-aheads that make the parser take this move: FIRST of the alternatives that start with sym
                        var la = new SortedSet<string>(StringComparer.Ordinal);
                        foreach (var p in prods.Where(p => p.Rhs.Count > 0 && p.Rhs[0] == sym))
                        {
                            var f = ll.Sets.FirstOfSequence(p.Rhs);
                            foreach (var a in f) if (a != Grammar.Epsilon) la.Add(a);
                            if (f.Contains(Grammar.Epsilon)) foreach (var b in ll.Sets.Follow[nt]) la.Add(b);
                        }
                        edge.Note = "on " + string.Join(" ", la);
                        edge.Conflict = la.Any(a => ll.Table.TryGetValue((nt, a), out var ps) && ps.Count > 1);
                        if (edge.Conflict) local[k].Conflict = true;
                    }
                    dfa.Edges.Add(edge);
                }
            }
            if (prods.Any(p => p.IsEpsilon) || first.IsAccept)
            {
                var follow = ll.Sets.Follow[nt].OrderBy(x => x, StringComparer.Ordinal).ToList();
                first.Lines.Add("+ ε on " + string.Join(" ", follow));
                first.Tip += $"\n{nt} ⇒ ε: the parser leaves {nt} without reading anything when the look-ahead is in FOLLOW({nt}) = {{{string.Join(", ", follow)}}}";
            }

            // rows: per column in creation order, so each band is as tall as its widest column
            var perCol = new Dictionary<int, int>();
            foreach (var st in local)
            {
                int c = st.Col;
                int n = perCol.GetValueOrDefault(c);
                st.Row = row + n;
                perCol[c] = n + 1;
            }
            int height = perCol.Values.DefaultIfEmpty(1).Max();
            dfa.Bands.Add(new FaBand(nt, row, height, string.Join("  |  ", prods.Select(p => p.RhsText))));
            row += height;
            band++;
        }
        dfa.TotalStates = dfa.States.Count;
        return dfa;
    }

    // ------------------------------------------------------------------ LR(1)

    /// <summary>
    /// The NFA of LR(1) items: one state per item [A → α • β, a]; reading X moves the dot over X, and
    /// [A → α • B β, a] has an ε-move to every [B → • γ, b] with b in FIRST(β a). Its subset construction
    /// is the canonical LR(1) collection (the DFA).
    /// </summary>
    public static Automaton LR1Nfa(LR1Result lr)
    {
        var g = lr.Augmented;
        var ff = new FirstFollow(g);
        var byLhs = g.NonTerminals.ToDictionary(nt => nt, nt => g.Productions.Where(p => p.Lhs == nt).Select(p => p.Index).ToList());
        var fa = new Automaton { Title = "NFA of LR(1) items", Boxes = true, AcceptArrow = true };

        var ids = new Dictionary<LR1Item, int>();
        var items = new List<LR1Item>();
        var work = new Queue<LR1Item>();
        int total = 0;
        int Get(LR1Item it)
        {
            if (ids.TryGetValue(it, out int i)) return i;
            total++;
            if (items.Count >= MaxNfaStates) return -1;
            ids[it] = i = items.Count;
            items.Add(it);
            work.Enqueue(it);
            return i;
        }
        var edges = new List<(int From, int To, string Label, bool Eps)>();
        Get(new LR1Item(0, 0, Grammar.EndMarker));
        while (work.Count > 0)
        {
            var it = work.Dequeue();
            int from = ids[it];
            var p = g.Productions[it.Prod];
            if (it.Dot >= p.Rhs.Count) continue;
            string x = p.Rhs[it.Dot];
            int to = Get(it with { Dot = it.Dot + 1 });
            if (to >= 0) edges.Add((from, to, x, false));
            if (!g.IsNonTerminal(x)) continue;
            var la = ff.FirstOfSequence(p.Rhs.Skip(it.Dot + 1).Append(it.Lookahead));
            foreach (int pi in byLhs[x])
                foreach (var b in la.Where(b => b != Grammar.Epsilon).OrderBy(b => b, StringComparer.Ordinal))
                {
                    int t = Get(new LR1Item(pi, 0, b));
                    if (t >= 0) edges.Add((from, t, "ε", true));
                }
        }

        // layout: one row per (production, look-ahead), the dot position is the column; rows grouped by non-terminal
        var ntOrder = g.NonTerminals.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i);
        var rows = items.Select(i => (i.Prod, i.Lookahead)).Distinct()
            .OrderBy(r => ntOrder[g.Productions[r.Prod].Lhs]).ThenBy(r => r.Prod).ThenBy(r => r.Lookahead, StringComparer.Ordinal).ToList();
        var rowOf = rows.Select((r, i) => (r, i)).ToDictionary(x => x.r, x => x.i);
        foreach (var it in items)
        {
            var p = g.Productions[it.Prod];
            var core = lr.ItemCore(it.Prod, it.Dot);
            var st = new FaState
            {
                Id = ids[it], Name = $"{core} , {it.Lookahead}",
                Lines = { $"{core} , {it.Lookahead}" },
                Col = it.Dot,
                Row = rowOf[(it.Prod, it.Lookahead)],
                IsStart = it.Prod == 0 && it.Dot == 0,
                IsAccept = it.Prod == 0 && it.Dot == p.Rhs.Count,
                Tip = $"[{core}, {it.Lookahead}]" + (it.Dot == p.Rhs.Count
                    ? (it.Prod == 0 ? "\nComplete start item: accept on $" : $"\nComplete item: reduce by r{it.Prod} when the look-ahead is '{it.Lookahead}'")
                    : g.IsNonTerminal(p.Rhs[it.Dot]) ? $"\nε-moves to every [{p.Rhs[it.Dot]} → • γ, b] with b in FIRST({string.Join(" ", p.Rhs.Skip(it.Dot + 1).Append(it.Lookahead))})"
                    : $"\nShift '{p.Rhs[it.Dot]}' moves the dot")
            };
            fa.States.Add(st);
        }
        fa.States.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (var (f, t, l, e) in edges)
            fa.Edges.Add(new FaEdge { From = f, To = t, Label = l, Epsilon = e, Terminal = !e && g.IsTerminal(l) });
        int start = 0;
        while (start < rows.Count)
        {
            string lhs = g.Productions[rows[start].Prod].Lhs;
            int end = start;
            while (end < rows.Count && g.Productions[rows[end].Prod].Lhs == lhs) end++;
            fa.Bands.Add(new FaBand(lhs, start, end - start, string.Join("  |  ", g.For(lhs).Select(p => p.RhsText))));
            start = end;
        }
        fa.TotalStates = total;
        return fa;
    }

    /// <summary>The canonical collection of LR(1) item sets drawn as a DFA: states I0, I1, … and their goto moves.</summary>
    public static Automaton LR1Dfa(LR1Result lr)
    {
        var g = lr.Augmented;
        var fa = new Automaton { Title = "DFA of LR(1) item sets (canonical collection)", Boxes = true, AcceptArrow = true, TotalStates = lr.States.Count };
        var shown = lr.States.Take(MaxDfaStates).ToList();
        var depth = new Dictionary<int, int> { [0] = 0 };
        var q = new Queue<int>();
        q.Enqueue(0);
        while (q.Count > 0)
        {
            int s = q.Dequeue();
            foreach (var t in lr.States[s].Transitions.Values)
                if (t < shown.Count && !depth.ContainsKey(t)) { depth[t] = depth[s] + 1; q.Enqueue(t); }
        }
        // order each column by the row of the state it was first reached from, so the drawing reads like a tree
        var row = new Dictionary<int, double>();
        foreach (var col in shown.Where(s => depth.ContainsKey(s.Id)).GroupBy(s => depth[s.Id]).OrderBy(c => c.Key))
        {
            int n = 0;
            foreach (var s in col.OrderBy(s => s.From is { } f && row.TryGetValue(f, out var r) ? r : -1).ThenBy(s => s.Id))
                row[s.Id] = n++;
        }
        foreach (var s in shown)
        {
            // every item of the state, kernel first, look-aheads of one core merged: E → E • + T , { $ + - }
            var lines = s.Items.GroupBy(i => (i.Prod, i.Dot))
                .Select(x => $"{lr.ItemCore(x.Key.Prod, x.Key.Dot)} , {LR1Result.LookaheadSet(x.Select(i => i.Lookahead))}").ToList();
            var reductions = lr.Action.Where(kv => kv.Key.State == s.Id && kv.Value.Any(a => a.Kind == LRActionKind.Reduce))
                .GroupBy(kv => kv.Value.First(a => a.Kind == LRActionKind.Reduce).Target)
                .Select(r => $"reduce by r{r.Key} on {string.Join(" ", r.Select(kv => kv.Key.T))}").ToList();
            bool accept = s.Items.Any(i => i.Prod == 0 && i.Dot == 1);
            fa.States.Add(new FaState
            {
                Id = s.Id, Name = $"I{s.Id}", Lines = lines,
                IsStart = s.Id == 0, IsAccept = accept,
                Conflict = lr.ConflictCells.Any(c => c.Item1 == s.Id),
                Col = depth.GetValueOrDefault(s.Id, 0),
                Row = row.GetValueOrDefault(s.Id, 0),
                Tip = $"State I{s.Id}" + (s.From is { } f ? $" = goto(I{f}, {s.Via})" : " = closure of the start item") + "\n" + string.Join("\n", lr.StateLines(s))
                      + (reductions.Count > 0 ? "\n\n" + string.Join("\n", reductions) : "") + (accept ? "\naccept on $" : "")
            });
        }
        foreach (var s in shown)
            foreach (var (sym, t) in s.Transitions)
                if (t < shown.Count)
                    fa.Edges.Add(new FaEdge { From = s.Id, To = t, Label = sym, Terminal = g.IsTerminal(sym) });
        return fa;
    }

    // ------------------------------------------------------------------ helpers

    private static FaState Add(Automaton fa, ref int id, string name, double row, int col, string tip, string group)
    {
        var s = new FaState { Id = id++, Name = name, Row = row, Col = col, Tip = tip, Group = group };
        fa.States.Add(s);
        return s;
    }

    private static string Dotted(Production p, int dot)
    {
        var parts = new List<string>(p.Rhs);
        parts.Insert(dot, "•");
        return $"{p.Lhs} → {string.Join(" ", parts)}";
    }
}
