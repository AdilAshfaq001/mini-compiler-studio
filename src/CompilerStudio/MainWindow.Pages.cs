using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using CompilerCore.Grammars;
using CompilerCore.IR;
using CompilerCore.Lexing;
using CompilerCore.Parsing;
using CompilerCore.Pipeline;
using CompilerStudio.Controls;
using Microsoft.Win32;
using static CompilerStudio.Controls.Ui;

namespace CompilerStudio;

public partial class MainWindow
{
    private DispatcherTimer? _playTimer;

    private void RenderPage()
    {
        _playTimer?.Stop();
        FrameworkElement content;
        try
        {
            content = _result == null
                ? Padded(Empty("Press Compile (F5) to run every phase of the compiler.", "\uE768"))
                : _page switch
                {
                    Page.Dashboard => DashboardPage(),
                    Page.Lexer => LexerPage(),
                    Page.Symbols => SymbolsPage(),
                    Page.Grammar => GrammarPage(),
                    Page.LL1 => LL1Page(),
                    Page.LR1 => LR1Page(),
                    Page.Semantic => SemanticPage(),
                    Page.Tac => TacPage(),
                    Page.Opt => OptPage(),
                    _ => GenPage()
                };
        }
        catch (Exception ex)
        {
            content = Padded(Empty("Could not display this page: " + ex.Message, "\uE783"));
        }

        // keep scroll positions only for a live recompile of the same page AND tab (another tab has other scrollers)
        int tab = _innerTab.TryGetValue(_page, out var it) ? it : 0;
        bool samePage = _renderedPage == _page && _renderedTab == tab && PageHost.Content is FrameworkElement;
        var offsets = samePage ? ScrollOffsets((FrameworkElement)PageHost.Content) : null;
        PageHost.Content = content;
        _renderedPage = _page;
        _renderedTab = tab;

        if (offsets != null)
        {
            // live recompile of the same page: keep the reader where they were
            Dispatcher.BeginInvoke(() =>
            {
                var now = ScrollViewers(content).ToList();
                for (int i = 0; i < now.Count && i < offsets.Count; i++)
                {
                    now[i].ScrollToVerticalOffset(offsets[i].V);
                    now[i].ScrollToHorizontalOffset(offsets[i].H);
                }
            }, DispatcherPriority.ContextIdle);
        }
        else
        {
            // navigation: fade + rise
            var tt = new TranslateTransform(0, 10);
            content.RenderTransform = tt;
            content.Opacity = 0;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            content.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = ease });
        }
    }

    private Page? _renderedPage;
    private int _renderedTab = -1;

    private static IEnumerable<ScrollViewer> ScrollViewers(DependencyObject root)
    {
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is ScrollViewer sv) yield return sv;
            foreach (var d in ScrollViewers(c)) yield return d;
        }
    }

    private static List<(double H, double V)> ScrollOffsets(FrameworkElement root) =>
        ScrollViewers(root).Select(s => (s.HorizontalOffset, s.VerticalOffset)).ToList();

    // ================================================================ layout helpers

    private static FrameworkElement Padded(FrameworkElement inner) =>
        new ScrollViewer { Content = new Border { Padding = new Thickness(28, 22, 28, 22), Child = inner }, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    /// <summary>Page with a fixed header area and a segmented tab control that fills the rest.</summary>
    private FrameworkElement TabbedPage(FrameworkElement header, IEnumerable<FrameworkElement> above, params (string Title, Func<FrameworkElement> Build)[] tabs)
    {
        var dp = new DockPanel { Margin = new Thickness(28, 22, 28, 16) };
        var top = new StackPanel();
        top.Children.Add(header);
        foreach (var a in above) top.Children.Add(a);
        DockPanel.SetDock(top, Dock.Top);
        dp.Children.Add(top);

        var tc = new TabControl { Style = (Style)FindResource("SegTabs") };
        foreach (var (title, build) in tabs)
            tc.Items.Add(new TabItem { Header = title, Tag = build });
        var page = _page;
        tc.SelectionChanged += (s, e) =>
        {
            if (e.OriginalSource != tc) return;
            _playTimer?.Stop();
            if (tc.SelectedItem is TabItem ti)
            {
                if (ti.Content == null && ti.Tag is Func<FrameworkElement> f)
                {
                    try { ti.Content = f(); }
                    catch (Exception ex) { ti.Content = Empty("Could not build this view: " + ex.Message, "\uE783"); }
                }
                _innerTab[page] = tc.SelectedIndex;
                if (_renderedPage == page) _renderedTab = tc.SelectedIndex;   // the visible scrollers now belong to this tab
            }
        };
        tc.SelectedIndex = Math.Min(_innerTab.GetValueOrDefault(page, 0), tabs.Length - 1);
        dp.Children.Add(tc);
        return dp;
    }

    private static ScrollViewer Scroll(FrameworkElement inner, bool horizontal = true) => new()
    {
        Content = inner,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
    };

    /// <summary>A caption on top and a filling element (e.g. a sticky table) below.</summary>
    private static DockPanel Fill(FrameworkElement top, FrameworkElement body)
    {
        var dp = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        dp.Children.Add(top);
        dp.Children.Add(body);
        return dp;
    }

    private static WrapPanel Wrap(params FrameworkElement[] items)
    {
        var w = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        foreach (var i in items) w.Children.Add(i);
        return w;
    }

    private static StackPanel Stack(params FrameworkElement[] items)
    {
        var s = new StackPanel();
        foreach (var i in items) s.Children.Add(i);
        return s;
    }

    private static Brush CategoryBrush(TokenType t) => t switch
    {
        TokenType.Keyword => B("Pink"),
        TokenType.Identifier => B("Blue"),
        TokenType.IntLiteral or TokenType.FloatLiteral or TokenType.CharLiteral => B("Orange"),
        TokenType.Operator or TokenType.Assign => B("Accent2"),
        TokenType.LParen or TokenType.RParen => B("Purple"),
        TokenType.EndOfInput => B("TextFaint"),
        TokenType.Error => B("Error"),
        _ => B("TextDim")
    };

    private static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    private FrameworkElement SkippedPage(string number, string title, string subtitle, string phase)
    {
        var p = _result!.Phase(phase);
        var failedIdx = _result.Phases.FindIndex(x => x.Status == PhaseStatus.Failed);
        var failedPhase = failedIdx >= 0 ? _result.Phases[failedIdx] : null;
        var pages = new[] { Page.Lexer, Page.Symbols, Page.LL1, Page.LR1, Page.Semantic, Page.Tac, Page.Opt, Page.Gen };

        var body = (StackPanel)Empty(failedPhase != null ? $"This phase depends on {failedPhase.Name}, which reported errors. Fix them and compile again." : (p.Summary.Length > 0 ? p.Summary : "This phase did not run."), "\uE916", B("Warning"));
        body.Margin = new Thickness(0, 24, 0, 0);
        var head = Txt(failedPhase != null ? $"Waiting on {failedPhase.Name}" : "Phase skipped", 20, B("Text"), bold: true);
        head.FontFamily = DisplayFont;
        head.HorizontalAlignment = HorizontalAlignment.Center;
        head.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Insert(1, head);
        ((FrameworkElement)body.Children[2]).Margin = new Thickness(0, 6, 0, 18);
        if (failedPhase != null && failedIdx < pages.Length)
        {
            var go = new Button { Style = (Style)FindResource("PrimaryButton"), Padding = new Thickness(18, 8, 18, 8), HorizontalAlignment = HorizontalAlignment.Center, Content = Txt("Go to failing phase  →", 12.5, Brushes.White, bold: true) };
            var target = pages[failedIdx];
            go.Click += (_, _) => Navigate(target);
            body.Children.Add(go);
        }
        // ghost skeleton of the page that would appear
        var ghost = new StackPanel { Margin = new Thickness(0, 30, 0, 0), Opacity = 0.5, Width = 520 };
        for (int i = 0; i < 3; i++)
        {
            var row = new Border { Height = 12, CornerRadius = new CornerRadius(6), Background = B("Bg4"), Margin = new Thickness(0, 0, i == 2 ? 180 : i * 60, 10) };
            var shimmer = new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(900)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(4), BeginTime = TimeSpan.FromMilliseconds(i * 150) };
            Timeline.SetDesiredFrameRate(shimmer, 24);
            row.BeginAnimation(OpacityProperty, shimmer);
            // an animation keeps ticking after its page is replaced; stop it with the page
            var rowRef = row;
            row.Unloaded += (_, _) => rowRef.BeginAnimation(OpacityProperty, null);
            ghost.Children.Add(row);
        }
        body.Children.Add(ghost);
        return Padded(Stack(Header(number, title, subtitle), body));
    }
    // ================================================================ Dashboard

    private FrameworkElement DashboardPage()
    {
        var r = _result!;
        var root = new StackPanel();
        var failed = r.Phases.FirstOrDefault(p => p.Status == PhaseStatus.Failed);
        bool ok = failed == null;
        var hue = ok ? B("Success") : B("Error");
        int passedCount = r.Phases.Count(p => p.Status is PhaseStatus.Success or PhaseStatus.Warning);

        // ---- hero (glass panel with gradient border, pulsing badge and score ring)
        var hero = new Grid();
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.ColumnDefinitions.Add(new ColumnDefinition());
        hero.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        hero.Children.Add(HeroBadge(ok));

        var firstErr = r.AllMessages.FirstOrDefault(m => !m.IsWarning);
        var over = Txt(ok ? "BUILD SUCCEEDED" : "BUILD FAILED", 10.5, hue, bold: true);
        var heroTitle = Txt(ok ? "Compilation successful" : $"Compilation failed at {failed!.Name}", 24, B("Text"), bold: true);
        heroTitle.FontFamily = DisplayFont;
        heroTitle.TextWrapping = TextWrapping.Wrap;
        heroTitle.Margin = new Thickness(0, 2, 0, 0);
        var heroSub = Txt(ok
                ? $"All {r.Phases.Count} phases completed — the program is lexically, syntactically and semantically valid."
                : $"{firstErr?.Location}{(firstErr?.Location.Length > 0 ? "  ·  " : "")}{firstErr?.Message ?? failed!.Summary}",
            13.5, B("TextDim"), wrap: true);
        heroSub.Margin = new Thickness(0, 3, 0, 8);
        heroSub.MaxWidth = 720;
        heroSub.HorizontalAlignment = HorizontalAlignment.Left;
        int nLines = r.Source.Split('\n').Length, nErr = r.AllMessages.Count(m => !m.IsWarning), nWarn = r.AllMessages.Count(m => m.IsWarning);
        var meta = Txt($"{_lastElapsed.TotalMilliseconds:0.0} ms  ·  {CompiledPreset?.Name ?? "Custom grammar"}  ·  {nLines} line{(nLines == 1 ? "" : "s")}" + (nErr + nWarn > 0 ? $"  ·  {nErr} err, {nWarn} warn" : ""),
            11.5, B("TextFaint"), mono: true);
        meta.TextTrimming = TextTrimming.CharacterEllipsis;
        var texts = Stack(over, heroTitle, heroSub, meta);
        Grid.SetColumn(texts, 1);
        texts.VerticalAlignment = VerticalAlignment.Center;
        hero.Children.Add(texts);
        var ring = ScoreRing(passedCount, r.Phases.Count, ok);
        Grid.SetColumn(ring, 2);
        hero.Children.Add(ring);

        var heroCard = new Border
        {
            Background = ok ? B("HeroSuccess") : B("HeroFail"),
            BorderBrush = ok ? B("HeroSuccessBorder") : B("HeroFailBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(18),
            Padding = new Thickness(20, 16, 20, 16),
            Margin = new Thickness(0, 0, 0, 16),
            Child = hero,
            Effect = (System.Windows.Media.Effects.Effect)FindResource("CardShadow")
        };
        root.Children.Add(heroCard);

        // ---- animated pipeline flow
        root.Children.Add(PipelineFlow(r));

        // ---- details (collapsed by default — the pipeline above already summarises everything)
        var pages = new[] { Page.Lexer, Page.Symbols, Page.LL1, Page.LR1, Page.Semantic, Page.Tac, Page.Opt, Page.Gen };
        root.Children.Add(Disclosure("dash-phases", "Phase details", $"{passedCount} of {r.Phases.Count} passed · click a card to open its page", () =>
        {
            var grid = Responsive(200, r.Phases.Select((p, i) => PhaseCard(i + 1, p, pages[i])), w => w >= 1500 ? 8 : w >= 640 ? 4 : 2);
            grid.Margin = new Thickness(0, 4, -10, 0);
            return grid;
        }, open: false));
        var gap = new Border { Height = 10 };
        root.Children.Add(gap);
        root.Children.Add(Disclosure("dash-grammar", "Active grammar", $"{CompiledPreset?.Name ?? "Custom grammar"} · {r.Grammar?.Productions.Count ?? 0} productions", () => Stack(
            Txt(CompiledPreset?.Description ?? "Grammar edited in the Grammar tab.", 12, B("TextDim"), wrap: true),
            new Border { Height = 10 },
            CodeBlock(r.Grammar?.ToText() ?? r.GrammarError ?? "", 12.5)), open: false));
        return Padded(root);
    }

    /// <summary>Fade + rise each child of a panel in turn.</summary>
    private static void Stagger(Panel panel, int startMs, int stepMs)
    {
        int i = 0;
        foreach (UIElement c in panel.Children)
        {
            var tt = new TranslateTransform(0, 12);
            var host = c as FrameworkElement;
            if (host == null) continue;
            // keep any existing transform (e.g. the hover lift) by nesting
            var group = new TransformGroup();
            if (host.RenderTransform is Transform existing && existing != Transform.Identity) group.Children.Add(existing);
            group.Children.Add(tt);
            host.RenderTransform = group;
            host.Opacity = 0;
            var begin = TimeSpan.FromMilliseconds(startMs + stepMs * i++);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            host.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320)) { BeginTime = begin, EasingFunction = ease });
            tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(380)) { BeginTime = begin, EasingFunction = ease });
        }
    }

    /// <summary>Big status badge with a soft glow and an expanding pulse ring.</summary>
    private static FrameworkElement HeroBadge(bool ok)
    {
        var hue = ok ? Theme.Tone("Success") : Theme.Tone("Error");
        var g = new Grid { Width = 64, Height = 64, Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Margin = new Thickness(-10),
            Fill = new RadialGradientBrush(Color.FromArgb(0x55, hue.R, hue.G, hue.B), Color.FromArgb(0, hue.R, hue.G, hue.B))
        });
        var pulse = new System.Windows.Shapes.Ellipse { Stroke = new SolidColorBrush(hue), StrokeThickness = 2, RenderTransformOrigin = new Point(0.5, 0.5) };
        var ps = new ScaleTransform(1, 1);
        pulse.RenderTransform = ps;
        g.Children.Add(pulse);
        var disc = new Border
        {
            Width = 48, Height = 48, CornerRadius = new CornerRadius(24),
            Background = new LinearGradientBrush(Ui.Mix(hue, Colors.White, 0.18), hue, 90),
            RenderTransformOrigin = new Point(0.5, 0.5),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = hue, BlurRadius = 20, ShadowDepth = 0, Opacity = 0.7 },
            Child = Icon(ok ? "\uE73E" : "\uE711", 22, Brushes.White)
        };
        ((TextBlock)disc.Child).HorizontalAlignment = HorizontalAlignment.Center;
        var ds = new ScaleTransform(0.6, 0.6);
        disc.RenderTransform = ds;
        g.Children.Add(disc);

        g.Loaded += (_, _) =>
        {
            var pop = new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(520)) { EasingFunction = new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut } };
            ds.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            ds.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            // a few pulses on arrival, then rest (an endless pulse keeps the whole page re-compositing)
            var grow = new DoubleAnimation(0.75, 1.35, TimeSpan.FromMilliseconds(1600)) { RepeatBehavior = new RepeatBehavior(3), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            var fade = new DoubleAnimation(0.8, 0, TimeSpan.FromMilliseconds(1600)) { RepeatBehavior = new RepeatBehavior(3) };
            Timeline.SetDesiredFrameRate(grow, 30);
            Timeline.SetDesiredFrameRate(fade, 30);
            ps.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
            ps.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
            pulse.BeginAnimation(OpacityProperty, fade);
        };
        return g;
    }

    /// <summary>Circular progress ring (phases passed / total) that sweeps in on load.</summary>
    private static FrameworkElement ScoreRing(int passed, int total, bool ok)
    {
        const double size = 76, thick = 7;
        var g = new Grid { Width = size, Height = size, Margin = new Thickness(18, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var track = new System.Windows.Shapes.Ellipse { Stroke = B("Bg4"), StrokeThickness = thick, Margin = new Thickness(thick / 2), Opacity = 0.8 };
        g.Children.Add(track);
        var arc = new System.Windows.Shapes.Path
        {
            Stroke = ok ? B("AccentGradient") : B("HeroFailBorder"),
            StrokeThickness = thick, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        if (!ok) arc.Stroke = B("Error");
        g.Children.Add(arc);
        var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        var big = Txt($"{passed}/{total}", 18, B("Text"), bold: true);
        big.FontFamily = DisplayFont;
        big.HorizontalAlignment = HorizontalAlignment.Center;
        center.Children.Add(big);
        var small = Txt("PHASES", 8.5, B("TextDim"), bold: true);
        small.HorizontalAlignment = HorizontalAlignment.Center;
        center.Children.Add(small);
        g.Children.Add(center);

        double target = total == 0 ? 0 : (double)passed / total;
        void Draw(double frac)
        {
            double r = (size - thick) / 2, cx = size / 2, cy = size / 2;
            frac = Math.Clamp(frac, 0, 0.9999);
            if (frac <= 0.0001) { arc.Data = null; return; }
            double a = frac * 2 * Math.PI;
            var start = new Point(cx, cy - r);
            var end = new Point(cx + r * Math.Sin(a), cy - r * Math.Cos(a));
            var fig = new PathFigure { StartPoint = start, IsClosed = false };
            fig.Segments.Add(new ArcSegment(end, new Size(r, r), 0, frac > 0.5, SweepDirection.Clockwise, true));
            arc.Data = new PathGeometry(new[] { fig });
        }
        g.Loaded += (_, _) =>
        {
            var t0 = DateTime.Now;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, _) =>
            {
                double p = Math.Min(1, (DateTime.Now - t0).TotalMilliseconds / 900);
                Draw(target * (1 - Math.Pow(1 - p, 3)));
                if (p >= 1) timer.Stop();
            };
            timer.Start();
        };
        Draw(0);
        return g;
    }

    /// <summary>Eight connected phase nodes; a glowing packet travels the line and lights each node as it passes.</summary>
    private FrameworkElement PipelineFlow(CompileResult r)
    {
        string[] names = { "Lexer", "Symbols", "LL(1)", "LR(1)", "Semantic", "TAC", "Optimize", "CodeGen" };
        string[] glyphs = { "\uE8D2", "\uE8EC", "\uE8AB", "\uE9D5", "\uE9F9", "\uE943", "\uE945", "\uE950" };
        var pages = new[] { Page.Lexer, Page.Symbols, Page.LL1, Page.LR1, Page.Semantic, Page.Tac, Page.Opt, Page.Gen };
        const int step = 120;

        string Metric(int i) => i switch
        {
            0 => $"{(r.Lex?.Tokens.Count - 1 ?? 0)} tokens",
            1 => $"{r.Symbols?.Entries.Count(e => e.Kind == "variable") ?? 0} symbols",
            2 => $"{r.LL1?.Steps.Count ?? 0} steps",
            3 => $"{r.LR1?.States.Count ?? 0} states",
            4 => r.Phases[4].Status == PhaseStatus.Warning ? "warning" : "passed",
            5 => $"{r.Tac?.Count ?? 0} instr",
            6 => r.Optimized != null ? $"{r.Optimized.Before.Count}→{r.Optimized.After.Count}" : "",
            _ => $"{r.Asm?.InstructionCount ?? 0} instr",
        };
        var grid = new Grid();
        var nodes = new Grid();
        var circles = new List<FrameworkElement>();
        int reached = 0; // index of the last node the packet visits
        for (int i = 0; i < r.Phases.Count && i < names.Length; i++)
        {
            nodes.ColumnDefinitions.Add(new ColumnDefinition());
            var p = r.Phases[i];
            var st = p.Status;
            if (st is PhaseStatus.Success or PhaseStatus.Warning or PhaseStatus.Failed) reached = i;
            var hueB = StatusBrush(st);
            var hue = (hueB as SolidColorBrush)?.Color ?? Theme.Tone("TextFaint");
            bool active = st is PhaseStatus.Success or PhaseStatus.Warning or PhaseStatus.Failed;

            var col = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand, Background = Brushes.Transparent };
            var circle = new Border
            {
                Width = 46, Height = 46, CornerRadius = new CornerRadius(23),
                Background = active ? new LinearGradientBrush(Color.FromArgb(0x40, hue.R, hue.G, hue.B), Color.FromArgb(0x14, hue.R, hue.G, hue.B), 90) : B("Bg3"),
                BorderBrush = active ? hueB : B("LineStrong"), BorderThickness = new Thickness(1.6),
                Child = Icon(st == PhaseStatus.Failed ? "\uE711" : glyphs[i], 17, active ? hueB : B("TextFaint")),
                RenderTransformOrigin = new Point(0.5, 0.5),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            if (active) circle.Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = hue, BlurRadius = 18, ShadowDepth = 0, Opacity = Theme.IsLight ? 0.3 : 0.5 };
            ((TextBlock)circle.Child).HorizontalAlignment = HorizontalAlignment.Center;
            var disc = new Grid { HorizontalAlignment = HorizontalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5) };
            disc.Children.Add(new Border { Width = 46, Height = 46, CornerRadius = new CornerRadius(23), Background = B("Bg2") });
            disc.Children.Add(circle);
            col.Children.Add(disc);
            circles.Add(circle);
            var nm = Txt(names[i], 12, active ? B("Text") : B("TextFaint"), bold: true);
            nm.HorizontalAlignment = HorizontalAlignment.Center;
            nm.Margin = new Thickness(0, 9, 0, 1);
            col.Children.Add(nm);
            var sub = Txt(st switch { PhaseStatus.Failed => "failed", PhaseStatus.Skipped or PhaseStatus.NotRun => "skipped", _ => Metric(i) },
                10.5, st == PhaseStatus.Failed ? B("Error") : B("TextFaint"), mono: true);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            col.Children.Add(sub);
            var pName = p.Name; var pSum = p.Summary; var pMs = p.Milliseconds; var pSt = st;
            WithTip(col, () => RichTip(pName, pSum, Txt($"{pSt} · {pMs:0.00} ms · click to open", 11, B("TextFaint"), mono: true)));
            var target = pages[i];
            col.MouseLeftButtonUp += (_, _) => Navigate(target);
            col.MouseEnter += (_, _) => circle.BorderThickness = new Thickness(2.4);
            col.MouseLeave += (_, _) => circle.BorderThickness = new Thickness(1.6);

            // light-up as the packet arrives
            var sc = new ScaleTransform(0.82, 0.82);
            circle.RenderTransform = sc;
            col.Opacity = 0.35;
            var begin = TimeSpan.FromMilliseconds(200 + step * i);
            var pop = new DoubleAnimation(0.82, 1, TimeSpan.FromMilliseconds(380)) { BeginTime = begin, EasingFunction = new BackEase { Amplitude = 0.6, EasingMode = EasingMode.EaseOut } };
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
            col.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = begin });
            if (st == PhaseStatus.Failed)
            {
                var shakeT = new TranslateTransform();
                col.RenderTransform = shakeT;
                var shake = new DoubleAnimationUsingKeyFrames { BeginTime = begin + TimeSpan.FromMilliseconds(260) };
                foreach (var (ms, x) in new[] { (0, 0.0), (60, -5.0), (120, 5.0), (180, -4.0), (240, 3.0), (300, 0.0) })
                    shake.KeyFrames.Add(new LinearDoubleKeyFrame(x, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));
                shakeT.BeginAnimation(TranslateTransform.XProperty, shake);
            }

            Grid.SetColumn(col, i);
            nodes.Children.Add(col);
        }

        // connector track + progress + travelling packet, positioned once the nodes are laid out
        var canvas = new Canvas { IsHitTestVisible = false };
        var trackLine = new Border { Height = 2, CornerRadius = new CornerRadius(1), Background = B("LineStrong") };
        bool okAll = r.Success;
        var progress = new Border { Height = 3, CornerRadius = new CornerRadius(1.5), Background = okAll ? B("AccentGradientH") : B("HeroFailBorder") };
        var packet = new System.Windows.Shapes.Ellipse
        {
            Width = 18, Height = 18,
            Fill = new RadialGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255)) { GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Theme.Tone("Accent2"), 0.45), new GradientStop(Color.FromArgb(0, 0, 0, 0), 1) } }
        };
        canvas.Children.Add(trackLine);
        canvas.Children.Add(progress);
        canvas.Children.Add(packet);
        bool played = false;
        void Layout()
        {
            if (circles.Count < 2 || !circles[0].IsLoaded) return;
            Point C(int i) => circles[i].TranslatePoint(new Point(circles[i].ActualWidth / 2, circles[i].ActualHeight / 2), canvas);
            var a = C(0); var z = C(circles.Count - 1); var e = C(reached);
            Canvas.SetLeft(trackLine, a.X); Canvas.SetTop(trackLine, a.Y - 1); trackLine.Width = Math.Max(0, z.X - a.X);
            Canvas.SetLeft(progress, a.X); Canvas.SetTop(progress, a.Y - 1.5);
            Canvas.SetTop(packet, a.Y - 9);
            double full = Math.Max(0, e.X - a.X);
            if (!played)
            {
                played = true;
                var dur = TimeSpan.FromMilliseconds(200 + step * reached);
                var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
                progress.BeginAnimation(WidthProperty, new DoubleAnimation(0, full, dur) { EasingFunction = ease });
                packet.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(a.X - 9, e.X - 9, dur) { EasingFunction = ease });
                packet.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(500)) { BeginTime = dur });
            }
            else
            {
                progress.BeginAnimation(WidthProperty, null);
                progress.Width = full;
                packet.BeginAnimation(Canvas.LeftProperty, null);
                packet.Opacity = 0;
            }
        }
        grid.Loaded += (_, _) => grid.Dispatcher.BeginInvoke(Layout, DispatcherPriority.Loaded);
        grid.SizeChanged += (_, _) => { if (played) Layout(); };

        grid.Children.Add(canvas);
        grid.Children.Add(nodes);
        Panel.SetZIndex(canvas, 0);
        Panel.SetZIndex(nodes, 1);

        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var ht = Txt("Compilation pipeline", 15, B("Text"), bold: true);
        ht.FontFamily = DisplayFont;
        head.Children.Add(ht);
        var hint = Txt("source  →  tokens  →  trees  →  TAC  →  assembly", 11.5, B("TextFaint"), mono: true);
        hint.HorizontalAlignment = HorizontalAlignment.Right;
        head.Children.Add(hint);

        var card = Card(Stack(head, grid), new Thickness(22, 18, 22, 18), new Thickness(0, 0, 0, 16));
        return card;
    }
    private FrameworkElement PhaseCard(int n, PhaseReport p, Page page)
    {
        var accent = StatusBrush(p.Status);
        string statusText = p.Status switch
        {
            PhaseStatus.Success => "PASSED", PhaseStatus.Warning => "WARNING", PhaseStatus.Failed => "FAILED", PhaseStatus.Skipped => "SKIPPED", _ => "—"
        };
        string[] glyphs = { "\uE8D2", "\uE8EC", "\uE8AB", "\uE9D5", "\uE9F9", "\uE943", "\uE945", "\uE950" };
        var top = new DockPanel();
        var icoBox = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8), Background = Soft(accent, 0x1E),
            Child = Icon(glyphs[(n - 1) % glyphs.Length], 14, accent)
        };
        ((TextBlock)icoBox.Child).HorizontalAlignment = HorizontalAlignment.Center;
        DockPanel.SetDock(icoBox, Dock.Left);
        top.Children.Add(icoBox);
        var num = Txt(n.ToString("00"), 11.5, B("TextFaint"), bold: true, mono: true);
        num.Margin = new Thickness(10, 0, 0, 0);
        DockPanel.SetDock(num, Dock.Left);
        top.Children.Add(num);
        var pill = Chip(statusText, accent, size: 10);
        pill.Margin = new Thickness(0);
        pill.HorizontalAlignment = HorizontalAlignment.Right;
        top.Children.Add(pill);

        var name = Txt(p.Name, 15, B("Text"), bold: true);
        name.FontFamily = DisplayFont;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        var summary = Txt(p.Summary, 12, B("TextDim"), wrap: true);
        summary.MaxHeight = 34;
        summary.TextTrimming = TextTrimming.CharacterEllipsis;
        summary.ToolTip = p.Summary;
        var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        foot.Children.Add(Txt(p.Milliseconds > 0 ? $"{p.Milliseconds:0.00} ms" : "—", 11.5, B("TextFaint"), mono: true));
        var open = Txt("Open →", 11.5, B("TextFaint"), bold: true);
        open.HorizontalAlignment = HorizontalAlignment.Right;
        foot.Children.Add(open);

        var sp = Stack(top, name, summary, foot);
        name.Margin = new Thickness(0, 12, 0, 3);
        summary.VerticalAlignment = VerticalAlignment.Top;

        var g = new Grid();
        g.Children.Add(sp);
        var card = Card(g, margin: new Thickness(0, 0, 10, 10));
        card.MinHeight = 150;
        card.Cursor = Cursors.Hand;
        card.ClipToBounds = true;
        var lift = new TranslateTransform();
        card.RenderTransform = lift;
        card.MouseEnter += (_, _) =>
        {
            card.BorderBrush = Soft(accent, 0x99);
            open.Foreground = accent;
            lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-3, TimeSpan.FromMilliseconds(140)));
        };
        card.MouseLeave += (_, _) =>
        {
            card.BorderBrush = B("CardBorder");
            open.Foreground = B("TextFaint");
            lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180)));
        };
        card.MouseLeftButtonUp += (_, _) => Navigate(page);
        return card;
    }

    // ================================================================ 01 Lexer

    private FrameworkElement LexerPage()
    {
        var r = _result!;
        var lex = r.Lex!;
        var tokens = lex.Tokens.Where(t => t.Type != TokenType.EndOfInput).ToList();
        var terms = r.Grammar != null ? new HashSet<string>(r.Grammar.Terminals) : null;
        int cats = tokens.Select(t => t.Type).Distinct().Count();

        var summary = Stack(
            SummaryLine(lex.Success ? B("Success") : B("Error"),
                new Seg(tokens.Count.ToString(), "tokens"),
                new Seg(r.Source.Length.ToString(), "characters"),
                new Seg(cats.ToString(), "categories", Tip: () => RichTip("Token distribution", "Share of each token category in the program.", TokenDistribution(tokens, 380))),
                lex.Success ? new Seg("", "no lexical errors") : new Seg(lex.Errors.Count.ToString(), lex.Errors.Count == 1 ? "lexical error" : "lexical errors", B("Error"), Alert: true)));
        if (tokens.Count > 0)
        {
            var slim = TokenBar(tokens, 4);
            slim.Width = 280;
            slim.HorizontalAlignment = HorizontalAlignment.Left;
            slim.Margin = new Thickness(17, 7, 0, 0);
            summary.Children.Add(slim);
        }

        var above = new List<FrameworkElement>();
        if (!lex.Success)
            above.Add(Banner($"{lex.Errors.Count} lexical error(s) found. Invalid characters are reported and skipped; parsing is blocked until they are fixed.", B("Error"), "\uE783"));

        return TabbedPage(Header("01", "Lexical Analysis", "A hand-written DFA scanner groups characters into tokens ⟨token-type, lexeme⟩, skipping whitespace and comments.", summary: summary),
            above,
            ("Token Table", () =>
            {
                var rows = tokens.Select((t, i) => new[] { (i + 1).ToString(), t.Lexeme, t.Category, t.ToTerminal(terms), t.Line.ToString(), t.Column.ToString() }).ToList();
                if (rows.Count == 0) return Empty("No tokens — the input is empty.");
                return Table(new[] { "#", "Lexeme", "Token type", "Grammar terminal", "Line", "Col" }, rows,
                    (row, col) => row >= 0 && col == 2 ? new CellStyle(CategoryBrush(tokens[row].Type), Bold: true)
                                : row >= 0 && col == 3 ? new CellStyle(B("Green"))
                                : null, frozenColumns: 1, sticky: true).Element;
            }),
            ("Token Stream", () =>
            {
                var lines = tokens.GroupBy(t => t.Line).ToList();
                FrameworkElement Line(int li)
                {
                    var line = lines[li];
                    var row = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
                    var ln = Txt(line.Key.ToString().PadLeft(3), 12, B("TextFaint"), mono: true);
                    ln.Width = 40;
                    ln.VerticalAlignment = VerticalAlignment.Top;
                    ln.Margin = new Thickness(0, 4, 0, 0);
                    DockPanel.SetDock(ln, Dock.Left);
                    row.Children.Add(ln);
                    var wp = new WrapPanel();
                    foreach (var t in line)
                    {
                        // compact: lexeme only, the ⟨type, lexeme⟩ pair on hover
                        var chip = Chip(t.Lexeme, CategoryBrush(t.Type), mono: true, size: 12);
                        chip.CornerRadius = new CornerRadius(6);
                        var tk = t;
                        WithTip(chip, () => RichTip($"⟨{tk.Category}, {tk.Lexeme}⟩", $"Line {tk.Line}, column {tk.Column}  ·  grammar terminal: {tk.ToTerminal(terms)}"));
                        wp.Children.Add(chip);
                    }
                    row.Children.Add(wp);
                    return row;
                }
                var hint = InfoTipRow("Hover a token to see its ⟨token-type, lexeme⟩ pair and position. Colours follow the token category.");
                if (tokens.Count == 0) return Fill(hint, Empty("No tokens — the input is empty."));
                return Fill(hint, VirtualList(lines.Count, Line));   // only the visible lines are built
            }),
            ($"Errors ({lex.Errors.Count})", () =>
            {
                if (lex.Errors.Count == 0) return Empty("No lexical errors. Every character belongs to a valid token.", "\uE73E", B("Success"));
                var tv = Table(new[] { "Line", "Col", "Error" }, lex.Errors.Select(e => new[] { e.Line.ToString(), e.Column.ToString(), e.Message }).ToList(),
                    (row, col) => row >= 0 && col == 2 ? new CellStyle(B("Error"), Mono: false) : null, stretchLast: true);
                return Scroll(tv.Element);
            }),
            ("Patterns", () =>
            {
                var rows = new List<string[]>
                {
                    new[] { "KEYWORD", "int | float | char", "int" },
                    new[] { "IDENTIFIER", "[A-Za-z_][A-Za-z0-9_]*", "rate, x1, _tmp" },
                    new[] { "INT_LITERAL", "[0-9]+", "42" },
                    new[] { "FLOAT_LITERAL", "[0-9]*\\.[0-9]+", "3.14" },
                    new[] { "CHAR_LITERAL", "'[^']'", "'x'" },
                    new[] { "ARITH_OPERATOR", "+ | - | * | /", "*" },
                    new[] { "ASSIGN_OP", "=", "=" },
                    new[] { "LEFT_PAREN / RIGHT_PAREN", "( | )", "(" },
                    new[] { "COMMA / SEMICOLON", ", | ;", ";" },
                    new[] { "(skipped)", "whitespace, // line comment, /* block comment */", "" },
                    new[] { "ERROR", "anything else, e.g. @ $ #, 12abc, 1.2.3, 'ab'", "@" },
                };
                return Scroll(Table(new[] { "Token", "Pattern (regular expression)", "Example" }, rows,
                    (row, col) => row >= 0 && col == 0 ? new CellStyle(B("Pink"), Bold: true) : row >= 0 && col == 1 ? new CellStyle(B("Accent2")) : null).Element);
            }));
    }

    /// <summary>A quiet caption row: just an (i) whose hover carries the explanation.</summary>
    private static FrameworkElement InfoTipRow(string body, string? title = "How to read this", FrameworkElement? right = null)
    {
        var dp = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var tip = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        tip.Children.Add(InfoTip(title, body));
        var lbl = Txt(title ?? "How to read this", 11.5, B("TextFaint"));
        lbl.Margin = new Thickness(6, 0, 0, 0);
        lbl.VerticalAlignment = VerticalAlignment.Center;
        WithTip(lbl, () => RichTip(title, body));
        tip.Children.Add(lbl);
        DockPanel.SetDock(tip, right != null ? Dock.Right : Dock.Left);
        dp.Children.Add(tip);
        dp.Children.Add(right ?? new Border());
        return dp;
    }

    /// <summary>Stacked share bar of token categories.</summary>
    private static Grid TokenBar(List<Token> tokens, double height)
    {
        var groups = tokens.GroupBy(t => t.Type).OrderByDescending(g => g.Count()).ToList();
        var bar = new Grid { Height = height };
        int i = 0;
        foreach (var g in groups)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(g.Count(), GridUnitType.Star) });
            double rr = height / 2;
            var seg = new Border
            {
                Background = CategoryBrush(g.Key), Margin = new Thickness(i == 0 ? 0 : 1.5, 0, 0, 0),
                CornerRadius = new CornerRadius(i == 0 ? rr : 0, i == groups.Count - 1 ? rr : 0, i == groups.Count - 1 ? rr : 0, i == 0 ? rr : 0)
            };
            Grid.SetColumn(seg, i++);
            bar.Children.Add(seg);
        }
        return bar;
    }
    /// <summary>One stacked bar showing the share of each token category, with a compact legend.</summary>
    private static FrameworkElement TokenDistribution(List<Token> tokens, double width = double.NaN)
    {
        var groups = tokens.GroupBy(t => t.Type).OrderByDescending(g => g.Count()).ToList();
        var bar = new Grid { Height = 10, Margin = new Thickness(0, 2, 0, 10) };
        var legend = new WrapPanel();
        int i = 0;
        foreach (var g in groups)
        {
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(g.Count(), GridUnitType.Star) });
            var hue = CategoryBrush(g.Key);
            var seg = new Border
            {
                Background = hue, Margin = new Thickness(i == 0 ? 0 : 1.5, 0, 0, 0),
                CornerRadius = new CornerRadius(i == 0 ? 5 : 0, i == groups.Count - 1 ? 5 : 0, i == groups.Count - 1 ? 5 : 0, i == 0 ? 5 : 0),
                ToolTip = $"{g.First().Category}: {g.Count()} ({100.0 * g.Count() / tokens.Count:0}%)"
            };
            Grid.SetColumn(seg, i);
            bar.Children.Add(seg);

            var item = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 16, 6) };
            item.Children.Add(new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), Background = hue, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center });
            item.Children.Add(Txt(g.First().Category, 11.5, B("TextDim"), bold: true));
            var n = Txt(g.Count().ToString(), 11.5, B("Text"), bold: true, mono: true);
            n.Margin = new Thickness(6, 0, 0, 0);
            item.Children.Add(n);
            legend.Children.Add(item);
            i++;
        }
        var cap = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
        cap.Children.Add(Txt("TOKEN DISTRIBUTION", 10, B("TextFaint"), bold: true));
        var tot = Txt($"{tokens.Count} tokens · {groups.Count} categories", 11.5, B("TextFaint"), mono: true);
        tot.HorizontalAlignment = HorizontalAlignment.Right;
        cap.Children.Add(tot);
        var all = Stack(cap, bar, legend);
        all.Width = width;
        return all;
    }

    // ================================================================ 02 Symbol table

    /// <summary>Header on top, one filling element below (no page scroll) — for table-centric pages.</summary>
    private static FrameworkElement FillPage(FrameworkElement header, IEnumerable<FrameworkElement> above, FrameworkElement body)
    {
        var dp = new DockPanel { Margin = new Thickness(28, 20, 28, 16) };
        var top = new StackPanel();
        top.Children.Add(header);
        foreach (var a in above) top.Children.Add(a);
        DockPanel.SetDock(top, Dock.Top);
        dp.Children.Add(top);
        dp.Children.Add(body);
        return dp;
    }

    private FrameworkElement SymbolsPage()
    {
        var r = _result!;
        var st = r.Symbols!;
        bool fromSemantic = r.Semantic != null;
        var entries = st.Entries.ToList();
        var vars = entries.Where(e => e.Kind == "variable").ToList();
        int undeclared = vars.Count(v => !v.Declared);
        string desc = "Every identifier with its attributes. Filled during scanning, then completed by the semantic analyzer (types, sizes, memory offsets).\n\n" + (fromSemantic
            ? "Showing the table after semantic analysis — declared types, memory layout and every line where a name is used."
            : "Showing the table built by the lexical analyser (semantic analysis has not run).");
        var summary = SummaryLine(undeclared > 0 ? B("Error") : B("Success"),
            new Seg(vars.Count.ToString(), "variables"),
            new Seg(vars.Count(v => v.Declared).ToString(), "declared"),
            undeclared > 0 ? new Seg(undeclared.ToString(), "undeclared", B("Error"), Alert: true) : new Seg("0", "undeclared"),
            new Seg(entries.Count(e => e.Kind == "temporary").ToString(), "temporaries"),
            new Seg($"{entries.Where(e => e.Declared || e.Kind == "temporary").Sum(e => e.Size)} B", "memory"));
        var header = Header("02", "Symbol Table", desc, summary: summary);
        if (entries.Count == 0) return Padded(Stack(header, Empty("No identifiers in the program.")));

        var rows = entries.Select((e, i) => new[]
        {
            (i + 1).ToString(), e.Name, e.Declared || e.Kind == "temporary" ? e.Type : "—", e.Kind, e.Scope,
            e.Declared || e.Kind == "temporary" ? e.Size.ToString() : "—", e.Declared || e.Kind == "temporary" ? $"+{e.Offset}" : "—",
            e.DeclaredLine > 0 ? e.DeclaredLine.ToString() : "—", e.UsedLinesText,
            e.Kind == "temporary" ? "compiler temp" : e.Generated ? "✓ generated" : e.Declared ? "✓ declared" : "✕ undeclared"
        }).ToList();
        var tv = Table(new[] { "#", "Name", "Type", "Kind", "Scope", "Size", "Offset", "Declared @", "Used on lines", "Status" }, rows,
            (row, col) =>
            {
                if (row < 0) return null;
                var e = entries[row];
                return col switch
                {
                    1 => new CellStyle(e.Kind == "temporary" ? B("Orange") : B("Blue"), Bold: true),
                    2 => new CellStyle(B("Pink")),
                    9 => new CellStyle(e.Kind == "temporary" ? B("TextDim") : e.Declared ? B("Success") : B("Error"), Bold: true, Mono: false),
                    _ => null
                };
            }, frozenColumns: 1, sticky: true);
        return FillPage(header, Array.Empty<FrameworkElement>(), tv.Element);
    }

    // ================================================================ Grammar

    private static FrameworkElement ChipList(IEnumerable<string> items, Brush hue)
    {
        var wp = new WrapPanel { MaxWidth = 440 };
        foreach (var n in items) wp.Children.Add(Chip(n, hue, mono: true));
        return wp;
    }

    private FrameworkElement GrammarPage()
    {
        var r = _result!;
        const string desc = "The context-free grammar used by both parsers, its LL(1)-ready transformation and the FIRST / FOLLOW sets.";
        if (r.Grammar == null)
            return Padded(Stack(Header("G", "Grammar & FIRST / FOLLOW", desc, null, "GRAMMAR ANALYSIS"), Banner(r.GrammarError ?? "Grammar error", B("Error"), "\uE783")));
        var g = r.Grammar;
        var summary = SummaryLine(B("Success"),
            new Seg(g.Start, "start symbol", B("Pink")),
            new Seg(g.NonTerminals.Count.ToString(), "non-terminals", Tip: () => RichTip("Non-terminals", null, ChipList(g.NonTerminals, B("Purple")))),
            new Seg(g.Terminals.Count.ToString(), "terminals", Tip: () => RichTip("Terminals", null, ChipList(g.Terminals, B("Green")))),
            new Seg(g.Productions.Count.ToString(), "productions"));
        var header = Header("G", "Grammar & FIRST / FOLLOW", desc, null, "GRAMMAR ANALYSIS", summary);

        return TabbedPage(header, Array.Empty<FrameworkElement>(),
            ("Productions", () => Table(new[] { "#", "Non-terminal", "", "Right-hand side" },
                    g.Productions.Select(p => new[] { (p.Index + 1).ToString(), p.Lhs, "→", p.RhsText }).ToList(),
                    (row, col) => row >= 0 && col == 1 ? new CellStyle(B("Purple"), Bold: true) : row >= 0 && col == 2 ? new CellStyle(B("Accent2")) : null, frozenColumns: 1, sticky: true).Element),
            ("LL(1) Transformation", () =>
            {
                if (r.LL1 == null) return Empty(r.LL1BuildError ?? "LL(1) analysis did not run.");
                var sp = new StackPanel();
                var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
                head.Children.Add(Txt($"Steps applied ({r.LL1.TransformLog.Count})", 13.5, B("Text"), bold: true));
                var it = InfoTip("Why transform?", "Left recursion is removed and common prefixes are factored out so a predictive parser can choose a production with one token of look-ahead.");
                it.Margin = new Thickness(8, 0, 0, 0);
                head.Children.Add(it);
                sp.Children.Add(head);
                var list = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
                foreach (var l in r.LL1.TransformLog)
                {
                    var row = new DockPanel { Margin = new Thickness(0) };
                    var ic = Icon("\uE8AB", 12, B("Accent"));
                    ic.Margin = new Thickness(2, 0, 10, 0);
                    DockPanel.SetDock(ic, Dock.Left);
                    row.Children.Add(ic);
                    row.Children.Add(Txt(l, 12.5, B("Text"), mono: true, wrap: true));
                    list.Children.Add(new Border { Child = row, Padding = new Thickness(0, 6, 0, 6), BorderBrush = B("Line"), BorderThickness = new Thickness(0, 0, 0, 1) });
                }
                if (r.LL1.TransformLog.Count == 0) list.Children.Add(Txt("No transformation was needed.", 12.5, B("TextDim")));
                sp.Children.Add(list);
                sp.Children.Add(Txt("Transformed grammar (used by the LL(1) parser)", 13.5, B("Text"), bold: true));
                ((FrameworkElement)sp.Children[^1]).Margin = new Thickness(0, 0, 0, 8);
                var lg = r.LL1.Grammar;
                var tv = Table(new[] { "#", "Non-terminal", "", "Right-hand side" },
                    lg.Productions.Select(p => new[] { (p.Index + 1).ToString(), p.Lhs, "→", p.RhsText }).ToList(),
                    (row, col) => row >= 0 && col == 1 ? new CellStyle(lg.Productions[row].Lhs.EndsWith('\'') ? B("Orange") : B("Purple"), Bold: true) : row >= 0 && col == 2 ? new CellStyle(B("Accent2")) : null, frozenColumns: 1);
                sp.Children.Add(tv.Element);
                return Scroll(sp);
            }),
            ("FIRST & FOLLOW", () =>
            {
                if (r.LL1 == null) return Empty(r.LL1BuildError ?? "LL(1) analysis did not run.");
                var sets = r.LL1.Sets;
                var lg = r.LL1.Grammar;
                var order = lg.Terminals.ToList();
                var rows = lg.NonTerminals.Select(n => new[] { n, FirstFollow.SetText(sets.First[n], order), FirstFollow.SetText(sets.Follow[n], order) }).ToList();
                var cap = InfoTipRow("FIRST(A) = terminals that can begin a string derived from A (ε if A ⇒* ε).\nFOLLOW(A) = terminals that can appear immediately after A ($ = end of input).\nSets are computed on the transformed grammar.", "FIRST and FOLLOW");
                return Fill(cap, Table(new[] { "Non-terminal", "FIRST", "FOLLOW" }, rows,
                    (row, col) => row >= 0 && col == 0 ? new CellStyle(B("Purple"), Bold: true) : row >= 0 && col == 1 ? new CellStyle(B("Green")) : row >= 0 && col == 2 ? new CellStyle(B("Orange")) : null, sticky: true).Element);
            }));
    }

    // ================================================================ 03 LL(1)

    private FrameworkElement LL1Page()
    {
        var r = _result!;
        const string desc = "Top-down, table-driven parsing with an explicit stack. M[A, a] tells which production to expand; panic-mode recovery skips or pops on errors.";
        if (r.LL1 == null)
            return r.LL1BuildError != null ? Padded(Stack(Header("03", "LL(1) Predictive Parser", desc), Banner(r.LL1BuildError, B("Error"), "\uE783"))) : SkippedPage("03", "LL(1) Predictive Parser", "", CompilerPipeline.PLL1);
        var ll = r.LL1;
        var summary = SummaryLine(ll.Success ? B("Success") : B("Error"),
            ll.Success ? new Seg("Accepted", "", B("Success")) : new Seg("Rejected", $"· {ll.Errors.Count} syntax error(s)", B("Error"), Alert: true),
            new Seg(ll.Steps.Count.ToString(), "steps"),
            new Seg((ll.Tree?.Count() ?? 0).ToString(), "tree nodes"),
            ll.IsLL1 ? new Seg("LL(1)", "no conflicts") : new Seg($"{ll.Conflicts.Count}", ll.Conflicts.Count == 1 ? "conflict" : "conflicts", B("Warning"), Alert: true));
        var header = Header("03", "LL(1) Predictive Parser", desc, summary: summary);
        var above = ParserStatus(ll.Success,
            $"Input REJECTED — {ll.Errors.Count} syntax error(s). First: {ll.Errors.FirstOrDefault()?.Location}  {ll.Errors.FirstOrDefault()?.Message}",
            ll.IsLL1, $"Grammar is NOT LL(1): {ll.Conflicts.Count} conflicting cell(s), shown in red. The first entry is used.");

        return TabbedPage(header, above,
            ("Parsing Table", () =>
            {
                var g = ll.Grammar;
                var cols = ll.TableColumns;
                var rows = g.NonTerminals.Select(nt => new[] { nt }.Concat(cols.Select(c =>
                    ll.Table.TryGetValue((nt, c), out var ps) ? string.Join("\n", ps.Select(p => $"{p.Lhs} → {p.RhsText}")) : "")).ToArray()).ToList();
                var tv = Table(new[] { "M[A, a]" }.Concat(cols).ToList(), rows, (row, col) =>
                {
                    if (row < 0) return col == 0 ? null : new CellStyle(B("Green"), Bold: true);
                    if (col == 0) return new CellStyle(B("Purple"), Bold: true);
                    var nt = g.NonTerminals[row];
                    if (ll.Table.TryGetValue((nt, cols[col - 1]), out var ps))
                        return ps.Count > 1 ? new CellStyle(B("Error"), Soft(B("Error"), 0x30), true, ToolTip: "Conflict: " + string.Join("  |  ", ps))
                             : ps[0].IsEpsilon ? new CellStyle(B("Warning"), ToolTip: $"ε-production: chosen when the look-ahead '{cols[col - 1]}' is in FOLLOW({nt})") : new CellStyle(B("Text"), ToolTip: $"M[{nt}, {cols[col - 1]}]");
                    return null;
                }, frozenColumns: 1, sticky: true);
                var top = new StackPanel();
                foreach (var c in ll.Conflicts) top.Children.Add(Banner(c, B("Error"), "\uE783"));
                top.Children.Add(InfoTipRow("Rows are non-terminals A, columns are look-ahead terminals a. Blank cells are error entries. Yellow entries are ε-productions, chosen when the look-ahead is in FOLLOW(A). Hover a cell for details.", "Reading M[A, a]"));
                return Fill(top, tv.Element);
            }),
            ("NFA", () => AutomatonTab(Automata.LL1Nfa(ll), "ll1-nfa.png",
                "Transition diagrams of the predictive parser, one per non-terminal of the transformed grammar. Each state is a position in a production (the dot •). From the initial state • A an ε-move enters every alternative; the path spells A → X1 … Xn and an ε-move reaches the final state A • (double border). A move on a non-terminal B (purple) means \"run B's diagram\"; green moves match a token.",
                $"{Plural(ll.Grammar.NonTerminals.Count, "diagram")}")),
            ("DFA", () => AutomatonTab(Automata.LL1Dfa(ll), "ll1-dfa.png",
                "The NFA made deterministic by subset construction: each DFA state Dk is the ε-closure of a set of NFA states {q…}, listed with their items. The moves out of each initial state are labelled with the look-ahead tokens that select them (the LL(1) predict sets, the same as row A of M[A, a]); \"ε on …\" means A derives ε and is left when the look-ahead is in FOLLOW(A). A look-ahead claimed twice is an LL(1) conflict (red).",
                $"{Plural(ll.Grammar.NonTerminals.Count, "diagram")}")),
            ("Parsing Trace", () => TraceView(ll.Steps, new[] { "Step", "Stack", "Input", "Action" },
                s => new[] { s.Number.ToString(), s.Stack, s.Input, s.Action })),
            ("Parse Tree", () => TreeView(ll.Tree, false, "Leftmost derivation tree built top-down while expanding non-terminals.")));
    }

    /// <summary>Problems only: success details live in the header summary line.</summary>
    private static List<FrameworkElement> ParserStatus(bool ok, string errText, bool grammarOk, string grammarBadText)
    {
        var list = new List<FrameworkElement>();
        if (!ok) list.Add(Banner(errText, B("Error"), "\uE783"));
        if (!grammarOk) list.Add(Banner(grammarBadText, B("Warning"), "\uE7BA"));
        return list;
    }

    // ================================================================ 04 LR(1)

    private FrameworkElement LR1Page()
    {
        var r = _result!;
        const string desc = "Bottom-up shift-reduce parsing driven by the ACTION / GOTO table built from the canonical collection of LR(1) items.";
        if (r.LR1 == null)
            return r.LR1BuildError != null ? Padded(Stack(Header("04", "Canonical LR(1) Parser", desc), Banner(r.LR1BuildError, B("Error"), "\uE783"))) : SkippedPage("04", "Canonical LR(1) Parser", "", CompilerPipeline.PLR1);
        var lr = r.LR1;
        var summary = SummaryLine(lr.Success ? B("Success") : B("Error"),
            lr.Success ? new Seg("Accepted", "", B("Success")) : new Seg("Rejected", "", B("Error"), Alert: true),
            new Seg(lr.Steps.Count.ToString(), "steps"),
            new Seg(lr.States.Count.ToString(), "states"),
            lr.IsLR1 ? new Seg("LR(1)", "no conflicts") : new Seg($"{lr.Conflicts.Count}", lr.Conflicts.Count == 1 ? "conflict" : "conflicts", B("Warning"), Alert: true));
        var header = Header("04", "Canonical LR(1) Parser", desc, summary: summary);
        var above = ParserStatus(lr.Success,
            $"Input REJECTED — {lr.Errors.FirstOrDefault()?.Location}  {lr.Errors.FirstOrDefault()?.Message}",
            lr.IsLR1, $"Grammar is NOT LR(1): {lr.Conflicts.Count} conflict(s). Shift is preferred for shift/reduce, the earlier production for reduce/reduce.");

        string ProdText(string action)
        {
            var m = System.Text.RegularExpressions.Regex.Match(action, @"r(\d+)");
            if (!m.Success) return action;
            int n = int.Parse(m.Groups[1].Value);
            var p = lr.Augmented.Productions.FirstOrDefault(x => x.Index == n);
            return p != null ? $"r{n}: reduce by {p}" : action;
        }

        return TabbedPage(header, above,
            ("Canonical Collection", () =>
            {
                FrameworkElement Full(CompilerCore.Parsing.LR1State s)
                {
                    var sp = new StackPanel();
                    var items = new TextBlock { FontFamily = MonoFont, FontSize = 12, Margin = new Thickness(0, 0, 0, 8), Foreground = B("Text"), Text = string.Join("\n", lr.StateLines(s)) };
                    sp.Children.Add(items);
                    var trans = new WrapPanel { MaxWidth = 440 };
                    foreach (var (sym, t) in s.Transitions)
                        trans.Children.Add(Chip($"{sym} → I{t}", lr.Augmented.IsTerminal(sym) ? B("Accent2") : B("Purple"), mono: true, size: 10.5));
                    foreach (var kv in lr.Action.Where(kv => kv.Key.State == s.Id && kv.Value.Any(a => a.Kind != LRActionKind.Shift)))
                        trans.Children.Add(Chip($"{kv.Key.T}: {string.Join("/", kv.Value.Where(a => a.Kind != LRActionKind.Shift))}", lr.ConflictCells.Contains((s.Id, kv.Key.T)) ? B("Error") : B("Orange"), mono: true, size: 10.5));
                    sp.Children.Add(trans);
                    return sp;
                }
                var wp = new WrapPanel();
                foreach (var s in lr.States.Take(400))
                {
                    bool conflict = lr.ConflictCells.Any(c => c.Item1 == s.Id);
                    var head = new StackPanel();
                    var top = new DockPanel();
                    var id = Txt($"I{s.Id}", 15, B("Accent"), bold: true, mono: true);
                    DockPanel.SetDock(id, Dock.Left);
                    top.Children.Add(id);
                    var ex = Icon("\uE70D", 9, B("TextFaint"));
                    ex.HorizontalAlignment = HorizontalAlignment.Right;
                    top.Children.Add(ex);
                    head.Children.Add(top);
                    var origin = Txt(s.From is { } f ? $"goto(I{f}, {s.Via})" : $"closure([{lr.Augmented.Start} → •{lr.Original.Start}, $])", 11.5, B("TextDim"), mono: true);
                    origin.TextTrimming = TextTrimming.CharacterEllipsis;
                    origin.Margin = new Thickness(0, 2, 0, 2);
                    head.Children.Add(origin);
                    var meta = Txt($"{Plural(lr.StateLines(s).Count(), "item")} · {Plural(s.Transitions.Count, "transition")}", 11, B("TextFaint"));
                    head.Children.Add(meta);
                    var holder = new StackPanel { Children = { head } };
                    var card = Card(holder, new Thickness(12, 10, 12, 10), new Thickness(0, 0, 8, 8));
                    card.Width = 168;
                    card.Cursor = Cursors.Hand;
                    card.VerticalAlignment = VerticalAlignment.Top;
                    if (conflict) card.BorderBrush = B("Error");
                    var st = s;
                    bool open = false;
                    WithTip(card, () => open ? RichTip(null, "Click to collapse") : RichTip($"State I{st.Id}", "Items [A → α • β, lookahead] · transitions and reductions", Full(st)));
                    void Toggle()
                    {
                        open = !open;
                        if (open) { holder.Children.Add(new Border { Height = 1, Background = B("Line"), Margin = new Thickness(0, 8, 0, 8) }); holder.Children.Add(Full(st)); card.Width = double.NaN; card.MinWidth = 220; ex.Text = "\uE70E"; }
                        else { while (holder.Children.Count > 1) holder.Children.RemoveAt(1); card.Width = 168; ex.Text = "\uE70D"; }
                    }
                    card.MouseLeftButtonUp += (_, _) => Toggle();
                    if (conflict) Toggle();
                    wp.Children.Add(card);
                }
                var outer = new StackPanel();
                outer.Children.Add(InfoTipRow("Each tile is one LR(1) state. Hover to preview its items [A → α • β, lookahead]; click to expand it in place. Chips show transitions (goto) and reductions on look-ahead symbols. States with conflicts are outlined in red and open automatically.", $"{lr.States.Count} canonical LR(1) states"));
                outer.Children.Add(wp);
                if (lr.States.Count > 400) outer.Children.Add(Txt($"… {lr.States.Count - 400} more states not shown", 12, B("TextDim")));
                return Scroll(outer, horizontal: false);
            }),
            ("NFA", () => AutomatonTab(Automata.LR1Nfa(lr), "lr1-nfa.png",
                "One state per LR(1) item [A → α • β , a] (a = look-ahead). Reading X moves the dot over X (solid moves, left to right); [A → α • B β , a] has an ε-move (dashed) to every [B → • γ , b] with b in FIRST(β a) — that is the closure. The start item is highlighted; [S' → S • , $] accepts on $. Hover an item to follow its moves.",
                "items", epsToggle: true)),
            ("DFA", () => AutomatonTab(Automata.LR1Dfa(lr), "lr1-dfa.png",
                "Subset construction of the item NFA: every box Ik lists its LR(1) items (kernel items first, then the closure, look-aheads of one core merged as $/+/-), and an arrow on X is goto(Ik, X). Terminal moves become shifts in ACTION, non-terminal moves become GOTO entries. I0 is the start state; the state with [S' → S • , $] accepts on $. Conflict states are outlined in red. Hover a state to highlight its moves and read its reductions.",
                "states")),
            ("ACTION / GOTO", () =>
            {
                var a = lr.ActionColumns;
                var gcols = lr.GotoColumns;
                var rows = lr.States.Select(s => new[] { s.Id.ToString() }
                    .Concat(a.Select(t => lr.Action.TryGetValue((s.Id, t), out var acts) ? string.Join(" / ", acts) : ""))
                    .Concat(gcols.Select(n => lr.Goto.TryGetValue((s.Id, n), out var gs) ? gs.ToString() : "")).ToArray()).ToList();
                var headers = new[] { "State" }.Concat(a).Concat(gcols).ToList();
                var tv = Table(headers, rows, (row, col) =>
                {
                    if (row < 0)
                        return col == 0 ? null : col <= a.Count ? new CellStyle(B("Accent2"), Soft(B("Accent2"), 0x14), true) : new CellStyle(B("Purple"), Soft(B("Purple"), 0x14), true);
                    if (col == 0) return null;
                    if (col <= a.Count)
                    {
                        if (lr.ConflictCells.Contains((row, a[col - 1]))) return new CellStyle(B("Error"), Soft(B("Error"), 0x30), true, ToolTip: "Conflict: " + rows[row][col]);
                        var txt = rows[row][col];
                        if (txt.Length == 0) return null;
                        var hue = txt.StartsWith("acc") ? B("Success") : txt.StartsWith("s") ? B("Accent2") : B("Orange");
                        string tip = txt.StartsWith("acc") ? "accept" : txt.StartsWith("s") ? $"shift '{a[col - 1]}' and go to state {txt.TrimStart('s')}" : ProdText(txt);
                        return new CellStyle(hue, Soft(hue, 0x16), Bold: txt.StartsWith("acc"), ToolTip: tip);
                    }
                    return rows[row][col].Length > 0 ? new CellStyle(B("Purple"), Soft(B("Purple"), 0x12), ToolTip: $"goto(I{row}, {gcols[col - a.Count - 1]}) = I{rows[row][col]}") : null;
                }, frozenColumns: 1, sticky: true);

                var top = new StackPanel();
                foreach (var c in lr.Conflicts.Take(20)) top.Children.Add(Banner(c, B("Error"), "\uE783"));
                var prods = Disclosure("lr-prods", "Numbered productions", $"{lr.Augmented.Productions.Count} · augmented grammar",
                    () => Table(new[] { "r", "Production" }, lr.Augmented.Productions.Select(p => new[] { p.Index.ToString(), p.ToString() }).ToList(),
                        (row, col) => row >= 0 && col == 0 ? new CellStyle(B("Orange"), Bold: true) : null).Element);
                top.Children.Add(InfoTipRow("sN = shift and go to state N  ·  rN = reduce by production N  ·  acc = accept.\nColumns after the terminals are GOTO entries for non-terminals. Hover any cell to read it in words.", "Reading the table"));
                var dp = new DockPanel();
                DockPanel.SetDock(top, Dock.Top);
                dp.Children.Add(top);
                DockPanel.SetDock(prods, Dock.Bottom);
                ((FrameworkElement)prods).Margin = new Thickness(0, 10, 0, 0);
                dp.Children.Add(prods);
                dp.Children.Add(tv.Element);
                return dp;
            }),
            ("Parsing Trace", () => TraceView(lr.Steps, new[] { "Step", "State stack", "Symbols", "Input", "Action" },
                s => new[] { s.Number.ToString(), s.Stack, s.Symbols, s.Input, s.Action })),
            ("Parse Tree", () => TreeView(lr.Tree, false, "Rightmost derivation in reverse: the tree is built bottom-up, one node per reduction.")));
    }
    // ================================================================ trace + tree helpers

    private FrameworkElement TraceView(List<ParseStep> steps, string[] headers, Func<ParseStep, string[]> row)
    {
        // the trace table is virtualised, but a pathological input can still produce hundreds of thousands of steps, so show the
        // beginning and the end (where ACCEPT / the error is) and say how many rows were left out
        const int maxRows = 60000, tailRows = 2000;
        int totalSteps = steps.Count;
        if (steps.Count > maxRows)
        {
            int omitted = steps.Count - maxRows;
            steps = steps.Take(maxRows - tailRows)
                .Append(new ParseStep { Number = 0, Action = $"… {omitted} steps not shown …" })
                .Concat(steps.Skip(steps.Count - tailRows)).ToList();
        }
        var rows = steps.Select(s => s.Number == 0 ? headers.Select((_, i) => i == 0 ? "…" : i == headers.Length - 1 ? s.Action : "").ToArray() : row(s)).ToList();
        int actionCol = headers.Length - 1;
        var tv = Table(headers, rows, (r, c) =>
        {
            if (r < 0) return null;
            var s = steps[r];
            if (c == actionCol)
                return s.IsError ? new CellStyle(B("Error"), Bold: true) : s.IsAccept ? new CellStyle(B("Success"), Bold: true)
                     : s.Action.StartsWith("Shift") || s.Action.StartsWith("Match") ? new CellStyle(B("Accent2"))
                     : s.Action.StartsWith("Output") ? new CellStyle(B("Purple"))
                     : s.Action.StartsWith("Reduce") ? new CellStyle(B("Orange")) : new CellStyle(B("Purple"));
            if (c == 0) return null;
            return c == actionCol - 1 ? new CellStyle(B("Green")) : null;
        }, frozenColumns: 1, sticky: true);

        int current = steps.Count - 1;
        var label = Txt("", 12, B("TextDim"), mono: true);
        label.Margin = new Thickness(12, 0, 12, 0);
        var highlight = Soft(B("Accent"), 0x40);
        var progressFill = new Border { CornerRadius = new CornerRadius(2), Background = B("AccentGradient"), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        var progress = new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = B("Bg3"), Width = 140, VerticalAlignment = VerticalAlignment.Center, Child = progressFill };

        void Show(int i, bool scroll = true)
        {
            current = Math.Clamp(i, 0, Math.Max(0, steps.Count - 1));
            for (int k = 0; k < tv.RowCount; k++)
            {
                tv.SetRowOpacity(k, k <= current ? 1.0 : 0.18);
                tv.SetRowBackground(k, k == current && current < steps.Count - 1 ? highlight : RowBrush(k));
            }
            label.Text = steps.Count == 0 ? "no steps"
                : steps[current].Number == 0 ? $"… / {totalSteps}" : $"step {steps[current].Number} / {totalSteps}";
            progressFill.Width = steps.Count == 0 ? 0 : 140.0 * (current + 1) / steps.Count;
            if (scroll) tv.ScrollIntoView(current);
        }

        var play = Ui.GhostButton("\uE768", "Play", (_, _) => { }, "Animate the parse step by step");
        var playIcon = (TextBlock)((StackPanel)play.Content).Children[0];
        var playText = (TextBlock)((StackPanel)play.Content).Children[1];
        void SetPlaying(bool on) { playIcon.Text = on ? "\uE769" : "\uE768"; playText.Text = on ? "Pause" : "Play"; }
        void Stop() { _playTimer?.Stop(); SetPlaying(false); }
        play.Click += (_, _) =>
        {
            if (_playTimer?.IsEnabled == true) { Stop(); return; }
            if (current >= steps.Count - 1) Show(0);
            _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            _playTimer.Tick += (_, _) =>
            {
                if (current >= steps.Count - 1) { Stop(); return; }
                Show(current + 1);
            };
            _playTimer.Start();
            SetPlaying(true);
        };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        bar.Children.Add(Ui.GhostButton("\uE892", "", (_, _) => { Stop(); Show(0); }, "First step"));
        bar.Children.Add(Ui.GhostButton("\uE76B", "", (_, _) => { Stop(); Show(current - 1); }, "Previous step"));
        bar.Children.Add(play);
        bar.Children.Add(Ui.GhostButton("\uE76C", "", (_, _) => { Stop(); Show(current + 1); }, "Next step"));
        bar.Children.Add(Ui.GhostButton("\uE893", "", (_, _) => { Stop(); Show(steps.Count - 1); }, "Show all steps"));
        bar.Children.Add(label);
        bar.Children.Add(progress);
        Show(current, scroll: false);

        var dp = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dp.Children.Add(bar);
        dp.Children.Add(tv.Element);
        return dp;
    }

    private FrameworkElement TreeView(ParseTreeNode? root, bool annotated, string caption)
    {
        var view = new ParseTreeView { ShowAttributes = annotated, Root = root };
        var zoomLabel = Txt("100%", 12, B("TextDim"), mono: true);
        zoomLabel.Margin = new Thickness(6, 0, 12, 0);
        void UpdZoom() => zoomLabel.Text = $"{view.Zoom * 100:0}%";
        var treeScroll = Scroll(view);

        void CenterRoot() => treeScroll.ScrollToHorizontalOffset(Math.Max(0, view.RootX * view.Zoom - treeScroll.ViewportWidth / 2));
        void FitWidth(double min)
        {
            if (view.TreeWidth <= 0 || treeScroll.ViewportWidth <= 0) return;
            view.Zoom = Math.Clamp((treeScroll.ViewportWidth - 4) / view.TreeWidth, min, 1.0);
            UpdZoom();
            treeScroll.UpdateLayout();
            CenterRoot();
        }
        treeScroll.Loaded += (_, _) =>
        {
            FitWidth(0.82);
            // a later layout pass of the freshly shown tab can clamp the offset back to 0: centre again once settled
            Dispatcher.BeginInvoke(() => { if (treeScroll.HorizontalOffset == 0) CenterRoot(); }, DispatcherPriority.ContextIdle);
        };
        UpdZoom();

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(IconGroup(
            Ui.GhostButton("\uE71F", "", (_, _) => { view.Zoom /= 1.15; UpdZoom(); }, "Zoom out (Ctrl + wheel)"),
            Ui.GhostButton("\uE8A3", "", (_, _) => { view.Zoom *= 1.15; UpdZoom(); }, "Zoom in (Ctrl + wheel)"),
            Ui.GhostButton("", "Fit", (_, _) => FitWidth(0.2), "Fit the whole tree in the view"),
            Ui.GhostButton("", "1:1", (_, _) => { view.Zoom = 1; UpdZoom(); treeScroll.UpdateLayout(); CenterRoot(); }, "Actual size (100%)"),
            new Border { Child = zoomLabel, Padding = new Thickness(4, 0, 0, 0) }));
        left.Children.Add(Ui.GhostButton("\uE768", "Grow", (_, _) => AnimateTree(view), "Animate the tree being built node by node"));
        var save = Ui.GhostButton("\uE74E", "", (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "PNG image (*.png)|*.png", FileName = annotated ? "annotated-tree.png" : "parse-tree.png" };
            if (dlg.ShowDialog(this) != true) return;
            try { view.SavePng(dlg.FileName); SetStatus("Saved " + dlg.FileName, B("Success")); }
            catch (Exception ex) { SetStatus("Could not save the image: " + ex.Message, B("Error")); }
        }, "Save the tree as a PNG image");
        save.Margin = new Thickness(8, 0, 0, 0);
        left.Children.Add(save);
        DockPanel.SetDock(left, Dock.Left);
        bar.Children.Add(left);
        view.MouseWheel += (_, _) => UpdZoom();

        FrameworkElement Legend()
        {
            var lg = Wrap(Chip("non-terminal", B("Accent")), Chip("terminal (token)", B("Success")), Chip("ε", B("TextDim")));
            if (annotated) lg.Children.Add(Chip("attribute = value", B("Orange"), mono: true));
            return lg;
        }
        var info = InfoTip("How to read this tree", caption + " Ctrl + mouse wheel zooms; drag the scrollbars to pan.", Legend);
        info.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(info);
        var host = new Border { Background = DotGrid(), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = treeScroll, Padding = new Thickness(1) };
        host.SizeChanged += (_, _) => treeScroll.Clip = new RectangleGeometry(new Rect(0, 0, treeScroll.ActualWidth, treeScroll.ActualHeight), 11, 11);
        var dp = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dp.Children.Add(bar);
        dp.Children.Add(host);
        return dp;
    }

    /// <summary>NFA / DFA drawing with zoom, fit, PNG export and a legend.</summary>
    private FrameworkElement AutomatonTab(Automaton fa, string fileName, string caption, string unit, bool epsToggle = false)
    {
        var view = new AutomatonView();
        bool manyEps = fa.EpsilonCount > 120;
        if (manyEps) view.ShowAllEpsilon = false;
        view.Automaton = fa;
        var zoomLabel = Txt("100%", 12, B("TextDim"), mono: true);
        zoomLabel.Margin = new Thickness(6, 0, 12, 0);
        void UpdZoom() => zoomLabel.Text = $"{view.Zoom * 100:0}%";
        var scroll = Scroll(view);
        void Fit(double min)
        {
            if (view.DiagramWidth <= 0 || scroll.ViewportWidth <= 0) return;
            view.Zoom = Math.Clamp(Math.Min((scroll.ViewportWidth - 4) / view.DiagramWidth, Math.Max(min, (scroll.ViewportHeight - 4) / view.DiagramHeight)), min, 1.0);
            UpdZoom();
        }
        scroll.Loaded += (_, _) => { if (view.DiagramWidth > 0 && scroll.ViewportWidth > 0) { view.Zoom = Math.Clamp((scroll.ViewportWidth - 4) / view.DiagramWidth, 0.8, 1.0); UpdZoom(); } };
        view.MouseWheel += (_, _) => UpdZoom();

        var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(IconGroup(
            Ui.GhostButton("\uE71F", "", (_, _) => { view.Zoom /= 1.15; UpdZoom(); }, "Zoom out (Ctrl + wheel)"),
            Ui.GhostButton("\uE8A3", "", (_, _) => { view.Zoom *= 1.15; UpdZoom(); }, "Zoom in (Ctrl + wheel)"),
            Ui.GhostButton("", "Fit", (_, _) => Fit(0.15), "Fit the whole automaton in the view"),
            Ui.GhostButton("", "1:1", (_, _) => { view.Zoom = 1; UpdZoom(); }, "Actual size (100%)"),
            new Border { Child = zoomLabel, Padding = new Thickness(4, 0, 0, 0) }));
        if (epsToggle && fa.EpsilonCount > 0)
        {
            var eps = new CheckBox { Content = "Show all ε-moves", IsChecked = view.ShowAllEpsilon, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0), Foreground = B("TextDim"), ToolTip = $"{fa.EpsilonCount} ε-moves. Off: only the hovered item's ε-moves are drawn." };
            eps.Checked += (_, _) => view.ShowAllEpsilon = true;
            eps.Unchecked += (_, _) => view.ShowAllEpsilon = false;
            left.Children.Add(eps);
        }
        var save = Ui.GhostButton("\uE74E", "", (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "PNG image (*.png)|*.png", FileName = fileName };
            if (dlg.ShowDialog(this) != true) return;
            try { view.SavePng(dlg.FileName); SetStatus("Saved " + dlg.FileName, B("Success")); }
            catch (Exception ex) { SetStatus("Could not save the image: " + ex.Message, B("Error")); }
        }, "Save the diagram as a PNG image");
        save.Margin = new Thickness(8, 0, 0, 0);
        left.Children.Add(save);
        var count = Txt(fa.Truncated ? $"{fa.States.Count} of {fa.TotalStates} {unit} drawn" : $"{fa.States.Count} states · {fa.Edges.Count} transitions" + (fa.EpsilonCount > 0 ? $" ({fa.EpsilonCount} ε)" : "") + $" · {unit}",
            12, fa.Truncated ? B("Warning") : B("TextFaint"));
        count.VerticalAlignment = VerticalAlignment.Center;
        count.Margin = new Thickness(14, 0, 0, 0);
        left.Children.Add(count);
        DockPanel.SetDock(left, Dock.Left);
        bar.Children.Add(left);

        FrameworkElement Legend() => Wrap(Chip("start state", B("Accent")), Chip("accepting (double border / $ → accept)", B("Success")),
            Chip("token move", B("Green"), mono: true), Chip("non-terminal move", B("Purple"), mono: true), Chip("ε-move (dashed)", B("TextDim"), mono: true), Chip("conflict", B("Error")));
        var info = InfoTip(fa.Title, caption + " Ctrl + mouse wheel zooms.", Legend);
        info.HorizontalAlignment = HorizontalAlignment.Right;
        bar.Children.Add(info);
        var host = new Border { Background = DotGrid(), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = scroll, Padding = new Thickness(1) };
        host.SizeChanged += (_, _) => scroll.Clip = new RectangleGeometry(new Rect(0, 0, scroll.ActualWidth, scroll.ActualHeight), 11, 11);
        var dp = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dp.Children.Add(bar);
        dp.Children.Add(host);
        return dp;
    }

    private void AnimateTree(ParseTreeView view)
    {
        _playTimer?.Stop();
        int n = 1;
        view.RevealCount = n;
        double interval = Math.Max(15, 1800.0 / Math.Max(1, view.NodeCount));
        // big trees reveal several nodes per tick so the whole animation never takes more than ~6 s
        int perTick = Math.Max(1, (int)Math.Ceiling(view.NodeCount * interval / 6000));
        _playTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(interval) };
        _playTimer.Tick += (_, _) =>
        {
            n += perTick;
            view.RevealCount = n;
            if (n >= view.NodeCount) { _playTimer!.Stop(); view.RevealCount = int.MaxValue; }
        };
        _playTimer.Start();
    }

    // ================================================================ 05 Semantic

    private FrameworkElement SemanticPage()
    {
        var r = _result!;
        const string desc = "Semantic rules attached to productions compute attributes (type, place, val, pairs, depth, inherited 'in'), check types and declarations, and emit three-address code.";
        const string ov = "PHASE 05  ·  SYNTAX-DIRECTED TRANSLATION";
        if (r.Semantic == null) return SkippedPage("05", "Semantic Analysis", "", CompilerPipeline.PSemantic);
        var sem = r.Semantic;
        var summary = SummaryLine(sem.Success ? (sem.Warnings.Count > 0 ? B("Warning") : B("Success")) : B("Error"),
            sem.Success ? new Seg("All checks passed", "", B("Success")) : new Seg($"{sem.Errors.Count}", sem.Errors.Count == 1 ? "semantic error" : "semantic errors", B("Error"), Alert: true),
            sem.Warnings.Count > 0 ? new Seg(sem.Warnings.Count.ToString(), "warnings", B("Warning"), Alert: true) : new Seg("0", "warnings"),
            new Seg(sem.Rules.Count.ToString(), "SDT rules"),
            new Seg(sem.Code.Count.ToString(), "TAC emitted"));
        var header = Header("05", "Semantic Analysis", desc, null, ov, summary);
        var above = new List<FrameworkElement>();
        if (!sem.Success) above.Add(Banner($"{sem.Errors.Count} semantic error(s): {sem.Errors[0].Location}  {sem.Errors[0].Message}", B("Error"), "\uE783"));

        int diag = sem.Errors.Count + sem.Warnings.Count;
        return TabbedPage(header, above,
            ("SDT Scheme", () =>
            {
                var tv = Table(new[] { "#", "Production", "Semantic rule / action" }, sem.Rules.Select(x => new[] { x.Index.ToString(), x.Production, x.Rule }).ToList(),
                    (row, col) => row >= 0 && col == 1 ? new CellStyle(B("Purple"), Bold: true) : row >= 0 && col == 2 ? new CellStyle(B("Orange"), ToolTip: sem.Rules[row].Rule) : null, frozenColumns: 1, sticky: true);
                return Fill(InfoTipRow("Each production carries a semantic rule. Rules are synthesized (computed from children) except 'in' / 'inh', which are inherited from the parent or left sibling. Hover a rule to read it in full.", "Syntax-directed definition"), tv.Element);
            }),
            ("Annotated Parse Tree", () => TreeView(sem.Tree, true, "Each node shows the attribute values computed by the semantic rules.")),
            ("Translation Steps", () =>
            {
                var rows = sem.Trace.Select((t, i) => new[] { (i + 1).ToString(), t }).ToList();
                if (rows.Count == 0) return Empty("No semantic actions were executed.");
                return Table(new[] { "#", "Action" }, rows, (row, col) => row >= 0 && col == 1
                    ? new CellStyle(sem.Trace[row].StartsWith("emit") ? B("Accent2") : sem.Trace[row].StartsWith("addtype") ? B("Pink") : B("Text")) : null, frozenColumns: 1, sticky: true).Element;
            }),
            ($"Diagnostics ({diag})", () =>
            {
                var all = sem.Errors.Concat(sem.Warnings).ToList();
                FrameworkElement Checks() => Table(new[] { "Check", "Rule" }, new List<string[]>
                {
                    new[] { "Undeclared variable", "every id used in an expression or on the left of '=' must be declared" },
                    new[] { "Redeclaration", "a name may be declared only once (addtype fails if the entry already has a type)" },
                    new[] { "Char in arithmetic", "+ - * / are defined only for int and float operands" },
                    new[] { "Assignment compatibility", "char ↔ number is an error; float → int is a warning (loss of precision)" },
                    new[] { "Implicit conversion", "int op float → float (warning)" },
                    new[] { "Division by zero", "a constant divisor that evaluates to 0 is an error" },
                    new[] { "Balanced parentheses", "pairs and depth are synthesized for every ( … ) group" },
                }, (row, col) => row >= 0 && col == 0 ? new CellStyle(B("Accent2"), Bold: true, Mono: false) : row >= 0 ? new CellStyle(B("TextDim"), Mono: false) : null, stretchLast: true).Element;
                var sp = new StackPanel();
                if (all.Count == 0)
                {
                    var ok = SummaryLine(B("Success"), new Seg("No semantic errors or warnings", "", B("Success")));
                    ok.Margin = new Thickness(0, 0, 0, 12);
                    sp.Children.Add(ok);
                }
                else
                {
                    sp.Children.Add(Table(new[] { "Severity", "Location", "Message" }, all.Select(e => new[] { e.IsWarning ? "Warning" : "Error", e.Location, e.Message }).ToList(),
                        (row, col) => row >= 0 && col == 0 ? new CellStyle(all[row].IsWarning ? B("Warning") : B("Error"), Bold: true) : row >= 0 && col == 2 ? new CellStyle(B("Text"), Mono: false) : null, stretchLast: true).Element);
                    sp.Children.Add(new Border { Height = 12 });
                }
                sp.Children.Add(Disclosure(all.Count == 0 ? "sem-checks-ok" : "sem-checks", "Checks performed", "7 rules", Checks, open: all.Count == 0));
                return Scroll(sp);
            }));
    }

    // ================================================================ 06 TAC

    private FrameworkElement TacPage()
    {
        var r = _result!;
        if (r.Tac == null) return SkippedPage("06", "Intermediate Code", "", CompilerPipeline.PTac);
        var tac = r.Tac;
        var summary = SummaryLine(B("Success"),
            new Seg(tac.Count.ToString(), "instructions"),
            new Seg(tac.Count(i => TacInstr.IsTemp(i.Result)).ToString(), "temporaries"),
            new Seg(tac.Count(i => i.IsBinary).ToString(), "operations"),
            new Seg(tac.Count(i => i.IsCopy).ToString(), "copies"));
        var header = Header("06", "Intermediate Code Generation", "Three-address code emitted by the semantic actions, shown as a listing, as quadruples and as triples.", summary: summary);
        var above = new List<FrameworkElement>();
        if (tac.Count == 0)
            above.Add(Banner(r.Semantic?.Symbols.Entries.Any(e => e.Declared) == true
                ? "This program only declares variables, so no executable code is produced (declarations become .DATA entries during code generation)."
                : "The program is empty, so no executable code is produced.", B("Accent2"), "\uE946"));

        return TabbedPage(header, above,
            ("Three-Address Code", () => tac.Count == 0 ? Empty("No three-address code for this program.") : Table(new[] { "#", "Instruction" }, tac.Select((t, i) => new[] { $"({i})", t.ToString() }).ToList(),
                (row, col) => row >= 0 && col == 1 ? new CellStyle(TacInstr.IsTemp(tac[row].Result) ? B("Text") : B("Accent2"), Bold: !TacInstr.IsTemp(tac[row].Result)) : null, frozenColumns: 1, sticky: true).Element),
            ("Quadruples", () => tac.Count == 0 ? Empty("No quadruples for this program.") : Table(new[] { "#", "op", "arg1", "arg2", "result" },
                tac.Select((t, i) => new[] { $"({i})", t.Op, t.Arg1, t.Arg2, t.Result }).ToList(),
                (row, col) => row >= 0 && col == 1 ? new CellStyle(B("Pink"), Bold: true) : row >= 0 && col == 4 ? new CellStyle(B("Accent2")) : null, frozenColumns: 1, sticky: true).Element),
            ("Triples", () =>
            {
                var def = new Dictionary<string, int>();
                var rows = new List<string[]>();
                for (int i = 0; i < tac.Count; i++)
                {
                    var t = tac[i];
                    string Ref(string a) => def.TryGetValue(a, out var k) ? $"({k})" : a;
                    rows.Add(t.IsCopy ? new[] { $"({i})", "=", t.Result, Ref(t.Arg1) } : new[] { $"({i})", t.Op, Ref(t.Arg1), Ref(t.Arg2) });
                    if (TacInstr.IsTemp(t.Result)) def[t.Result] = i;
                }
                return Fill(InfoTipRow("In triples, temporaries disappear: a result is referred to by the position (i) of the instruction that computes it.", "Triples"),
                    Table(new[] { "#", "op", "arg1", "arg2" }, rows, (row, col) => row >= 0 && col == 1 ? new CellStyle(B("Pink"), Bold: true) : row >= 0 && rows[row][col].StartsWith("(") && col > 1 ? new CellStyle(B("Orange")) : null, frozenColumns: 1, sticky: true).Element);
            }));
    }

    // ================================================================ 07 Optimization

    private FrameworkElement OptPage()
    {
        var r = _result!;
        if (r.Optimized == null) return SkippedPage("07", "Code Optimization", "", CompilerPipeline.POpt);
        var o = r.Optimized;
        double pct = o.Before.Count == 0 ? 0 : 100.0 * o.Saved / o.Before.Count;
        var summary = SummaryLine(B("Success"),
            new Seg($"{o.Before.Count} → {o.After.Count}", "instructions"),
            new Seg($"−{pct:0}%", "", B("Success")),
            new Seg(o.Steps.Count.ToString(), "transformations", Tip: () => RichTip("Techniques", "Constant folding · constant & copy propagation · algebraic simplification · common sub-expression elimination · copy coalescing · dead-code elimination")),
            new Seg(o.Passes.ToString(), "passes"));
        var header = Header("07", "Code Optimization", "Machine-independent optimisations on the basic block, repeated until no rule applies.", summary: summary);

        return TabbedPage(header, Array.Empty<FrameworkElement>(),
            ("Before / After", () =>
            {
                var cols = new Grid();
                cols.ColumnDefinitions.Add(new ColumnDefinition());
                cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(14) });
                cols.ColumnDefinitions.Add(new ColumnDefinition());
                FrameworkElement Cap(string text, Brush hue) { var c = Txt(text, 11.5, hue, bold: true); c.Margin = new Thickness(0, 0, 0, 8); return c; }
                var before = Fill(Cap($"BEFORE · {o.Before.Count}", B("TextDim")),
                    Table(new[] { "#", "Three-address code" }, o.Before.Select((t, i) => new[] { $"({i})", t.ToString() }).ToList(), stretchLast: true, sticky: true).Element);
                var after = Fill(Cap($"AFTER · {o.After.Count}", B("Success")),
                    Table(new[] { "#", "Optimized code", "Applied" }, o.After.Select((t, i) => new[] { $"({i})", t.ToString(), t.Note }).ToList(),
                        (row, col) => row >= 0 && col == 1 ? new CellStyle(B("Success"), Bold: true) : row >= 0 && col == 2 ? new CellStyle(B("Orange"), Mono: false, ToolTip: o.After[row].Note) : null, stretchLast: true, sticky: true).Element);
                cols.Children.Add(before);
                Grid.SetColumn(after, 2);
                cols.Children.Add(after);
                return cols;
            }),
            ($"Transformations ({o.Steps.Count})", () =>
            {
                if (o.Steps.Count == 0) return Stack(Banner("The code is already optimal — no rule applies.", B("Accent2"), "\uE946"));
                return Fill(InfoTipRow("Constant folding · constant & copy propagation · algebraic simplification · common sub-expression elimination · copy coalescing · dead-code elimination. The rules run in passes until nothing changes.", "Techniques applied"),
                    Table(new[] { "Pass", "Technique", "Before", "After" }, o.Steps.Select(s => new[] { s.Pass.ToString(), s.Rule, s.Before, s.After }).ToList(),
                        (row, col) => row < 0 ? null : col == 1 ? new CellStyle(TechniqueBrush(o.Steps[row].Rule), Bold: true, Mono: false) : col == 2 ? new CellStyle(B("TextDim")) : col == 3 ? new CellStyle(o.Steps[row].After == "(removed)" ? B("Error") : B("Success")) : null, sticky: true).Element);
            }));
    }
    private static Brush TechniqueBrush(string rule) =>
        rule.StartsWith(Optimizer.Folding) ? B("Orange") :
        rule.StartsWith(Optimizer.ConstProp) ? B("Pink") :
        rule.StartsWith(Optimizer.CopyProp) ? B("Purple") :
        rule.StartsWith(Optimizer.Algebraic) ? B("Accent2") :
        rule.StartsWith(Optimizer.Cse) ? B("Blue") :
        rule.StartsWith(Optimizer.Coalesce) ? B("Green") : B("Error");

    // ================================================================ 08 Code generation

    private FrameworkElement GenPage()
    {
        var r = _result!;
        if (r.Asm == null) return SkippedPage("08", "Code Generation", "", CompilerPipeline.PGen);
        var asm = r.Asm;
        const string regText = "Temporaries live in registers and are freed after their last use; a result's register is reused for the next operation. User variables are stored to memory. When all four registers are busy, the temporary used farthest in the future is spilled.";
        var summary = SummaryLine(B("Success"),
            new Seg(asm.InstructionCount.ToString(), "instructions", Tip: () => RichTip("TAC → target", $"{r.Optimized!.After.Count} optimized three-address instructions became {asm.InstructionCount} target instructions.")),
            new Seg($"{asm.RegistersUsed} / 4", "registers", Tip: () => RichTip("Register allocation", regText)),
            new Seg(asm.Lines.Count(l => l.Op is "DW" or "DD" or "DB").ToString(), "data items"));
        var header = Header("08", "Target Code Generation", "Register-based assembly produced from the optimized three-address code with a simple register descriptor (R0–R3).", summary: summary);

        var ed = new ICSharpCode.AvalonEdit.TextEditor
        {
            Text = asm.Text,
            IsReadOnly = true,
            FontFamily = MonoFont,
            FontSize = 13.5,
            ShowLineNumbers = true,
            Background = Brushes.Transparent,
            Foreground = B("Text"),
            LineNumbersForeground = B("LineNo"),
            SyntaxHighlighting = Highlighting.Asm,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        ed.TextArea.SelectionBrush = B("Selection");

        FrameworkElement InstructionSet() => Table(new[] { "Instruction", "Meaning" }, new List<string[]>
        {
            new[] { "MOV d, s", "d ← s" },
            new[] { "ADD R, s", "R ← R + s" },
            new[] { "SUB R, s", "R ← R − s" },
            new[] { "MUL R, s", "R ← R × s" },
            new[] { "DIV R, s", "R ← R ÷ s" },
            new[] { "xxxF", "floating-point variant" },
            new[] { "#k", "immediate constant k" },
            new[] { "DW / DD / DB", "reserve int / float / char" },
            new[] { "HALT", "stop execution" },
        }, (row, col) => row >= 0 && col == 0 ? new CellStyle(B("Accent2"), Bold: true) : row >= 0 ? new CellStyle(B("TextDim"), Mono: false) : null).Element;

        var edBar = new DockPanel();
        var edIcon = Icon("\uE950", 12, B("Accent2"));
        edIcon.Margin = new Thickness(0, 0, 8, 0);
        edBar.Children.Add(edIcon);
        edBar.Children.Add(Txt("program.asm", 12.5));
        var right = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var asmTag = Chip("register machine · R0–R3", B("TextDim"), size: 10.5);
        asmTag.Margin = new Thickness(0, 0, 10, 0);
        right.Children.Add(asmTag);
        var isa = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Help, Background = Brushes.Transparent };
        isa.Children.Add(Icon("\uE946", 11, B("TextDim")));
        var isaT = Txt("Instruction set", 12, B("TextDim"));
        isaT.Margin = new Thickness(6, 0, 0, 0);
        isa.Children.Add(isaT);
        WithTip(isa, () => RichTip("Instruction set", "The target is a simple register machine with four registers R0–R3.", InstructionSet()));
        right.Children.Add(isa);
        var copy = Ui.GhostButton("\uE8C8", "", (_, _) =>
        {
            // the clipboard can be locked by another application for a moment
            try { Clipboard.SetText(asm.Text); SetStatus("Assembly copied to clipboard", B("Success")); }
            catch (Exception ex) { SetStatus("Could not copy to the clipboard: " + ex.Message, B("Error")); }
        }, "Copy the assembly");
        copy.Padding = new Thickness(8, 4, 8, 4);
        copy.Margin = new Thickness(0, 0, 6, 0);
        right.Children.Add(copy);
        var save = Ui.GhostButton("\uE74E", "", (_, _) =>
        {
            var dlg = new SaveFileDialog { Filter = "Assembly (*.asm)|*.asm", FileName = "program.asm" };
            if (dlg.ShowDialog(this) != true) return;
            try { System.IO.File.WriteAllText(dlg.FileName, asm.Text); SetStatus("Saved " + dlg.FileName, B("Success")); }
            catch (Exception ex) { SetStatus("Could not save the file: " + ex.Message, B("Error")); }
        }, "Save as .asm");
        save.Padding = new Thickness(8, 4, 8, 4);
        right.Children.Add(save);
        edBar.Children.Add(right);
        var edHead = new Border { Padding = new Thickness(12, 6, 8, 6), BorderBrush = B("Line"), BorderThickness = new Thickness(0, 0, 0, 1), Background = B("Bg2"), CornerRadius = new CornerRadius(12, 12, 0, 0), Child = edBar };
        var edDock = new DockPanel();
        DockPanel.SetDock(edHead, Dock.Top);
        edDock.Children.Add(edHead);
        ed.Margin = new Thickness(4, 8, 4, 4);
        edDock.Children.Add(ed);
        var edHost = new Border { Background = B("EditorBg"), BorderBrush = B("Line"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = edDock };
        return FillPage(header, Array.Empty<FrameworkElement>(), edHost);
    }}
