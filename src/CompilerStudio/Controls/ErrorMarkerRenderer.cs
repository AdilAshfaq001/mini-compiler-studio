using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace CompilerStudio.Controls;

/// <summary>Draws red / amber squiggly underlines under error ranges in the source editor.</summary>
public sealed class ErrorMarkerRenderer : IBackgroundRenderer
{
    public sealed record Marker(int Offset, int Length, bool Warning, string Message);

    private readonly TextView _view;
    public List<Marker> Markers { get; } = new();
    public int HighlightLine { get; set; } = -1;

    private static readonly Pen ErrorPen = MakePen(Color.FromRgb(0xF8, 0x51, 0x49));
    private static readonly Pen WarnPen = MakePen(Color.FromRgb(0xE3, 0xB3, 0x41));
    private static readonly Brush LineBrush = MakeBrush(Color.FromArgb(0x22, 0xF8, 0x51, 0x49));
    private static readonly Brush FocusBrush = MakeBrush(Color.FromArgb(0x30, 0x7C, 0x5C, 0xFF));

    private static Pen MakePen(Color c) { var p = new Pen(new SolidColorBrush(c), 1.3); p.Freeze(); return p; }
    private static Brush MakeBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    public ErrorMarkerRenderer(TextView view) => _view = view;

    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext dc)
    {
        if (!textView.VisualLinesValid) return;
        var doc = textView.Document;
        if (doc == null) return;

        foreach (var m in Markers)
        {
            int start = Math.Clamp(m.Offset, 0, doc.TextLength);
            int len = m.Length;
            if (len <= 0)
            {
                // zero-width (e.g. "end of input"): underline the previous character
                if (start > 0) { start--; len = 1; } else if (doc.TextLength > 0) len = 1; else continue;
            }
            len = Math.Min(len, doc.TextLength - start);
            if (len <= 0) continue;
            var seg = new TextSegment { StartOffset = start, Length = len };

            if (!m.Warning)
            {
                var line = doc.GetLineByOffset(start);
                foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = line.Offset, Length = line.Length }))
                    dc.DrawRectangle(LineBrush, null, new Rect(0, r.Top, textView.ActualWidth, r.Height));
            }
            foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, seg))
                DrawSquiggle(dc, r, m.Warning ? WarnPen : ErrorPen);
        }

        if (HighlightLine > 0 && HighlightLine <= doc.LineCount)
        {
            var line = doc.GetLineByNumber(HighlightLine);
            foreach (var r in BackgroundGeometryBuilder.GetRectsForSegment(textView, new TextSegment { StartOffset = line.Offset, Length = Math.Max(1, line.Length) }))
                dc.DrawRectangle(FocusBrush, null, new Rect(0, r.Top, textView.ActualWidth, r.Height));
        }
    }

    private static void DrawSquiggle(DrawingContext dc, Rect r, Pen pen)
    {
        double y = r.Bottom - 1.5;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(r.Left, y), false, false);
            bool up = true;
            for (double x = r.Left + 2.5; x <= r.Right + 2.5; x += 2.5)
            {
                ctx.LineTo(new Point(x, up ? y - 2 : y), true, true);
                up = !up;
            }
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    public void Refresh() => _view.InvalidateLayer(KnownLayer.Selection);
}
