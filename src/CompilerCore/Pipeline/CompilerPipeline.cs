using System.Diagnostics;
using CompilerCore.Grammars;
using CompilerCore.IR;
using CompilerCore.Lexing;
using CompilerCore.Parsing;
using CompilerCore.Semantic;

namespace CompilerCore.Pipeline;

public enum PhaseStatus { NotRun, Success, Warning, Failed, Skipped }

public sealed class PhaseReport
{
    public string Name { get; init; } = "";
    public PhaseStatus Status { get; set; } = PhaseStatus.NotRun;
    public string Summary { get; set; } = "";
    public double Milliseconds { get; set; }
}

public sealed class CompileResult
{
    public string Source { get; init; } = "";
    public string GrammarText { get; init; } = "";
    public Grammar? Grammar { get; set; }
    public string? GrammarError { get; set; }
    public LexerResult? Lex { get; set; }
    public SymbolTable? LexSymbols { get; set; }
    public LL1Result? LL1 { get; set; }
    public LR1Result? LR1 { get; set; }
    public string? LL1BuildError { get; set; }
    public string? LR1BuildError { get; set; }
    public SemanticResult? Semantic { get; set; }
    public List<TacInstr>? Tac { get; set; }
    public OptimizationResult? Optimized { get; set; }
    public CodeGenResult? Asm { get; set; }

    public List<PhaseReport> Phases { get; } = new();
    public List<CompilerError> AllMessages { get; } = new();

    public PhaseReport Phase(string name) => Phases.First(p => p.Name == name);
    public bool Success => Phases.All(p => p.Status is PhaseStatus.Success or PhaseStatus.Warning);

    /// <summary>Symbol table to display: the semantic one when available, else the lexical one.</summary>
    public SymbolTable? Symbols => Semantic?.Symbols ?? LexSymbols;
}

public static class CompilerPipeline
{
    public const string PLexer = "Lexical Analysis";
    public const string PSymbols = "Symbol Table";
    public const string PLL1 = "LL(1) Parser";
    public const string PLR1 = "LR(1) Parser";
    public const string PSemantic = "Semantic Analysis";
    public const string PTac = "Intermediate Code";
    public const string POpt = "Code Optimization";
    public const string PGen = "Code Generation";

    public static readonly string[] PhaseNames = { PLexer, PSymbols, PLL1, PLR1, PSemantic, PTac, POpt, PGen };

    /// <summary>
    /// Runs every phase. The work happens on a thread with a large stack so that very deep parse trees
    /// (thousands of nested parentheses or statements) are analysed instead of crashing the process.
    /// </summary>
    public static CompileResult Run(string source, string grammarText)
    {
        CompileResult? result = null;
        Exception? error = null;
        var worker = new Thread(() =>
        {
            try { result = RunPhases(source ?? "", grammarText ?? ""); }
            catch (Exception ex) { error = ex; }
        }, 64 * 1024 * 1024) { IsBackground = true, Name = "compiler" };
        worker.Start();
        worker.Join();
        if (error != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        return result!;
    }

    private static CompileResult RunPhases(string source, string grammarText)
    {
        var r = new CompileResult { Source = source, GrammarText = grammarText };
        foreach (var n in PhaseNames) r.Phases.Add(new PhaseReport { Name = n });
        var sw = new Stopwatch();

        void Skip(string reason, params string[] names)
        {
            foreach (var n in names)
            {
                var p = r.Phase(n);
                if (p.Status == PhaseStatus.NotRun) { p.Status = PhaseStatus.Skipped; p.Summary = reason; }
            }
        }

        // ---------------- grammar
        try { r.Grammar = Grammar.Parse(grammarText); }
        catch (GrammarParseException ex) { r.GrammarError = ex.Message; r.AllMessages.Add(new CompilerError("Grammar", ex.Message)); }

        // ---------------- lexer + symbol table
        sw.Restart();
        r.Lex = Lexer.Tokenize(source);
        r.LexSymbols = SymbolTable.FromTokens(r.Lex.Tokens);
        var lexP = r.Phase(PLexer);
        lexP.Milliseconds = sw.Elapsed.TotalMilliseconds;
        int tokenCount = r.Lex.Tokens.Count - 1;
        r.AllMessages.AddRange(r.Lex.Errors);
        lexP.Status = r.Lex.Success ? PhaseStatus.Success : PhaseStatus.Failed;
        lexP.Summary = r.Lex.Success ? $"{tokenCount} tokens recognised" : $"{r.Lex.Errors.Count} lexical error(s), {tokenCount} valid tokens";

        var symP = r.Phase(PSymbols);
        symP.Status = r.Lex.Success ? PhaseStatus.Success : PhaseStatus.Warning;
        symP.Summary = $"{r.LexSymbols.Entries.Count} identifier(s), {r.LexSymbols.Entries.Count(e => e.Declared)} declared";

        if (!r.Lex.Success)
        {
            Skip("Skipped: fix the lexical errors first", PLL1, PLR1, PSemantic, PTac, POpt, PGen);
            return r;
        }
        if (r.Grammar == null)
        {
            // both parsers need the grammar: report them as failed (not merely skipped) so the build is not shown as successful
            string msg = r.GrammarError!.StartsWith("Grammar", StringComparison.OrdinalIgnoreCase) ? r.GrammarError : "Grammar error: " + r.GrammarError;
            r.LL1BuildError = r.LR1BuildError = msg;
            foreach (var n in new[] { PLL1, PLR1 })
            {
                var p = r.Phase(n);
                p.Status = PhaseStatus.Failed;
                p.Summary = msg;
            }
            Skip("Skipped: the grammar could not be read", PSemantic, PTac, POpt, PGen);
            return r;
        }

        // ---------------- LL(1)
        var llP = r.Phase(PLL1);
        sw.Restart();
        try
        {
            r.LL1 = LL1Parser.Parse(r.Grammar, r.Lex.Tokens);
            llP.Milliseconds = sw.Elapsed.TotalMilliseconds;
            r.AllMessages.AddRange(r.LL1.Errors);
            if (!r.LL1.IsLL1)
                r.AllMessages.Add(new CompilerError(PLL1, $"Grammar is not LL(1): {r.LL1.Conflicts.Count} table conflict(s)", isWarning: true));
            llP.Status = r.LL1.Success ? (r.LL1.IsLL1 ? PhaseStatus.Success : PhaseStatus.Warning) : PhaseStatus.Failed;
            llP.Summary = r.LL1.Success
                ? $"ACCEPTED in {r.LL1.Steps.Count} steps" + (r.LL1.IsLL1 ? "" : $" ({r.LL1.Conflicts.Count} conflicts)")
                : $"REJECTED — {r.LL1.Errors.Count} syntax error(s)";
        }
        catch (Exception ex)
        {
            r.LL1BuildError = ex.Message;
            llP.Status = PhaseStatus.Failed;
            llP.Summary = ex.Message;
            r.AllMessages.Add(new CompilerError(PLL1, ex.Message));
        }

        // ---------------- LR(1)
        var lrP = r.Phase(PLR1);
        sw.Restart();
        try
        {
            r.LR1 = LR1Parser.Parse(r.Grammar, r.Lex.Tokens);
            lrP.Milliseconds = sw.Elapsed.TotalMilliseconds;
            r.AllMessages.AddRange(r.LR1.Errors);
            if (!r.LR1.IsLR1)
                r.AllMessages.Add(new CompilerError(PLR1, $"Grammar is not LR(1): {r.LR1.Conflicts.Count} conflict(s); shift preferred", isWarning: true));
            lrP.Status = r.LR1.Success ? (r.LR1.IsLR1 ? PhaseStatus.Success : PhaseStatus.Warning) : PhaseStatus.Failed;
            lrP.Summary = r.LR1.Success
                ? $"ACCEPTED — {r.LR1.States.Count} states, {r.LR1.Steps.Count} steps"
                : $"REJECTED — {r.LR1.Errors.FirstOrDefault()?.Message}";
        }
        catch (Exception ex)
        {
            r.LR1BuildError = ex.Message;
            lrP.Status = PhaseStatus.Failed;
            lrP.Summary = ex.Message;
            r.AllMessages.Add(new CompilerError(PLR1, ex.Message));
        }

        // the annotated tree comes from the LR(1) parse (it uses the original grammar)
        if (r.LR1?.Success != true || r.LR1.Tree == null)
        {
            Skip("Skipped: the program must parse successfully first", PSemantic, PTac, POpt, PGen);
            return r;
        }

        try
        {
            // ---------------- semantic analysis (SDT) + intermediate code
            var semP = r.Phase(PSemantic);
            sw.Restart();
            r.Semantic = SemanticAnalyzer.Analyze(r.Grammar, r.LR1.Tree);
            semP.Milliseconds = sw.Elapsed.TotalMilliseconds;
            r.AllMessages.AddRange(r.Semantic.Errors);
            r.AllMessages.AddRange(r.Semantic.Warnings);
            semP.Status = !r.Semantic.Success ? PhaseStatus.Failed : r.Semantic.Warnings.Count > 0 ? PhaseStatus.Warning : PhaseStatus.Success;
            semP.Summary = r.Semantic.Success
                ? $"Type checks passed{(r.Semantic.Warnings.Count > 0 ? $" with {r.Semantic.Warnings.Count} warning(s)" : "")}"
                : $"{r.Semantic.Errors.Count} semantic error(s)";

            if (!r.Semantic.Success)
            {
                Skip("Skipped: fix the semantic errors first", PTac, POpt, PGen);
                return r;
            }

            var tacP = r.Phase(PTac);
            r.Tac = r.Semantic.Code;
            tacP.Status = PhaseStatus.Success;
            tacP.Summary = $"{r.Tac.Count} three-address instruction(s), {r.Tac.Count(i => TacInstr.IsTemp(i.Result))} temporaries";

            // ---------------- optimisation
            var optP = r.Phase(POpt);
            sw.Restart();
            var syms = r.Semantic.Symbols;
            r.Optimized = Optimizer.Optimize(r.Tac, n => syms.Lookup(n)?.Type ?? "int");
            optP.Milliseconds = sw.Elapsed.TotalMilliseconds;
            optP.Status = PhaseStatus.Success;
            optP.Summary = $"{r.Optimized.Before.Count} → {r.Optimized.After.Count} instructions, {r.Optimized.Steps.Count} transformation(s)";

            // ---------------- code generation
            var genP = r.Phase(PGen);
            sw.Restart();
            r.Asm = CodeGenerator.Generate(r.Optimized.After, syms);
            genP.Milliseconds = sw.Elapsed.TotalMilliseconds;
            genP.Status = PhaseStatus.Success;
            genP.Summary = $"{r.Asm.InstructionCount} target instruction(s), {r.Asm.RegistersUsed} register(s) used";
        }
        catch (Exception ex)
        {
            // an internal failure in a late phase must not throw away the results of the earlier phases
            var failing = r.Phases.FirstOrDefault(p => p.Status == PhaseStatus.NotRun);
            string name = failing?.Name ?? PGen;
            if (failing != null) { failing.Status = PhaseStatus.Failed; failing.Summary = "Internal error: " + ex.Message; }
            r.AllMessages.Add(new CompilerError(name, "Internal error: " + ex.Message));
            Skip("Skipped: an earlier phase failed", PSemantic, PTac, POpt, PGen);
        }
        return r;
    }
}
