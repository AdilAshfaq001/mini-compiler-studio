using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CompilerCore.Parsing;

namespace CompilerStudio.Controls;

/// <summary>Draws a parse tree (optionally annotated with semantic attributes) with tidy layout and zoom.</summary>
public sealed class ParseTreeView : FrameworkElement
{
    private sealed class Box
    {
        public ParseTreeNode Node = null!;
        public double X, Y, W, H;            // X = centre
        public double SubtreeWidth;
        public double Left;                  // left edge of the subtree (layout only)
        public int Depth;
        public List<Box> Kids = new();
        public FormattedText Title = null!;
        public FormattedText? Lexeme;
        public List<FormattedText> Attrs = new();
    }

    private ParseTreeNode? _root;
    private Box? _layout;
    private Size _size;
    private double _zoom = 1.0;
    private bool _showAttributes;
    private int _revealCount = int.MaxValue;
    private readonly List<Box> _order = new();

    private static readonly Typeface Bold = new(Ui.UiFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Mono = new(Ui.MonoFont, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);

    private const double LevelGap = 58, SiblingGap = 18;

    /// <summary>Theme-dependent paint set, rebuilt whenever the theme changes.</summary>
    private sealed class Paints
    {
        public Brush NtFill = null!, TFill = null!, EpsFill = null!, RootFill = null!;
        public Pen NtPen = null!, TPen = null!, EpsPen = null!, ErrPen = null!, RootPen = null!;
        public Brush NtHalo = null!, THalo = null!, RootHalo = null!, PulseBrush = null!;
        public Brush Text = null!, OnRoot = null!, Lex = null!, Attr = null!, Dim = null!, Bg = null!;
        public Color NtStroke, TStroke, EpsStroke, Edge;
    }

    private static Paints? _paints;
    private static bool _paintsLight;

    private static Paints P
    {
        get
        {
            if (_paints != null && _paintsLight == Theme.IsLight) return _paints;
            _paintsLight = Theme.IsLight;
            Color T(string k) => Theme.Tone(k);
            var p = new Paints
            {
                NtStroke = T("TreeNtStroke"), TStroke = T("TreeTStroke"), EpsStroke = T("TreeEpsStroke"), Edge = T("TreeEdge")
            };
            p.NtFill = Grad(T("TreeNtTop"), T("TreeNtBottom"));
            p.TFill = Grad(T("TreeTTop"), T("TreeTBottom"));
            p.EpsFill = Frozen(T("TreeEps"));
            p.RootFill = Grad(T("Accent"), T("Accent2"), horizontal: true);
            p.NtPen = FrozenPen(WithAlpha(p.NtStroke, 0xD0), 1.3);
            p.TPen = FrozenPen(WithAlpha(p.TStroke, 0xD0), 1.3);
            p.ErrPen = FrozenPen(T("TreeError"), 1.8);
            p.RootPen = FrozenPen(WithAlpha(Colors.White, Theme.IsLight ? (byte)0x60 : (byte)0x40), 1);
            var dash = new Pen(Frozen(p.EpsStroke), 1.2) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
            dash.Freeze();
            p.EpsPen = dash;
            p.NtHalo = Frozen(WithAlpha(p.NtStroke, Theme.IsLight ? (byte)0x1A : (byte)0x24));
            p.THalo = Frozen(WithAlpha(p.TStroke, Theme.IsLight ? (byte)0x16 : (byte)0x1E));
            p.RootHalo = Frozen(WithAlpha(T("Accent"), 0x40));
            p.PulseBrush = Frozen(WithAlpha(T("Accent2"), 0x55));
            p.Text = Frozen(T("TreeText"));
            p.OnRoot = Frozen(Colors.White);
            p.Lex = Frozen(T("TreeLex"));
            p.Attr = Frozen(T("TreeAttr"));
            p.Dim = Frozen(T("TextDim"));
            p.Bg = Frozen(T("Bg1"));
            return _paints = p;
        }
    }

    private static Color WithAlpha(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
    private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static Pen FrozenPen(Color c, double w) { var p = new Pen(Frozen(c), w); p.Freeze(); return p; }
    private static Brush Grad(Color a, Color b, bool horizontal = false)
    {
        var g = new LinearGradientBrush(a, b, horizontal ? new Point(0, 0) : new Point(0, 0), horizontal ? new Point(1, 1) : new Point(0, 1));
        g.Freeze();
        return g;
    }
    public ParseTreeView()
    {
        ClipToBounds = false;
        Focusable = true;
        // subscribe only while on screen: a static event would otherwise keep every tree ever built alive
        Loaded += (_, _) =>
        {
            Theme.Changed -= Rebuild; Theme.Changed += Rebuild;
            _sv = FindScroller();
            if (_sv != null) _sv.ScrollChanged += OnScroll;
            if (_builtLight != Theme.IsLight) Rebuild();
        };
        Unloaded += (_, _) =>
        {
            Theme.Changed -= Rebuild;
            if (_sv != null) _sv.ScrollChanged -= OnScroll;
            _sv = null;
        };
    }

    // ---- viewport culling: only the part of a big tree near the visible area is drawn; scrolling far redraws
    private System.Windows.Controls.ScrollViewer? _sv;
    private Rect _window = Rect.Empty;
    private bool _builtLight;
    private double _dip = 1;

    private System.Windows.Controls.ScrollViewer? FindScroller()
    {
        DependencyObject? d = VisualTreeHelper.GetParent(this);
        while (d != null && d is not System.Windows.Controls.ScrollViewer) d = VisualTreeHelper.GetParent(d);
        return d as System.Windows.Controls.ScrollViewer;
    }

    /// <summary>Visible area in unscaled tree coordinates (everything when not inside a scroller).</summary>
    private Rect Viewport()
    {
        _sv ??= FindScroller();   // the first render happens before Loaded
        if (_sv == null) return new Rect(0, 0, double.MaxValue / 4, double.MaxValue / 4);
        // during the very first layout pass the viewport is not known yet: draw a screen-sized corner,
        // ScrollChanged follows immediately with the real viewport and redraws if needed
        if (_sv.ViewportWidth <= 0) return new Rect(0, 0, Math.Max(1600, _sv.ActualWidth) / _zoom, Math.Max(1000, _sv.ActualHeight) / _zoom);
        try
        {
            var r = _sv.TransformToDescendant(this).TransformBounds(new Rect(0, 0, _sv.ViewportWidth, _sv.ViewportHeight));
            return new Rect(r.X / _zoom, r.Y / _zoom, r.Width / _zoom, r.Height / _zoom);
        }
        catch (InvalidOperationException) { return new Rect(0, 0, double.MaxValue / 4, double.MaxValue / 4); }
    }

    private void OnScroll(object? s, System.Windows.Controls.ScrollChangedEventArgs e)
    {
        if (_order.Count < 300) return;               // small trees are drawn whole
        var vp = Viewport();
        if (!_window.Contains(vp)) InvalidateVisual();
    }

    public ParseTreeNode? Root
    {
        get => _root;
        set { _root = value; Rebuild(); }
    }

    public bool ShowAttributes
    {
        get => _showAttributes;
        set { _showAttributes = value; Rebuild(); }
    }

    public double Zoom
    {
        get => _zoom;
        set { _zoom = Math.Clamp(value, 0.25, 3.0); InvalidateMeasure(); InvalidateVisual(); }
    }

    /// <summary>Number of nodes visible in creation (pre-order) order; used to animate tree growth.</summary>
    public int RevealCount
    {
        get => _revealCount;
        set { _revealCount = value; InvalidateVisual(); }
    }

    public int NodeCount => _order.Count;

    /// <summary>Unscaled width of the whole drawing.</summary>
    public double TreeWidth => _size.Width;

    /// <summary>Unscaled x coordinate of the root's centre.</summary>
    public double RootX => _layout?.X ?? 0;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Zoom *= e.Delta > 0 ? 1.1 : 1 / 1.1;
            e.Handled = true;
        }
        base.OnMouseWheel(e);
    }

    private void Rebuild()
    {
        _builtLight = Theme.IsLight;
        _dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        _edgePens.Clear();
        _texts.Clear();
        _order.Clear();
        _layout = null;
        if (_root != null)
        {
            // every pass is iterative: a deeply nested program (thousands of parentheses) must not overflow the UI thread's stack
            _layout = Make(_root, _order);
            var rowHeights = new List<double>();
            foreach (var b in _order)
            {
                while (rowHeights.Count <= b.Depth) rowHeights.Add(0);
                rowHeights[b.Depth] = Math.Max(rowHeights[b.Depth], b.H);
            }
            var rowY = new List<double>();
            double y = 24;
            foreach (var h in rowHeights) { rowY.Add(y); y += h + LevelGap; }
            Place(_order, 24, rowY);
            _size = new Size(_layout.SubtreeWidth + 48, y);
        }
        else _size = new Size(0, 0);
        InvalidateMeasure();
        InvalidateVisual();
    }

    /// <summary>Creates the boxes in pre-order (parents before children) and sizes every subtree.</summary>
    private Box Make(ParseTreeNode rootNode, List<Box> order)
    {
        var root = NewBox(rootNode, 0);
        var stack = new Stack<Box>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var b = stack.Pop();
            order.Add(b);
            foreach (var c in b.Node.Children) b.Kids.Add(NewBox(c, b.Depth + 1));
            for (int i = b.Kids.Count - 1; i >= 0; i--) stack.Push(b.Kids[i]);
        }
        // children follow their parent in pre-order, so walking backwards sizes children first
        for (int i = order.Count - 1; i >= 0; i--)
        {
            var b = order[i];
            double kidsWidth = b.Kids.Count == 0 ? 0 : b.Kids.Sum(k => k.SubtreeWidth) + SiblingGap * (b.Kids.Count - 1);
            b.SubtreeWidth = Math.Max(b.W, kidsWidth);
        }
        return root;
    }

    private Box NewBox(ParseTreeNode n, int depth)
    {
        var b = new Box { Node = n, Depth = depth };
        string title = n.IsEpsilon ? "ε" : n.Symbol;
        bool isRoot = ReferenceEquals(n, _root);
        b.Title = Text(title, Bold, 13.5, isRoot ? P.OnRoot : n.IsTerminal ? P.Lex : P.Text);
        if (n.IsTerminal && n.Token != null && n.Token.Lexeme != n.Symbol)
            b.Lexeme = Text(n.Token.Lexeme, Mono, 12, P.Text);
        if (_showAttributes)
            foreach (var kv in n.Attributes.Where(kv => kv.Key is not ("emitted" or "assigned")))
                b.Attrs.Add(Text($"{kv.Key} = {kv.Value}", Mono, 10.5, P.Attr));

        double w = b.Title.Width;
        double h = b.Title.Height;
        if (b.Lexeme != null) { w = Math.Max(w, b.Lexeme.Width); h += b.Lexeme.Height; }
        foreach (var a in b.Attrs) { w = Math.Max(w, a.Width); h += a.Height; }
        b.W = Math.Max(w + 26, 38);
        b.H = h + 14;
        return b;
    }

    /// <summary>Tidy layout: children are centred under their parent's subtree, a parent sits above its children.</summary>
    private static void Place(List<Box> order, double left, List<double> rowY)
    {
        if (order.Count == 0) return;
        order[0].Left = left;
        foreach (var b in order)            // pre-order: a parent's left edge is known before its children
        {
            b.Y = rowY[b.Depth];
            if (b.Kids.Count == 0) continue;
            double kidsWidth = b.Kids.Sum(k => k.SubtreeWidth) + SiblingGap * (b.Kids.Count - 1);
            double x = b.Left + (b.SubtreeWidth - kidsWidth) / 2;
            foreach (var k in b.Kids)
            {
                k.Left = x;
                x += k.SubtreeWidth + SiblingGap;
            }
        }
        for (int i = order.Count - 1; i >= 0; i--)   // post-order: centre each parent over its children
        {
            var b = order[i];
            b.X = b.Kids.Count == 0 ? b.Left + b.SubtreeWidth / 2 : (b.Kids[0].X + b.Kids[^1].X) / 2;
        }
    }

    // labels repeat a lot (E, id, type = int …): one FormattedText per distinct label, shared by every node that shows it
    private readonly Dictionary<(string, Typeface, double, Brush), FormattedText> _texts = new();
    private FormattedText Text(string s, Typeface tf, double size, Brush brush)
    {
        var key = (s, tf, size, brush);
        if (!_texts.TryGetValue(key, out var ft))
            _texts[key] = ft = new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, size, brush, _dip);
        return ft;
    }

    protected override Size MeasureOverride(Size availableSize) => new(_size.Width * _zoom, _size.Height * _zoom);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, Math.Max(ActualWidth, 1), Math.Max(ActualHeight, 1)));
        if (_layout == null)
        {
            var msg = Text("No parse tree available — compile a program that parses successfully.", Bold, 13, P.Dim);
            dc.DrawText(msg, new Point(24, 24));
            return;
        }
        dc.PushTransform(new ScaleTransform(_zoom, _zoom));
        int count = Math.Min(_order.Count, Math.Max(1, _revealCount));
        var shown = _order.Count == count ? _order : _order.GetRange(0, count);
        var visible = count == _order.Count ? null : new HashSet<Box>(shown);
        // draw a window three viewports tall/wide around what is visible; scrolling outside it triggers a redraw
        Rect win = Rect.Empty;
        if (_order.Count >= 300)
        {
            var vp = Viewport();
            win = vp;
            win.Inflate(vp.Width, vp.Height);
        }
        _window = win;
        DrawEdges(dc, visible, win);
        foreach (var b in shown)
            if (win.IsEmpty || win.IntersectsWith(new Rect(b.X - b.W / 2 - 8, b.Y - 8, b.W + 16, b.H + 16))) DrawNode(dc, b);
        // while growing, ring the most recently added node
        if (_revealCount < _order.Count && shown.Count > 0)
        {
            var last = shown[^1];
            var r = new Rect(last.X - last.W / 2, last.Y, last.W, last.H);
            r.Inflate(6, 6);
            dc.DrawRoundedRectangle(null, new Pen(P.PulseBrush, 2), r, 14, 14);
        }
        dc.Pop();
    }

    // edge pens depend only on (parent kind, child kind): a vertical gradient relative to the curve's bounding box
    // equals the old per-edge absolute gradient, because the curve spans exactly p0.Y..p1.Y
    private readonly Dictionary<(Color, Color), (Pen Grad, Pen Solid, Brush Dot)> _edgePens = new();

    private (Pen Grad, Pen Solid, Brush Dot) EdgePen(Color from, Color to)
    {
        if (_edgePens.TryGetValue((from, to), out var v)) return v;
        byte a = Theme.IsLight ? (byte)0x90 : (byte)0x80;
        var brush = new LinearGradientBrush(WithAlpha(from, a), WithAlpha(to, a), new Point(0, 0), new Point(0, 1));
        brush.Freeze();
        var grad = new Pen(brush, 1.6); grad.Freeze();
        var solid = FrozenPen(WithAlpha(to, a), 1.6);
        v = (grad, solid, Frozen(WithAlpha(to, 0xC0)));
        _edgePens[(from, to)] = v;
        return v;
    }

    private void DrawEdges(DrawingContext dc, HashSet<Box>? visible, Rect win = default)
    {
        var p = P;
        bool cull = !win.IsEmpty && win != default;
        foreach (var b in _order)
        {
            if (visible != null && !visible.Contains(b)) continue;
            foreach (var k in b.Kids)
            {
                if (visible != null && !visible.Contains(k)) continue;
                var p0 = new Point(b.X, b.Y + b.H);
                var p1 = new Point(k.X, k.Y - 1);
                if (cull && !win.IntersectsWith(new Rect(p0, p1))) continue;
                double my = (p0.Y + p1.Y) / 2;
                var geo = new StreamGeometry();
                using (var ctx = geo.Open())
                {
                    ctx.BeginFigure(p0, false, false);
                    ctx.BezierTo(new Point(p0.X, my), new Point(p1.X, my), p1, true, true);
                }
                geo.Freeze();
                Color from = b.Node.IsTerminal ? p.TStroke : p.NtStroke;
                Color to = k.Node.IsEpsilon ? p.EpsStroke : k.Node.IsTerminal ? p.TStroke : p.NtStroke;
                var pens = EdgePen(from, to);
                // a perfectly vertical curve has a zero-width bounding box, where a relative gradient would not paint
                dc.DrawGeometry(null, Math.Abs(p0.X - p1.X) < 0.5 ? pens.Solid : pens.Grad, geo);
                // anchor dot where the edge meets the child
                dc.DrawEllipse(pens.Dot, null, new Point(p1.X, p1.Y), 2.2, 2.2);
            }
        }
    }

    private void DrawNode(DrawingContext dc, Box b)
    {
        var p = P;
        var n = b.Node;
        bool isRoot = ReferenceEquals(n, _root);
        var rect = new Rect(b.X - b.W / 2, b.Y, b.W, b.H);
        double radius = n.IsTerminal ? b.H / 2 : 9;

        // soft halo
        if (!n.IsEpsilon)
        {
            var halo = rect;
            halo.Inflate(3.5, 3.5);
            dc.DrawRoundedRectangle(isRoot ? p.RootHalo : n.IsTerminal ? p.THalo : p.NtHalo, null, halo, radius + 3.5, radius + 3.5);
        }
        Brush fill = isRoot ? p.RootFill : n.IsEpsilon ? p.EpsFill : n.IsTerminal ? p.TFill : p.NtFill;
        Pen pen = n.IsError ? p.ErrPen : isRoot ? p.RootPen : n.IsEpsilon ? p.EpsPen : n.IsTerminal ? p.TPen : p.NtPen;
        dc.DrawRoundedRectangle(fill, pen, rect, radius, radius);

        double y = b.Y + 7;
        dc.DrawText(b.Title, new Point(b.X - b.Title.Width / 2, y));
        y += b.Title.Height;
        if (b.Lexeme != null)
        {
            dc.DrawText(b.Lexeme, new Point(b.X - b.Lexeme.Width / 2, y));
            y += b.Lexeme.Height;
        }
        foreach (var a in b.Attrs)
        {
            dc.DrawText(a, new Point(b.X - a.Width / 2, y));
            y += a.Height;
        }
    }
    public void SavePng(string path)
    {
        if (_layout == null) return;
        // 2× for crisp images, but keep huge trees within what a bitmap can hold (~16k px a side, ~100 MP)
        double scale = Math.Min(2, Math.Min(16000 / Math.Max(1, _size.Width), 16000 / Math.Max(1, _size.Height)));
        scale = Math.Min(scale, Math.Sqrt(1e8 / Math.Max(1, _size.Width * _size.Height)));
        int w = Math.Max(1, (int)Math.Ceiling(_size.Width * scale)), h = Math.Max(1, (int)Math.Ceiling(_size.Height * scale));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(P.Bg, null, new Rect(0, 0, w, h));
            dc.PushTransform(new ScaleTransform(scale, scale));
            DrawEdges(dc, null);
            foreach (var b in _order) DrawNode(dc, b);
            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
