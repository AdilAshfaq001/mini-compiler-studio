namespace CompilerCore.IR;

public sealed record OptStep(int Pass, string Rule, string Before, string After);

public sealed class OptimizationResult
{
    public List<TacInstr> Before { get; init; } = new();
    public List<TacInstr> After { get; set; } = new();
    public List<OptStep> Steps { get; } = new();
    public int Passes { get; set; }
    public int Saved => Before.Count - After.Count;
}

/// <summary>
/// Machine-independent optimisations on a straight-line block of three-address code:
/// constant folding, constant propagation, copy propagation, algebraic simplification,
/// common sub-expression elimination, copy coalescing and dead-code elimination.
/// Repeated until nothing changes.
/// </summary>
public static class Optimizer
{
    public const string Folding = "Constant folding";
    public const string ConstProp = "Constant propagation";
    public const string CopyProp = "Copy propagation";
    public const string Algebraic = "Algebraic simplification";
    public const string Cse = "Common sub-expression elimination";
    public const string Coalesce = "Copy coalescing";
    public const string Dce = "Dead code elimination";

    public static OptimizationResult Optimize(IReadOnlyList<TacInstr> code, Func<string, string>? typeOf = null)
    {
        typeOf ??= _ => "int";
        var res = new OptimizationResult { Before = code.Select(c => c.Clone()).ToList() };
        var cur = code.Select(c => { var x = c.Clone(); x.Note = ""; return x; }).ToList();

        int pass = 0;
        bool changed = true;
        while (changed && pass < 12)
        {
            pass++;
            changed = false;
            changed |= Propagate(cur, res, pass, typeOf);
            changed |= Simplify(cur, res, pass);
            changed |= CommonSubexpressions(cur, res, pass, typeOf);
            changed |= CoalesceCopies(cur, res, pass, typeOf);
            changed |= DeadCode(cur, res, pass);
        }
        res.Passes = pass;
        res.After = cur;
        return res;
    }

    private static void Log(OptimizationResult r, int pass, string rule, string before, TacInstr? after)
    {
        r.Steps.Add(new OptStep(pass, rule, before, after?.ToString() ?? "(removed)"));
        if (after != null && !after.Note.Contains(rule))
            after.Note = after.Note.Length == 0 ? rule : after.Note + ", " + rule;
    }

    private static bool IsVar(string s) => s.Length > 0 && !TacInstr.IsConst(s);

    // ------------------------------------------------ constant folding + constant / copy propagation
    private static bool Propagate(List<TacInstr> code, OptimizationResult r, int pass, Func<string, string> typeOf)
    {
        bool changed = false;
        var consts = new Dictionary<string, string>();
        var copies = new Dictionary<string, string>();
        var copiesOf = new Dictionary<string, HashSet<string>>();   // y -> { x | copies[x] == y }, so Kill is not a full scan

        void Kill(string v)
        {
            consts.Remove(v);
            if (copies.Remove(v, out var src) && copiesOf.TryGetValue(src, out var set)) set.Remove(v);
            if (copiesOf.Remove(v, out var dependents))
                foreach (var k in dependents) copies.Remove(k);
        }
        void AddCopy(string x, string y)
        {
            copies[x] = y;
            if (!copiesOf.TryGetValue(y, out var set)) copiesOf[y] = set = new HashSet<string>();
            set.Add(x);
        }

        foreach (var ins in code)
        {
            string before = ins.ToString();
            string rule = "";
            string Sub(string a)
            {
                if (consts.TryGetValue(a, out var c)) { rule = ConstProp; return c; }
                if (copies.TryGetValue(a, out var y)) { if (rule == "") rule = CopyProp; return y; }
                return a;
            }
            ins.Arg1 = Sub(ins.Arg1);
            if (ins.IsBinary) ins.Arg2 = Sub(ins.Arg2);
            if (rule != "") { Log(r, pass, rule, before, ins); changed = true; }

            if (ins.IsBinary && TacInstr.TryValue(ins.Arg1, out var a) && TacInstr.TryValue(ins.Arg2, out var b) &&
                TacInstr.IsConst(ins.Arg1) && TacInstr.IsConst(ins.Arg2) && !(ins.Op == "/" && b == 0))
            {
                bool isFloat = typeOf(ins.Result) == "float" || ins.Arg1.Contains('.') || ins.Arg2.Contains('.');
                double v = ins.Op switch
                {
                    "+" => a + b, "-" => a - b, "*" => a * b,
                    _ => isFloat ? a / b : Math.Truncate(a / b)
                };
                if (double.IsFinite(v))
                {
                    string b4 = ins.ToString();
                    ins.Op = "="; ins.Arg1 = TacInstr.Format(v, isFloat); ins.Arg2 = "";
                    Log(r, pass, Folding, b4, ins);
                    changed = true;
                }
            }

            // storing a float constant into an int variable truncates it (x = 2.5  →  x = 2)
            if (ins.IsCopy && TacInstr.IsConst(ins.Arg1) && ins.Arg1.Contains('.') && typeOf(ins.Result) == "int" &&
                TacInstr.TryValue(ins.Arg1, out var fv))
            {
                string b4 = ins.ToString();
                ins.Arg1 = TacInstr.Format(Math.Truncate(fv), false);
                Log(r, pass, Folding + " (float → int conversion)", b4, ins);
                changed = true;
            }

            Kill(ins.Result);
            if (ins.IsCopy)
            {
                if (TacInstr.IsConst(ins.Arg1))
                {
                    // a float variable holding 1 is propagated as 1.0, so b / n stays a float division
                    consts[ins.Result] = typeOf(ins.Result) == "float" && !ins.Arg1.Contains('.') && !ins.Arg1.StartsWith('\'') &&
                                         TacInstr.TryValue(ins.Arg1, out var iv)
                        ? TacInstr.Format(iv, true)
                        : ins.Arg1;
                }
                // x = y is only a pure copy when no conversion happens (int ← float truncates)
                else if (ins.Arg1 != ins.Result && typeOf(ins.Arg1) == typeOf(ins.Result)) AddCopy(ins.Result, ins.Arg1);
            }
        }
        return changed;
    }

    // ------------------------------------------------ algebraic identities
    private static bool Simplify(List<TacInstr> code, OptimizationResult r, int pass)
    {
        bool changed = false;
        foreach (var ins in code.Where(i => i.IsBinary))
        {
            string before = ins.ToString();
            string? copyOf = null;
            bool Is(string s, double v) => TacInstr.IsConst(s) && TacInstr.TryValue(s, out var x) && x == v;

            switch (ins.Op)
            {
                case "+":
                    if (Is(ins.Arg2, 0)) copyOf = ins.Arg1;
                    else if (Is(ins.Arg1, 0)) copyOf = ins.Arg2;
                    break;
                case "-":
                    if (Is(ins.Arg2, 0)) copyOf = ins.Arg1;
                    else if (ins.Arg1 == ins.Arg2 && IsVar(ins.Arg1)) copyOf = "0";
                    break;
                case "*":
                    if (Is(ins.Arg2, 1)) copyOf = ins.Arg1;
                    else if (Is(ins.Arg1, 1)) copyOf = ins.Arg2;
                    else if (Is(ins.Arg1, 0) || Is(ins.Arg2, 0)) copyOf = "0";
                    else if (Is(ins.Arg2, 2)) { ins.Op = "+"; ins.Arg2 = ins.Arg1; Log(r, pass, Algebraic + " (strength reduction x*2 → x+x)", before, ins); changed = true; }
                    break;
                case "/":
                    if (Is(ins.Arg2, 1)) copyOf = ins.Arg1;
                    break;
            }
            if (copyOf != null)
            {
                ins.Op = "="; ins.Arg1 = copyOf; ins.Arg2 = "";
                Log(r, pass, Algebraic, before, ins);
                changed = true;
            }
        }
        return changed;
    }

    // ------------------------------------------------ common sub-expressions
    private static bool CommonSubexpressions(List<TacInstr> code, OptimizationResult r, int pass, Func<string, string> typeOf)
    {
        bool changed = false;
        var avail = new Dictionary<string, string>(); // "a+b" -> holder
        var byVar = new Dictionary<string, List<string>>(); // variable -> keys that mention it (as holder or operand)
        void Index(string v, string key) { if (!byVar.TryGetValue(v, out var l)) byVar[v] = l = new List<string>(); l.Add(key); }
        void Invalidate(string v)
        {
            if (!byVar.Remove(v, out var keys)) return;
            foreach (var k in keys)
                if (avail.TryGetValue(k, out var h) && (h == v || ExprUses(k, v))) avail.Remove(k);
        }
        foreach (var ins in code)
        {
            if (ins.IsBinary)
            {
                string a = ins.Arg1, b = ins.Arg2;
                if ((ins.Op is "+" or "*") && string.CompareOrdinal(a, b) > 0) (a, b) = (b, a);
                string key = $"{a}{ins.Op}{b}";
                if (avail.TryGetValue(key, out var holder) && holder != ins.Result && typeOf(holder) == typeOf(ins.Result))
                {
                    string before = ins.ToString();
                    ins.Op = "="; ins.Arg1 = holder; ins.Arg2 = "";
                    Log(r, pass, Cse, before, ins);
                    changed = true;
                    Invalidate(ins.Result);
                    continue;
                }
                Invalidate(ins.Result);
                if (ins.Result != a && ins.Result != b)
                {
                    avail[key] = ins.Result;
                    Index(ins.Result, key); Index(a, key); Index(b, key);
                }
            }
            else Invalidate(ins.Result);
        }
        return changed;
    }

    private static bool ExprUses(string key, string v)
    {
        foreach (var op in new[] { "+", "-", "*", "/" })
        {
            int i = key.IndexOf(op, 1, StringComparison.Ordinal);
            if (i > 0) return key[..i] == v || key[(i + 1)..] == v;
        }
        return false;
    }

    // ------------------------------------------------ t = a op b ; x = t   →   x = a op b
    private static bool CoalesceCopies(List<TacInstr> code, OptimizationResult r, int pass, Func<string, string> typeOf)
    {
        bool changed = false;
        // use counts once (merging keeps every other count unchanged: the merged instruction reads what def read)
        var uses = new Dictionary<string, int>();
        foreach (var ins in code)
        {
            uses[ins.Arg1] = uses.GetValueOrDefault(ins.Arg1) + 1;
            if (ins.IsBinary) uses[ins.Arg2] = uses.GetValueOrDefault(ins.Arg2) + 1;
        }
        for (int i = 0; i + 1 < code.Count; i++)
        {
            var def = code[i];
            var use = code[i + 1];
            if (!TacInstr.IsTemp(def.Result) || !use.IsCopy || use.Arg1 != def.Result) continue;
            if (uses.GetValueOrDefault(def.Result) != 1) continue;
            // x = t would convert (e.g. int ← float): keep the temporary so the operation keeps its own type
            if (typeOf(def.Result) != typeOf(use.Result)) continue;
            string before = def + " ; " + use;
            var merged = new TacInstr(def.Op, def.Arg1, def.Arg2, use.Result) { Note = def.Note };
            code[i] = merged;
            code.RemoveAt(i + 1);
            uses[def.Result] = 0;
            Log(r, pass, Coalesce, before, merged);
            changed = true;
        }
        return changed;
    }

    // ------------------------------------------------ dead temporaries / self copies
    private static bool DeadCode(List<TacInstr> code, OptimizationResult r, int pass)
    {
        bool changed = false;
        var live = new HashSet<string>();
        // first thing that happens to each variable after the current position: true = written, false = read
        var next = new Dictionary<string, bool>();
        for (int i = code.Count - 1; i >= 0; i--)
        {
            var ins = code[i];
            bool selfCopy = ins.IsCopy && ins.Arg1 == ins.Result;
            bool deadTemp = TacInstr.IsTemp(ins.Result) && !live.Contains(ins.Result);
            // a user variable overwritten later without being read in between is a dead store
            bool deadStore = !TacInstr.IsTemp(ins.Result) && next.TryGetValue(ins.Result, out var written) && written;
            if (selfCopy || deadTemp || deadStore)
            {
                Log(r, pass, Dce + (selfCopy ? " (x = x)" : deadStore ? " (dead store)" : ""), ins.ToString(), null);
                code.RemoveAt(i);
                changed = true;
                continue;
            }
            live.Remove(ins.Result);
            if (IsVar(ins.Arg1)) live.Add(ins.Arg1);
            if (ins.IsBinary && IsVar(ins.Arg2)) live.Add(ins.Arg2);
            // an instruction that reads and writes v counts as a read (reads are checked first)
            next[ins.Result] = true;
            next[ins.Arg1] = false;
            if (ins.IsBinary) next[ins.Arg2] = false;
        }
        return changed;
    }

}
