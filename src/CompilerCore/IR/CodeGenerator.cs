using System.Text;
using CompilerCore.Lexing;

namespace CompilerCore.IR;

public sealed class AsmLine
{
    public string Label { get; init; } = "";
    public string Op { get; init; } = "";
    public string Operands { get; init; } = "";
    public string Comment { get; init; } = "";
    public bool IsSection { get; init; }
    /// <summary>Width of the label column; widened by the generator so long variable names keep the columns aligned.</summary>
    public int LabelWidth { get; set; } = 10;

    public override string ToString()
    {
        if (IsSection) return Op;
        var sb = new StringBuilder();
        sb.Append(Label.Length > 0 ? (Label + ":").PadRight(Math.Max(LabelWidth, Label.Length + 2)) : new string(' ', LabelWidth));
        sb.Append(Op.PadRight(7));
        sb.Append(Operands.PadRight(18));
        if (Comment.Length > 0) sb.Append("; ").Append(Comment);
        return sb.ToString().TrimEnd();
    }
}

public sealed class CodeGenResult
{
    public List<AsmLine> Lines { get; } = new();
    public int RegistersUsed { get; set; }
    public int InstructionCount => Lines.Count(l => !l.IsSection && l.Op.Length > 0 && l.Label.Length == 0 && !l.Op.StartsWith("."));
    public string Text => string.Join(Environment.NewLine, Lines.Select(l => l.ToString()));
}

/// <summary>
/// Generates register-based assembly-like target code from three-address code using a simple
/// register descriptor (R0–R3), keeping temporaries in registers and spilling when needed.
/// </summary>
public static class CodeGenerator
{
    private static readonly string[] Regs = { "R0", "R1", "R2", "R3" };

    public static CodeGenResult Generate(IReadOnlyList<TacInstr> code, SymbolTable symbols)
    {
        var res = new CodeGenResult();

        // ---------- data section
        res.Lines.Add(new AsmLine { IsSection = true, Op = "        .DATA" });
        var vars = symbols.Entries.Where(e => e.Kind == "variable").ToList();
        foreach (var name in code.SelectMany(i => new[] { i.Result, i.Arg1, i.Arg2 }))
            if (name.Length > 0 && !TacInstr.IsConst(name) && !TacInstr.IsTemp(name) && vars.All(v => v.Name != name))
                vars.Add(new SymbolEntry { Name = name, Type = "int", Size = 4 });
        foreach (var v in vars)
        {
            string dir = v.Type switch { "float" => "DD", "char" => "DB", _ => "DW" };
            res.Lines.Add(new AsmLine { Label = v.Name, Op = dir, Operands = v.Type == "float" ? "0.0" : "0", Comment = $"{v.Type}, {SymbolTable.SizeOf(v.Type)} byte(s)" });
        }

        res.Lines.Add(new AsmLine { IsSection = true, Op = "" });
        res.Lines.Add(new AsmLine { IsSection = true, Op = "        .CODE" });
        res.Lines.Add(new AsmLine { Label = "MAIN", Op = "", Operands = "" });

        var holds = new string?[Regs.Length];          // register → temp
        var inReg = new Dictionary<string, int>();      // temp → register
        var spilled = new HashSet<string>();
        int maxUsed = 0;

        int LastUse(string v, int from)
        {
            int last = -1;
            for (int k = from; k < code.Count; k++)
                if (code[k].Arg1 == v || (code[k].IsBinary && code[k].Arg2 == v)) last = k;
            return last;
        }

        void Emit(string op, string operands, string comment = "") =>
            res.Lines.Add(new AsmLine { Op = op, Operands = operands, Comment = comment });

        int Alloc(int idx, string comment)
        {
            for (int r = 0; r < Regs.Length; r++)
                if (holds[r] == null) { maxUsed = Math.Max(maxUsed, r + 1); return r; }
            // spill the temp whose next use is farthest away
            int victim = Enumerable.Range(0, Regs.Length).OrderByDescending(r => LastUse(holds[r]!, idx) < 0 ? int.MaxValue : LastUse(holds[r]!, idx)).First();
            string t = holds[victim]!;
            Emit("MOV", $"{t}, {Regs[victim]}", "spill " + t);
            spilled.Add(t);
            inReg.Remove(t);
            holds[victim] = null;
            return victim;
        }

        void Free(int r)
        {
            if (holds[r] != null) inReg.Remove(holds[r]!);
            holds[r] = null;
        }

        string Operand(string a) =>
            TacInstr.IsConst(a) ? "#" + a : inReg.TryGetValue(a, out var r) ? Regs[r] : a;

        void FreeIfDead(string a, int idx)
        {
            if (inReg.TryGetValue(a, out var r) && LastUse(a, idx + 1) < 0) Free(r);
        }

        for (int i = 0; i < code.Count; i++)
        {
            var ins = code[i];
            string comment = ins.ToString();
            string type = symbols.Lookup(ins.Result)?.Type ?? "int";
            string suffix = type == "float" ? "F" : "";

            if (ins.IsCopy)
            {
                if (inReg.TryGetValue(ins.Arg1, out var rs))
                {
                    if (TacInstr.IsTemp(ins.Result) && LastUse(ins.Arg1, i + 1) < 0)
                    {
                        holds[rs] = ins.Result; inReg.Remove(ins.Arg1); inReg[ins.Result] = rs;
                        res.Lines.Add(new AsmLine { Comment = comment + "   (register renamed)" });
                    }
                    else
                    {
                        Emit("MOV", $"{ins.Result}, {Regs[rs]}", comment);
                        FreeIfDead(ins.Arg1, i);
                    }
                }
                else if (TacInstr.IsConst(ins.Arg1) && !TacInstr.IsTemp(ins.Result))
                {
                    Emit("MOV", $"{ins.Result}, #{ins.Arg1}", comment);
                }
                else
                {
                    int r = Alloc(i, comment);
                    Emit("MOV", $"{Regs[r]}, {Operand(ins.Arg1)}", comment);
                    if (TacInstr.IsTemp(ins.Result)) { holds[r] = ins.Result; inReg[ins.Result] = r; }
                    else Emit("MOV", $"{ins.Result}, {Regs[r]}");
                }
                continue;
            }

            string op = ins.Op switch { "+" => "ADD", "-" => "SUB", "*" => "MUL", _ => "DIV" } + suffix;
            int rd;
            if (inReg.TryGetValue(ins.Arg1, out var r1) && LastUse(ins.Arg1, i + 1) < 0)
            {
                rd = r1;                       // reuse the operand's register
                string o2 = Operand(ins.Arg2);
                inReg.Remove(ins.Arg1);
                holds[rd] = null;
                Emit(op, $"{Regs[rd]}, {o2}", comment);
            }
            else
            {
                string o1 = Operand(ins.Arg1);
                rd = Alloc(i, comment);
                // the allocation may have spilled an operand: re-read operand locations
                if (spilled.Contains(ins.Arg1)) o1 = Operand(ins.Arg1);
                Emit("MOV", $"{Regs[rd]}, {o1}", comment);
                Emit(op, $"{Regs[rd]}, {Operand(ins.Arg2)}");
            }
            if (ins.Arg2 != ins.Arg1) FreeIfDead(ins.Arg2, i);

            if (TacInstr.IsTemp(ins.Result))
            {
                holds[rd] = ins.Result;
                inReg[ins.Result] = rd;
            }
            else
            {
                Emit("MOV", $"{ins.Result}, {Regs[rd]}", $"store {ins.Result}");
                holds[rd] = null;
            }
        }

        Emit("HALT", "", "end of program");
        res.RegistersUsed = maxUsed;
        int labelWidth = Math.Max(10, res.Lines.Max(l => l.Label.Length) + 2);
        foreach (var l in res.Lines) l.LabelWidth = labelWidth;
        return res;
    }
}
