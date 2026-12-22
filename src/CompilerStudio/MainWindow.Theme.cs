using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CompilerCore.Pipeline;
using CompilerStudio.Controls;
using static CompilerStudio.Controls.Ui;

namespace CompilerStudio;

/// <summary>Light/dark switching (with a circular reveal), the ambient aurora and the phase rail.</summary>
public partial class MainWindow
{
    private readonly List<(Ellipse Blob, RadialGradientBrush Brush)> _aurora = new();
    private bool _themeBusy;

    private void InitTheme()
    {
        BuildAurora();
        PlaceThemeKnob(animate: false);
        HeaderAddon = BuildPhaseRail;
        Theme.Changed += () =>
        {
            ApplyEditorColors(SourceEditor);
            ApplyEditorColors(GrammarEditor);
            SourceEditor.SyntaxHighlighting = Highlighting.MiniC;
            GrammarEditor.SyntaxHighlighting = Highlighting.Grammar;
            ApplyNativeChrome();
            TintAurora(animate: false);
        };
    }

    // ------------------------------------------------------------------ switch

    private void ThemeSwitch_Click(object sender, MouseButtonEventArgs e) => ToggleTheme();

    private void ToggleTheme()
    {
        if (_themeBusy) return;
        _themeBusy = true;

        // 1) freeze the current look into a bitmap laid over the window
        bool overlay = RootBorder.ActualWidth > 0 && RootBorder.ActualHeight > 0;
        if (overlay)
        {
            var bmp = Snapshot((FrameworkElement)ThemeOverlay.Parent);
            ThemeOverlay.Source = bmp;
            ThemeOverlay.Clip = null;
            ThemeOverlay.Visibility = Visibility.Visible;
        }

        // 2) swap palettes underneath and refresh everything built in code
        bool light = !Theme.IsLight;
        Theme.Apply(light);
        Settings.LightTheme = light;
        PlaceThemeKnob(animate: true);
        if (_result != null) UpdateChrome();
        RenderPage();

        if (!overlay) { _themeBusy = false; return; }

        // 3) reveal the new theme through a circle growing out of the switch
        var grid = (FrameworkElement)ThemeOverlay.Parent;
        var c = ThemeSwitch.TranslatePoint(new Point(ThemeSwitch.ActualWidth / 2, ThemeSwitch.ActualHeight / 2), grid);
        double rMax = new[] { new Point(0, 0), new Point(grid.ActualWidth, 0), new Point(0, grid.ActualHeight), new Point(grid.ActualWidth, grid.ActualHeight) }
            .Max(p => (p - c).Length) + 20;
        var hole = new EllipseGeometry(c, 0, 0);
        ThemeOverlay.Clip = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, grid.ActualWidth, grid.ActualHeight)), hole);
        var dur = TimeSpan.FromMilliseconds(620);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var anim = new DoubleAnimation(0, rMax, dur) { EasingFunction = ease };
        anim.Completed += (_, _) =>
        {
            ThemeOverlay.Visibility = Visibility.Collapsed;
            ThemeOverlay.Source = null;
            ThemeOverlay.Clip = null;
            _themeBusy = false;
        };
        hole.BeginAnimation(EllipseGeometry.RadiusXProperty, new DoubleAnimation(0, rMax, dur) { EasingFunction = ease });
        hole.BeginAnimation(EllipseGeometry.RadiusYProperty, anim);
    }

    private void PlaceThemeKnob(bool animate)
    {
        double x = Theme.IsLight ? 26 : 0;
        ThemeKnobIcon.Text = Theme.IsLight ? "\uE706" : "\uE708";
        if (animate)
            ThemeKnobShift.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(x, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut } });
        else
        {
            ThemeKnobShift.BeginAnimation(TranslateTransform.XProperty, null);
            ThemeKnobShift.X = x;
        }
    }

    private static void ApplyEditorColors(ICSharpCode.AvalonEdit.TextEditor ed)
    {
        ed.TextArea.SelectionBrush = B("Selection");
        ed.TextArea.Caret.CaretBrush = B("Accent2");
        ed.TextArea.TextView.CurrentLineBackground = B("CurrentLine");
        ed.TextArea.TextView.CurrentLineBorder = new Pen(B("CurrentLineBorder"), 1);
        ed.TextArea.TextView.LinkTextForegroundBrush = B("Accent2");
        ed.TextArea.TextView.Redraw();
    }

    // ------------------------------------------------------------------ aurora

    private void BuildAurora()
    {
        // (relative x, relative y, width, height, glide x, glide y, unused)
        var spec = new (double X, double Y, double W, double H, double Dx, double Dy, double S)[]
        {
            (-0.18, -0.45, 760, 560, 90, 50, 23),
            (0.62, -0.40, 680, 520, -80, 70, 29),
            (0.20, 0.55, 820, 520, 70, -60, 34),
        };
        foreach (var s in spec)
        {
            var brush = new RadialGradientBrush { GradientOrigin = new Point(0.5, 0.5) };
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
            brush.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
            var e = new Ellipse { Width = s.W, Height = s.H, Fill = brush, CacheMode = new BitmapCache(0.5) };
            var tt = new TranslateTransform();
            e.RenderTransform = tt;
            Aurora.Children.Add(e);
            _aurora.Add((e, brush));

            void Place()
            {
                Canvas.SetLeft(e, Aurora.ActualWidth * s.X);
                Canvas.SetTop(e, Aurora.ActualHeight * Math.Max(-0.5, s.Y) + (s.Y > 0 ? 0 : 0));
            }
            Aurora.SizeChanged += (_, _) => Place();

            _auroraShift.Add((tt, s.Dx, s.Dy));
        }
        TintAurora(animate: false);
    }

    // The blobs used to drift forever; because they sit behind the whole page, every drift frame re-composited
    // all the content above them (~17% of a CPU core while idle). Now they glide to a new spot only when a
    // compile finishes (together with the result tint) and then rest: same look, zero idle cost.
    private readonly List<(TranslateTransform T, double Dx, double Dy)> _auroraShift = new();
    private int _auroraGlide;

    private void GlideAurora()
    {
        _auroraGlide++;
        var rnd = new Random(_auroraGlide * 7919);
        foreach (var (tt, dx, dy) in _auroraShift)
        {
            double f = _auroraGlide % 2 == 1 ? 0.55 + 0.45 * rnd.NextDouble() : 0.15 * rnd.NextDouble();
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };
            var ax = new DoubleAnimation(dx * f, TimeSpan.FromMilliseconds(2600)) { EasingFunction = ease };
            var ay = new DoubleAnimation(dy * f, TimeSpan.FromMilliseconds(2600)) { EasingFunction = ease };
            Timeline.SetDesiredFrameRate(ax, 30);
            Timeline.SetDesiredFrameRate(ay, 30);
            tt.BeginAnimation(TranslateTransform.XProperty, ax);
            tt.BeginAnimation(TranslateTransform.YProperty, ay);
        }
    }
    /// <summary>Colours the aurora: brand purple/cyan, with the third blob following the compile result.</summary>
    private void TintAurora(bool animate)
    {
        var cols = Theme.Aurora;
        if (_result != null)
            cols[2] = _result.Success ? Theme.Tone("Success") : Theme.Tone("Error");
        double op = Theme.AuroraOpacity;
        if (animate) GlideAurora();
        for (int i = 0; i < _aurora.Count; i++)
        {
            var (blob, brush) = _aurora[i];
            var c = cols[Math.Min(i, cols.Length - 1)];
            byte a = (byte)(255 * op * (i == 2 ? 0.8 : 1));
            var inner = Color.FromArgb(a, c.R, c.G, c.B);
            var outer = Color.FromArgb(0, c.R, c.G, c.B);
            if (animate)
            {
                brush.GradientStops[0].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(inner, TimeSpan.FromMilliseconds(900)));
                brush.GradientStops[1].BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(outer, TimeSpan.FromMilliseconds(900)));
            }
            else
            {
                brush.GradientStops[0].BeginAnimation(GradientStop.ColorProperty, null);
                brush.GradientStops[1].BeginAnimation(GradientStop.ColorProperty, null);
                brush.GradientStops[0].Color = inner;
                brush.GradientStops[1].Color = outer;
            }
        }
    }

    // ------------------------------------------------------------------ phase rail

    private static readonly (string Num, Page Page, string Phase)[] RailPhases =
    {
        ("01", Page.Lexer, CompilerPipeline.PLexer), ("02", Page.Symbols, CompilerPipeline.PSymbols),
        ("03", Page.LL1, CompilerPipeline.PLL1), ("04", Page.LR1, CompilerPipeline.PLR1),
        ("05", Page.Semantic, CompilerPipeline.PSemantic), ("06", Page.Tac, CompilerPipeline.PTac),
        ("07", Page.Opt, CompilerPipeline.POpt), ("08", Page.Gen, CompilerPipeline.PGen),
    };

    /// <summary>Compact 8-segment pipeline shown at the right of each phase header; the current phase is lit.</summary>
    private FrameworkElement? BuildPhaseRail(string number)
    {
        if (_result == null || number is "◆") return null;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (num, page, phase) in RailPhases)
        {
            var st = _result.Phase(phase).Status;
            bool current = num == number;
            Brush fill = st switch
            {
                PhaseStatus.Success => B("Success"),
                PhaseStatus.Warning => B("Warning"),
                PhaseStatus.Failed => B("Error"),
                _ => B("Bg4")
            };
            var seg = new Border
            {
                Width = current ? 34 : 16, Height = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 0, 4, 0),
                Background = current ? B("AccentGradientH") : fill,
                Opacity = current ? 1 : st is PhaseStatus.Skipped or PhaseStatus.NotRun ? 0.7 : 0.85,
                Cursor = Cursors.Hand,
                ToolTip = $"{num} · {phase} — {st}",
                VerticalAlignment = VerticalAlignment.Center
            };
            if (current) seg.Effect = (System.Windows.Media.Effects.Effect)FindResource("GlowShadow");
            var target = page;
            seg.MouseLeftButtonUp += (_, _) => Navigate(target);
            row.Children.Add(seg);
        }
        return row;
    }
}
