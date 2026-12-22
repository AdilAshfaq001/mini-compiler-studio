using CompilerCore.Grammars;
using CompilerCore.IR;
using CompilerCore.Lexing;
using CompilerCore.Parsing;

namespace CompilerCore.Semantic;

public sealed record SdtRule(int Index, string Production, string Rule);

public sealed class SemanticResult
{
    public ParseTreeNode? Tree { get; set; }
    public List<SdtRule> Rules { get; } = new();
    public List<CompilerError> Errors { get; } = new();
    public List<CompilerError> Warnings { get; } = new();
    public List<string> Trace { get; } = new();
    public List<TacInstr> Code { get; } = new();
    public SymbolTable Symbols { get; } = new();
    public bool Success => Errors.Count == 0;
}

/// <summary>
/// Syntax-directed translation over the LR(1) parse tree. Semantic actions are chosen by the
/// shape of each production, so they work for the preset grammars and for edited grammars too:
/// binary operators, parenthesised expressions, unit productions, assignments, declarations
/// (inherited type attribute), balanced parentheses (pairs / depth) and LL-style tails (E' → + T E').
/// </summary>
public sealed class SemanticAnalyzer
{
    private const string Phase = "Semantic";
    private static readonly HashSet<string> Ops = new() { "+", "-", "*", "/" };
    private static readonly HashSet<string> TypeNames = new() { "int", "float", "char" };

    private readonly Grammar _g;
    private readonly SemanticResult _r = new();
    private readonly bool _checkDeclarations;
    private readonly HashSet<string> _parenNts;
    private readonly HashSet<string> _tailNts;
    private int _temp;
    private int _parenGroup;

    private SemanticAnalyzer(Grammar g)
    {
        _g = g;
        _checkDeclarations = g.Terminals.Any(TypeNames.Contains);
        _parenNts = g.NonTerminals.Where(nt => g.For(nt).Any(p => IsParenNtProduction(p))).ToHashSet();
        _tailNts = g.NonTerminals.Where(nt => g.For(nt).All(p => p.IsEpsilon || (p.Rhs.Count >= 2 && Ops.Contains(p.Rhs[0])))
                                            && g.For(nt).Any(p => !p.IsEpsilon)).ToHashSet();
    }

    // A → ... ( A ) ...  : a non-terminal that nests itself inside parentheses
    private static bool IsParenNtProduction(Production p)
    {
        for (int i = 0; i + 2 < p.Rhs.Count; i++)
            if (p.Rhs[i] == "(" && p.Rhs[i + 1] == p.Lhs && p.Rhs[i + 2] == ")") return true;
        return false;
    }

    public static SemanticResult Analyze(Grammar g, ParseTreeNode tree)
    {
        var a = new SemanticAnalyzer(g);
        a.BuildRules();
        a._r.Tree = tree;
        // t1, t2, … name the compiler's temporaries in the three-address code; a variable with such a name
        // would be confused with them (and silently overwritten / dropped by the optimiser)
        foreach (var tok in tree.Descendants().Select(d => d.Token).Where(t => t != null && t.Type == TokenType.Identifier && TacInstr.IsTemp(t.Lexeme))
                                .GroupBy(t => t!.Lexeme).Select(g => g.First()))
            a.Error($"'{tok!.Lexeme}' is reserved for compiler temporaries (t1, t2, …) — please rename the variable", tok);
        a.Eval(tree);
        if (tree.Attributes.TryGetValue("place", out var place) && !tree.Attributes.ContainsKey("assigned"))
        {
            // a bare expression: store its value in 'result'
            string type = tree.Attributes.GetValueOrDefault("type", "int");
            a._r.Symbols.Declare("result", type == "char" ? "int" : type, 0, generated: true);
            a.Emit(TacInstr.Copy("result", place), "result = E.place");
        }
        if (tree.Attributes.ContainsKey("pairs"))
            a.EmitParen(tree);
        return a._r;
    }

    // ---------------------------------------------------------------- SDT rule table

    private void BuildRules()
    {
        foreach (var p in _g.Productions)
            _r.Rules.Add(new SdtRule(p.Index + 1, p.ToString(), RuleFor(p)));
    }

    private string RuleFor(Production p)
    {
        var r = p.Rhs;
        string L = p.Lhs;
        // occurrences of the LHS (or repeated symbols) on the right get numbered: E → E1 + T, S → ( S1 ) S2
        string Sub(string s, int i)
        {
            bool repeated = s == L || r.Count(x => x == s) > 1;
            return repeated ? s + r.Take(i + 1).Count(x => x == s) : s;
        }

        if (_parenNts.Contains(L))
        {
            if (p.IsEpsilon) return $"{L}.pairs = 0;  {L}.depth = 0";
            var pairsParts = new List<string>();
            var depthParts = new List<string>();
            int opens = r.Count(x => x == "("), inside = 0;
            if (opens > 0) pairsParts.Add(opens.ToString());
            for (int i = 0; i < r.Count; i++)
            {
                if (r[i] == "(") { inside++; continue; }
                if (r[i] == ")") { inside--; continue; }
                if (!_g.IsNonTerminal(r[i])) continue;
                string k = Sub(r[i], i);
                pairsParts.Add($"{k}.pairs");
                depthParts.Add(inside > 0 ? $"{k}.depth + {inside}" : $"{k}.depth");
            }
            if (depthParts.Count == 0) depthParts.Add(opens > 0 ? "1" : "0");
            string depth = depthParts.Count == 1 ? depthParts[0] : $"max({string.Join(", ", depthParts)})";
            return $"{L}.pairs = {string.Join(" + ", pairsParts)};  {L}.depth = {depth}";
        }
        if (p.IsEpsilon)
            return _tailNts.Contains(L) ? $"{L}.syn = {L}.inh" : "—";
        if (r.Count == 1 && TypeNames.Contains(r[0])) return $"{L}.type = {r[0]}";
        if (r.Count == 1 && r[0] == "id") return $"{L}.place = id.name;  {L}.type = lookup(id.name).type   // error if undeclared";
        if (r.Count == 1 && r[0] == "num") return $"{L}.place = num.lexval;  {L}.val = num.lexval;  {L}.type = num.type";
        if (r.Count == 1 && _g.IsNonTerminal(r[0])) return $"{L}.place = {r[0]}.place;  {L}.type = {r[0]}.type;  {L}.val = {r[0]}.val";
        if (r.Count == 3 && Ops.Contains(r[1]) && _g.IsNonTerminal(r[0]) && _g.IsNonTerminal(r[2]))
        {
            string a = Sub(r[0], 0), b = Sub(r[2], 2);
            return $"{L}.place = newtemp();  {L}.type = max({a}.type, {b}.type);  emit({L}.place '=' {a}.place '{r[1]}' {b}.place)";
        }
        if (r.Count == 3 && r[0] == "(" && r[2] == ")") return $"{L}.place = {r[1]}.place;  {L}.type = {r[1]}.type;  {L}.val = {r[1]}.val";
        if (r.Count >= 3 && r[0] == "id" && r[1] == "=")
            return $"check(lookup(id).declared);  check(compatible(id.type, {r[2]}.type));  emit(id.name '=' {r[2]}.place)";
        if (r.Count == 2 && _g.IsNonTerminal(r[1]) && _tailNts.Contains(r[1]))
            return $"{r[1]}.inh = {r[0]}.place;  {L}.place = {r[1]}.syn";
        if (_tailNts.Contains(L) && r.Count == 3 && Ops.Contains(r[0]))
            return $"t = newtemp();  emit(t '=' {L}.inh '{r[0]}' {r[1]}.place);  {r[2]}1.inh = t;  {L}.syn = {r[2]}1.syn";
        if (IsTypeNt(r.FirstOrDefault()) && r.Count >= 2)
            return $"{r[1]}.in = {r[0]}.type   // inherited attribute";
        if (r.Contains(",") && r.Contains("id"))
        {
            var lst = r.FirstOrDefault(s => _g.IsNonTerminal(s));
            return lst != null ? $"{lst}1.in = {L}.in;  addtype(id.entry, {L}.in)   // error if redeclared" : $"addtype(id.entry, {L}.in)";
        }
        if (r.Count == 1 && r[0] == "id") return $"addtype(id.entry, {L}.in)";
        return "visit children in order";
    }

    private bool IsTypeNt(string? s) =>
        s != null && _g.IsNonTerminal(s) && _g.For(s).Any() && _g.For(s).All(p => p.Rhs.Count == 1 && TypeNames.Contains(p.Rhs[0]));

    // ---------------------------------------------------------------- evaluation

    private string NewTemp(string type)
    {
        string t = "t" + (++_temp);
        _r.Symbols.AddTemp(t, type);
        return t;
    }

    private void Emit(TacInstr ins, string why)
    {
        _r.Code.Add(ins);
        _r.Trace.Add($"emit  {ins,-22}  ⟵ {why}");
    }

    private void Error(string msg, Token? t) => _r.Errors.Add(CompilerError.At(Phase, msg, t));
    private void Warn(string msg, Token? t) => _r.Warnings.Add(CompilerError.At(Phase, msg, t, warning: true));

    private static Token? FirstToken(ParseTreeNode n) => n.Descendants().FirstOrDefault(d => d.Token != null && d.Token.Type != TokenType.EndOfInput)?.Token;

    private void Eval(ParseTreeNode n)
    {
        if (n.IsTerminal) return;
        var kids = n.Children;
        var p = n.Production;
        var rhs = p?.Rhs ?? kids.Select(k => k.Symbol).ToList();
        string sym = n.Symbol;

        // ---- balanced parentheses: pairs / depth
        if (_parenNts.Contains(sym))
        {
            int pairs = 0, depth = 0, inside = 0;
            foreach (var k in kids)
            {
                if (k.IsTerminal)
                {
                    if (k.Symbol == "(") { pairs++; inside++; depth = Math.Max(depth, inside); }
                    else if (k.Symbol == ")") inside--;
                    continue;
                }
                Eval(k);
                pairs += int.Parse(k.Attributes.GetValueOrDefault("pairs", "0"));
                depth = Math.Max(depth, int.Parse(k.Attributes.GetValueOrDefault("depth", "0")) + inside);
            }
            n.Attributes["pairs"] = pairs.ToString();
            n.Attributes["depth"] = depth.ToString();
            return;
        }

        // ---- ε
        if (rhs.Count == 0) return;

        // ---- type keyword: T → int
        if (rhs.Count == 1 && kids[0].IsTerminal && TypeNames.Contains(kids[0].Symbol))
        {
            n.Attributes["type"] = kids[0].Symbol;
            _r.Trace.Add($"{sym}.type = {kids[0].Symbol}");
            return;
        }

        // ---- leaf operand: F → id | num
        if (rhs.Count == 1 && kids[0].IsTerminal && kids[0].Token != null)
        {
            var tok = kids[0].Token!;
            if (tok.Type == TokenType.Identifier) { Operand(n, tok); return; }
            if (tok.IsNumber) { Literal(n, tok); return; }
        }

        // ---- declaration: D → Type L ;   (L.in = Type.type)
        if (kids.Count >= 2 && !kids[0].IsTerminal && IsTypeNt(kids[0].Symbol))
        {
            Eval(kids[0]);
            string type = kids[0].Attributes.GetValueOrDefault("type", "int");
            foreach (var k in kids.Skip(1).Where(k => !k.IsTerminal))
                Declare(k, type);
            n.Attributes["type"] = type;
            return;
        }

        // ---- assignment: S → id = E ;
        if (kids.Count >= 3 && kids[0].Token?.Type == TokenType.Identifier && kids[1].Symbol == "=")
        {
            Assignment(n);
            return;
        }

        // ---- binary operator: E → E op T
        if (kids.Count == 3 && !kids[0].IsTerminal && kids[1].IsTerminal && Ops.Contains(kids[1].Symbol) && !kids[2].IsTerminal)
        {
            Eval(kids[0]);
            Eval(kids[2]);
            Binary(n, kids[0].Attributes, kids[1], kids[2].Attributes);
            return;
        }

        // ---- parenthesised expression: F → ( E )
        if (kids.Count == 3 && kids[0].Symbol == "(" && kids[2].Symbol == ")" && !kids[1].IsTerminal)
        {
            Eval(kids[1]);
            CopyAttrs(kids[1], n);
            return;
        }

        // ---- LL-style tail: E → T E'
        if (kids.Count == 2 && !kids[0].IsTerminal && _tailNts.Contains(kids[1].Symbol))
        {
            Eval(kids[0]);
            var syn = Tail(kids[1], kids[0].Attributes);
            foreach (var kv in syn) n.Attributes[kv.Key] = kv.Value;
            return;
        }

        // ---- unit production: E → T
        if (kids.Count == 1 && !kids[0].IsTerminal)
        {
            Eval(kids[0]);
            CopyAttrs(kids[0], n);
            if (kids[0].Attributes.ContainsKey("pairs") && !_parenNts.Contains(sym)) EmitParen(kids[0]);
            return;
        }

        // ---- anything else (statement lists, wrappers): visit children in order
        foreach (var k in kids)
        {
            Eval(k);
            if (!k.IsTerminal && k.Attributes.ContainsKey("pairs") && _parenNts.Contains(k.Symbol)) EmitParen(k);
            if (!k.IsTerminal && k.Attributes.ContainsKey("place") && kids.Count > 1) k.Attributes["assigned"] = "stmt";
        }
        if (kids.Count == 1) CopyAttrs(kids[0], n);
    }

    private static void CopyAttrs(ParseTreeNode from, ParseTreeNode to)
    {
        foreach (var key in new[] { "place", "type", "val", "assigned" })
            if (from.Attributes.TryGetValue(key, out var v)) to.Attributes[key] = v;
    }

    private void Operand(ParseTreeNode n, Token tok)
    {
        var e = _r.Symbols.Lookup(tok.Lexeme);
        string type;
        if (e == null || !e.Declared)
        {
            if (_checkDeclarations)
                Error($"Undeclared variable '{tok.Lexeme}' used in expression", tok);
            type = "int";
            if (e == null && !_checkDeclarations) _r.Symbols.Declare(tok.Lexeme, "int", tok.Line);
            e = _r.Symbols.GetOrAdd(tok.Lexeme);
        }
        else type = e.Type;
        e.UsedLines.Add(tok.Line);
        n.Attributes["place"] = tok.Lexeme;
        n.Attributes["type"] = type;
        _r.Trace.Add($"{n.Symbol}.place = {tok.Lexeme};  {n.Symbol}.type = {type}");
    }

    private void Literal(ParseTreeNode n, Token tok)
    {
        string type = tok.Type switch { TokenType.FloatLiteral => "float", TokenType.CharLiteral => "char", _ => "int" };
        n.Attributes["place"] = tok.Lexeme;
        n.Attributes["type"] = type;
        n.Attributes["val"] = tok.Lexeme;
        _r.Trace.Add($"{n.Symbol}.place = {tok.Lexeme};  {n.Symbol}.val = {tok.Lexeme};  {n.Symbol}.type = {type}");
    }

    private void Binary(ParseTreeNode n, Dictionary<string, string> left, ParseTreeNode opNode, Dictionary<string, string> right)
    {
        string op = opNode.Symbol;
        var tok = opNode.Token;
        string lt = left.GetValueOrDefault("type", "int"), rt = right.GetValueOrDefault("type", "int");
        if (lt == "char" || rt == "char")
            Error($"Type error: operator '{op}' cannot be applied to a char operand", tok);
        string type = lt == "float" || rt == "float" ? "float" : "int";
        if (lt != rt && lt != "char" && rt != "char")
            Warn($"Implicit conversion int → float in '{left.GetValueOrDefault("place")} {op} {right.GetValueOrDefault("place")}'", tok);

        // constant value (synthesized attribute 'val') for display and checks
        string? val = null;
        if (left.TryGetValue("val", out var lv) && right.TryGetValue("val", out var rv) &&
            TacInstr.TryValue(lv, out var a) && TacInstr.TryValue(rv, out var b))
        {
            if (op == "/" && b == 0) Error("Division by zero in constant expression", tok);
            else
            {
                double v = op switch { "+" => a + b, "-" => a - b, "*" => a * b, _ => type == "int" ? Math.Truncate(a / b) : a / b };
                val = TacInstr.Format(v, type == "float");
            }
        }
        else if (op == "/" && right.TryGetValue("val", out var rv2) && TacInstr.TryValue(rv2, out var d) && d == 0)
            Error("Division by zero", tok);

        string t = NewTemp(type);
        n.Attributes["place"] = t;
        n.Attributes["type"] = type;
        if (val != null) n.Attributes["val"] = val;
        Emit(new TacInstr(op, left.GetValueOrDefault("place", "?"), right.GetValueOrDefault("place", "?"), t),
             $"{n.Symbol} → {n.Symbol} {op} …  ({n.Symbol}.type = {type}{(val != null ? ", val = " + val : "")})");
    }

    private Dictionary<string, string> Tail(ParseTreeNode tail, Dictionary<string, string> inh)
    {
        tail.Attributes["inh"] = inh.GetValueOrDefault("place", "?");
        var kids = tail.Children;
        Dictionary<string, string> syn;
        if (kids.Count == 0 || kids[0].IsEpsilon)
        {
            syn = new Dictionary<string, string>(inh.Where(kv => kv.Key is "place" or "type" or "val"));
        }
        else
        {
            var operand = kids[1];
            Eval(operand);
            var tmp = new ParseTreeNode(tail.Symbol, false);
            Binary(tmp, inh, kids[0], operand.Attributes);
            syn = kids.Count > 2 && _tailNts.Contains(kids[2].Symbol) ? Tail(kids[2], tmp.Attributes) : tmp.Attributes;
        }
        tail.Attributes["syn"] = syn.GetValueOrDefault("place", "?");
        return syn;
    }

    private void Declare(ParseTreeNode list, string type)
    {
        list.Attributes["in"] = type;
        foreach (var k in list.Children)
        {
            if (k.IsTerminal)
            {
                if (k.Token?.Type != TokenType.Identifier) continue;
                var tok = k.Token;
                if (_r.Symbols.Declare(tok.Lexeme, type, tok.Line))
                {
                    var e = _r.Symbols.Lookup(tok.Lexeme)!;
                    _r.Trace.Add($"addtype({tok.Lexeme}, {type})   size = {e.Size}, offset = {e.Offset}");
                    k.Attributes["entry"] = $"{tok.Lexeme}:{type}";
                }
                else
                {
                    var prev = _r.Symbols.Lookup(tok.Lexeme)!;
                    Error($"Redeclaration of '{tok.Lexeme}' (already declared as {prev.Type} on line {prev.DeclaredLine})", tok);
                }
            }
            else Declare(k, type);
        }
    }

    private void Assignment(ParseTreeNode n)
    {
        var kids = n.Children;
        var idTok = kids[0].Token!;
        var expr = kids.Skip(2).FirstOrDefault(k => !k.IsTerminal);
        if (expr == null) return;
        Eval(expr);

        var e = _r.Symbols.Lookup(idTok.Lexeme);
        string target;
        if (e == null || !e.Declared)
        {
            if (_checkDeclarations) Error($"Undeclared variable '{idTok.Lexeme}' on the left of '='", idTok);
            else _r.Symbols.Declare(idTok.Lexeme, expr.Attributes.GetValueOrDefault("type", "int"), idTok.Line);
            e = _r.Symbols.GetOrAdd(idTok.Lexeme);
            target = expr.Attributes.GetValueOrDefault("type", "int");
        }
        else target = e.Type;
        e.UsedLines.Add(idTok.Line);

        string src = expr.Attributes.GetValueOrDefault("type", "int");
        if (target != src)
        {
            if (target == "char" || src == "char")
                Error($"Type mismatch: cannot assign {src} to {target} variable '{idTok.Lexeme}'", idTok);
            else if (target == "int" && src == "float")
                Warn($"Possible loss of precision: float value assigned to int '{idTok.Lexeme}'", idTok);
        }
        n.Attributes["type"] = target;
        n.Attributes["assigned"] = idTok.Lexeme;
        Emit(TacInstr.Copy(idTok.Lexeme, expr.Attributes.GetValueOrDefault("place", "?")), $"{idTok.Lexeme} = {expr.Symbol}.place");
    }

    private void EmitParen(ParseTreeNode n)
    {
        if (n.Attributes.ContainsKey("emitted")) return;
        n.Attributes["emitted"] = "yes";
        _parenGroup++;
        string pairs = n.Attributes["pairs"], depth = n.Attributes["depth"];
        string pv = $"paren{_parenGroup}_pairs", dv = $"paren{_parenGroup}_depth";
        _r.Symbols.Declare(pv, "int", FirstToken(n)?.Line ?? 0, generated: true);
        _r.Symbols.Declare(dv, "int", FirstToken(n)?.Line ?? 0, generated: true);
        _r.Trace.Add($"Balanced: {n.Symbol}.pairs = {pairs}, {n.Symbol}.depth = {depth}");
        Emit(TacInstr.Copy(pv, pairs), $"{n.Symbol}.pairs");
        Emit(TacInstr.Copy(dv, depth), $"{n.Symbol}.depth");
    }
}
