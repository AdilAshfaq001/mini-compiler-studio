using CompilerCore.Grammars;
using CompilerCore.Lexing;

namespace CompilerCore.Parsing;

public sealed class LL1Result
{
    public Grammar Original { get; init; } = null!;
    public Grammar Grammar { get; init; } = null!;
    public List<string> TransformLog { get; init; } = new();
    public FirstFollow Sets { get; init; } = null!;
    /// <summary>M[A, a] → productions (more than one = conflict).</summary>
    public Dictionary<(string Nt, string T), List<Production>> Table { get; init; } = new();
    public List<string> TableColumns { get; init; } = new();
    public List<string> Conflicts { get; } = new();
    public List<ParseStep> Steps { get; } = new();
    public List<CompilerError> Errors { get; } = new();
    public ParseTreeNode? Tree { get; set; }
    public bool Accepted { get; set; }
    public bool IsLL1 => Conflicts.Count == 0;
    public bool Success => Accepted && Errors.Count == 0;
}

/// <summary>Table-driven predictive (LL(1)) parser with panic-mode error recovery.</summary>
public static class LL1Parser
{
    private const string Phase = "LL(1) Parser";
    /// <summary>Base step budget; grows with the input length so long programs are never cut off.</summary>
    private const int BaseSteps = 5000;
    private const int MaxStackShown = 60;

    public static LL1Result Build(Grammar original)
    {
        var log = new List<string>();
        var g = GrammarTransforms.PrepareForLL1(original, log);
        var ff = new FirstFollow(g);
        var cols = g.Terminals.Concat(new[] { Grammar.EndMarker }).ToList();
        var table = new Dictionary<(string, string), List<Production>>();
        var res = new LL1Result { Original = original, Grammar = g, TransformLog = log, Sets = ff, Table = table, TableColumns = cols };

        void Put(string nt, string t, Production p)
        {
            if (!table.TryGetValue((nt, t), out var list)) table[(nt, t)] = list = new List<Production>();
            if (!list.Contains(p)) list.Add(p);
        }

        foreach (var p in g.Productions)
        {
            var first = ff.FirstOfSequence(p.Rhs);
            foreach (var a in first.Where(a => a != Grammar.Epsilon)) Put(p.Lhs, a, p);
            if (first.Contains(Grammar.Epsilon))
                foreach (var b in ff.Follow[p.Lhs]) Put(p.Lhs, b, p);
        }
        foreach (var kv in table.Where(kv => kv.Value.Count > 1))
            res.Conflicts.Add($"M[{kv.Key.Item1}, {kv.Key.Item2}] has {kv.Value.Count} entries: " + string.Join("  |  ", kv.Value));
        return res;
    }

    public static LL1Result Parse(Grammar original, IReadOnlyList<Token> tokens)
    {
        var res = Build(original);
        var g = res.Grammar;
        var input = tokens.Where(t => t.Type != TokenType.Error).ToList();
        if (input.Count == 0 || input[^1].Type != TokenType.EndOfInput)
            input.Add(new Token(TokenType.EndOfInput, "$", 0, 0, -1));
        // map tokens with the terminals of the original grammar too, exactly like the LR(1) parser does
        // (a terminal that only occurs in an unreachable rule must not silently turn into "id")
        var terms = new HashSet<string>(g.Terminals.Concat(original.Terminals));
        int maxSteps = BaseSteps + 40 * input.Count;
        // in an LL(1) grammar the parser cannot expand forever without matching a token; a left-recursive or
        // ambiguous grammar (whose conflicts we resolve by taking the first entry) can, so we stop it
        int loopBudget = 20 * g.Productions.Count + 100;
        int expansionsSinceMatch = 0, stackAtMatch = 2;

        var root = new ParseTreeNode(g.Start, false);
        var stack = new List<(string Sym, ParseTreeNode? Node)> { ("$", null), (g.Start, root) };
        int ip = 0;
        int step = 0;

        string StackText() => stack.Count <= MaxStackShown
            ? string.Join(" ", stack.Select(s => s.Sym))
            : "$ … " + string.Join(" ", stack.Skip(stack.Count - (MaxStackShown - 1)).Select(s => s.Sym));
        string InputText()
        {
            var rest = input.Skip(ip).Take(26).Select(t => t.ToTerminal(terms)).ToList();
            return rest.Count > 25 ? string.Join(" ", rest.Take(25)) + " …" : string.Join(" ", rest);
        }
        void AddStep(string action, bool error = false, bool accept = false) =>
            res.Steps.Add(new ParseStep { Number = ++step, Stack = StackText(), Input = InputText(), Action = action, IsError = error, IsAccept = accept });

        bool looping = false;
        while (step < maxSteps)
        {
            var (top, node) = stack[^1];
            var tok = input[ip];
            string a = tok.ToTerminal(terms);

            if (top == "$")
            {
                if (a == "$")
                {
                    AddStep("ACCEPT", accept: true);
                    res.Accepted = true;
                    break;
                }
                // extra input after a complete sentence
                AddStep($"Error: unexpected '{tok.Lexeme}' after end of input; skip", error: true);
                res.Errors.Add(CompilerError.At(Phase, $"Unexpected '{tok.Lexeme}' — the input should have ended here", tok));
                ip++;
                continue;
            }

            if (g.IsTerminal(top))
            {
                if (top == a)
                {
                    AddStep($"Match '{tok.Lexeme}'");
                    if (node != null) node.Token = tok;
                    stack.RemoveAt(stack.Count - 1);
                    ip++;
                    expansionsSinceMatch = 0;
                    stackAtMatch = stack.Count;
                }
                else
                {
                    AddStep($"Error: expected '{top}' but found '{Show(tok)}'; pop '{top}'", error: true);
                    res.Errors.Add(CompilerError.At(Phase, $"Expected '{top}' but found {Show(tok)}", tok));
                    if (node != null) node.IsError = true;
                    stack.RemoveAt(stack.Count - 1);
                }
                continue;
            }

            if (res.Table.TryGetValue((top, a), out var prods))
            {
                if (++expansionsSinceMatch > stackAtMatch + loopBudget)
                {
                    looping = true;
                    AddStep($"Stopped: {top} keeps expanding without consuming '{tok.Lexeme}' (grammar is not LL(1))", error: true);
                    res.Errors.Add(CompilerError.At(Phase,
                        $"Parsing stopped: the parser loops on {top} without consuming input — the grammar is left-recursive or ambiguous (see the LL(1) table conflicts)", tok));
                    break;
                }
                var p = prods[0];
                AddStep($"Output {p.Lhs} → {p.RhsText}" + (prods.Count > 1 ? "  (conflict: first entry used)" : ""));
                stack.RemoveAt(stack.Count - 1);
                if (p.IsEpsilon)
                {
                    node?.Add(new ParseTreeNode(Grammar.Epsilon, true));
                }
                else
                {
                    var children = p.Rhs.Select(s => new ParseTreeNode(s, g.IsTerminal(s))).ToList();
                    if (node != null)
                    {
                        node.Production = p;
                        foreach (var c in children) node.Add(c);
                    }
                    for (int i = children.Count - 1; i >= 0; i--) stack.Add((children[i].Symbol, children[i]));
                }
                if (node != null) node.Production = p;
                continue;
            }

            // error: M[top, a] is empty → panic mode recovery
            var expected = res.TableColumns.Where(c => res.Table.ContainsKey((top, c))).ToList();
            res.Errors.Add(CompilerError.At(Phase, $"Unexpected {Show(tok)} while parsing {top}; expected one of: {string.Join(" ", expected.Select(x => x == "$" ? "end of input" : x))}", tok));
            if (a == "$" || res.Sets.Follow[top].Contains(a))
            {
                AddStep($"Error: M[{top}, {a}] empty; '{a}' ∈ FOLLOW({top}) → pop {top} (synch)", error: true);
                if (node != null) node.IsError = true;
                stack.RemoveAt(stack.Count - 1);
            }
            else
            {
                AddStep($"Error: M[{top}, {a}] empty → skip input '{tok.Lexeme}'", error: true);
                ip++;
                expansionsSinceMatch = 0;
            }
            if (res.Errors.Count > 25) { AddStep("Too many errors — parsing stopped", error: true); break; }
        }
        if (!looping && step >= maxSteps) res.Errors.Add(new CompilerError(Phase, "Parsing aborted: step limit reached"));
        res.Tree = root;
        return res;
    }

    internal static string Show(Token t) => t.Type == TokenType.EndOfInput ? "end of input" : $"'{t.Lexeme}'";
}
