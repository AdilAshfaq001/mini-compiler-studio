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

Console.WriteLine(failed == 0 ? "\nALL CHECKS PASSED" : $"\n{failed} CHECK(S) FAILED");
return failed == 0 ? 0 : 1;
