<div align="center">

# λ Mini Compiler Studio

**A complete compiler for a small C-like language with a desktop app that shows how every phase works, written in C# / WPF.**

Lexer → Symbol Table → LL(1) → LR(1) → Syntax-Directed Translation → Three-Address Code → Optimization → Target Code

![.NET 8](https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white)
![WPF](https://img.shields.io/badge/UI-WPF-0C54C2)
![C#](https://img.shields.io/badge/C%23-12-239120?logo=csharp&logoColor=white)
![Windows](https://img.shields.io/badge/platform-Windows%20x64-0078D6?logo=windows&logoColor=white)

<img src="docs/screenshots/dashboard-dark.png" alt="Pipeline overview, dark theme" width="900">

</div>

---

## Contents

- [What it does](#what-it-does)
- [Quick start](#quick-start)
- [The phases](#the-phases)
- [Grammars](#grammars)
- [Error handling](#error-handling)
- [Light and dark themes](#light-and-dark-themes)
- [Using the app](#using-the-app)
- [How it's built](#how-its-built)
- [Testing](#testing)
- [Performance](#performance)
- [Course requirements](#course-requirements)

## What it does

Type a program (or pick one of the built-in valid or invalid test cases) and the studio compiles it as you type. Each compiler phase has its own page, so you can see what that phase produces and why:

- **Lexical analysis:** a hand-written scanner. It shows a token table, a colour-coded token stream, lexical errors with line and column, and the token patterns as regular expressions.
- **Symbol table:** type, kind, scope, size, memory offset, the line where each name is declared and the lines where it is used.
- **LL(1) parser:** removes left recursion and applies left factoring automatically, then computes FIRST / FOLLOW sets. It shows the predictive parsing table, the transition-diagram NFA and its DFA, a step-by-step stack trace you can play, and the parse tree.
- **Canonical LR(1) parser:** the full LR(1) item-set collection, the NFA of LR(1) items and the DFA of item sets, the ACTION / GOTO table, shift/reduce and reduce/reduce conflict detection, a playable trace and the parse tree.
- **Semantic analysis (SDT):** semantic rules for every production and an annotated parse tree with synthesized and inherited attributes. It checks types, declarations, implicit conversions and division by zero.
- **Intermediate code:** three-address code, quadruples and triples.
- **Optimization:** constant folding, constant and copy propagation, algebraic simplification, common sub-expression elimination, copy coalescing and dead-code elimination. You see the code before and after, and which rule changed each line.
- **Code generation:** register-based assembly with `.DATA` / `.CODE` sections and a register allocator for R0–R3 that spills when all four are busy.

Grammars are **not hard-coded**. You can edit the grammar in the app, and all the tables (FIRST/FOLLOW, LL(1), LR(1)) are rebuilt on every compile. If the grammar is ambiguous, the conflicts are highlighted instead of the app crashing.

## Quick start

### Option 1: run the ready-made exe

Download **`MiniCompilerStudio.exe`** from the [latest release](../../releases/latest) and double-click it. It's a single self-contained file, so it runs on any 64-bit Windows 10/11 PC without installing .NET.

### Option 2: build from source

```powershell
git clone https://github.com/AdilAshfaq001/mini-compiler-studio.git
cd mini-compiler-studio
.\run.ps1
```

The first run downloads the .NET 8 SDK into `.\.dotnet` inside the project folder (about 200 MB, one time). Nothing is installed system-wide, and NuGet packages are kept in `.\.nuget` too.

| Task | Command |
|---|---|
| Build and run the app | `.\run.ps1` |
| Build the solution | `.\build.ps1` |
| Run the test suite | `.\test.ps1` (add `-v` to print the TAC and assembly) |
| Make the standalone exe in `dist\` | `.\publish.ps1` |
| Open in Visual Studio | `CompilerStudio.sln` |

> If PowerShell blocks the scripts, run `Set-ExecutionPolicy -Scope Process Bypass` in that window first.

## The phases

### 01 · Lexical analysis
The summary line gives token, character and category counts; hover the numbers for details. The token stream colours each token by category, and hovering a token shows its `⟨type, lexeme⟩` pair and position.

<img src="docs/screenshots/lexer.png" alt="Token table" width="49%"> <img src="docs/screenshots/token-stream.png" alt="Token stream" width="49%">

### G · Grammar analysis and LL(1) transformation
Left recursion and common prefixes are removed step by step, and the transformed grammar is shown alongside its FIRST / FOLLOW sets.

<img src="docs/screenshots/grammar-ll1.png" alt="LL(1) transformation" width="900">

### 03 · LL(1) predictive parser
The parsing table `M[A, a]` (hover a cell for the production it applies), plus a stack/input/action trace with Play, Step, First and Last controls.

<img src="docs/screenshots/ll1-table.png" alt="LL(1) parsing table" width="49%"> <img src="docs/screenshots/ll1-trace.png" alt="LL(1) parsing trace" width="49%">

**NFA and DFA.** The NFA tab draws the predictive parser's transition diagrams, one per non-terminal. Each state is a dotted item such as `E → T • E'`, and ε-moves lead into each alternative. The DFA tab makes them deterministic by subset construction: each state lists the NFA states it contains, and each move out of a start state is labelled with the look-ahead tokens that select it (the same entries as the LL(1) table).

<img src="docs/screenshots/ll1-nfa.png" alt="LL(1) transition-diagram NFA" width="49%"> <img src="docs/screenshots/ll1-dfa.png" alt="LL(1) DFA" width="49%">

### 04 · Canonical LR(1) parser
Each LR(1) state is a compact tile; hover it to see the full item set, or click to expand it. The ACTION / GOTO table explains `sN`, `rN` and `goto` in its tooltips.

<img src="docs/screenshots/lr1-states.png" alt="Canonical LR(1) collection" width="49%"> <img src="docs/screenshots/lr1-table.png" alt="ACTION / GOTO table" width="49%">

**NFA and DFA.** The NFA tab has one state per LR(1) item `[A → α • β , a]`. Shifting the dot is a move on a symbol, and closure is the dashed ε-moves. The DFA tab is the canonical collection drawn as a textbook diagram: each box lists all of its items (look-aheads written as `{ $ + - }`), right-angled arrows are the gotos, and the accepting state has a `$ → accept` arrow. States are numbered the textbook way (I1 = goto(I0, E), I2 = goto(I0, T), …). Hover a state to highlight its moves.

<img src="docs/screenshots/lr1-nfa.png" alt="NFA of LR(1) items" width="49%"> <img src="docs/screenshots/lr1-dfa.png" alt="DFA of LR(1) item sets" width="49%">

Parse trees are drawn with a tidy layout. You can zoom, fit to width, watch the tree grow node by node, or save it as a PNG.

<img src="docs/screenshots/parse-tree.png" alt="Parse tree" width="900">

### 05 · Semantic analysis (syntax-directed translation)
The annotated parse tree shows the attribute values computed at every node, such as `type`, `place`, `val`, the inherited `in` attribute, and `pairs` / `depth` for parentheses.

<img src="docs/screenshots/annotated-tree.png" alt="Annotated parse tree" width="900">

### 06 · 07 · 08 · Intermediate code, optimization, target code

<img src="docs/screenshots/tac.png" alt="Three-address code" width="49%"> <img src="docs/screenshots/optimization.png" alt="Optimization before / after" width="49%">

<img src="docs/screenshots/codegen.png" alt="Generated assembly" width="900">

## Grammars

Pick a grammar from the dropdown, or edit the text directly in the **Grammar** tab (`A -> α | β`, `ε` or `eps` for empty, `#` for comments).

| Grammar | Productions |
|---|---|
| **Arithmetic expressions** | `E → E + T \| E - T \| T`  `T → T * F \| T / F \| F`  `F → ( E ) \| id \| num` |
| **Balanced parentheses** | `S → ( S ) S \| ε` |
| **Variable declarations** | `D → Type L ;`  `Type → int \| float \| char`  `L → L , id \| id` |
| **Mini-C program** (default) | a statement list combining all three: declarations, assignments and parenthesis groups |

The LL(1) parser works on the automatically transformed grammar (for example `E → T E'`, `E' → + T E' | ε`). The LR(1) parser works on the original grammar, augmented with `S' → S`.

## Error handling

Any input is accepted, valid or not. Compilation stops at the phase that fails, every later phase is marked as skipped, and the error is underlined in the editor. Clicking a message in **Problems** jumps to that spot.

<img src="docs/screenshots/error-syntax.png" alt="Syntax error" width="49%"> <img src="docs/screenshots/error-semantic.png" alt="Semantic error" width="49%">

| Kind | Examples |
|---|---|
| Lexical | illegal character `@`, malformed number `12abc`, unterminated comment, integer literal out of range |
| Syntax | missing operand `a + * b`, unbalanced `((`, bad declaration `int , x;`, with the tokens that were expected |
| Semantic | undeclared variable, redeclaration, `char` in arithmetic, `float → int` loss of precision (a warning), division by a constant zero |
| Grammar | missing `->`, ambiguous or non-LL(1) grammars (conflicts are shown in red), cyclic grammars |

## Light and dark themes

Toggle with the switch in the title bar or **Ctrl + T**. The app animates the switch with a circular reveal and remembers your choice.

<img src="docs/screenshots/dashboard-light.png" alt="Light theme" width="900">

## Using the app

| Shortcut | Action |
|---|---|
| `F5` | Compile |
| `Ctrl + B` | Show / hide the sidebar |
| `Ctrl + E` | Show / hide the editor |
| `Ctrl + J` | Show / hide the Problems panel |
| `Ctrl + T` | Switch light / dark theme |
| `Ctrl + O` / `Ctrl + S` | Open / save a source or grammar file |
| `Ctrl + mouse wheel` | Zoom parse trees |

The pages keep the main facts visible and put the rest behind hover. Numbers with a dotted underline and **(i)** icons show explanations and legends, and sections such as *Phase details* expand when clicked.

## How it's built

```
src/
  CompilerCore/              class library: all compiler logic, no UI
    Lexing/                  Token, Lexer (hand-written scanner), SymbolTable
    Grammar/                 Grammar parser, FIRST/FOLLOW, left-recursion removal + left factoring, presets
    Parsing/                 LL(1) table + parser, canonical LR(1) collection + parser, parse trees
    Semantic/                SDT scheme, attribute evaluation, type checking
    IR/                      three-address code, optimizer, register-based code generator
    Pipeline/                runs the phases in order and collects per-phase results and errors
  CompilerStudio/            WPF desktop app
    Controls/                theme engine, virtualized tables, parse-tree renderer, syntax highlighting
    Themes/                  control styles
    Fonts/                   Inter and JetBrains Mono (SIL Open Font License)
tests/SmokeTest/             runs every built-in test case through all phases and checks the results
```

- **No parser generators.** The scanner, FIRST/FOLLOW, the grammar transformations, both parsing tables and the parsers are all hand-written.
- **The compiler and the UI are separate.** `CompilerCore` has no UI dependency. The app runs the pipeline on a background thread and recompiles about half a second after you stop typing.
- **Only one NuGet package:** [AvalonEdit](https://github.com/icsharpcode/AvalonEdit) for the code editor. Everything else (theme, tables, tree drawing, animations) is written by hand.

## Testing

```powershell
.\test.ps1
```

The smoke test runs every valid and invalid sample of every grammar through the whole pipeline. It checks that each one passes, or fails at the expected phase with the expected error. It also includes regression checks for edge cases: deep nesting, very long programs, int/float mixing in the optimizer, cyclic grammars and reserved names. The automata are checked too: a separate from-scratch LR(1) construction must produce exactly the same item sets and gotos, subset construction of the item NFA must give back the canonical collection, and the LL(1) DFA's look-ahead labels must equal the LL(1) table.

During development the compiler was also checked against independent implementations:
- Accepting or rejecting about 13,000 random strings over 17 grammars, compared with an Earley recogniser.
- Thousands of random programs evaluated four ways (source semantics, unoptimised TAC, optimised TAC, and an interpreter for the generated assembly), including programs that spill registers.

## Performance

- **Compiling:** a typical program compiles in about 15 ms. A 1,000-line program takes about 0.7 s, on a background thread so the window never freezes.
- **Opening pages:** long token tables, symbol tables and parser traces are virtualized (only the visible rows exist). Large parse trees only draw the part on screen. Every page opens in under 0.3 s, even for a 1,000-line program.
- **When idle:** CPU use is 0%. Animations run only when something happens, such as a compile or a theme switch.

## Course requirements

| Requirement | Where |
|---|---|
| Lexer and symbol table | pages 01 and 02 · `Lexing/Lexer.cs`, `Lexing/SymbolTable.cs` |
| LL(1) parser | pages G and 03 · `Grammar/*.cs`, `Parsing/LL1Parser.cs` |
| LR(1) parser | page 04 · `Parsing/LR1Parser.cs` |
| Semantic analyzer / SDT | page 05 · `Semantic/SemanticAnalyzer.cs` |
| Code optimization | pages 06 and 07 · `IR/Tac.cs`, `IR/Optimizer.cs` |
| Code generation | page 08 · `IR/CodeGenerator.cs` |
| Three grammars through every phase | Grammar dropdown; the *Mini-C program* preset combines all three |
| Any valid or invalid input | the *Test case* dropdown has valid and invalid samples for each grammar, or type your own |

---

<div align="center">
Built as the Compiler Construction lab final project.
</div>
