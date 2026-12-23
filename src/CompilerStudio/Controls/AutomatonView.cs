using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CompilerCore.Parsing;

namespace CompilerStudio.Controls;

/// <summary>
/// Draws an NFA / DFA in the textbook style: every state is a box (title + its items) on a grid, and the
/// transitions are right-angled lines routed through the free channels between the columns and rows, so a
/// line never crosses a box. Each channel is split into lanes so parallel lines do not overlap.
/// The static drawing is cached in one visual; hovering a state redraws only a small overlay.
/// </summary>
public sealed class AutomatonView : FrameworkElement
{
    private sealed class Node
    {
        public FaState S = null!;
        public int Col, Row;              // Row orders the boxes of a column
        public double X, Y, W, H;
        public Rect Bounds => new(X, Y, W, H);
        public bool Header;
        // edges that leave from / enter at each side, in port order
        public readonly List<Edge> OutRight = new(), InLeft = new(), InTop = new(), InBottom = new();
    }

    private enum Kind { Self, ViaSource, ViaTarget, Track, Back }

    private sealed class Edge
    {
        public Node From = null!, To = null!;
        public string Label = "";
        public string? Note;
        public bool Eps, Terminal, Conflict, Hidden;
        public Kind K;
        public int V1, V2;                 // vertical channels used (v = the gap right of column v)
        public int LaneV1, LaneV2;
        public double TrackY, Ya, Yb;      // horizontal track; ports on the source / target
        public bool EnterTop;              // Back: enters the target from the top (else from the bottom)
        public readonly List<Point> Pts = new();
        public Point LabelAt;
    }

    private Automaton? _fa;
    private readonly List<Node> _nodes = new();
    private readonly Dictionary<int, Node> _byId = new();
    private readonly List<Edge> _edges = new();
    private readonly List<(FaBand Band, Rect Area)> _bands = new();
    private Size _size;
    private double _zoom = 1;
    private Node? _hover;
    private readonly DrawingVisual _base = new(), _overlay = new();
    private readonly VisualCollection _visuals;
    private double _dip = 1;
    private bool _builtLight;
    private bool _showEps = true;

    private const double Pad = 24, BandPad = 34, Lane = 8, LineH = 16, HeaderH = 22;

    public AutomatonView()
    {
        _visuals = new VisualCollection(this) { _base, _overlay };
        Focusable = true;
        ToolTipService.SetInitialShowDelay(this, 250);
        ToolTipService.SetShowDuration(this, 60000);
        Loaded += (_, _) => { Theme.Changed -= Rebuild; Theme.Changed += Rebuild; if (_builtLight != Theme.IsLight) Rebuild(); };
        Unloaded += (_, _) => Theme.Changed -= Rebuild;
    }

    protected override int VisualChildrenCount => _visuals.Count;
    protected override Visual GetVisualChild(int index) => _visuals[index];

    public Automaton? Automaton
    {
        get => _fa;
        set { _fa = value; Rebuild(); }
    }

    /// <summary>Draw the ε-moves of every state (otherwise only those of the hovered state).</summary>
    public bool ShowAllEpsilon
    {
        get => _showEps;
        set { _showEps = value; if (_fa != null) Rebuild(); }
    }

    public double Zoom
    {
        get => _zoom;
        set
        {
            _zoom = Math.Clamp(value, 0.15, 3.0);
            LayoutTransform = new ScaleTransform(_zoom, _zoom);
        }
    }

    public double DiagramWidth => _size.Width;
    public double DiagramHeight => _size.Height;

    protected override Size MeasureOverride(Size availableSize) => _size;

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            Zoom *= e.Delta > 0 ? 1.1 : 1 / 1.1;
            e.Handled = true;
        }
        base.OnMouseWheel(e);
    }

    // ------------------------------------------------------------------ paints

    private sealed class Paints
    {
        public Brush Fill = null!, StartFill = null!, Text = null!, Dim = null!, Faint = null!;
        public Brush Nt = null!, T = null!, Eps = null!, Err = null!, Ok = null!, Orange = null!;
        public Brush BandA = null!, Dimmer = null!, Hi = null!;
        public Pen Stroke = null!, StartStroke = null!, AcceptPen = null!, ErrPen = null!, HiPen = null!, HiEdge = null!, Divider = null!;
        public Pen Edge = null!, EdgeEps = null!, EdgeErr = null!;
    }

    private static Paints? _p;
    private static bool _pLight;

    private static Paints P
    {
        get
        {
            if (_p != null && _pLight == Theme.IsLight) return _p;
            _pLight = Theme.IsLight;
            Color T(string k) => Theme.Tone(k);
            Brush F(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
            Pen Pn(Color c, double w, bool dash = false)
            {
                var p = new Pen(F(c), w) { LineJoin = PenLineJoin.Miter };
                if (dash) p.DashStyle = new DashStyle(new double[] { 3, 2.5 }, 0);
                p.Freeze();
                return p;
            }
            Color A(Color c, byte a) => Color.FromArgb(a, c.R, c.G, c.B);
            bool l = Theme.IsLight;
            return _p = new Paints
            {
                Fill = F(T("Bg2")), StartFill = F(A(T("Accent"), l ? (byte)0x14 : (byte)0x22)),
                Text = F(T("Text")), Dim = F(T("TextDim")), Faint = F(T("TextFaint")),
                Nt = F(T("Purple")), T = F(T("Green")), Eps = F(T("TextFaint")), Err = F(T("Error")), Ok = F(T("Success")), Orange = F(T("Orange")),
                BandA = F(A(T("Accent"), l ? (byte)0x0A : (byte)0x0C)),
                Dimmer = F(A(T("Bg1"), l ? (byte)0xB4 : (byte)0xA8)), Hi = F(T("Accent")),
                Stroke = Pn(l ? T("LineStrong") : A(T("TextDim"), 0x90), 1.3), StartStroke = Pn(T("Accent"), 2), AcceptPen = Pn(T("Success"), 1.4),
                ErrPen = Pn(T("Error"), 2), HiPen = Pn(T("Accent"), 2.2), HiEdge = Pn(T("Accent"), 2), Divider = Pn(A(T("TextDim"), 0x50), 1),
                Edge = Pn(A(T("Text"), l ? (byte)0xB0 : (byte)0x9A), 1.25),
                EdgeEps = Pn(A(T("TextFaint"), l ? (byte)0xB0 : (byte)0xA0), 1.1, dash: true), EdgeErr = Pn(T("Error"), 1.6)
            };
        }
    }

    private static readonly Typeface UiBold = new(Ui.UiFontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Typeface Mono = new(Ui.MonoFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface MonoBold = new(Ui.MonoFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    private FormattedText Ft(string s, Typeface tf, double size, Brush b) =>
        new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, tf, size, b, _dip);

    // ------------------------------------------------------------------ layout
    //
    // 1. vertical placement: a grid of rows when the automaton has bands (one per non-terminal), otherwise each
    //    column is stacked independently (compact, like the textbook drawing of the LR(1) collection);
    // 2. routing: every line leaves a box on its right side and runs in the vertical channel right of a column;
    //    to cross other columns it uses a horizontal track found in the gaps between boxes (a gap free in every
    //    column it crosses), falling back to the margin below everything, which is always free;
    // 3. ports and lanes: lines get distinct ports on each box side and distinct lanes in each channel.

    private int _maxCol;
    private double[] _colX = Array.Empty<double>(), _colW = Array.Empty<double>();
    private double[] _vStart = Array.Empty<double>(), _vLane = Array.Empty<double>();   // index = channel + 1
    private List<(double Lo, double Hi)>[] _free = Array.Empty<List<(double, double)>>();
    private readonly List<(double Y, double Lo, double Hi)> _tracks = new();
    private double _bottom;

    private double VX(int v, int lane) => _vStart[v + 1] + 6 + lane * _vLane[v + 1];

    private const double Gap = 30, AccRoom = 46, Clear = 7, Corridor = 46;

    private void Rebuild()
    {
        _builtLight = Theme.IsLight;
        _dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        _nodes.Clear(); _byId.Clear(); _edges.Clear(); _bands.Clear(); _tracks.Clear(); _blocks.Clear(); _hover = null;
        if (_fa == null || _fa.States.Count == 0) { _size = new Size(600, 120); InvalidateMeasure(); DrawBase(); DrawOverlay(); return; }

        // ---- boxes
        foreach (var s in _fa.States)
        {
            var n = new Node { S = s, Col = s.Col, Row = (int)Math.Round(s.Row), Header = s.Name != s.Lines.FirstOrDefault() };
            double w = n.Header ? Ft(s.Name, MonoBold, 13, P.Text).Width + 16 : 0;
            foreach (var l in s.Lines) w = Math.Max(w, Ft(l, Mono, 11.5, P.Text).Width);
            n.W = Math.Max(n.Header ? 70 : 50, w + 22);
            n.H = (n.Header ? HeaderH + 4 : 4) + s.Lines.Count * LineH + 6;
            _nodes.Add(n);
            _byId[s.Id] = n;
        }
        _maxCol = _nodes.Max(n => n.Col);
        bool acceptArrow = _fa.AcceptArrow;
        double AccBelow(Node n) => acceptArrow && n.S.IsAccept ? AccRoom : 0;

        // ---- vertical placement
        bool bands = _fa.Bands.Count > 0;
        if (bands)
        {
            int maxRow = _nodes.Max(n => n.Row);
            var rowH = new double[maxRow + 1];
            var rowAcc = new double[maxRow + 1];
            foreach (var n in _nodes) { rowH[n.Row] = Math.Max(rowH[n.Row], n.H); rowAcc[n.Row] = Math.Max(rowAcc[n.Row], AccBelow(n)); }
            var bandStart = _fa.Bands.Select(b => (int)Math.Round(b.FirstRow)).ToHashSet();
            var rowY = new double[maxRow + 1];
            double y = Pad;
            for (int r = 0; r <= maxRow; r++)
            {
                if (bandStart.Contains(r)) y += BandPad;
                rowY[r] = y;
                y += rowH[r] + rowAcc[r] + (bandStart.Contains(r + 1) ? 14 : 26);
            }
            foreach (var n in _nodes) n.Y = rowY[n.Row] + (rowH[n.Row] - n.H) / 2;
            foreach (var b in _fa.Bands)
            {
                int r0 = (int)Math.Round(b.FirstRow), r1 = Math.Clamp((int)Math.Round(b.FirstRow + b.RowCount) - 1, r0, maxRow);
                double top = rowY[r0] - BandPad + 2;
                double bottom = rowY[r1] + rowH[r1] + rowAcc[r1] + 8;
                _bands.Add((b, new Rect(Pad / 2, top, 0, Math.Max(20, bottom - top))));   // width set later
            }
        }
        else
        {
            // stack each column, but keep shared horizontal corridors free (boxes taller than a shelf excepted),
            // so lines can cross the drawing between the boxes instead of detouring below it
            double top0 = Pad + 30;
            double shelf = Math.Max(150, _nodes.Where(n => n.H + AccBelow(n) < 260).Select(n => n.H + AccBelow(n)).DefaultIfEmpty(0).Max());
            double ShelfStart(int k) => top0 + k * (shelf + Corridor);
            foreach (var col in _nodes.GroupBy(n => n.Col))
            {
                double y = top0;
                foreach (var n in col.OrderBy(n => n.Row).ThenBy(n => n.S.Id))
                {
                    double h = n.H + AccBelow(n);
                    int k = (int)Math.Floor((y - top0) / (shelf + Corridor));
                    if (y > ShelfStart(k) + shelf) { k++; y = ShelfStart(k); }               // inside a corridor
                    if (h <= shelf && y + h > ShelfStart(k) + shelf) y = ShelfStart(k + 1);   // would cross the next corridor
                    else if (h > shelf && y > ShelfStart(k)) y = ShelfStart(k + 1);
                    n.Y = y;
                    y += h + Gap;
                }
            }
        }
        _bottom = _nodes.Max(n => n.Y + n.H + AccBelow(n)) + 26;

        // free vertical intervals of every column (gaps between boxes, and everything above and below)
        _free = new List<(double, double)>[_maxCol + 1];
        for (int c = 0; c <= _maxCol; c++)
        {
            var list = new List<(double, double)>();
            double lo = 0;
            foreach (var n in _nodes.Where(n => n.Col == c).OrderBy(n => n.Y))
            {
                if (n.Y - Clear > lo) list.Add((lo, n.Y - Clear));
                lo = Math.Max(lo, n.Y + n.H + AccBelow(n) + Clear);
            }
            list.Add((lo, double.MaxValue));
            _free[c] = list;
        }

        // ---- edges: parallel moves share one line
        foreach (var grp in _fa.Edges.Where(e => _byId.ContainsKey(e.From) && _byId.ContainsKey(e.To)).GroupBy(e => (e.From, e.To)))
        {
            var list = grp.ToList();
            var e = new Edge
            {
                From = _byId[grp.Key.From], To = _byId[grp.Key.To],
                Label = string.Join(", ", list.Select(l => l.Label).Distinct()),
                Note = list.Select(l => l.Note).FirstOrDefault(n => n != null),
                Eps = list.All(l => l.Epsilon), Terminal = list.Any(l => l.Terminal), Conflict = list.Any(l => l.Conflict)
            };
            e.Hidden = e.Eps && !_showEps;
            _edges.Add(e);
        }
        // short lines first, so they get the tracks closest to their boxes
        foreach (var e in _edges.Where(e => !e.Hidden).OrderBy(e => Math.Abs(e.To.Col - e.From.Col) * 10000 + Math.Abs(e.To.Y - e.From.Y)))
            Route(e);
        // hidden ε-moves (drawn only on hover) are routed afterwards and must not reserve tracks or ports
        int kept = _tracks.Count, keptB = _blocks.Count;
        foreach (var e in _edges.Where(e => e.Hidden)) Route(e);
        _tracks.RemoveRange(kept, _tracks.Count - kept);
        _blocks.RemoveRange(keptB, _blocks.Count - keptB);

        // ---- ports
        foreach (var e in _edges)
        {
            if (e.Hidden) continue;
            e.From.OutRight.Add(e);
            if (e.K == Kind.Self) continue;
            if (e.K == Kind.Back) (e.EnterTop ? e.To.InTop : e.To.InBottom).Add(e);
            else e.To.InLeft.Add(e);
        }
        double FirstTurn(Edge e) => e.K == Kind.Self ? double.MinValue : e.K is Kind.Track or Kind.Back ? e.TrackY : e.To.Y + e.To.H / 2;
        double Arrive(Edge e) => e.K == Kind.Track ? e.TrackY : e.From.Y + e.From.H / 2;
        foreach (var n in _nodes)
        {
            n.OutRight.Sort((a, b) => FirstTurn(a).CompareTo(FirstTurn(b)));
            n.InLeft.Sort((a, b) => Arrive(a).CompareTo(Arrive(b)));
            n.InTop.Sort((a, b) => a.TrackY.CompareTo(b.TrackY));
            n.InBottom.Sort((a, b) => b.TrackY.CompareTo(a.TrackY));
        }
        foreach (var e in _edges)
        {
            e.Ya = Port(e.From.Y + 4, e.From.H - 8, e.From.OutRight, e);
            if (e.K is not (Kind.Back or Kind.Self)) e.Yb = Port(e.To.Y + 4, e.To.H - 8, e.To.InLeft, e);
        }

        // ---- lanes in the vertical channels
        var vSeg = new Dictionary<int, List<(Edge E, int Which, double Lo, double Hi)>>();
        void AddV(Edge e, int v, int which, double a, double b) =>
            (vSeg.TryGetValue(v, out var l) ? l : vSeg[v] = new()).Add((e, which, Math.Min(a, b), Math.Max(a, b)));
        foreach (var e in _edges.Where(x => !x.Hidden))
            switch (e.K)
            {
                case Kind.ViaSource: AddV(e, e.V1, 1, e.Ya, e.Yb); break;
                case Kind.ViaTarget: AddV(e, e.V2, 2, e.Ya, e.Yb); break;
                case Kind.Track: AddV(e, e.V1, 1, e.Ya, e.TrackY); AddV(e, e.V2, 2, e.TrackY, e.Yb); break;
                case Kind.Back: AddV(e, e.V1, 1, e.Ya, e.TrackY); break;
            }
        var vLanes = new int[_maxCol + 2];
        foreach (var (v, segs) in vSeg)
            vLanes[v + 1] = Colour(segs.Select(s => (s.Lo, s.Hi)).ToList(), (i, lane) =>
            {
                var s = segs[i];
                if (s.Which == 1) s.E.LaneV1 = lane; else s.E.LaneV2 = lane;
            });

        // ---- room for the labels written just after a line leaves its box
        var labelRoom = new double[_maxCol + 1];
        foreach (var e in _edges.Where(x => !x.Hidden && x.K != Kind.Self))
            labelRoom[e.From.Col] = Math.Max(labelRoom[e.From.Col], LabelWidth(e) + 14);

        // ---- horizontal placement
        double gutter = bands ? 96 : 20;
        _colW = new double[_maxCol + 1];
        foreach (var n in _nodes) _colW[n.Col] = Math.Max(_colW[n.Col], n.W);
        _colX = new double[_maxCol + 1];
        _vStart = new double[_maxCol + 2];
        _vLane = new double[_maxCol + 2];
        static double LaneSize(int lanes) => lanes > 16 ? Math.Max(2.5, 16 * Lane / lanes) : Lane;
        double x = Pad + gutter;
        _vLane[0] = LaneSize(vLanes[0]);
        _vStart[0] = x;
        x += Math.Max(26, Math.Min(16, vLanes[0]) * _vLane[0] + 12);
        for (int c = 0; c <= _maxCol; c++)
        {
            _colX[c] = x;
            x += _colW[c];
            _vLane[c + 1] = LaneSize(vLanes[c + 1]);
            _vStart[c + 1] = x + labelRoom[c];
            x += labelRoom[c] + Math.Max(26, Math.Min(16, vLanes[c + 1]) * _vLane[c + 1] + 14);
        }
        double width = x + Pad;
        foreach (var n in _nodes) n.X = _colX[n.Col];
        for (int i = 0; i < _bands.Count; i++) { var r = _bands[i].Area; r.Width = width - Pad; _bands[i] = (_bands[i].Band, r); }

        // ---- geometry
        double height = _bottom;
        foreach (var e in _edges)
        {
            Geometry(e);
            if (!e.Hidden) foreach (var p in e.Pts) { width = Math.Max(width, p.X + Pad); height = Math.Max(height, p.Y + Pad); }
        }
        _size = new Size(width, height + Pad);
        InvalidateMeasure();
        DrawBase();
        DrawOverlay();
    }

    /// <summary>Greedy interval colouring; returns the number of lanes used.</summary>
    private static int Colour(List<(double Lo, double Hi)> segs, Action<int, int> assign)
    {
        var order = Enumerable.Range(0, segs.Count).OrderBy(i => segs[i].Lo).ThenByDescending(i => segs[i].Hi).ToList();
        var laneEnd = new List<double>();
        foreach (int i in order)
        {
            int lane = laneEnd.FindIndex(end => end < segs[i].Lo - 4);
            if (lane < 0) { lane = laneEnd.Count; laneEnd.Add(segs[i].Hi); }
            else laneEnd[lane] = segs[i].Hi;
            assign(i, lane);
        }
        return laneEnd.Count;
    }

    private double LabelWidth(Edge e)
    {
        if (e.Eps && _fa!.EpsilonCount > 40) return 0;
        double w = Ft(e.Label, MonoBold, 11.5, P.Text).Width;
        if (e.Note != null) w = Math.Max(w, Ft(e.Note, Mono, 10, P.Text).Width);
        return w;
    }

    /// <summary>True if [lo, hi] is free in every column c0..c1.</summary>
    private bool Free(double lo, double hi, int c0, int c1)
    {
        for (int c = c0; c <= c1; c++)
            if (!_free[c].Any(f => f.Lo <= lo && f.Hi >= hi)) return false;
        return true;
    }

    private readonly List<(double YLo, double YHi, double Lo, double Hi)> _blocks = new();

    private bool TrackTaken(double y, double lo, double hi) =>
        _tracks.Any(t => Math.Abs(t.Y - y) < Lane - 0.5 && t.Lo < hi - 0.05 && lo < t.Hi - 0.05) ||
        _blocks.Any(b => y > b.YLo - Lane && y < b.YHi + Lane && b.Lo < hi - 0.05 && lo < b.Hi - 0.05);

    /// <summary>A straight run at a box's height across the columns lo..hi: no track may lie on it.</summary>
    private bool StraightRun(Node n, int c0, int c1)
    {
        if (c0 > c1) return true;
        if (!Free(n.Y, n.Y + n.H, c0, c1)) return false;
        if (_tracks.Any(t => t.Y > n.Y - Lane && t.Y < n.Y + n.H + Lane && t.Lo < c1 + 1 - 0.05 && c0 < t.Hi - 0.05)) return false;
        _blocks.Add((n.Y, n.Y + n.H, c0, c1 + 1));
        return true;
    }

    /// <summary>
    /// Finds a free horizontal track spanning columns c0..c1 (span lo..hi in column units, for overlap tests),
    /// inside [winLo, winHi] if given, as close to <paramref name="pref"/> as possible; registers it.
    /// </summary>
    private double? FindTrack(int c0, int c1, double lo, double hi, double pref, double winLo = 0, double winHi = double.MaxValue)
    {
        double? best = null;
        double bestD = double.MaxValue;
        // candidate gaps: intersections of the free intervals of all crossed columns
        var cands = (c0 <= c1 ? _free[c0] : new List<(double Lo, double Hi)> { (0, double.MaxValue) })
            .Select(f => (Lo: Math.Max(f.Lo, winLo), Hi: Math.Min(f.Hi, winHi))).Where(f => f.Hi - f.Lo > 6).ToList();
        foreach (var (flo, fhi) in cands)
        {
            double top = Math.Min(fhi, _bottom - 4);
            for (double y = flo + 6; y <= top - 4; y += Lane)
            {
                double d = Math.Abs(y - pref);
                if (d >= bestD) continue;
                if (!Free(y - 1, y + 1, c0, c1) || TrackTaken(y, lo, hi)) continue;
                best = y; bestD = d;
            }
        }
        if (best is { } b) _tracks.Add((b, lo, hi));
        return best;
    }

    /// <summary>A track in the margin above (if there is room) or below all boxes, whichever is nearer.</summary>
    private double EdgeTrack(double lo, double hi, double pref)
    {
        double top = _nodes.Min(n => n.Y) - Clear - 4;
        if (pref - top < _bottom - pref)
            for (double y = top; y >= 8; y -= Lane)
                if (!TrackTaken(y, lo, hi)) { _tracks.Add((y, lo, hi)); return y; }
        double yb = _bottom;
        while (TrackTaken(yb, lo, hi)) yb += Lane;
        _tracks.Add((yb, lo, hi));
        return yb;
    }

    private void Route(Edge e)
    {
        var a = e.From; var b = e.To;
        if (a == b) { e.K = Kind.Self; return; }
        double ca = a.Y + a.H / 2, cb = b.Y + b.H / 2;
        if (b.Col > a.Col)
        {
            // through the columns in between: straight at the source's height, or at the target's, or on a track
            if (b.Col == a.Col + 1) { e.K = Kind.ViaSource; e.V1 = a.Col; return; }
            if (StraightRun(a, a.Col + 1, b.Col - 1)) { e.K = Kind.ViaTarget; e.V2 = b.Col - 1; return; }
            if (StraightRun(b, a.Col + 1, b.Col - 1)) { e.K = Kind.ViaSource; e.V1 = a.Col; return; }
            e.K = Kind.Track; e.V1 = a.Col; e.V2 = b.Col - 1;
            e.TrackY = FindTrack(a.Col + 1, b.Col - 1, a.Col + 1, b.Col, (ca + cb) / 2) ?? EdgeTrack(a.Col + 1, b.Col, (ca + cb) / 2);
            return;
        }
        // backwards (or within one column): along a gap next to the target, entering it from the top or bottom
        e.V1 = a.Col;
        bool fromAbove = cb > ca;
        double lo = b.Col, hi = a.Col + 1;
        foreach (bool top in fromAbove ? new[] { true, false } : new[] { false, true })
        {
            var gap = _free[b.Col].FirstOrDefault(f => top ? Math.Abs(f.Hi - (b.Y - Clear)) < 0.5 : Math.Abs(f.Lo - (b.Y + b.H + (b.S.IsAccept && _fa!.AcceptArrow ? AccRoom : 0) + Clear)) < 0.5);
            if (gap.Hi <= gap.Lo) continue;
            double pref = top ? gap.Hi - 6 : gap.Lo + 6;
            if (FindTrack(b.Col + 1, a.Col, lo, hi, pref, gap.Lo, gap.Hi) is { } ty)
            {
                e.K = Kind.Back; e.EnterTop = top; e.TrackY = ty;
                return;
            }
        }
        // otherwise any gap free across all the columns in between (the corridors), entering from the left;
        // failing that, the always-free margin above or below everything
        e.K = Kind.Track; e.V2 = b.Col - 1;
        e.TrackY = FindTrack(b.Col, a.Col, b.Col, a.Col + 1, (ca + cb) / 2) ?? EdgeTrack(b.Col, a.Col + 1, (ca + cb) / 2);
    }

    private static double Port(double start, double size, List<Edge> side, Edge e)
    {
        int i = side.IndexOf(e), n = side.Count;
        if (n <= 1 || i < 0) return start + size / 2;
        double margin = Math.Min(10, size / 4);
        return start + margin + (size - 2 * margin) * i / (n - 1);
    }

    private void Geometry(Edge e)
    {
        var a = e.From; var b = e.To;
        e.Pts.Clear();
        if (e.K == Kind.Self)
        {
            // loop from the top port on the right side, over the top-right corner, back in from the top
            double py = e.Ya, px = a.X + a.W - 18, top = a.Y - 14, lx = a.X + a.W + Math.Max(16, LabelWidth(e) + 10);
            e.Pts.AddRange(new[] { new Point(a.X + a.W, py), new Point(lx, py), new Point(lx, top), new Point(px, top), new Point(px, a.Y) });
            e.LabelAt = new Point(a.X + a.W + 5, py);
            return;
        }
        double ya = e.Ya, yb = e.Yb;
        e.Pts.Add(new Point(a.X + a.W, ya));
        e.LabelAt = new Point(a.X + a.W + 6, ya);
        double l1 = VX(e.V1, e.Hidden ? 0 : e.LaneV1), l2 = VX(e.V2, e.Hidden ? 0 : e.LaneV2);
        switch (e.K)
        {
            case Kind.ViaSource:
                if (Math.Abs(yb - ya) > 0.5) { e.Pts.Add(new Point(l1, ya)); e.Pts.Add(new Point(l1, yb)); }
                e.Pts.Add(new Point(b.X, yb));
                break;
            case Kind.ViaTarget:
                if (Math.Abs(yb - ya) > 0.5) { e.Pts.Add(new Point(l2, ya)); e.Pts.Add(new Point(l2, yb)); }
                e.Pts.Add(new Point(b.X, yb));
                break;
            case Kind.Track:
                e.Pts.Add(new Point(l1, ya)); e.Pts.Add(new Point(l1, e.TrackY)); e.Pts.Add(new Point(l2, e.TrackY));
                e.Pts.Add(new Point(l2, yb)); e.Pts.Add(new Point(b.X, yb));
                break;
            case Kind.Back:
            {
                var side = e.EnterTop ? b.InTop : b.InBottom;
                double px = Port(b.X + 8, b.W - 16, side, e);
                double py = e.EnterTop ? b.Y : b.Y + b.H;
                e.Pts.Add(new Point(l1, ya)); e.Pts.Add(new Point(l1, e.TrackY)); e.Pts.Add(new Point(px, e.TrackY)); e.Pts.Add(new Point(px, py));
                break;
            }
        }
    }
    // ------------------------------------------------------------------ drawing

    private Pen EdgePen(Edge e) => e.Conflict ? P.EdgeErr : e.Eps ? P.EdgeEps : P.Edge;
    private Brush LabelBrush(Edge e) => e.Conflict ? P.Err : e.Eps ? P.Eps : e.Terminal ? P.T : P.Nt;

    private static void Arrow(StreamGeometryContext g, Edge e, double size)
    {
        var tip = e.Pts[^1];
        var dir = tip - e.Pts[^2];
        if (dir.Length < 0.01) return;
        dir.Normalize();
        var n = new Vector(-dir.Y, dir.X);
        var bse = tip - dir * size;
        g.BeginFigure(tip, true, true);
        g.LineTo(bse + n * size * 0.45, false, false);
        g.LineTo(bse - n * size * 0.45, false, false);
    }

    private void DrawEdgeSet(DrawingContext dc, IEnumerable<Edge> edges, Pen? overridePen, Brush? overrideFill)
    {
        foreach (var grp in edges.GroupBy(e => overridePen ?? EdgePen(e)))
        {
            var geo = new StreamGeometry();
            var heads = new StreamGeometry();
            using (var g = geo.Open())
            using (var h = heads.Open())
                foreach (var e in grp)
                {
                    if (e.Pts.Count < 2) continue;
                    var pts = e.Pts.ToList();
                    var d = pts[^1] - pts[^2];
                    if (d.Length > 7) { d.Normalize(); pts[^1] -= d * 6; }   // the line stops where the arrow head starts
                    g.BeginFigure(pts[0], false, false);
                    g.PolyLineTo(pts.Skip(1).ToList(), true, false);
                    Arrow(h, e, e.Eps ? 7 : 8);
                }
            geo.Freeze(); heads.Freeze();
            dc.DrawGeometry(null, grp.Key, geo);
            dc.DrawGeometry(overrideFill ?? grp.Key.Brush, null, heads);
        }
    }

    private void DrawLabel(DrawingContext dc, Edge e, bool hi)
    {
        if (e.Eps && !hi && (_fa!.EpsilonCount > 40 || e.Hidden)) return;
        var ft = Ft(e.Label, MonoBold, 11.5, hi ? P.Hi : LabelBrush(e));
        var at = e.LabelAt;
        if (hi) dc.DrawRoundedRectangle(P.Fill, null, new Rect(at.X - 3, at.Y - ft.Height - 1, ft.Width + 6, ft.Height), 3, 3);
        dc.DrawText(ft, new Point(at.X, at.Y - ft.Height - 0.5));
        if (e.Note != null) dc.DrawText(Ft(e.Note, Mono, 10, e.Conflict ? P.Err : P.Orange), new Point(at.X, at.Y + 1));
    }

    private static void Head(DrawingContext dc, Brush b, Point tip, Vector dir)
    {
        var n = new Vector(-dir.Y, dir.X);
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(tip, true, true);
            c.LineTo(tip - dir * 8 + n * 4.5, false, false);
            c.LineTo(tip - dir * 8 - n * 4.5, false, false);
        }
        g.Freeze();
        dc.DrawGeometry(b, null, g);
    }

    private void DrawNode(DrawingContext dc, Node n, bool hi)
    {
        var s = n.S;
        var rect = n.Bounds;
        var stroke = hi ? P.HiPen : s.Conflict ? P.ErrPen : s.IsStart ? P.StartStroke : P.Stroke;
        dc.DrawRoundedRectangle(s.IsStart ? P.StartFill : P.Fill, stroke, rect, 4, 4);
        if (s.IsAccept && !_fa!.AcceptArrow)
        {
            var outer = rect; outer.Inflate(3.5, 3.5);
            dc.DrawRoundedRectangle(null, P.AcceptPen, outer, 6, 6);
        }
        double ty = rect.Y + 4;
        if (n.Header)
        {
            var hd = Ft(s.Name, MonoBold, 13, s.Conflict ? P.Err : P.Hi);
            dc.DrawText(hd, new Point(rect.X + (rect.Width - hd.Width) / 2, ty + 1));
            ty += HeaderH;
            dc.DrawLine(P.Divider, new Point(rect.X + 6, ty - 2), new Point(rect.Right - 6, ty - 2));
            ty += 3;
        }
        foreach (var l in s.Lines)
        {
            Brush b = l.StartsWith("{") ? P.Faint : l.StartsWith("+") ? P.Orange : P.Text;
            dc.DrawText(Ft(l, Mono, 11.5, b), new Point(rect.X + 11, ty));
            ty += LineH;
        }
        if (s.IsStart)
        {
            var tip = new Point(n.X, n.Y + Math.Min(n.H / 2, 12));
            dc.DrawLine(P.HiPen, new Point(tip.X - 20, tip.Y), new Point(tip.X - 6, tip.Y));
            Head(dc, P.Hi, tip, new Vector(1, 0));
        }
        if (s.IsAccept && _fa!.AcceptArrow)
        {
            // "$" arrow down to the word accept, as in the textbook drawing
            double cx = n.X + n.W / 2, y0 = n.Y + n.H, y1 = y0 + 24;
            dc.DrawLine(P.AcceptPen, new Point(cx, y0), new Point(cx, y1 - 6));
            Head(dc, P.Ok, new Point(cx, y1), new Vector(0, 1));
            var dollar = Ft("$", MonoBold, 12, P.Ok);
            dc.DrawText(dollar, new Point(cx - dollar.Width - 5, y0 + 3));
            var acc = Ft("accept", UiBold, 12.5, P.Ok);
            dc.DrawText(acc, new Point(cx - acc.Width / 2, y1 + 1));
        }
    }

    private void DrawBase()
    {
        using var dc = _base.RenderOpen();
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(_size));
        if (_fa == null || _nodes.Count == 0)
        {
            dc.DrawText(Ft("Nothing to draw.", UiBold, 13, P.Dim), new Point(24, 24));
            return;
        }
        for (int i = 0; i < _bands.Count; i++)
        {
            var (b, area) = _bands[i];
            if (i % 2 == 0) dc.DrawRoundedRectangle(P.BandA, null, area, 10, 10);
            dc.DrawText(Ft(b.Name, UiBold, 15, P.Hi), new Point(area.X + 12, area.Y + 8));
            if (b.Caption != null)
            {
                var cap = Ft($"{b.Name} → {b.Caption}", Mono, 11, P.Faint);
                cap.MaxTextWidth = Math.Max(100, area.Width - 120);
                cap.MaxLineCount = 1;
                cap.Trimming = TextTrimming.CharacterEllipsis;
                dc.DrawText(cap, new Point(area.X + 108, area.Y + 10));
            }
        }
        DrawEdgeSet(dc, _edges.Where(e => !e.Hidden), null, null);
        foreach (var n in _nodes) DrawNode(dc, n, false);
        foreach (var e in _edges) DrawLabel(dc, e, false);
    }

    private void DrawOverlay()
    {
        using var dc = _overlay.RenderOpen();
        if (_hover == null) return;
        var mine = _edges.Where(e => e.From == _hover || e.To == _hover).ToList();
        dc.DrawRectangle(P.Dimmer, null, new Rect(_size));
        DrawEdgeSet(dc, mine, P.HiEdge, P.Hi);
        foreach (var n in mine.SelectMany(e => new[] { e.From, e.To }).Append(_hover).Distinct()) DrawNode(dc, n, n == _hover);
        foreach (var e in mine) DrawLabel(dc, e, true);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        Node? hit = null;
        foreach (var n in _nodes)
        {
            var r = n.Bounds;
            r.Inflate(3, 3);
            if (r.Contains(p)) { hit = n; break; }
        }
        if (hit == _hover) return;
        _hover = hit;
        DrawOverlay();
        Cursor = hit != null ? Cursors.Hand : null;
        if (hit == null) { ToolTip = null; return; }
        var tip = new TextBlock
        {
            Text = hit.S.Tip.Length > 0 ? hit.S.Tip : hit.S.Name,
            FontFamily = Ui.MonoFont, FontSize = 12, Foreground = Ui.B("Text"), MaxWidth = 640, TextWrapping = TextWrapping.Wrap
        };
        ToolTip = new ToolTip { Content = tip };
    }

    /// <summary>Highlights a state as if hovered (screenshot / test hook).</summary>
    public void HoverState(int? id)
    {
        _hover = id is { } k ? _byId.GetValueOrDefault(k) : null;
        DrawOverlay();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hover == null) return;
        _hover = null;
        ToolTip = null;
        DrawOverlay();
    }

    public void SavePng(string path)
    {
        double scale = Math.Min(2, Math.Sqrt(60_000_000 / Math.Max(1, _size.Width * _size.Height)));
        int w = (int)Math.Ceiling(_size.Width * scale), h = (int)Math.Ceiling(_size.Height * scale);
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(scale, scale));
            dc.DrawRectangle(Ui.B("Bg1"), null, new Rect(_size));
            dc.DrawDrawing(_base.Drawing);
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
