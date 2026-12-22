using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;

namespace CompilerStudio.Controls;

public sealed record CellStyle(Brush? Foreground = null, Brush? Background = null, bool Bold = false, bool Mono = true, string? ToolTip = null);

public sealed class TableView
{
    public required FrameworkElement Element { get; init; }
    public required int RowCount { get; init; }

    // resting background / opacity per row; realised rows read these, so virtualised rows stay in sync
    internal Brush?[] Back = Array.Empty<Brush?>();
    internal double[] Op = Array.Empty<double>();
    internal Func<int, Border?> Realized = _ => null;
    internal Action<int> Reveal = _ => { };

    /// <summary>Sets a row's resting background (hover returns to it).</summary>
    public void SetRowBackground(int row, Brush b)
    {
        if (row < 0 || row >= RowCount) return;
        Back[row] = b;
        if (Realized(row) is { } r) { r.Tag = b; if (r.BorderBrush == null) r.Background = b; }
    }

    public void SetRowOpacity(int row, double op)
    {
        if (row < 0 || row >= RowCount || Op[row] == op) return;
        Op[row] = op;
        if (Realized(row) is { Child: Panel p }) foreach (UIElement c in p.Children) c.Opacity = op;
    }

    public void ScrollIntoView(int row) { if (row >= 0 && row < RowCount) Reveal(row); }
}

/// <summary>ItemsControl whose rows are built on demand by a callback (row index → element) and virtualised.</summary>
internal sealed class VirtualRows : ItemsControl
{
    public Func<int, FrameworkElement> Build = _ => new Border();
    public readonly Dictionary<int, FrameworkElement> Live = new();
    protected override bool IsItemItsOwnContainerOverride(object item) => false;
    protected override DependencyObject GetContainerForItemOverride() => new ContentPresenter();
    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        int i = (int)item;
        var row = Build(i);
        Live[i] = row;
        ((ContentPresenter)element).Content = row;
        ((ContentPresenter)element).Tag = i;
    }
    protected override void ClearContainerForItemOverride(DependencyObject element, object item)
    {
        if (((ContentPresenter)element).Content is FrameworkElement b && Live.TryGetValue((int)item, out var cur) && cur == b) Live.Remove((int)item);
        ((ContentPresenter)element).Content = null;
    }

    /// <summary>Puts the ScrollViewer inside the template, so the VirtualizingStackPanel owns the scrolling.</summary>
    public ScrollViewer UseScroller(bool horizontal)
    {
        var svf = new FrameworkElementFactory(typeof(ScrollViewer), "sv");
        svf.SetValue(ScrollViewer.CanContentScrollProperty, true);
        svf.SetValue(UIElement.FocusableProperty, false);
        svf.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        svf.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        svf.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = svf };
        ApplyTemplate();
        return (ScrollViewer)Template.FindName("sv", this);
    }

    public VirtualRows()
    {
        Focusable = false;
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
        ScrollViewer.SetCanContentScroll(this, true);
        ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
    }
}
/// <summary>Factory for the styled building blocks used on every page.</summary>
public static class Ui
{
    public static Brush B(string key) => (Brush)Application.Current.Resources[key];
    public static FontFamily MonoFont => (FontFamily)Application.Current.Resources["MonoFont"];
    public static FontFamily IconFont => (FontFamily)Application.Current.Resources["IconFont"];
    public static FontFamily DisplayFont => (FontFamily)Application.Current.Resources["DisplayFont"];
    public static FontFamily UiFontFamily => (FontFamily)Application.Current.Resources["UiFont"];

    private static Brush AltRow => B("AltRow");
    private static Brush HoverRow => B("HoverRow");

    /// <summary>Optional element shown at the right of every page header (set by the main window: the phase rail).</summary>
    public static Func<string, FrameworkElement?>? HeaderAddon { get; set; }

    public static Brush Hex(string hex)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
        b.Freeze();
        return b;
    }

    public static Brush RowBrush(int r) => r % 2 == 1 ? AltRow : Brushes.Transparent;

    public static TextBlock Txt(string text, double size = 13, Brush? fg = null, bool bold = false, bool mono = false, bool wrap = false)
    {
        var t = new TextBlock
        {
            Text = text,
            FontSize = size,
            Foreground = fg ?? B("Text"),
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (mono) t.FontFamily = MonoFont;
        return t;
    }

    public static TextBlock Icon(string glyph, double size = 14, Brush? fg = null) =>
        new() { Text = glyph, FontFamily = IconFont, FontSize = size, Foreground = fg ?? B("TextDim"), VerticalAlignment = VerticalAlignment.Center };

    public static Border Card(UIElement child, Thickness? padding = null, Thickness? margin = null) => new()
    {
        Background = B("CardFill"),
        BorderBrush = B("CardBorder"),
        BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(12),
        Padding = padding ?? new Thickness(18),
        Margin = margin ?? new Thickness(0),
        Child = child
    };

    public static Border Chip(string text, Brush fg, Brush? bg = null, bool mono = false, double size = 11.5)
    {
        var t = Txt(text, size, fg, bold: true, mono: mono);
        return new Border
        {
            Background = bg ?? Soft(fg, 0x1E),
            BorderBrush = Soft(fg, 0x33),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(20),
            Padding = new Thickness(9, 2, 9, 3),
            Margin = new Thickness(0, 0, 6, 6),
            Child = t,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    public static Brush Soft(Brush b, byte alpha = 0x26)
    {
        if (b is SolidColorBrush s)
        {
            var c = s.Color;
            var r = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B));
            r.Freeze();
            return r;
        }
        return B("Bg3");
    }

    /// <summary>KPI tile: hue hairline, caps label, large count-up value with gradient ink, glowing icon.</summary>
    public static FrameworkElement Stat(string label, string value, Brush accent, string? icon = null)
    {
        var hue = (accent as SolidColorBrush)?.Color ?? Theme.Tone("Accent");
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var sp = new StackPanel();
        sp.Children.Add(Txt(label.ToUpperInvariant(), 10.5, B("TextDim"), bold: true));
        var v = Txt(value, 28, Ink(hue), bold: true);
        v.FontFamily = DisplayFont;
        v.Margin = new Thickness(0, 2, 0, -2);
        v.TextTrimming = TextTrimming.CharacterEllipsis;
        CountUp(v, value);
        sp.Children.Add(v);
        g.Children.Add(sp);
        if (icon != null)
        {
            var glow = new Ellipse
            {
                Width = 74, Height = 74, Margin = new Thickness(-22), IsHitTestVisible = false,
                Fill = new RadialGradientBrush(Color.FromArgb((byte)(Theme.IsLight ? 0x22 : 0x3A), hue.R, hue.G, hue.B), Color.FromArgb(0, hue.R, hue.G, hue.B))
            };
            var ic = new Border
            {
                Width = 32, Height = 32, CornerRadius = new CornerRadius(9), Background = Soft(accent, 0x24),
                BorderBrush = Soft(accent, 0x40), BorderThickness = new Thickness(1),
                VerticalAlignment = VerticalAlignment.Top, Child = Icon(icon, 15, accent)
            };
            ((TextBlock)ic.Child).HorizontalAlignment = HorizontalAlignment.Center;
            var icHost = new Grid { VerticalAlignment = VerticalAlignment.Top };
            icHost.Children.Add(glow);
            icHost.Children.Add(ic);
            Grid.SetColumn(icHost, 1);
            g.Children.Add(icHost);
        }
        // hue hairline along the top edge, fading out to the right
        var line = new Border
        {
            Height = 2, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(-16, -13, -14, 0),
            Background = new LinearGradientBrush(Color.FromArgb(0xFF, hue.R, hue.G, hue.B), Color.FromArgb(0, hue.R, hue.G, hue.B), 0)
        };
        var host = new Grid();
        host.Children.Add(g);
        host.Children.Add(line);
        var card = Card(host, new Thickness(16, 13, 14, 12), new Thickness(0, 0, 10, 10));
        card.ClipToBounds = true;
        card.Loaded += (_, _) => ClipRounded(card, 12);
        Lift(card);
        return card;
    }

    /// <summary>Vertical gradient "ink" for big numbers: the hue fading into a lighter/brighter variant.</summary>
    public static Brush Ink(Color hue)
    {
        Color top = Theme.IsLight ? Mix(hue, Colors.Black, 0.12) : Mix(hue, Colors.White, 0.35);
        Color bottom = Theme.IsLight ? hue : hue;
        var b = new LinearGradientBrush(top, bottom, 90);
        b.Freeze();
        return b;
    }

    public static Color Mix(Color a, Color b, double t) => Color.FromArgb(255,
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    /// <summary>Animates every integer inside <paramref name="final"/> from 0 up to its value (ease-out, ~650 ms).</summary>
    public static void CountUp(TextBlock tb, string final)
    {
        var parts = System.Text.RegularExpressions.Regex.Split(final, @"(\d+)");
        if (parts.Length < 2) return;
        bool done = false;
        tb.Loaded += (_, _) =>
        {
            if (done) return;
            done = true;
            var start = DateTime.Now;
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, _) =>
            {
                double p = Math.Min(1, (DateTime.Now - start).TotalMilliseconds / 650);
                double k = 1 - Math.Pow(1 - p, 3);
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < parts.Length; i++)
                    sb.Append(i % 2 == 1 && long.TryParse(parts[i], out var n) ? ((long)Math.Round(n * k)).ToString() : parts[i]);
                tb.Text = sb.ToString();
                if (p >= 1) { timer.Stop(); tb.Text = final; }
            };
            timer.Start();
        };
    }

    /// <summary>Gentle lift + shadow on hover.</summary>
    public static void Lift(FrameworkElement el)
    {
        var tt = new TranslateTransform();
        el.RenderTransform = tt;
        el.MouseEnter += (_, _) => tt.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(-2, TimeSpan.FromMilliseconds(140)) { EasingFunction = new System.Windows.Media.Animation.CubicEase() });
        el.MouseLeave += (_, _) => tt.BeginAnimation(TranslateTransform.YProperty, new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new System.Windows.Media.Animation.CubicEase() });
    }

    /// <summary>Compact page header: small glowing tile, overline, title with an (i) for the description, optional summary line and the phase rail.</summary>
    public static FrameworkElement Header(string number, string title, string subtitle, Brush? accent = null, string? overline = null, FrameworkElement? summary = null)
    {
        var g = new Grid { Margin = new Thickness(0, 0, 0, 14) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var glowColor = (accent as SolidColorBrush)?.Color ?? Theme.Tone("Accent");
        var badge = new Border
        {
            Width = 42, Height = 42, CornerRadius = new CornerRadius(12),
            Background = accent ?? B("AccentGradient"),
            Margin = new Thickness(0, 0, 14, 0),
            VerticalAlignment = VerticalAlignment.Top,
            Effect = new DropShadowEffect { Color = glowColor, BlurRadius = 22, ShadowDepth = 0, Opacity = Theme.IsLight ? 0.3 : 0.55 },
            Child = Txt(number, 16, Brushes.White, bold: true)
        };
        ((TextBlock)badge.Child).HorizontalAlignment = HorizontalAlignment.Center;
        ((TextBlock)badge.Child).FontFamily = DisplayFont;
        var tile = new Grid { VerticalAlignment = VerticalAlignment.Top };
        tile.Children.Add(badge);
        tile.Children.Add(new Border
        {
            Width = 42, Height = 20, CornerRadius = new CornerRadius(12, 12, 0, 0), VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 0, 14, 0), IsHitTestVisible = false,
            Background = new LinearGradientBrush(Color.FromArgb(0x40, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), 90)
        });
        g.Children.Add(tile);

        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        string ov = overline ?? (number.All(char.IsDigit) ? $"PHASE {number}  ·  OF 08" : "OVERVIEW");
        sp.Children.Add(Txt(ov, 10, B("Accent2"), bold: true));
        var titleRow = new StackPanel { Orientation = Orientation.Horizontal };
        var t = Txt(title, 22, B("Text"), bold: true);
        t.FontFamily = DisplayFont;
        t.TextTrimming = TextTrimming.CharacterEllipsis;
        titleRow.Children.Add(t);
        if (!string.IsNullOrWhiteSpace(subtitle))
        {
            var tip = InfoTip(title, subtitle);
            tip.Margin = new Thickness(10, 3, 0, 0);
            titleRow.Children.Add(tip);
        }
        sp.Children.Add(titleRow);
        if (summary != null)
        {
            summary.Margin = new Thickness(0, 5, 0, 0);
            sp.Children.Add(summary);
        }
        Grid.SetColumn(sp, 1);
        g.Children.Add(sp);

        if (HeaderAddon?.Invoke(number) is { } addon)
        {
            addon.Margin = new Thickness(18, 6, 0, 0);
            addon.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(addon, 2);
            g.Children.Add(addon);
        }
        return g;
    }

    // ------------------------------------------------------------------ progressive disclosure

    private static void TipTiming(DependencyObject d)
    {
        ToolTipService.SetInitialShowDelay(d, 200);
        ToolTipService.SetBetweenShowDelay(d, 0);
        ToolTipService.SetShowDuration(d, int.MaxValue);
        ToolTipService.SetPlacement(d, PlacementMode.Bottom);
    }

    /// <summary>Rich tooltip body: bold title, wrapped description, optional extra element.</summary>
    public static FrameworkElement RichTip(string? title, string? body, FrameworkElement? extra = null)
    {
        var sp = new StackPanel { MaxWidth = 460 };
        if (!string.IsNullOrEmpty(title))
        {
            var tt = Txt(title, 12.5, B("Text"), bold: true, wrap: true);
            sp.Children.Add(tt);
        }
        if (!string.IsNullOrEmpty(body))
        {
            var b = Txt(body, 12, B("TextDim"), wrap: true);
            b.LineHeight = 18;
            b.Margin = new Thickness(0, string.IsNullOrEmpty(title) ? 0 : 4, 0, 0);
            sp.Children.Add(b);
        }
        if (extra != null)
        {
            extra.Margin = new Thickness(0, sp.Children.Count > 0 ? 10 : 0, 0, 0);
            sp.Children.Add(extra);
        }
        return sp;
    }

    /// <summary>Attaches a lazily-built rich tooltip to any element.</summary>
    public static T WithTip<T>(T el, Func<FrameworkElement> content) where T : FrameworkElement
    {
        el.ToolTip = new ToolTip();
        TipTiming(el);
        el.ToolTipOpening += (_, _) => ((ToolTip)el.ToolTip).Content = content();
        return el;
    }

    /// <summary>Small "(i)" icon: hover for a rich explanation, click to pin it open.</summary>
    public static FrameworkElement InfoTip(string? title, string? body, Func<FrameworkElement>? extra = null)
    {
        var glyph = Icon("\uE946", 10, B("TextFaint"));
        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        var circle = new Border
        {
            Width = 18, Height = 18, CornerRadius = new CornerRadius(9), BorderBrush = B("LineStrong"), BorderThickness = new Thickness(1),
            Background = Brushes.Transparent, Child = glyph, Cursor = Cursors.Help, VerticalAlignment = VerticalAlignment.Center
        };
        FrameworkElement Build() => RichTip(title, body, extra?.Invoke());
        WithTip(circle, Build);
        circle.MouseEnter += (_, _) => { glyph.Foreground = B("Accent"); circle.Background = Soft(B("Accent"), 0x1E); circle.BorderBrush = Soft(B("Accent"), 0x80); };
        circle.MouseLeave += (_, _) => { glyph.Foreground = B("TextFaint"); circle.Background = Brushes.Transparent; circle.BorderBrush = B("LineStrong"); };
        circle.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            if (circle.ToolTip is ToolTip tip) tip.IsOpen = false;
            var pop = new Popup
            {
                PlacementTarget = circle, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true,
                PopupAnimation = PopupAnimation.Fade, VerticalOffset = 4,
                Child = new Border
                {
                    Margin = new Thickness(8, 2, 8, 14),
                    Background = B("Bg2"), BorderBrush = B("LineStrong"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(14, 12, 14, 12), Effect = (Effect)Application.Current.Resources["PopupShadow"], Child = Build()
                }
            };
            pop.IsOpen = true;
        };
        return circle;
    }

    /// <summary>One segment of a <see cref="SummaryLine"/>.</summary>
    public sealed record Seg(string Value, string Label, Brush? Hue = null, Func<FrameworkElement>? Tip = null, bool Alert = false);

    /// <summary>Single calm line of facts: "● 59 tokens · 9 categories · no errors"; segments with a tip have a dotted underline.</summary>
    public static FrameworkElement SummaryLine(Brush? status, params Seg[] segs)
    {
        var sp = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        if (status != null)
        {
            var c = (status as SolidColorBrush)?.Color ?? Theme.Tone("Success");
            sp.Children.Add(new Ellipse
            {
                Width = 8, Height = 8, Fill = status, Margin = new Thickness(0, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center,
                Effect = new DropShadowEffect { Color = c, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.8 }
            });
        }
        for (int i = 0; i < segs.Length; i++)
        {
            var s = segs[i];
            if (i > 0)
            {
                var dot = Txt("·", 13, B("TextFaint"));
                dot.Margin = new Thickness(8, 0, 8, 0);
                sp.Children.Add(dot);
            }
            FrameworkElement el;
            if (s.Alert)
            {
                var hue = s.Hue ?? B("Error");
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(Txt(s.Value, 12.5, hue, bold: true));
                if (s.Label.Length > 0) { var l = Txt(" " + s.Label, 12.5, hue); row.Children.Add(l); }
                el = new Border { Background = Soft(hue, 0x1C), BorderBrush = Soft(hue, 0x55), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(7, 1, 8, 2), Child = row };
            }
            else
            {
                var tb = new TextBlock { FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
                if (s.Value.Length > 0) tb.Inlines.Add(new System.Windows.Documents.Run(s.Value) { Foreground = s.Hue ?? B("Text"), FontWeight = FontWeights.SemiBold });
                if (s.Label.Length > 0) tb.Inlines.Add(new System.Windows.Documents.Run((s.Value.Length > 0 ? " " : "") + s.Label) { Foreground = B("TextDim") });
                el = tb;
            }
            if (s.Tip != null)
            {
                var wrap = new Border
                {
                    Child = el, BorderBrush = B("LineStrong"), BorderThickness = new Thickness(0, 0, 0, 1), Cursor = Cursors.Help,
                    Background = Brushes.Transparent, Padding = new Thickness(0, 0, 0, 1)
                };
                // dashed underline
                wrap.BorderBrush = DashBrush();
                WithTip(wrap, s.Tip);
                el = wrap;
            }
            el.VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(el);
        }
        return sp;
    }

    private static Brush DashBrush()
    {
        var c = Theme.Tone("LineStrong");
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(4, 0), MappingMode = BrushMappingMode.Absolute, SpreadMethod = GradientSpreadMethod.Repeat };
        b.GradientStops.Add(new GradientStop(Color.FromArgb(255, c.R, c.G, c.B), 0));
        b.GradientStops.Add(new GradientStop(Color.FromArgb(255, c.R, c.G, c.B), 0.5));
        b.GradientStops.Add(new GradientStop(Colors.Transparent, 0.5));
        b.GradientStops.Add(new GradientStop(Colors.Transparent, 1));
        b.Freeze();
        return b;
    }

    private static readonly Dictionary<string, bool> DisclosureState = new();

    /// <summary>Collapsible card: chevron + title + meta; the body is built the first time it opens and its state is remembered.</summary>
    public static FrameworkElement Disclosure(string key, string title, string meta, Func<FrameworkElement> build, bool open = false)
    {
        bool isOpen = DisclosureState.TryGetValue(key, out var st) ? st : open;
        var chev = Icon("\uE76C", 10, B("TextDim"));
        var rot = new RotateTransform(isOpen ? 90 : 0);
        chev.RenderTransform = rot;
        chev.RenderTransformOrigin = new Point(0.5, 0.5);
        chev.Margin = new Thickness(0, 0, 12, 0);
        var head = new DockPanel();
        DockPanel.SetDock(chev, Dock.Left);
        head.Children.Add(chev);
        var m = Txt(meta, 12, B("TextFaint"));
        m.HorizontalAlignment = HorizontalAlignment.Right;
        DockPanel.SetDock(m, Dock.Right);
        head.Children.Add(m);
        var tt = Txt(title, 13.5, B("Text"), bold: true);
        head.Children.Add(tt);
        var headB = new Border { Child = head, Padding = new Thickness(14, 11, 14, 11), Background = Brushes.Transparent, Cursor = Cursors.Hand, CornerRadius = new CornerRadius(10) };
        var body = new Border { Padding = new Thickness(14, 0, 14, 14), Visibility = Visibility.Collapsed };
        void Apply(bool animate)
        {
            if (isOpen && body.Child == null) body.Child = build();
            body.Visibility = isOpen ? Visibility.Visible : Visibility.Collapsed;
            if (animate) rot.BeginAnimation(RotateTransform.AngleProperty, new System.Windows.Media.Animation.DoubleAnimation(isOpen ? 90 : 0, TimeSpan.FromMilliseconds(150)));
            else rot.Angle = isOpen ? 90 : 0;
        }
        headB.MouseEnter += (_, _) => headB.Background = B("Bg3");
        headB.MouseLeave += (_, _) => headB.Background = Brushes.Transparent;
        headB.MouseLeftButtonUp += (_, _) => { isOpen = !isOpen; DisclosureState[key] = isOpen; Apply(true); };
        Apply(false);
        var card = new Border
        {
            Background = B("CardFill"), BorderBrush = B("CardBorder"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(11),
            Margin = new Thickness(0, 0, 0, 10), Child = new StackPanel { Children = { headB, body } }
        };
        return card;
    }

    /// <summary>Segmented pill of flat buttons separated by hairlines.</summary>
    public static Border IconGroup(params FrameworkElement[] items)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        for (int i = 0; i < items.Length; i++)
        {
            if (i > 0) sp.Children.Add(new Border { Width = 1, Background = B("Line"), Margin = new Thickness(0, 6, 0, 6) });
            if (items[i] is Button b) { b.Background = Brushes.Transparent; b.BorderThickness = new Thickness(0); b.Margin = new Thickness(0); b.Padding = new Thickness(9, 5, 9, 5); }
            items[i].VerticalAlignment = VerticalAlignment.Center;
            sp.Children.Add(items[i]);
        }
        return new Border
        {
            Height = 32, CornerRadius = new CornerRadius(8), BorderBrush = B("Line"), BorderThickness = new Thickness(1), Background = B("Bg2"),
            Child = sp, Margin = new Thickness(0, 0, 8, 0), ClipToBounds = true
        };
    }
    public static FrameworkElement Section(string title, string? caption = null)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 10, 0, 10) };
        var t = Txt(title, 15, B("Text"), bold: true);
        t.FontFamily = DisplayFont;
        sp.Children.Add(t);
        if (caption != null)
        {
            var c = Txt(caption, 12, B("TextDim"), wrap: true);
            c.Margin = new Thickness(0, 2, 0, 0);
            sp.Children.Add(c);
        }
        return sp;
    }

    public static FrameworkElement Empty(string message, string glyph = "\uE946", Brush? tint = null)
    {
        var hue = tint ?? B("Accent");
        var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(40) };
        var host = new Grid { Width = 120, Height = 120, HorizontalAlignment = HorizontalAlignment.Center };
        var c = (hue as SolidColorBrush)?.Color ?? Theme.Tone("Accent");
        host.Children.Add(new Ellipse { Fill = new RadialGradientBrush(Color.FromArgb(0x30, c.R, c.G, c.B), Color.FromArgb(0, c.R, c.G, c.B)) });
        host.Children.Add(new Ellipse
        {
            Width = 84, Height = 84, Stroke = Soft(hue, 0x70), StrokeThickness = 1.3, StrokeDashArray = new DoubleCollection { 3, 3 },
            Fill = Soft(hue, 0x10)
        });
        var ic = Icon(glyph, 30, hue);
        ic.HorizontalAlignment = HorizontalAlignment.Center;
        host.Children.Add(ic);
        sp.Children.Add(host);
        var t = Txt(message, 14, B("TextDim"), wrap: true);
        t.TextAlignment = TextAlignment.Center;
        t.Margin = new Thickness(0, 10, 0, 0);
        t.MaxWidth = 460;
        sp.Children.Add(t);
        return sp;
    }
    public static Border Banner(string text, Brush accent, string glyph)
    {
        var dp = new DockPanel();
        var ic = Icon(glyph, 15, accent);
        ic.Margin = new Thickness(0, 0, 11, 0);
        ic.VerticalAlignment = VerticalAlignment.Top;
        ic.Margin = new Thickness(0, 1, 11, 0);
        DockPanel.SetDock(ic, Dock.Left);
        dp.Children.Add(ic);
        dp.Children.Add(Txt(text, 12.5, B("Text"), wrap: true));
        return new Border
        {
            Background = Soft(accent, 0x18),
            BorderBrush = Soft(accent, 0x55),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(13, 10, 13, 10),
            Margin = new Thickness(0, 0, 0, 10),
            Child = dp
        };
    }

    /// <summary>A compact, wrapping row of status pills (icon + text).</summary>
    public static WrapPanel StatusRow(params (string Text, Brush Accent, string Glyph)[] items)
    {
        var w = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var (text, accent, glyph) in items)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            var ic = Icon(glyph, 12, accent);
            ic.Margin = new Thickness(0, 0, 8, 0);
            sp.Children.Add(ic);
            sp.Children.Add(Txt(text, 12.5, B("Text")));
            w.Children.Add(new Border
            {
                Background = Soft(accent, 0x16),
                BorderBrush = Soft(accent, 0x48),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(11, 6, 12, 6),
                Margin = new Thickness(0, 0, 8, 8),
                Child = sp
            });
        }
        return w;
    }

    /// <summary>Uniform grid whose column count adapts to the available width.</summary>
    public static UniformGrid Responsive(double minItemWidth, IEnumerable<FrameworkElement> items, Func<double, int>? columns = null)
    {
        var ug = new UniformGrid { Margin = new Thickness(0, 0, -10, 0) };
        int n = 0;
        foreach (var i in items) { ug.Children.Add(i); n++; }
        ug.Columns = Math.Min(n, 4);
        ug.SizeChanged += (_, e) =>
        {
            int c = columns?.Invoke(e.NewSize.Width) ?? Math.Max(1, (int)(e.NewSize.Width / minItemWidth));
            if (columns == null && n <= 6 && e.NewSize.Width / n >= 140) c = n;          // one tidy row
            else if (columns == null && c < n) c = (int)Math.Ceiling(n / Math.Ceiling(n / (double)c)); // balanced rows
            c = Math.Clamp(c, 1, Math.Max(1, n));
            if (ug.Columns != c) ug.Columns = c;
        };
        return ug;
    }

    public static Border CodeBlock(string text, double size = 13)
    {
        var tb = new TextBox
        {
            Text = text,
            IsReadOnly = true,
            FontFamily = MonoFont,
            FontSize = size,
            Foreground = B("Text"),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            CaretBrush = B("Accent"),
            SelectionBrush = B("Accent"),
            FocusVisualStyle = null
        };
        return new Border
        {
            Background = B("Bg1"),
            BorderBrush = B("Line"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(14, 11, 14, 11),
            Child = tb
        };
    }

    /// <summary>Dotted canvas background used behind parse trees.</summary>
    public static Brush DotGrid()
    {
        var dot = new GeometryDrawing(B("DotColor"), null, new EllipseGeometry(new Point(1, 1), 1, 1));
        var bg = new GeometryDrawing(B("Bg1"), null, new RectangleGeometry(new Rect(0, 0, 22, 22)));
        var group = new DrawingGroup();
        group.Children.Add(bg);
        group.Children.Add(dot);
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 22, 22),
            ViewportUnits = BrushMappingMode.Absolute,
            Viewbox = new Rect(0, 0, 22, 22),
            ViewboxUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    // ------------------------------------------------------------------ tables

    private static Border HeaderCell(string text, CellStyle? st, int c, int frozenColumns) => new()
    {
        Padding = new Thickness(12, 10, 12, 10),
        BorderBrush = B("Line"),
        BorderThickness = new Thickness(0, 0, c < frozenColumns ? 1 : 0, 0),
        Background = st?.Background ?? Brushes.Transparent,
        Child = Txt(st?.Mono == true ? text : text.ToUpperInvariant(), st?.Mono == true ? 11.5 : 10.5, st?.Foreground ?? B("TextDim"), bold: true, mono: st?.Mono ?? false)
    };

    /// <summary>
    /// Builds a styled table. <paramref name="style"/> receives (row, column) — row -1 is the header.
    /// With <paramref name="sticky"/> the header stays fixed while the body scrolls (the table then fills its container);
    /// sticky tables are virtualised, so only the visible rows exist — thousands of rows open instantly.
    /// </summary>
    public static TableView Table(IList<string> headers, IList<string[]> rows, Func<int, int, CellStyle?>? style = null,
                                  int frozenColumns = 0, double? maxHeight = null, bool stretchLast = false, bool sticky = false)
    {
        var view = sticky ? VirtualTable(headers, rows, style, frozenColumns, stretchLast, out var inner)
                          : GridTable(headers, rows, style, frozenColumns, maxHeight, stretchLast, out inner);
        var card = new Border
        {
            Background = B("CardFill"),
            BorderBrush = B("CardBorder"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Child = new Border { CornerRadius = new CornerRadius(11), ClipToBounds = true, Child = inner },
            HorizontalAlignment = stretchLast || sticky ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            VerticalAlignment = sticky ? VerticalAlignment.Stretch : VerticalAlignment.Top
        };
        // rounded clipping of the inner content
        ((Border)card.Child).SizeChanged += (_, _) => ClipRounded((Border)card.Child, 11);
        return new TableView { Element = card, RowCount = rows.Count, Back = view.Back, Op = view.Op, Realized = view.Realized, Reveal = view.Reveal };
    }

    private sealed class TableParts
    {
        public Brush?[] Back = Array.Empty<Brush?>();
        public double[] Op = Array.Empty<double>();
        public Func<int, Border?> Realized = _ => null;
        public Action<int> Reveal = _ => { };
    }

    /// <summary>One row: a background border (hover / highlight) holding a grid of cells.</summary>
    private static Border BuildRow(int r, string[] row, int columns, Func<int, int, CellStyle?>? style, int frozenColumns,
                                   Func<int, GridLength> width, bool filler, Brush back, double opacity)
    {
        var g = new Grid();
        for (int c = 0; c < columns; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = width(c) });
        if (filler) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int c = 0; c < columns && c < row.Length; c++)
        {
            var st = style?.Invoke(r, c);
            var t = Txt(row[c] ?? "", 12.5, st?.Foreground ?? (c < frozenColumns ? B("TextDim") : B("Text")), bold: st?.Bold ?? c < frozenColumns, mono: st?.Mono ?? true);
            t.TextTrimming = TextTrimming.CharacterEllipsis;
            var cell = new Border
            {
                Padding = new Thickness(12, 7, 12, 7),
                Background = st?.Background ?? Brushes.Transparent,
                BorderBrush = B("Line"),
                BorderThickness = new Thickness(0, 0, c < frozenColumns ? 1 : 0, 0),
                Child = t,
                Opacity = opacity
            };
            if (st?.ToolTip != null) cell.ToolTip = st.ToolTip;
            Grid.SetColumn(cell, c);
            g.Children.Add(cell);
        }
        var b = new Border { Background = back, Tag = back, BorderThickness = new Thickness(2, 0, 0, 0), Child = g, SnapsToDevicePixels = true };
        b.MouseEnter += (_, _) => { b.Background = HoverRow; b.BorderBrush = B("Accent"); };
        b.MouseLeave += (_, _) => { b.Background = (Brush)b.Tag; b.BorderBrush = null; };
        return b;
    }

    private static Border HeaderRow(IList<string> headers, Func<int, int, CellStyle?>? style, int frozenColumns, Func<int, GridLength> width, bool filler)
    {
        var g = new Grid { SnapsToDevicePixels = true };
        for (int c = 0; c < headers.Count; c++) g.ColumnDefinitions.Add(new ColumnDefinition { Width = width(c) });
        if (filler) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int c = 0; c < headers.Count; c++)
        {
            var cell = HeaderCell(headers[c], style?.Invoke(-1, c), c, frozenColumns);
            Grid.SetColumn(cell, c);
            g.Children.Add(cell);
        }
        return new Border { Background = B("TableHead"), BorderBrush = B("AccentLine"), BorderThickness = new Thickness(2, 0, 0, 1), Child = g };
    }

    /// <summary>Column widths from the widest few strings of each column (measured once, not per cell).</summary>
    private static double[] MeasureColumns(IList<string> headers, IList<string[]> rows, Func<int, int, CellStyle?>? style, int frozenColumns)
    {
        var w = new double[headers.Count];
        double dip = 1.0;
        if (Application.Current?.MainWindow is { } mw) dip = VisualTreeHelper.GetDpi(mw).PixelsPerDip;
        double Measure(string s, bool mono, bool bold, double size)
        {
            if (s.Length == 0) return 0;
            var tf = new Typeface(mono ? MonoFont : UiFontFamily, FontStyles.Normal, bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal);
            return new FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, size, Brushes.Black, dip).WidthIncludingTrailingWhitespace;
        }
        for (int c = 0; c < headers.Count; c++)
        {
            var hs = style?.Invoke(-1, c);
            bool hm = hs?.Mono == true;
            double best = Measure(hm ? headers[c] : headers[c].ToUpperInvariant(), hm, true, hm ? 11.5 : 10.5);
            // candidates: the longest strings of this column (proportional text may differ a little; a few spare px absorb it)
            var cand = new List<int>();
            int keep = 6;
            var lens = new List<(int Len, int Row)>();
            for (int r = 0; r < rows.Count; r++)
            {
                var row = rows[r];
                int len = c < row.Length ? (row[c]?.Length ?? 0) : 0;
                if (lens.Count < keep) { lens.Add((len, r)); lens.Sort(); }
                else if (len > lens[0].Len) { lens[0] = (len, r); lens.Sort(); }
            }
            foreach (var (len, r) in lens)
            {
                if (len == 0) continue;
                var st = style?.Invoke(r, c);
                best = Math.Max(best, Measure(rows[r][c], st?.Mono ?? true, st?.Bold ?? c < frozenColumns, 12.5));
            }
            w[c] = Math.Ceiling(best) + 24 + 4 + (c < frozenColumns ? 1 : 0);
        }
        return w;
    }

    private static TableParts VirtualTable(IList<string> headers, IList<string[]> rows, Func<int, int, CellStyle?>? style,
                                           int frozenColumns, bool stretchLast, out FrameworkElement inner)
    {
        int n = rows.Count, cols = headers.Count;
        var widths = MeasureColumns(headers, rows, style, frozenColumns);
        bool filler = !stretchLast;
        GridLength Width(int c) => stretchLast && c == cols - 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[c]);
        double fixedWidth = widths.Take(stretchLast ? cols - 1 : cols).Sum() + 2;
        if (stretchLast) fixedWidth += Math.Min(widths[cols - 1], 160);   // the stretched column still keeps some room

        var parts = new TableParts { Back = new Brush?[n], Op = Enumerable.Repeat(1.0, n).ToArray() };
        var list = new VirtualRows { ItemsSource = Enumerable.Range(0, n).ToList() };
        var header = HeaderRow(headers, style, frozenColumns, Width, filler);

        double viewport = 0;
        list.Build = r => BuildRow(r, rows[r], cols, style, frozenColumns, Width, filler, parts.Back[r] ?? RowBrush(r), parts.Op[r]) is var b
            ? Sized(b) : b;
        Border Sized(Border b) { b.MinWidth = Math.Max(fixedWidth, viewport); return b; }
        parts.Realized = r => list.Live.TryGetValue(r, out var b) ? (Border)b : null;

        var bodyScroll = list.UseScroller(!stretchLast);
        var headScroll = new ScrollViewer
        {
            Content = header,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false
        };
        void Fit()
        {
            viewport = bodyScroll.ViewportWidth;
            header.MinWidth = Math.Max(fixedWidth, viewport) + (bodyScroll.ComputedVerticalScrollBarVisibility == Visibility.Visible ? 12 : 0);
            foreach (var b in list.Live.Values) b.MinWidth = Math.Max(fixedWidth, viewport);
        }
        bodyScroll.ScrollChanged += (_, e) =>
        {
            if (e.HorizontalChange != 0) headScroll.ScrollToHorizontalOffset(e.HorizontalOffset);
            if (e.ViewportWidthChange != 0 || e.ExtentHeightChange != 0) Fit();
        };
        bodyScroll.SizeChanged += (_, _) => Fit();
        parts.Reveal = r =>
        {
            var panel = FindChild<VirtualizingStackPanel>(list);
            if (panel == null) return;
            // keep the row a little away from the edges, like BringIntoView on a real element
            double rowH = list.Live.Values.FirstOrDefault()?.ActualHeight is > 0 and var h ? h : 31;
            double top = r * rowH, off = bodyScroll.VerticalOffset, vh = bodyScroll.ViewportHeight;
            if (top < off) bodyScroll.ScrollToVerticalOffset(top);
            else if (top + rowH > off + vh) bodyScroll.ScrollToVerticalOffset(top + rowH - vh);
        };

        var dp = new DockPanel();
        DockPanel.SetDock(headScroll, Dock.Top);
        dp.Children.Add(headScroll);
        dp.Children.Add(list);
        inner = dp;
        return parts;
    }

    /// <summary>Vertically scrolling list whose items are built only when they scroll into view.</summary>
    public static FrameworkElement VirtualList(int count, Func<int, FrameworkElement> build)
    {
        var list = new VirtualRows { ItemsSource = Enumerable.Range(0, count).ToList(), Build = build };
        list.UseScroller(horizontal: false);
        return list;
    }

    private static T? FindChild<T>(DependencyObject d) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
        {
            var c = VisualTreeHelper.GetChild(d, i);
            if (c is T t) return t;
            if (FindChild<T>(c) is { } deeper) return deeper;
        }
        return null;
    }

    /// <summary>Plain (non-virtualised) table for small inline tables that live inside a scrolling page.</summary>
    private static TableParts GridTable(IList<string> headers, IList<string[]> rows, Func<int, int, CellStyle?>? style,
                                        int frozenColumns, double? maxHeight, bool stretchLast, out FrameworkElement inner)
    {
        var widths = MeasureColumns(headers, rows, style, frozenColumns);
        int cols = headers.Count;
        GridLength Width(int c) => stretchLast && c == cols - 1 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[c]);
        var parts = new TableParts { Back = new Brush?[rows.Count], Op = Enumerable.Repeat(1.0, rows.Count).ToArray() };
        var sp = new StackPanel();
        sp.Children.Add(HeaderRow(headers, style, frozenColumns, Width, false));
        var built = new Border[rows.Count];
        for (int r = 0; r < rows.Count; r++)
        {
            built[r] = BuildRow(r, rows[r], cols, style, frozenColumns, Width, false, RowBrush(r), 1);
            sp.Children.Add(built[r]);
        }
        parts.Realized = r => built[r];
        parts.Reveal = r => built[r].BringIntoView();
        var scroll = new ScrollViewer
        {
            Content = sp,
            HorizontalScrollBarVisibility = stretchLast ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = maxHeight.HasValue ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled
        };
        if (maxHeight.HasValue) scroll.MaxHeight = maxHeight.Value;
        inner = scroll;
        return parts;
    }
    private static void ClipRounded(Border b, double r)
    {
        if (b.ActualWidth <= 0 || b.ActualHeight <= 0) return;
        b.Clip = new RectangleGeometry(new Rect(0, 0, b.ActualWidth, b.ActualHeight), r, r);
    }

    public static Button GhostButton(string glyph, string text, RoutedEventHandler onClick, string? tip = null)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph.Length > 0) { var ic = Icon(glyph, 12, B("Text")); ic.Margin = new Thickness(0, 0, text.Length > 0 ? 7 : 0, 0); sp.Children.Add(ic); }
        if (text.Length > 0) sp.Children.Add(Txt(text, 12.5));
        var b = new Button { Content = sp, Style = (Style)Application.Current.Resources["GhostButton"], Margin = new Thickness(0, 0, 6, 0) };
        if (tip != null) b.ToolTip = tip;
        b.Click += onClick;
        return b;
    }
}
