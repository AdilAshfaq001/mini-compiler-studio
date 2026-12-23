using CompilerCore.Grammars;
using CompilerCore.Pipeline;

// Runs every built-in sample through the whole pipeline and checks it passes / fails where expected.
// Usage: dotnet run --project tests/SmokeTest [-- -v]
bool verbose = args.Contains("-v");
int failed = 0;

foreach (var s in Presets.Samples)
{
    var preset = Presets.All.First(p => p.Name == s.Grammar);
    var r = CompilerPipeline.Run(s.Source, preset.Text);
    var firstFail = r.Phases.FirstOrDefault(p => p.Status == PhaseStatus.Failed);

    bool ok;
    string detail;
    if (s.Valid)
    {
        ok = r.Success;
        detail = ok ? "all phases passed" : $"failed at {firstFail?.Name}: {firstFail?.Summary}";
    }
    else
    {
        string expected = s.ExpectedFailPhase switch
        {
            "Lexer" => CompilerPipeline.PLexer,
            "Semantic" => CompilerPipeline.PSemantic,
            _ => CompilerPipeline.PLR1
        };
        bool parserOk = s.ExpectedFailPhase == "Parser"
            ? r.Phase(CompilerPipeline.PLL1).Status == PhaseStatus.Failed && r.Phase(CompilerPipeline.PLR1).Status == PhaseStatus.Failed
            : r.Phase(expected).Status == PhaseStatus.Failed;
        ok = parserOk;
        detail = $"failed at {firstFail?.Name ?? "nothing"}: " + string.Join(" | ", r.AllMessages.Where(m => !m.IsWarning).Take(2).Select(m => m.Message));
    }

    Console.ForegroundColor = ok ? ConsoleColor.Green : ConsoleColor.Red;
    Console.Write(ok ? "PASS " : "FAIL ");
    Console.ResetColor();
    Console.WriteLine($"[{s.Grammar.Split(' ')[0]} {s.Grammar.Split(' ').ElementAtOrDefault(1)}] {s.Name}: {detail}");
    if (!ok) failed++;

    if (verbose || !ok)
    {
        foreach (var p in r.Phases) Console.WriteLine($"     {p.Name,-20} {p.Status,-8} {p.Summary}");
        if (r.LL1 != null && r.LL1.Conflicts.Count > 0) Console.WriteLine("     LL1 conflicts: " + string.Join("; ", r.LL1.Conflicts));
        if (r.LR1 != null && r.LR1.Conflicts.Count > 0) Console.WriteLine("     LR1 conflicts: " + string.Join("; ", r.LR1.Conflicts.Take(3)));
        if (verbose && r.Tac != null)
        {
            Console.WriteLine("     TAC:       " + string.Join("  ;  ", r.Tac));
            Console.WriteLine("     Optimized: " + string.Join("  ;  ", r.Optimized!.After));
            Console.WriteLine(r.Asm!.Text.Replace("\n", "\n        "));
        }
    }
}

// grammar-level checks
var ambiguous = CompilerPipeline.Run("a + b", "E -> E + E | id");
Console.WriteLine($"Ambiguous grammar: LL1 conflicts={ambiguous.LL1?.Conflicts.Count}, LR1 conflicts={ambiguous.LR1?.Conflicts.Count}");
if (ambiguous.LR1 == null || ambiguous.LR1.Conflicts.Count == 0) { failed++; Console.WriteLine("FAIL ambiguous grammar should have conflicts"); }

foreach (var p in Presets.All)
{
    var r = CompilerPipeline.Run(p.DefaultSource, p.Text);
    Console.WriteLine($"{p.Name}: LL(1) conflicts={r.LL1?.Conflicts.Count}, LR(1) states={r.LR1?.States.Count}, conflicts={r.LR1?.Conflicts.Count}");
    if (verbose && r.LL1 != null) Console.WriteLine("   transformed:\n   " + r.LL1.Grammar.ToText().Replace("\n", "\n   "));
    if ((r.LL1?.Conflicts.Count ?? 1) > 0 || (r.LR1?.Conflicts.Count ?? 1) > 0) failed++;
}

// regression checks (QA pass): every one of these was a real bug at some point
void Check(bool ok, string what)
{
    Console.ForegroundColor = ok ? ConsoleColor.Green : ConsoleColor.Red;
    Console.Write(ok ? "PASS " : "FAIL ");
    Console.ResetColor();
    Console.WriteLine("[regression] " + what);
    if (!ok) failed++;
}
string Opt(CompileResult r) => r.Optimized == null ? "(not run)" : string.Join(" ; ", r.Optimized.After);
var prog = Presets.Program.Text;

var rTemp = CompilerPipeline.Run("int t1, x; t1 = 5; x = t1 + 1;", prog);
Check(rTemp.Phase(CompilerPipeline.PSemantic).Status == PhaseStatus.Failed, "a variable named t1 is rejected (it would clash with temporaries)");

var rHuge = CompilerPipeline.Run("int a; a = 99999999999999999999;", prog);
Check(rHuge.Phase(CompilerPipeline.PLexer).Status == PhaseStatus.Failed, "an int literal that overflows is a lexical error");

var rTrunc = CompilerPipeline.Run("int x; x = 5.0 / 2; x = x + 1;", prog);
Check(Opt(rTrunc) == "x = 3", $"float constant stored in an int is truncated before propagation (got {Opt(rTrunc)})");

var rIntDiv = CompilerPipeline.Run("int a; float f; f = (a - a + 7) / 2;", prog);
Check(Opt(rIntDiv) == "f = 3", $"int division stays int division after copy coalescing into a float (got {Opt(rIntDiv)})");

var rFloatVar = CompilerPipeline.Run("int c, x; float b; b = 1; x = b / c;", prog);
Check(Opt(rFloatVar).Contains("1.0 / c"), $"a float variable holding 1 is propagated as 1.0, so b / c stays a float division (got {Opt(rFloatVar)})");

var rGram = CompilerPipeline.Run("a", "E -> E + T\nT id");
Check(!rGram.Success && rGram.Phase(CompilerPipeline.PLL1).Status == PhaseStatus.Failed, "a grammar syntax error fails the build (not 'Compilation successful')");

var rDollar = CompilerPipeline.Run("a", "S -> $ a");
Check(rDollar.GrammarError != null, "'$' cannot be used as a grammar symbol");

var swCyc = System.Diagnostics.Stopwatch.StartNew();
var rCyc = CompilerPipeline.Run("a a", "A -> A | a");
Check(rCyc.LL1 != null && rCyc.LL1.Errors.Any(e => e.Message.StartsWith("Parsing stopped")) && rCyc.LL1.Steps.Count < 1000 && swCyc.ElapsedMilliseconds < 2000,
    "a cyclic grammar stops the LL(1) parser with a clear message instead of running to the step limit");

var rUnreach = CompilerPipeline.Run("foo", "S -> id\nX -> foo");
Check(rUnreach.LL1?.Success == false && rUnreach.LR1?.Success == false, "LL(1) and LR(1) map tokens to terminals the same way (unreachable rules)");

var longSrc = new System.Text.StringBuilder("int a, b, c;\n");
for (int i = 0; i < 1500; i++) longSrc.Append($"a = a + b * {i % 7 + 1} - c;\n");
var rLong = CompilerPipeline.Run(longSrc.ToString(), prog);
Check(rLong.Success, "a 1500-statement program compiles (no step limit, no stack overflow)");

var rDeep = CompilerPipeline.Run(new string('(', 3000) + new string(')', 3000), Presets.Parentheses.Text);
Check(rDeep.Success, "3000 nested parentheses compile (no stack overflow)");

var rEmpty = CompilerPipeline.Run("", Presets.Parentheses.Text);
Check(rEmpty.Semantic != null && rEmpty.Semantic.Symbols.Entries.All(e => e.Declared), "compiler-generated variables (paren1_pairs, result) count as declared");

Check(CompilerCore.Parsing.LR1Parser.Build(Grammar.Parse("S -> C C\nC -> c C | d")).States.Count == 10, "canonical LR(1) of S → C C has 10 states");
Check(CompilerCore.Parsing.LR1Parser.Build(Grammar.Parse("E -> E + T | T\nT -> T * F | F\nF -> ( E ) | id")).States.Count == 22, "canonical LR(1) of the expression grammar has 22 states");

// NFA / DFA views: subset construction of the LR(1) item NFA must give back the canonical collection,
// and every LL(1) transition diagram must determinise to a DFA whose initial moves match the table
foreach (var gp in Presets.All)
{
    var gram = Grammar.Parse(gp.Text);
    var lr = CompilerCore.Parsing.LR1Parser.Build(gram);
    var nfa = CompilerCore.Parsing.Automata.LR1Nfa(lr);
    var adj = nfa.Edges.GroupBy(e => e.From).ToDictionary(x => x.Key, x => x.ToList());
    SortedSet<int> Clo(IEnumerable<int> seed)
    {
        var set = new SortedSet<int>(seed); var st = new Stack<int>(set);
        while (st.Count > 0) foreach (var e in adj.GetValueOrDefault(st.Pop()) ?? new()) if (e.Epsilon && set.Add(e.To)) st.Push(e.To);
        return set;
    }
    var seen = new HashSet<string>(); var work = new Queue<SortedSet<int>>();
    var s0 = Clo(new[] { 0 }); seen.Add(string.Join(",", s0)); work.Enqueue(s0);
    while (work.Count > 0)
    {
        var cur = work.Dequeue();
        foreach (var g in cur.SelectMany(q => adj.GetValueOrDefault(q) ?? new()).Where(e => !e.Epsilon).GroupBy(e => e.Label))
        {
            var nx = Clo(g.Select(e => e.To));
            if (seen.Add(string.Join(",", nx))) work.Enqueue(nx);
        }
    }
    Check(nfa.Truncated || seen.Count == lr.States.Count, $"{gp.Name}: subset construction of the LR(1) item NFA gives the {lr.States.Count} canonical states (got {seen.Count})");
    var dfa = CompilerCore.Parsing.Automata.LR1Dfa(lr);
    Check(dfa.States.Count == lr.States.Count && dfa.Edges.Count == lr.States.Sum(x => x.Transitions.Count), $"{gp.Name}: LR(1) DFA drawing has every state and goto");
    var ll = CompilerCore.Parsing.LL1Parser.Build(gram);
    var ldfa = CompilerCore.Parsing.Automata.LL1Dfa(ll);
    Check(ldfa.States.Count(x => x.IsStart) == ll.Grammar.NonTerminals.Count && ldfa.Edges.All(e => ldfa.Edges.Count(o => o.From == e.From && o.Label == e.Label) == 1),
        $"{gp.Name}: LL(1) DFA has one diagram per non-terminal and is deterministic");
}

// ---- strict NFA / DFA verification -------------------------------------------------------------
{
    // (1) an LR(1) construction written from scratch here (own FIRST sets, closure and goto), compared with the
    //     parser's canonical collection item-for-item and edge-for-edge
    bool SameCollection(string text, out string why)
    {
        why = "";
        var g = Grammar.Parse(text);
        var lr = CompilerCore.Parsing.LR1Parser.Build(g);
        var prods = lr.Augmented.Productions.Select(p => (p.Lhs, Rhs: p.Rhs.ToArray())).ToList();
        var nts = prods.Select(p => p.Lhs).ToHashSet();
        var first = nts.ToDictionary(n => n, _ => new HashSet<string>());
        var nullable = new HashSet<string>();
        for (bool ch = true; ch;)
        {
            ch = false;
            foreach (var (l, r) in prods)
            {
                bool all = true;
                foreach (var x in r)
                {
                    if (!nts.Contains(x)) { ch |= first[l].Add(x); all = false; break; }
                    foreach (var y in first[x]) ch |= first[l].Add(y);
                    if (!nullable.Contains(x)) { all = false; break; }
                }
                if (all) ch |= nullable.Add(l);
            }
        }
        HashSet<string> FirstSeq(IEnumerable<string> seq)
        {
            var res = new HashSet<string>();
            foreach (var x in seq)
            {
                if (!nts.Contains(x)) { res.Add(x); return res; }
                res.UnionWith(first[x]);
                if (!nullable.Contains(x)) return res;
            }
            return res;   // callers always append a look-ahead terminal, so this is never reached with ε
        }
        HashSet<(int, int, string)> Clos(IEnumerable<(int, int, string)> k)
        {
            var set = new HashSet<(int P, int D, string A)>(k);
            for (bool ch = true; ch;)
            {
                ch = false;
                foreach (var (p, d, a) in set.ToList())
                {
                    if (d >= prods[p].Rhs.Length || !nts.Contains(prods[p].Rhs[d])) continue;
                    var la = FirstSeq(prods[p].Rhs.Skip(d + 1).Append(a));
                    for (int q = 0; q < prods.Count; q++)
                        if (prods[q].Lhs == prods[p].Rhs[d])
                            foreach (var b in la) ch |= set.Add((q, 0, b));
                }
            }
            return set;
        }
        string Key(HashSet<(int, int, string)> s) => string.Join(";", s.OrderBy(x => x.Item1).ThenBy(x => x.Item2).ThenBy(x => x.Item3, StringComparer.Ordinal));
        var states = new List<HashSet<(int, int, string)>> { Clos(new[] { (0, 0, "$") }) };
        var idx = new Dictionary<string, int> { [Key(states[0])] = 0 };
        var edges = new HashSet<(int, string, int)>();
        for (int i = 0; i < states.Count; i++)
            foreach (var x in states[i].Where(t => t.Item2 < prods[t.Item1].Rhs.Length).Select(t => prods[t.Item1].Rhs[t.Item2]).Distinct().ToList())
            {
                var nx = Clos(states[i].Where(t => t.Item2 < prods[t.Item1].Rhs.Length && prods[t.Item1].Rhs[t.Item2] == x).Select(t => (t.Item1, t.Item2 + 1, t.Item3)));
                if (!idx.TryGetValue(Key(nx), out int j)) { j = states.Count; states.Add(nx); idx[Key(nx)] = j; }
                edges.Add((i, x, j));
            }
        if (states.Count != lr.States.Count) { why = $"{states.Count} vs {lr.States.Count} states"; return false; }
        // match states by content, then compare every goto edge through that matching
        var map = new Dictionary<int, int>();
        foreach (var st in lr.States)
        {
            var k = Key(st.Items.Select(i => (i.Prod, i.Dot, i.Lookahead)).ToHashSet());
            if (!idx.TryGetValue(k, out int j)) { why = $"I{st.Id} has no equal state"; return false; }
            map[st.Id] = j;
        }
        var mine = lr.States.SelectMany(st => st.Transitions.Select(t => (map[st.Id], t.Key, map[t.Value]))).ToHashSet();
        if (!mine.SetEquals(edges)) { why = "goto edges differ"; return false; }
        return true;
    }
    foreach (var gp in Presets.All.Select(p => p.Text).Append("E -> E + T | T\nT -> T * F | F\nF -> ( E ) | id").Append("S -> C C\nC -> c C | d").Append("S -> L = R | R\nL -> * R | id\nR -> L"))
        Check(SameCollection(gp, out var why), $"independent LR(1) construction gives exactly the same item sets and gotos: {gp.Split('\n')[0]}… {why}");

    // (2) textbook numbering: goto(I0, E) = I1, T = I2, F = I3, ( = I4, id = I5, and I1 is the accepting state
    var dragon = CompilerCore.Parsing.LR1Parser.Build(Grammar.Parse("E -> E + T | T\nT -> T * F | F\nF -> ( E ) | id"));
    var t0 = dragon.States[0].Transitions;
    Check(t0["E"] == 1 && t0["T"] == 2 && t0["F"] == 3 && t0["("] == 4 && t0["id"] == 5 && dragon.States[1].Items.Any(i => i.Prod == 0 && i.Dot == 1),
        "LR(1) states are numbered like the textbook (I1 = goto(I0,E) accepts, I2 = T, I3 = F, I4 = (, I5 = id)");

    foreach (var gp in Presets.All)
    {
        var gram = Grammar.Parse(gp.Text);
        var lr = CompilerCore.Parsing.LR1Parser.Build(gram);

        // (3) the LR(1) item NFA: subset construction gives exactly the canonical item sets
        var nfa = CompilerCore.Parsing.Automata.LR1Nfa(lr);
        var name = nfa.States.ToDictionary(x => x.Id, x => x.Name);
        var adj = nfa.Edges.GroupBy(e => e.From).ToDictionary(x => x.Key, x => x.ToList());
        SortedSet<int> Clo(IEnumerable<int> seed)
        {
            var set = new SortedSet<int>(seed); var st = new Stack<int>(set);
            while (st.Count > 0) foreach (var e in adj.GetValueOrDefault(st.Pop()) ?? new()) if (e.Epsilon && set.Add(e.To)) st.Push(e.To);
            return set;
        }
        string Names(IEnumerable<int> ids) => string.Join("\n", ids.Select(i => name[i]).OrderBy(x => x, StringComparer.Ordinal));
        var canon = lr.States.Select(st => string.Join("\n", st.Items.Select(i => $"{lr.ItemCore(i.Prod, i.Dot)} , {i.Lookahead}").OrderBy(x => x, StringComparer.Ordinal))).ToHashSet();
        var seen = new HashSet<string>(); var work = new Queue<SortedSet<int>>();
        var s0 = Clo(new[] { 0 }); seen.Add(Names(s0)); work.Enqueue(s0);
        while (work.Count > 0)
        {
            var cur = work.Dequeue();
            foreach (var grp in cur.SelectMany(q => adj.GetValueOrDefault(q) ?? new()).Where(e => !e.Epsilon).GroupBy(e => e.Label))
            {
                var nx = Clo(grp.Select(e => e.To));
                if (seen.Add(Names(nx))) work.Enqueue(nx);
            }
        }
        Check(nfa.Truncated || seen.SetEquals(canon), $"{gp.Name}: subset construction of the item NFA gives exactly the {lr.States.Count} canonical item sets");
        Check(nfa.States.Count(x => x.IsStart) == 1 && nfa.States.Single(x => x.IsStart).Name.StartsWith(lr.Augmented.Start + " → • ") &&
              nfa.States.Where(x => x.IsAccept).All(x => x.Name == $"{lr.Augmented.Start} → {lr.Original.Start} • , $"), $"{gp.Name}: item NFA start = [S' → • S , $], accept = [S' → S • , $]");

        // (4) the DFA drawing shows exactly the canonical states, their items and their gotos
        var dfa = CompilerCore.Parsing.Automata.LR1Dfa(lr);
        var drawn = dfa.Edges.Select(e => (e.From, e.Label, e.To)).ToHashSet();
        var real = lr.States.SelectMany(st => st.Transitions.Select(t => (st.Id, t.Key, t.Value))).ToHashSet();
        Check(drawn.SetEquals(real) && dfa.States.All(x => x.Lines.Count == lr.StateLines(lr.States[x.Id]).Count()) &&
              dfa.States.Where(x => x.IsAccept).Select(x => x.Id).SequenceEqual(lr.States.Where(st => st.Items.Any(i => i.Prod == 0 && i.Dot == 1)).Select(st => st.Id)),
            $"{gp.Name}: LR(1) DFA drawing = canonical states, items, gotos and accepting state");

        // (5) LL(1): every diagram spells exactly its productions; the DFA is ε-free, deterministic, and its
        //     look-ahead labels are exactly the rows of the LL(1) table
        var ll = CompilerCore.Parsing.LL1Parser.Build(gram);
        var lnfa = CompilerCore.Parsing.Automata.LL1Nfa(ll);
        var lout = lnfa.Edges.GroupBy(e => e.From).ToDictionary(x => x.Key, x => x.ToList());
        bool spells = ll.Grammar.NonTerminals.All(nt =>
        {
            var start = lnfa.States.Single(x => x.IsStart && x.Group == nt);
            var fin = lnfa.States.Single(x => x.IsAccept && x.Group == nt);
            var paths = new List<string>();
            foreach (var e0 in lout[start.Id])
            {
                var syms = new List<string>(); int q = e0.To;
                while (q != fin.Id) { var e = lout[q].Single(); if (!e.Epsilon) syms.Add(e.Label); q = e.To; }
                paths.Add(syms.Count == 0 ? "ε" : string.Join(" ", syms));
            }
            return paths.OrderBy(x => x).SequenceEqual(ll.Grammar.For(nt).Select(p => p.RhsText).OrderBy(x => x));
        });
        Check(spells, $"{gp.Name}: each LL(1) transition diagram spells exactly the productions of its non-terminal");

        var ldfa = CompilerCore.Parsing.Automata.LL1Dfa(ll);
        bool det = ldfa.Edges.All(e => !e.Epsilon) && ldfa.Edges.GroupBy(e => (e.From, e.Label)).All(x => x.Count() == 1);
        bool predict = ldfa.States.Where(x => x.IsStart).All(st =>
        {
            string nt = st.Group;
            var rowT = ll.TableColumns.Where(t => ll.Table.ContainsKey((nt, t))).ToList();
            foreach (var e in ldfa.Edges.Where(e => e.From == st.Id))
            {
                var expect = rowT.Where(t => ll.Table[(nt, t)].Any(p => p.Rhs.Count > 0 && p.Rhs[0] == e.Label)).OrderBy(x => x, StringComparer.Ordinal);
                if (e.Note != "on " + string.Join(" ", expect)) return false;
            }
            var epsT = rowT.Where(t => ll.Table[(nt, t)].Any(p => p.IsEpsilon)).OrderBy(x => x, StringComparer.Ordinal).ToList();
            var epsLine = st.Lines.FirstOrDefault(l => l.StartsWith("+ ε on "));
            return epsT.Count == 0 ? epsLine == null : epsLine == "+ ε on " + string.Join(" ", epsT);
        });
        Check(det && predict, $"{gp.Name}: LL(1) DFA is deterministic and its look-ahead labels equal the LL(1) table rows");
    }
}

Console.WriteLine(failed == 0 ? "\nALL CHECKS PASSED" : $"\n{failed} CHECK(S) FAILED");
return failed == 0 ? 0 : 1;
