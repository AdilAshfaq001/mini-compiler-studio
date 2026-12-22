namespace CompilerCore.Grammars;

public sealed record GrammarPreset(string Name, string Description, string Text, string DefaultSource);

public sealed record SampleProgram(string Name, string Grammar, bool Valid, string Source, string ExpectedFailPhase = "");

public static class Presets
{
    public static readonly GrammarPreset Program = new(
        "Mini-C Program (all 3)",
        "Statements combining variable declarations, arithmetic assignments and balanced-parentheses checks.",
        """
        # Mini-C program = list of statements
        Program  -> StmtList
        StmtList -> Stmt StmtList | ε
        Stmt     -> Decl | Assign | ParenStmt

        # Grammar 3: declaration of variables
        Decl   -> Type IdList ;
        Type   -> int | float | char
        IdList -> IdList , id | id

        # Grammar 1: arithmetic operations
        Assign -> id = E ;
        E -> E + T | E - T | T
        T -> T * F | T / F | F
        F -> ( E ) | id | num

        # Grammar 2: balanced parentheses
        ParenStmt -> B ;
        B -> ( B ) B | ε
        """,
        """
        // Mini-C: all three grammars together
        int a, b, c, n;     // declarations
        float rate;

        a = 10;             // arithmetic
        b = a * 2 + n;
        c = (a + b) * (a + b) - 4 / 2;
        rate = c * 1 + 0;

        (()(()));           // parentheses
        """);

    public static readonly GrammarPreset Arithmetic = new(
        "G1 – Arithmetic Expressions",
        "Classic left-recursive expression grammar with + - * / and parentheses.",
        """
        E -> E + T | E - T | T
        T -> T * F | T / F | F
        F -> ( E ) | id | num
        """,
        "(a + b) * c - 8 / 4 + 2 * 3");

    public static readonly GrammarPreset Parentheses = new(
        "G2 – Balanced Parentheses",
        "Strings of correctly nested and matched parentheses.",
        """
        S -> ( S ) S | ε
        """,
        "( ( ) ( ( ) ) ) ( )");

    public static readonly GrammarPreset Declarations = new(
        "G3 – Variable Declarations",
        "One or more C-style declarations: type followed by a comma separated identifier list.",
        """
        DeclList -> Decl DeclList | Decl
        Decl -> Type L ;
        Type -> int | float | char
        L -> L , id | id
        """,
        """
        int x, y, z;
        float average;
        char grade;
        """);

    public static IReadOnlyList<GrammarPreset> All { get; } = new[] { Program, Arithmetic, Parentheses, Declarations };

    public static IReadOnlyList<SampleProgram> Samples { get; } = new[]
    {
        // ---- Program grammar ----
        new SampleProgram("✔ Full program", Program.Name, true, Program.DefaultSource),
        new SampleProgram("✔ Optimisation showcase", Program.Name, true,
            """
            int a, b, x, y, z;
            x = (a + b) * (a + b);   // common sub-expression
            y = x * 1 + 0;           // algebraic identities
            z = 4 * 5 - 2 * 3;       // constant folding
            z = y + z;               // propagation
            """),
        new SampleProgram("✖ Lexical error (illegal char)", Program.Name, false,
            """
            int a, b;
            a = b @ 5;
            """, "Lexer"),
        new SampleProgram("✖ Lexical error (12abc)", Program.Name, false,
            """
            int 12abc;
            """, "Lexer"),
        new SampleProgram("✖ Syntax error (missing operand)", Program.Name, false,
            """
            int a, b;
            a = (b + ;
            """, "Parser"),
        new SampleProgram("✖ Syntax error (unbalanced)", Program.Name, false,
            """
            int a;
            (()(();
            """, "Parser"),
        new SampleProgram("✖ Syntax error (bad declaration)", Program.Name, false,
            """
            int , x;
            """, "Parser"),
        new SampleProgram("✖ Semantic: undeclared variable", Program.Name, false,
            """
            int a;
            a = z + 5;
            """, "Semantic"),
        new SampleProgram("✖ Semantic: redeclaration", Program.Name, false,
            """
            int a;
            float a;
            a = 1;
            """, "Semantic"),
        new SampleProgram("✖ Semantic: type mismatch", Program.Name, false,
            """
            char c;
            int n;
            c = 'x';
            n = c * 2;
            """, "Semantic"),
        new SampleProgram("✖ Semantic: divide by zero", Program.Name, false,
            """
            int a;
            a = 10 / (5 - 5);
            """, "Semantic"),

        // ---- Arithmetic ----
        new SampleProgram("✔ Expression", Arithmetic.Name, true, Arithmetic.DefaultSource),
        new SampleProgram("✔ Constant expression", Arithmetic.Name, true, "(2 + 3) * 4 - 6 / 2"),
        new SampleProgram("✖ Missing operand", Arithmetic.Name, false, "a + * b", "Parser"),
        new SampleProgram("✖ Missing ')'", Arithmetic.Name, false, "(a + b * c", "Parser"),

        // ---- Parentheses ----
        new SampleProgram("✔ Nested parentheses", Parentheses.Name, true, Parentheses.DefaultSource),
        new SampleProgram("✔ Empty string (ε)", Parentheses.Name, true, ""),
        new SampleProgram("✖ Extra ')'", Parentheses.Name, false, "( ) )", "Parser"),
        new SampleProgram("✖ Unclosed '('", Parentheses.Name, false, "( ( ( ) )", "Parser"),

        // ---- Declarations ----
        new SampleProgram("✔ Declarations", Declarations.Name, true, Declarations.DefaultSource),
        new SampleProgram("✖ Missing ';'", Declarations.Name, false, "int a, b\nfloat c;", "Parser"),
        new SampleProgram("✖ Trailing comma", Declarations.Name, false, "int a, ;", "Parser"),
        new SampleProgram("✖ Redeclared variable", Declarations.Name, false, "int a;\nchar a;", "Semantic"),
    };
}
