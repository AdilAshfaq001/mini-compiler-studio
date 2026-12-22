using CompilerCore.Grammars;
using CompilerCore.Lexing;

namespace CompilerCore.Parsing;

public sealed class ParseTreeNode
{
    public string Symbol { get; }
    public bool IsTerminal { get; }
    public Token? Token { get; set; }
    public Production? Production { get; set; }
    public List<ParseTreeNode> Children { get; } = new();
    public ParseTreeNode? Parent { get; set; }

    /// <summary>Attributes computed by the semantic analyzer (annotated parse tree).</summary>
    public Dictionary<string, string> Attributes { get; } = new();

    /// <summary>True when the node is a placeholder for a symbol popped by error recovery.</summary>
    public bool IsError { get; set; }

    public ParseTreeNode(string symbol, bool isTerminal, Token? token = null)
    {
        Symbol = symbol;
        IsTerminal = isTerminal;
        Token = token;
    }

    public bool IsEpsilon => Symbol == Grammar.Epsilon;

    public string Label => IsTerminal && Token != null && Token.Lexeme != Symbol && !IsEpsilon
        ? $"{Symbol}\n{Token.Lexeme}"
        : Symbol;

    public void Add(ParseTreeNode child)
    {
        child.Parent = this;
        Children.Add(child);
    }

    public IEnumerable<ParseTreeNode> Descendants()
    {
        // iterative pre-order walk: deep trees (thousands of nested parentheses) must not recurse
        var stack = new Stack<ParseTreeNode>();
        stack.Push(this);
        while (stack.Count > 0)
        {
            var n = stack.Pop();
            yield return n;
            for (int i = n.Children.Count - 1; i >= 0; i--) stack.Push(n.Children[i]);
        }
    }

    public int Count() => Descendants().Count();
}

public sealed class ParseStep
{
    public int Number { get; set; }
    public string Stack { get; set; } = "";
    public string Symbols { get; set; } = "";
    public string Input { get; set; } = "";
    public string Action { get; set; } = "";
    public bool IsError { get; set; }
    public bool IsAccept { get; set; }
}
