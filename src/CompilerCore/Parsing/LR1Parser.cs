using System.Text;
using CompilerCore.Grammars;
using CompilerCore.Lexing;

namespace CompilerCore.Parsing;

public readonly record struct LR1Item(int Prod, int Dot, string Lookahead);

public enum LRActionKind { Shift, Reduce, Accept }

public sealed record LRAction(LRActionKind Kind, int Target)
{
    public override string ToString() => Kind switch
    {
        LRActionKind.Shift => $"s{Target}",
        LRActionKind.Reduce => $"r{Target}",
        _ => "acc"
    };
}

public sealed class LR1State
{
    public int Id { get; init; }
    public List<LR1Item> Items { get; init; } = new();
    public Dictionary<string, int> Transitions { get; } = new();
    /// <summary>Symbol that leads into this state (for display).</summary>
    public string? Via { get; init; }
    public int? From { get; init; }
}

public sealed class LR1Result
{
    public Grammar Original { get; init; } = null!;
    /// <summary>Augmented grammar: production 0 is S' → S.</summary>
    public Grammar Augmented { get; init; } = null!;
    public List<LR1State> States { get; } = new();
    public Dictionary<(int State, string T), List<LRAction>> Action { get; } = new();
    public Dictionary<(int State, string Nt), int> Goto { get; } = new();
    public List<string> ActionColumns { get; init; } = new();
    public List<string> GotoColumns { get; init; } = new();
    public List<string> Conflicts { get; } = new();
    public HashSet<(int, string)> ConflictCells { get; } = new();
    public List<ParseStep> Steps { get; } = new();
    public List<CompilerError> Errors { get; } = new();
    public ParseTreeNode? Tree { get; set; }
    public bool Accepted { get; set; }
    public bool IsLR1 => Conflicts.Count == 0;
    public bool Success => Accepted && Errors.Count == 0;

    public string ItemText(LR1Item it) => ItemCore(it.Prod, it.Dot) + ", " + it.Lookahead;

    public string ItemCore(int prod, int dot)
    {
        var p = Augmented.Productions[prod];
        var parts = new List<string>(p.Rhs);
        parts.Insert(dot, "•");
        return $"{p.Lhs} → {string.Join(" ", parts)}";
    }

    /// <summary>Items of a state with lookaheads of the same core merged: [A → α•β, a / b].</summary>
    public IEnumerable<string> StateLines(LR1State s) =>
        s.Items.GroupBy(i => (i.Prod, i.Dot))
               .Select(g => $"[{ItemCore(g.Key.Prod, g.Key.Dot)} , {LookaheadSet(g.Select(x => x.Lookahead))}]");

    /// <summary>Look-ahead set as { $ + - }: a separator such as "/" would be confused with the terminal "/".</summary>
    public static string LookaheadSet(IEnumerable<string> la) => "{ " + string.Join(" ", la.Distinct()) + " }";
}

/// <summary>Canonical LR(1) parser: builds the collection of LR(1) item sets and the ACTION/GOTO table.</summary>
public static class LR1Parser
{
    private const string Phase = "LR(1) Parser";
    private const int MaxStates = 3000;

    public static LR1Result Build(Grammar g)
    {
        string startPrime = Grammar.FreshName(g.Start, g.NonTerminals.Concat(g.Terminals).ToList());
        var prods = new List<Production> { new(startPrime, new[] { g.Start }) };
        prods.AddRange(g.Productions.Select(p => new Production(p.Lhs, p.Rhs)));
        var aug = new Grammar(startPrime, prods);
        var ff = new FirstFollow(aug);

        var res = new LR1Result
        {
            Original = g,
            Augmented = aug,
            ActionColumns = g.Terminals.Concat(new[] { Grammar.EndMarker }).ToList(),
            GotoColumns = g.NonTerminals.ToList()
        };

        var byLhs = aug.NonTerminals.ToDictionary(nt => nt, nt => aug.Productions.Where(p => p.Lhs == nt).Select(p => p.Index).ToList());

        List<LR1Item> Closure(IEnumerable<LR1Item> kernel)
        {
            var set = new HashSet<LR1Item>(kernel);
            var work = new Queue<LR1Item>(set);
            while (work.Count > 0)
            {
                var it = work.Dequeue();
                var p = aug.Productions[it.Prod];
                if (it.Dot >= p.Rhs.Count) continue;
                string b = p.Rhs[it.Dot];
                if (!aug.IsNonTerminal(b)) continue;
                var beta = p.Rhs.Skip(it.Dot + 1).Append(it.Lookahead);
                var la = ff.FirstOfSequence(beta);
                foreach (int pi in byLhs[b])
                    foreach (var x in la)
                    {
                        if (x == Grammar.Epsilon) continue;
                        var ni = new LR1Item(pi, 0, x);
                        if (set.Add(ni)) work.Enqueue(ni);
                    }
            }
            return set.OrderBy(i => i.Dot == 0 ? 1 : 0).ThenBy(i => i.Prod).ThenBy(i => i.Dot).ThenBy(i => i.Lookahead, StringComparer.Ordinal).ToList();
        }

        static string Key(IEnumerable<LR1Item> items) =>
            string.Join(";", items.Select(i => $"{i.Prod}.{i.Dot}.{i.Lookahead}").OrderBy(s => s, StringComparer.Ordinal));

        var index = new Dictionary<string, int>();
        var start = Closure(new[] { new LR1Item(0, 0, Grammar.EndMarker) });
        res.States.Add(new LR1State { Id = 0, Items = start });
        index[Key(start)] = 0;

        for (int si = 0; si < res.States.Count; si++)
        {
            var st = res.States[si];
            // symbols in the order they follow the dot in the state's items (kernel first, then closure), so the
            // numbering matches the textbook construction: goto(I0, E) = I1, goto(I0, T) = I2, …
            var symbolsOrder = st.Items.Select(i => aug.Productions[i.Prod]).Zip(st.Items, (p, i) => i.Dot < p.Rhs.Count ? p.Rhs[i.Dot] : null)
                .Where(x => x != null).Select(x => x!).Distinct().ToList();
            foreach (var x in symbolsOrder)
            {
                var kernel = st.Items.Where(i =>
                {
                    var p = aug.Productions[i.Prod];
                    return i.Dot < p.Rhs.Count && p.Rhs[i.Dot] == x;
                }).Select(i => i with { Dot = i.Dot + 1 }).ToList();
                if (kernel.Count == 0) continue;
                string kk = Key(kernel);
                // the closure is determined by the kernel, so the kernel key identifies the state
                if (!index.TryGetValue("K:" + kk, out int target))
                {
                    var items = Closure(kernel);
                    string fk = Key(items);
                    if (!index.TryGetValue(fk, out target))
                    {
                        if (res.States.Count >= MaxStates)
                            throw new InvalidOperationException($"LR(1) automaton exceeds {MaxStates} states");
                        target = res.States.Count;
                        res.States.Add(new LR1State { Id = target, Items = items, Via = x, From = si });
                        index[fk] = target;
                    }
                    index["K:" + kk] = target;
                }
                st.Transitions[x] = target;
            }
        }

        // ACTION / GOTO
        void AddAction(int s, string t, LRAction a)
        {
            if (!res.Action.TryGetValue((s, t), out var list)) res.Action[(s, t)] = list = new List<LRAction>();
            if (!list.Contains(a)) list.Add(a);
        }

        foreach (var st in res.States)
        {
            foreach (var (sym, target) in st.Transitions)
            {
                if (aug.IsTerminal(sym)) AddAction(st.Id, sym, new LRAction(LRActionKind.Shift, target));
                else res.Goto[(st.Id, sym)] = target;
            }
            foreach (var it in st.Items)
            {
                var p = aug.Productions[it.Prod];
                if (it.Dot < p.Rhs.Count) continue;
                if (it.Prod == 0) AddAction(st.Id, Grammar.EndMarker, new LRAction(LRActionKind.Accept, 0));
                else AddAction(st.Id, it.Lookahead, new LRAction(LRActionKind.Reduce, it.Prod));
            }
        }

        foreach (var kv in res.Action.Where(kv => kv.Value.Count > 1).OrderBy(kv => kv.Key.State))
        {
            bool hasShift = kv.Value.Any(a => a.Kind == LRActionKind.Shift);
            string kind = hasShift ? "shift/reduce" : "reduce/reduce";
            res.Conflicts.Add($"State I{kv.Key.State} on '{kv.Key.T}': {kind} conflict ({string.Join(", ", kv.Value.Select(a => Describe(res, a)))})");
            res.ConflictCells.Add((kv.Key.State, kv.Key.T));
            // default resolution: prefer shift, else the earliest production
            var keep = kv.Value.OrderBy(a => a.Kind == LRActionKind.Shift ? 0 : 1).ThenBy(a => a.Target).ToList();
            kv.Value.Clear();
            kv.Value.AddRange(keep);
        }
        return res;
    }

    public static string Describe(LR1Result r, LRAction a) => a.Kind switch
    {
        LRActionKind.Shift => $"shift {a.Target}",
        LRActionKind.Reduce => $"reduce by {r.Augmented.Productions[a.Target]}",
        _ => "accept"
    };

    public static LR1Result Parse(Grammar g, IReadOnlyList<Token> tokens)
    {
        var res = Build(g);
        var aug = res.Augmented;
        var input = tokens.Where(t => t.Type != TokenType.Error).ToList();
        if (input.Count == 0 || input[^1].Type != TokenType.EndOfInput)
            input.Add(new Token(TokenType.EndOfInput, "$", 0, 0, -1));
        var terms = new HashSet<string>(g.Terminals);
        int maxSteps = 10000 + 40 * input.Count;
        // a cyclic grammar (A → A) can reduce forever without shifting; stop it instead of spinning
        int loopBudget = 20 * aug.Productions.Count + 100;
        int reducesSinceShift = 0, stackAtShift = 1;
        const int maxShown = 60;
        string Tail(IEnumerable<string> items, int count) => count <= maxShown
            ? string.Join(" ", items)
            : "… " + string.Join(" ", items.Skip(count - (maxShown - 1)));

        var states = new List<int> { 0 };
        var symbols = new List<string>();
        var nodes = new List<ParseTreeNode>();
        int ip = 0, step = 0;

        string InputText()
        {
            var rest = input.Skip(ip).Take(26).Select(t => t.ToTerminal(terms)).ToList();
            return rest.Count > 25 ? string.Join(" ", rest.Take(25)) + " …" : string.Join(" ", rest);
        }
        void AddStep(string action, bool error = false, bool accept = false) =>
            res.Steps.Add(new ParseStep
            {
                Number = ++step,
                Stack = Tail(states.Select(x => x.ToString()), states.Count),
                Symbols = "$ " + Tail(symbols, symbols.Count),
                Input = InputText(),
                Action = action,
                IsError = error,
                IsAccept = accept
            });

        bool looping = false;
        while (step < maxSteps)
        {
            int s = states[^1];
            var tok = input[ip];
            string a = tok.ToTerminal(terms);

            if (!res.Action.TryGetValue((s, a), out var acts) || acts.Count == 0)
            {
                var expected = res.ActionColumns.Where(c => res.Action.ContainsKey((s, c)))
                                                .Select(c => c == "$" ? "end of input" : $"'{c}'").ToList();
                AddStep($"Error: ACTION[{s}, {a}] is empty", error: true);
                res.Errors.Add(CompilerError.At(Phase,
                    $"Syntax error at {LL1Parser.Show(tok)}; expected {(expected.Count == 0 ? "nothing" : string.Join(", ", expected))}", tok));
                break;
            }

            var act = acts[0];
            switch (act.Kind)
            {
                case LRActionKind.Shift:
                    AddStep($"Shift '{tok.Lexeme}', goto {act.Target}");
                    states.Add(act.Target);
                    symbols.Add(a);
                    nodes.Add(new ParseTreeNode(a, true, tok));
                    ip++;
                    reducesSinceShift = 0;
                    stackAtShift = states.Count;
                    break;

                case LRActionKind.Reduce:
                {
                    var p = aug.Productions[act.Target];
                    if (++reducesSinceShift > stackAtShift + loopBudget)
                    {
                        looping = true;
                        AddStep($"Stopped: reducing to {p.Lhs} forever without shifting (cyclic grammar)", error: true);
                        res.Errors.Add(CompilerError.At(Phase,
                            $"Parsing stopped: the parser keeps reducing {p.Lhs} without consuming input — the grammar is cyclic (e.g. {p.Lhs} → {p.Lhs})", tok));
                        goto done;
                    }
                    AddStep($"Reduce by r{act.Target}: {p.Lhs} → {p.RhsText}");
                    int n = p.Rhs.Count;
                    var node = new ParseTreeNode(p.Lhs, false) { Production = g.Productions[act.Target - 1] };
                    if (n == 0) node.Add(new ParseTreeNode(Grammar.Epsilon, true));
                    else
                    {
                        foreach (var c in nodes.GetRange(nodes.Count - n, n)) node.Add(c);
                        nodes.RemoveRange(nodes.Count - n, n);
                        states.RemoveRange(states.Count - n, n);
                        symbols.RemoveRange(symbols.Count - n, n);
                    }
                    int t = states[^1];
                    if (!res.Goto.TryGetValue((t, p.Lhs), out int gs))
                    {
                        res.Errors.Add(new CompilerError(Phase, $"Internal error: GOTO[{t}, {p.Lhs}] undefined"));
                        res.Tree = node;
                        return res;
                    }
                    states.Add(gs);
                    symbols.Add(p.Lhs);
                    nodes.Add(node);
                    break;
                }

                case LRActionKind.Accept:
                    AddStep("ACCEPT", accept: true);
                    res.Accepted = true;
                    res.Tree = nodes.Count > 0 ? nodes[^1] : null;
                    return res;
            }
        }
    done:
        if (!looping && step >= maxSteps) res.Errors.Add(new CompilerError(Phase, "Parsing aborted: step limit reached"));
        // build a partial tree from whatever is on the stack (for display)
        if (nodes.Count > 0)
        {
            var partial = new ParseTreeNode("(partial)", false);
            foreach (var n in nodes) partial.Add(n);
            res.Tree = partial;
        }
        return res;
    }
}
