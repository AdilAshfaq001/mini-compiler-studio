using System.IO;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace CompilerStudio.Controls;

/// <summary>Syntax colouring definitions for the source, grammar and assembly editors.</summary>
public static class Highlighting
{
    private static readonly Dictionary<(string, bool), IHighlightingDefinition> Cache = new();

    public static IHighlightingDefinition MiniC => Get("MiniC", MiniCX);
    public static IHighlightingDefinition Grammar => Get("Grammar", GrammarX);
    public static IHighlightingDefinition Asm => Get("Asm", AsmX);

    private static IHighlightingDefinition Get(string name, string template)
    {
        if (Cache.TryGetValue((name, Theme.IsLight), out var d)) return d;
        string x = template;
        foreach (var (k, v) in Theme.SyntaxColors) x = x.Replace("{" + k + "}", v);
        return Cache[(name, Theme.IsLight)] = Load(x);
    }

    private static IHighlightingDefinition Load(string xshd)
    {
        using var reader = XmlReader.Create(new StringReader(xshd));
        return HighlightingLoader.Load(reader, HighlightingManager.Instance);
    }

    private const string MiniCX = """
        <SyntaxDefinition name="MiniC" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="{Comment}" fontStyle="italic" />
          <Color name="Keyword" foreground="{Keyword}" fontWeight="bold" />
          <Color name="Number" foreground="{Number}" />
          <Color name="Char" foreground="{Char}" />
          <Color name="Operator" foreground="{Operator}" />
          <Color name="Paren" foreground="{Paren}" fontWeight="bold" />
          <Color name="Punct" foreground="{Punct}" />
          <RuleSet>
            <Span color="Comment" begin="//" />
            <Span color="Comment" multiline="true" begin="/\*" end="\*/" />
            <Span color="Char" begin="'" end="'" />
            <Keywords color="Keyword"><Word>int</Word><Word>float</Word><Word>char</Word></Keywords>
            <Rule color="Number">\b\d+(\.\d+)?\b</Rule>
            <Rule color="Operator">[+\-*/=]</Rule>
            <Rule color="Paren">[()]</Rule>
            <Rule color="Punct">[;,]</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string GrammarX = """
        <SyntaxDefinition name="Grammar" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="{Comment}" fontStyle="italic" />
          <Color name="Arrow" foreground="{Operator}" fontWeight="bold" />
          <Color name="Bar" foreground="{Keyword}" fontWeight="bold" />
          <Color name="Eps" foreground="{Eps}" />
          <Color name="NonTerminal" foreground="{NonTerminal}" fontWeight="bold" />
          <Color name="Terminal" foreground="{Terminal}" />
          <RuleSet>
            <Span color="Comment" begin="\#" />
            <Span color="Comment" begin="//" />
            <Rule color="Arrow">-&gt;|→|::=</Rule>
            <Rule color="Bar">\|</Rule>
            <Rule color="Eps">ε|\beps\b|\bepsilon\b</Rule>
            <Rule color="NonTerminal">\b[A-Z][A-Za-z0-9_]*'*</Rule>
            <Rule color="Terminal">[^\s|]+</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;

    private const string AsmX = """
        <SyntaxDefinition name="Asm" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="{Comment}" fontStyle="italic" />
          <Color name="Directive" foreground="{Keyword}" fontWeight="bold" />
          <Color name="Op" foreground="{Operator}" fontWeight="bold" />
          <Color name="Reg" foreground="{Paren}" />
          <Color name="Imm" foreground="{Number}" />
          <Color name="Label" foreground="{Terminal}" />
          <RuleSet>
            <Span color="Comment" begin=";" />
            <Rule color="Directive">\.[A-Z]+|\bD[WBD]\b</Rule>
            <Rule color="Label">^\s*[A-Za-z_][A-Za-z0-9_]*:</Rule>
            <Rule color="Op">\b(MOV|ADDF?|SUBF?|MULF?|DIVF?|HALT)\b</Rule>
            <Rule color="Reg">\bR[0-9]\b</Rule>
            <Rule color="Imm">\#[0-9.'A-Za-z]+|\b[0-9]+(\.[0-9]+)?\b</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;
}
