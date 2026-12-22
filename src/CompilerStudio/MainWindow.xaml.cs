using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using CompilerCore.Grammars;
using CompilerCore.Lexing;
using CompilerCore.Pipeline;
using CompilerStudio.Controls;
using Microsoft.Win32;
using static CompilerStudio.Controls.Ui;

namespace CompilerStudio;

public enum Page { Dashboard, Lexer, Symbols, Grammar, LL1, LR1, Semantic, Tac, Opt, Gen }

public partial class MainWindow : Window
{
    private sealed record NavDef(Page Page, string Number, string Title, string? Phase, string? Section = null);

    private static readonly NavDef[] NavDefs =
    {
        new(Page.Dashboard, "◆", "Pipeline Overview", null, "OVERVIEW"),
        new(Page.Lexer, "01", "Lexical Analysis", CompilerPipeline.PLexer, "ANALYSIS · FRONT END"),
        new(Page.Symbols, "02", "Symbol Table", CompilerPipeline.PSymbols),
        new(Page.Grammar, "G", "Grammar & Sets", null),
        new(Page.LL1, "03", "LL(1) Parser", CompilerPipeline.PLL1),
        new(Page.LR1, "04", "LR(1) Parser", CompilerPipeline.PLR1),
        new(Page.Semantic, "05", "Semantic Analysis", CompilerPipeline.PSemantic),
        new(Page.Tac, "06", "Intermediate Code", CompilerPipeline.PTac, "SYNTHESIS · BACK END"),
        new(Page.Opt, "07", "Code Optimization", CompilerPipeline.POpt),
        new(Page.Gen, "08", "Code Generation", CompilerPipeline.PGen),
    };

    private readonly Dictionary<Page, RadioButton> _nav = new();
    private readonly Dictionary<Page, Ellipse> _dots = new();
    private readonly Dictionary<Page, int> _innerTab = new();
    private readonly DispatcherTimer _debounce;
    private readonly ErrorMarkerRenderer _markers;
    private CompileResult? _result;
    private TimeSpan _lastElapsed;
    private Page _page = Page.Dashboard;
    private int _version;
    private bool _loading;
    private string? _currentFile;

    public MainWindow()
    {
        InitializeComponent();

        SetupEditor(SourceEditor, Highlighting.MiniC);
        SetupEditor(GrammarEditor, Highlighting.Grammar);
        _markers = new ErrorMarkerRenderer(SourceEditor.TextArea.TextView);
        SourceEditor.TextArea.TextView.BackgroundRenderers.Add(_markers);

        SourceEditor.TextChanged += (_, _) => { if (!_loading) MarkDirty(true); ScheduleCompile(); };
        SourceInitialized += (_, _) => ApplyNativeChrome();
        BuildKeyHints();
        InitTheme();
        GrammarEditor.TextChanged += (_, _) => ScheduleCompile();
        SourceEditor.TextArea.Caret.PositionChanged += (_, _) => UpdateCaret();

        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _debounce.Tick += async (_, _) => { _debounce.Stop(); await CompileAsync(); };

        // small laptop screens (e.g. 1366×768): start maximized with a tighter layout
        var wa = SystemParameters.WorkArea;
        if (wa.Width < 1600 || wa.Height < 940)
        {
            Width = Math.Min(Width, wa.Width);
            Height = Math.Min(Height, wa.Height);
            WindowState = WindowState.Maximized;
            RootBorder.Margin = new Thickness(7);
            MaxButton.Content = "\uE923";
            if (wa.Width < 1500)
            {
                EditorColumn.Width = new GridLength(370);
                PresetCombo.Width = 235;
                SampleCombo.Width = 235;
            }
            if (wa.Height < 860) ConsoleRowDef.Height = new GridLength(130);
        }

        BuildNav();
        PreviewKeyDown += OnPreviewKeyDown;
        StateChanged += (_, _) =>
        {
            RootBorder.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            MaxButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        };

        _loading = true;
        foreach (var p in Presets.All) PresetCombo.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p, ToolTip = p.Description });
        _loading = false;
        PresetCombo.SelectedIndex = 0;
        UpdateCaret();
    }

    // ---------------------------------------------------------------- editors

    private static void SetupEditor(ICSharpCode.AvalonEdit.TextEditor ed, ICSharpCode.AvalonEdit.Highlighting.IHighlightingDefinition hl)
    {
        ed.SyntaxHighlighting = hl;
        ed.Options.ConvertTabsToSpaces = true;
        ed.Options.IndentationSize = 4;
        ed.Options.HighlightCurrentLine = true;
        ed.Options.EnableHyperlinks = false;
        ed.TextArea.SelectionForeground = null;
        ed.TextArea.SelectionBorder = null;
        ed.TextArea.SelectionCornerRadius = 3;
        ApplyEditorColors(ed);
    }

    private void UpdateCaret()
    {
        var c = SourceEditor.TextArea.Caret;
        CaretInfo.Text = $"Ln {c.Line}, Col {c.Column}";
    }

    private void ScheduleCompile()
    {
        if (_loading) return;
        if (LiveCheck.IsChecked == true)
        {
            _debounce.Stop();
            _debounce.Start();
            SetStatus("Editing…", B("TextFaint"));
        }
    }

    // ---------------------------------------------------------------- navigation

    private void BuildNav()
    {
        foreach (var d in NavDefs)
        {
            if (d.Section != null)
            {
                var lbl = Txt(d.Section, 10.5, B("TextFaint"), bold: true);
                lbl.Margin = new Thickness(20, NavPanel.Children.Count == 0 ? 0 : 14, 0, 6);
                NavPanel.Children.Add(lbl);
                _navSections.Add(lbl);
                // thin divider shown instead of the label when the sidebar is collapsed
                var div = new Border { Height = 1, Background = B("Line"), Margin = new Thickness(14, NavPanel.Children.Count == 1 ? 0 : 10, 14, 8), Visibility = Visibility.Collapsed };
                NavPanel.Children.Add(div);
                _navDividers.Add(div);
            }
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var badge = new Border
            {
                Width = 26, Height = 22, CornerRadius = new CornerRadius(6), Background = B("Bg3"), Margin = new Thickness(0, 0, 10, 0),
                BorderThickness = new Thickness(0), BorderBrush = Brushes.Transparent,
                Child = new TextBlock { Text = d.Number, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = B("TextDim"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontFamily = MonoFont }
            };
            g.Children.Add(badge);
            var title = new TextBlock { Text = d.Title, VerticalAlignment = VerticalAlignment.Center };
            title.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(RadioButton), 1) });
            Grid.SetColumn(title, 1);
            g.Children.Add(title);
            var dot = new Ellipse { Width = 8, Height = 8, Fill = B("Bg4"), VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(dot, 2);
            g.Children.Add(dot);
            _dots[d.Page] = dot;
            _navTitles.Add(title);
            _navBadges[d.Page] = badge;

            var rb = new RadioButton { Style = (Style)FindResource("NavItem"), Content = g, GroupName = "nav", Tag = d.Page, ToolTip = d.Title };
            ToolTipService.SetIsEnabled(rb, false);
            rb.Checked += (_, _) => Navigate(d.Page);
            _nav[d.Page] = rb;
            NavPanel.Children.Add(rb);
        }
        _nav[Page.Dashboard].IsChecked = true;
    }

    public void Navigate(Page page)
    {
        _page = page;
        // checking the sidebar item raises Checked, which navigates (and renders) again; render only once
        if (_nav[page].IsChecked != true) { _nav[page].IsChecked = true; if (_page == page) return; }
        RenderPage();
    }

    // ---------------------------------------------------------------- presets / samples

    private GrammarPreset? CurrentPreset => (PresetCombo.SelectedItem as ComboBoxItem)?.Tag as GrammarPreset;

    /// <summary>The preset whose grammar was compiled, or null once the grammar has been edited by hand.</summary>
    private GrammarPreset? CompiledPreset => CurrentPreset is { } p && _result != null &&
        Norm(p.Text) == Norm(_result.GrammarText) ? p : null;
    private static string Norm(string s) => string.Join("\n", s.Replace("\r", "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0));

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || CurrentPreset is not { } p) return;
        _loading = true;
        GrammarEditor.Text = p.Text;
        SourceEditor.Text = p.DefaultSource;
        _currentFile = null;
        FillSamples(p);
        _loading = false;
        _dirty = false;
        UpdateFileStatus();
        _ = CompileAsync();
    }

    private void FillSamples(GrammarPreset p)
    {
        SampleCombo.Items.Clear();
        SampleCombo.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = "Load a test case…", FontSize = 12.5, Foreground = B("TextDim"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center }, Tag = null });
        foreach (var s in Presets.Samples.Where(s => s.Grammar == p.Name))
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(Txt(s.Valid ? "VALID" : "INVALID", 10, s.Valid ? B("Success") : B("Error"), bold: true));
            var name = s.Name.TrimStart('✔', '✖', ' ');
            var t = Txt(name, 12.5);
            t.Margin = new Thickness(8, 0, 0, 0);
            sp.Children.Add(t);
            SampleCombo.Items.Add(new ComboBoxItem { Content = sp, Tag = s });
        }
        SampleCombo.SelectedIndex = 0;
    }

    private void SampleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || (SampleCombo.SelectedItem as ComboBoxItem)?.Tag is not SampleProgram s) return;
        _loading = true;
        SourceEditor.Text = s.Source;
        _loading = false;
        _dirty = false;
        UpdateFileStatus();
        EditorTabs.SelectedIndex = 0;
        _ = CompileAsync();
    }

    // ---------------------------------------------------------------- compile

    private async void Compile_Click(object sender, RoutedEventArgs e) => await CompileAsync();

    private async Task CompileAsync()
    {
        _debounce.Stop();
        int ver = ++_version;
        string src = SourceEditor.Text, gram = GrammarEditor.Text;
        SetStatus("Compiling…", B("Accent"));
        var sw = Stopwatch.StartNew();
        CompileResult r;
        try
        {
            r = await Task.Run(() => CompilerPipeline.Run(src, gram));
        }
        catch (Exception ex)
        {
            SetStatus("Internal error: " + ex.Message, B("Error"));
            return;
        }
        sw.Stop();
        if (ver != _version) return;
        _result = r;
        _lastElapsed = sw.Elapsed;
        UpdateChrome();
        RenderPage();
    }

    private void SetStatus(string text, Brush dot)
    {
        StatusText.Text = text;
        StatusDot.Fill = dot;
    }

    private static Brush StatusBrush(PhaseStatus s) => s switch
    {
        PhaseStatus.Success => B("Success"),
        PhaseStatus.Warning => B("Warning"),
        PhaseStatus.Failed => B("Error"),
        PhaseStatus.Skipped => B("TextFaint"),
        _ => B("Bg4")
    };

    private void UpdateChrome()
    {
        var r = _result!;
        foreach (var d in NavDefs)
        {
            PhaseStatus st = d.Phase != null ? r.Phase(d.Phase).Status
                : d.Page == Page.Grammar ? (r.GrammarError != null ? PhaseStatus.Failed : (r.LL1?.IsLL1 == false || r.LR1?.IsLR1 == false) ? PhaseStatus.Warning : PhaseStatus.Success)
                : r.Success ? PhaseStatus.Success : PhaseStatus.Failed;
            _dots[d.Page].Fill = StatusBrush(st);
            _navBadges[d.Page].BorderBrush = st is PhaseStatus.NotRun or PhaseStatus.Skipped ? Brushes.Transparent : Soft(StatusBrush(st), 0x99);
            _dots[d.Page].ToolTip = d.Phase != null ? $"{st}: {r.Phase(d.Phase).Summary}" : st.ToString();
        }

        int passed = r.Phases.Count(p => p.Status is PhaseStatus.Success or PhaseStatus.Warning);
        double track = ((FrameworkElement)SideProgress.Parent).ActualWidth;
        SideProgress.Width = Math.Max(0, track > 0 ? track : 180) * passed / r.Phases.Count;
        var failed = r.Phases.FirstOrDefault(p => p.Status == PhaseStatus.Failed);
        if (failed == null)
        {
            SideResult.Text = $"✓ Compiled  ·  {passed}/{r.Phases.Count}  ·  {_lastElapsed.TotalMilliseconds:0} ms";
            SideResult.Foreground = B("Success");
            SideResultSub.Text = $"{passed}/{r.Phases.Count} phases passed · {_lastElapsed.TotalMilliseconds:0} ms";
            SideProgress.Background = B("AccentGradientH");
            SideResultCard.Background = B("HeroSuccess");
            SideResultCard.BorderBrush = B("HeroSuccessBorder");
        }
        else
        {
            SideResult.Text = $"✕ Failed at {failed.Name}  ·  {passed}/{r.Phases.Count}";
            SideResult.Foreground = B("Error");
            SideResultSub.Text = $"{passed}/{r.Phases.Count} phases passed";
            SideProgress.Background = B("Error");
            SideResultCard.Background = B("HeroFail");
            SideResultCard.BorderBrush = B("HeroFailBorder");
        }
        SideResultCard.ToolTip = failed == null
            ? $"Compiled successfully — {passed} of {r.Phases.Count} phases passed in {_lastElapsed.TotalMilliseconds:0.0} ms"
            : $"Compilation failed at {failed.Name} — {passed} of {r.Phases.Count} phases passed. {failed.Summary}";
        TintAurora(animate: true);

        int errors = r.AllMessages.Count(m => !m.IsWarning);
        int warns = r.AllMessages.Count(m => m.IsWarning);
        ErrCount.Text = $"{errors} error{(errors == 1 ? "" : "s")}";
        WarnCount.Text = $"{warns} warning{(warns == 1 ? "" : "s")}";
        NoProblemsPill.Visibility = errors + warns == 0 ? Visibility.Visible : Visibility.Collapsed;
        ErrCountBadge.Visibility = errors > 0 ? Visibility.Visible : Visibility.Collapsed;
        WarnCountBadge.Visibility = warns > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConsoleHint.Visibility = errors + warns > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!_consoleUserSet) SetConsole(collapse: errors + warns == 0);
        SetStatus(failed == null
                ? $"Compilation succeeded in {_lastElapsed.TotalMilliseconds:0.0} ms"
                : $"Compilation failed at {failed.Name} — {errors} error(s)",
            failed == null ? B("Success") : B("Error"));
        StatusRight.Text = _currentFile != null ? System.IO.Path.GetFileName(_currentFile) : "untitled.mc";
        StatusRight.ToolTip = $"{CompiledPreset?.Name ?? "Custom grammar"}  ·  {r.Lex?.Tokens.Count - 1 ?? 0} tokens  ·  UTF-8";

        // editor markers
        _markers.Markers.Clear();
        foreach (var m in r.AllMessages.Where(m => m.Offset >= 0 && m.Phase != "Grammar"))
            _markers.Markers.Add(new ErrorMarkerRenderer.Marker(m.Offset, m.Length, m.IsWarning, m.Message));
        _markers.HighlightLine = -1;
        _markers.Refresh();

        BuildConsole();
    }

    private void BuildConsole()
    {
        ConsolePanel.Children.Clear();
        var r = _result!;
        if (r.AllMessages.Count == 0)
        {
            ConsolePanel.Children.Add(ConsoleRow("\uE73E", B("Success"), "Build", "All phases completed without errors or warnings.", "", null));
        }
        // errors first (in phase order), then warnings
        foreach (var m in r.AllMessages.OrderBy(m => m.IsWarning).ThenBy(m => Array.IndexOf(CompilerPipeline.PhaseNames, PhaseOf(m.Phase))))
            ConsolePanel.Children.Add(ConsoleRow(m.IsWarning ? "\uE7BA" : "\uE783", m.IsWarning ? B("Warning") : B("Error"), m.Phase, m.Message, m.Location, m));

        var sep = Txt("PHASE LOG", 10, B("TextFaint"), bold: true);
        sep.Margin = new Thickness(8, 10, 0, 4);
        ConsolePanel.Children.Add(sep);
        foreach (var p in r.Phases)
        {
            string glyph = p.Status switch { PhaseStatus.Success => "\uE73E", PhaseStatus.Warning => "\uE7BA", PhaseStatus.Failed => "\uE711", _ => "\uE738" };
            var row = ConsoleRow(glyph, StatusBrush(p.Status), p.Name, p.Summary, p.Milliseconds > 0 ? $"{p.Milliseconds:0.00} ms" : "", null, dim: true);
            ConsolePanel.Children.Add(row);
        }
    }

    private static string PhaseOf(string phase) => phase switch
    {
        "Lexer" => CompilerPipeline.PLexer,
        "Semantic" => CompilerPipeline.PSemantic,
        _ => phase
    };

    private FrameworkElement ConsoleRow(string glyph, Brush color, string phase, string message, string loc, CompilerError? err, bool dim = false)
    {
        var g = new Grid { Margin = new Thickness(0, 1, 0, 1) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(150) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.Children.Add(Icon(glyph, 12, color));
        var ph = Txt(phase, 11.5, dim ? B("TextFaint") : B("TextDim"), bold: true);
        Grid.SetColumn(ph, 1);
        g.Children.Add(ph);
        var msg = Txt(message, 12.5, dim ? B("TextDim") : B("Text"));
        msg.TextTrimming = TextTrimming.CharacterEllipsis;
        msg.ToolTip = message;
        Grid.SetColumn(msg, 2);
        g.Children.Add(msg);
        var l = Txt(loc, 11.5, B("TextFaint"), mono: true);
        l.Margin = new Thickness(12, 0, 4, 0);
        Grid.SetColumn(l, 3);
        g.Children.Add(l);

        var b = new Border { Child = g, Padding = new Thickness(8, 4, 8, 4), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent };
        if (err != null)
        {
            b.Cursor = Cursors.Hand;
            b.MouseEnter += (_, _) => b.Background = B("Bg3");
            b.MouseLeave += (_, _) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (_, _) => JumpTo(err);
        }
        return b;
    }

    private void JumpTo(CompilerError err)
    {
        if (err.Phase == "Grammar")
        {
            EditorTabs.SelectedIndex = 1;
            var m = System.Text.RegularExpressions.Regex.Match(err.Message, @"line (\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int gl) && gl <= GrammarEditor.Document.LineCount)
            {
                var line = GrammarEditor.Document.GetLineByNumber(gl);
                GrammarEditor.Select(line.Offset, line.Length);
                GrammarEditor.ScrollToLine(gl);
            }
            SetEditor(false);
            GrammarEditor.Focus();
            return;
        }
        SetEditor(false);
        EditorTabs.SelectedIndex = 0;
        if (err.Offset < 0) return;
        int off = Math.Clamp(err.Offset, 0, SourceEditor.Document.TextLength);
        int len = Math.Min(Math.Max(err.Length, 0), SourceEditor.Document.TextLength - off);
        SourceEditor.Select(off, len);
        SourceEditor.TextArea.Caret.Offset = off + len;
        int lineNo = SourceEditor.Document.GetLineByOffset(off).LineNumber;
        SourceEditor.ScrollToLine(lineNo);
        _markers.HighlightLine = lineNo;
        _markers.Refresh();
        SourceEditor.Focus();
    }

    // ---------------------------------------------------------------- window chrome / files / keys

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5) { e.Handled = true; await CompileAsync(); }
        else if (e.Key == Key.O && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Open_Click(this, new RoutedEventArgs()); }
        else if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Save_Click(this, new RoutedEventArgs()); }
        else if (e.Key == Key.B && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; SetSidebar(!_sidebarCollapsed); }
        else if (e.Key == Key.E && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; SetEditor(!_editorCollapsed); }
        else if (e.Key == Key.T && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; ToggleTheme(); }
        else if (e.Key == Key.J && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; _consoleUserSet = true; SetConsole(!_consoleCollapsed); }
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Mini-C source (*.mc;*.txt;*.c)|*.mc;*.txt;*.c|Grammar (*.grammar;*.g)|*.grammar;*.g|All files (*.*)|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        string text;
        try { text = File.ReadAllText(dlg.FileName); }
        catch (Exception ex) { SetStatus("Could not open the file: " + ex.Message, B("Error")); return; }
        string ext = System.IO.Path.GetExtension(dlg.FileName).ToLowerInvariant();
        if (ext is ".grammar" or ".g")
        {
            GrammarEditor.Text = text;
            EditorTabs.SelectedIndex = 1;
        }
        else
        {
            _currentFile = dlg.FileName;
            _loading = true;
            SourceEditor.Text = text;
            _loading = false;
            _dirty = false;
            UpdateFileStatus();
            EditorTabs.SelectedIndex = 0;
        }
        _ = CompileAsync();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        bool grammar = EditorTabs.SelectedIndex == 1;
        var dlg = new SaveFileDialog
        {
            Filter = grammar ? "Grammar (*.grammar)|*.grammar|Text (*.txt)|*.txt" : "Mini-C source (*.mc)|*.mc|Text (*.txt)|*.txt",
            FileName = grammar ? "grammar.grammar" : (_currentFile != null ? System.IO.Path.GetFileName(_currentFile) : "program.mc")
        };
        if (dlg.ShowDialog(this) != true) return;
        try { File.WriteAllText(dlg.FileName, grammar ? GrammarEditor.Text : SourceEditor.Text); }
        catch (Exception ex) { SetStatus("Could not save the file: " + ex.Message, B("Error")); return; }
        if (!grammar)
        {
            _currentFile = dlg.FileName;
            _dirty = false;
            UpdateFileStatus();
        }
        SetStatus("Saved " + dlg.FileName, B("Success"));
    }
}
