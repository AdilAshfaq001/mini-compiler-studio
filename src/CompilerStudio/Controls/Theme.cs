using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace CompilerStudio.Controls;

/// <summary>
/// Runtime theme engine. Both palettes live here; <see cref="Apply"/> publishes them as application
/// resources (consumed through DynamicResource in XAML and <see cref="Ui.B"/> in code) and re-points
/// any brush that code assigned directly, so a switch never needs the UI to be rebuilt.
/// </summary>
public static class Theme
{
    public static bool IsLight { get; private set; }
    public static event Action? Changed;

    private static readonly Dictionary<string, (string Dark, string Light)> Solid = new()
    {
        // surfaces
        ["Bg0"] = ("#0A0D13", "#EEF0F5"),
        ["Bg1"] = ("#10141C", "#FFFFFF"),
        ["Bg2"] = ("#161B25", "#FFFFFF"),
        ["Bg3"] = ("#1E2431", "#E8EBF2"),
        ["Bg4"] = ("#2A3142", "#D9DEE8"),
        ["Line"] = ("#232A38", "#C8CEDA"),
        ["LineStrong"] = ("#323A4C", "#AEB6C6"),
        // text
        ["Text"] = ("#E8ECF4", "#151925"),
        ["TextDim"] = ("#8E97AA", "#4F576A"),
        ["TextFaint"] = ("#5B6478", "#7A8296"),
        // accents
        ["Accent"] = ("#7C5CFF", "#6A4CF5"),
        ["AccentSoft"] = ("#2A7C5CFF", "#1C6A4CF5"),
        ["AccentLine"] = ("#667C5CFF", "#806A4CF5"),
        ["Accent2"] = ("#22D3EE", "#0891B2"),
        ["Success"] = ("#3FB950", "#1A7F37"),
        ["SuccessSoft"] = ("#1F3FB950", "#1C1A7F37"),
        ["Warning"] = ("#E3B341", "#9A6700"),
        ["WarningSoft"] = ("#1FE3B341", "#1F9A6700"),
        ["Error"] = ("#F85149", "#CF222E"),
        ["ErrorSoft"] = ("#1FF85149", "#1ACF222E"),
        // syntax / categorical
        ["Orange"] = ("#FFA657", "#C2570C"),
        ["Pink"] = ("#FF7EB6", "#C21E6B"),
        ["Blue"] = ("#79C0FF", "#0B5CD6"),
        ["Green"] = ("#7EE787", "#1A7F37"),
        ["Purple"] = ("#D2A8FF", "#8250DF"),
        // component tokens
        ["AltRow"] = ("#07FFFFFF", "#0B151925"),
        ["HoverRow"] = ("#167C5CFF", "#126A4CF5"),
        ["TableHead"] = ("#131823", "#EEF1F6"),
        ["ScrollThumb"] = ("#343C4E", "#B9C0CE"),
        ["ScrollThumbHover"] = ("#4E586E", "#A6AEC0"),
        ["Selection"] = ("#557C5CFF", "#386A4CF5"),
        ["LineNo"] = ("#3D4556", "#9AA2B3"),
        ["CurrentLine"] = ("#09FFFFFF", "#F2F4F9"),
        ["CurrentLineBorder"] = ("#0FFFFFFF", "#DCE0E9"),
        ["EditorBg"] = ("#0A0D13", "#FFFFFF"),
        ["ConsoleBg"] = ("#0C1017", "#FAFBFD"),
        ["DotColor"] = ("#1F2634", "#C6CCD8"),
        ["SegTrack"] = ("#0D1118", "#E1E5EC"),
        ["SegActive"] = ("#2C3446", "#FFFFFF"),
        ["Highlight"] = ("#12FFFFFF", "#FFFFFFFF"),
        ["Glass"] = ("#D9131822", "#E6FFFFFF"),
        ["OnAccent"] = ("#FFFFFF", "#FFFFFF"),
        // parse tree
        ["TreeNtTop"] = ("#2D2366", "#F4F1FF"),
        ["TreeNtBottom"] = ("#1D1745", "#E7E1FF"),
        ["TreeNtStroke"] = ("#8F7CFF", "#6A4CF5"),
        ["TreeTTop"] = ("#0F322E", "#EEF8F1"),
        ["TreeTBottom"] = ("#0A2320", "#DDF1E3"),
        ["TreeTStroke"] = ("#3FB950", "#1A7F37"),
        ["TreeEps"] = ("#1A1F2A", "#F1F2F6"),
        ["TreeEpsStroke"] = ("#5B6478", "#9AA1B2"),
        ["TreeText"] = ("#ECEFF6", "#1C2030"),
        ["TreeLex"] = ("#7EE787", "#157033"),
        ["TreeAttr"] = ("#FFA657", "#B54F08"),
        ["TreeEdge"] = ("#454E66", "#9DA5B8"),
        ["TreeError"] = ("#F85149", "#CF222E"),
    };

    private static readonly Dictionary<string, (string[] Dark, string[] Light, Point Start, Point End)> Gradients = new()
    {
        ["AccentGradient"] = (new[] { "#7C5CFF", "#22D3EE" }, new[] { "#6A4CF5", "#06B6D4" }, new(0, 0), new(1, 1)),
        ["AccentGradientH"] = (new[] { "#7C5CFF", "#22D3EE" }, new[] { "#6A4CF5", "#06B6D4" }, new(0, 0), new(1, 0)),
        ["HeroSuccess"] = (new[] { "#E6102A1F", "#E60F1B25", "#E6181436" }, new[] { "#F2EAF7EF", "#F2EAF5FA", "#F2F1EDFF" }, new(0, 0), new(1, 1)),
        ["HeroFail"] = (new[] { "#E62C1316", "#E61D1220", "#E622132B" }, new[] { "#F2FDEDED", "#F2FCEFF4", "#F2F5EEFF" }, new(0, 0), new(1, 1)),
        ["HeroSuccessBorder"] = (new[] { "#993FB950", "#8822D3EE", "#667C5CFF" }, new[] { "#991A7F37", "#880891B2", "#666A4CF5" }, new(0, 0), new(1, 1)),
        ["HeroFailBorder"] = (new[] { "#99F85149", "#88FF7EB6", "#557C5CFF" }, new[] { "#99CF222E", "#88C21E6B", "#556A4CF5" }, new(0, 0), new(1, 1)),
        ["CardFill"] = (new[] { "#E61A202D", "#E6141923" }, new[] { "#FAFFFFFF", "#F2FFFFFF" }, new(0, 0), new(0, 1)),
        ["CardBorder"] = (new[] { "#2E3647", "#222938" }, new[] { "#CDD3DE", "#BCC3D1" }, new(0, 0), new(0, 1)),
        ["ActiveNav"] = (new[] { "#407C5CFF", "#0A7C5CFF" }, new[] { "#246A4CF5", "#056A4CF5" }, new(0, 0), new(1, 0)),
        ["SideGlass"] = (new[] { "#F210141C", "#F20E1219" }, new[] { "#FAFFFFFF", "#F5FBFBFD" }, new(0, 0), new(0, 1)),
    };

    /// <summary>Aurora blob colours (top-left, top-right, bottom) and their opacity.</summary>
    public static Color[] Aurora => IsLight
        ? new[] { C("#7C5CFF"), C("#06B6D4"), C("#FF7EB6") }
        : new[] { C("#7C5CFF"), C("#22D3EE"), C("#FF7EB6") };
    public static double AuroraOpacity => IsLight ? 0.10 : 0.17;

    public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    /// <summary>Current colour of a palette key.</summary>
    public static Color Tone(string key) => C(IsLight ? Solid[key].Light : Solid[key].Dark);

    public static IReadOnlyDictionary<string, string> SyntaxColors => new Dictionary<string, string>
    {
        ["Comment"] = IsLight ? "#8A92A6" : "#6A7389",
        ["Keyword"] = IsLight ? "#C21E6B" : "#FF7EB6",
        ["Number"] = IsLight ? "#C2570C" : "#FFA657",
        ["Char"] = IsLight ? "#0B5CD6" : "#A5D6FF",
        ["Operator"] = IsLight ? "#0891B2" : "#22D3EE",
        ["Paren"] = IsLight ? "#8250DF" : "#D2A8FF",
        ["Punct"] = IsLight ? "#596174" : "#8A93A6",
        ["Eps"] = IsLight ? "#9A6700" : "#E3B341",
        ["NonTerminal"] = IsLight ? "#6A4CF5" : "#B9A6FF",
        ["Terminal"] = IsLight ? "#1A7F37" : "#7EE787",
    };

    public static void Apply(bool light)
    {
        var res = Application.Current.Resources;

        // remember which brush instance belonged to which key, to re-point code-assigned values
        var map = new Dictionary<Brush, Brush>(ReferenceEqualityComparer.Instance);
        var old = new Dictionary<string, object?>();
        foreach (var k in Solid.Keys.Concat(Gradients.Keys)) old[k] = res.Contains(k) ? res[k] : TryFind(k);

        IsLight = light;

        foreach (var (key, v) in Solid)
        {
            var b = new SolidColorBrush(C(light ? v.Light : v.Dark));
            b.Freeze();
            res[key] = b;
            if (old[key] is Brush ob) map[ob] = b;
        }
        foreach (var (key, v) in Gradients)
        {
            var stops = light ? v.Light : v.Dark;
            var g = new LinearGradientBrush { StartPoint = v.Start, EndPoint = v.End };
            for (int i = 0; i < stops.Length; i++) g.GradientStops.Add(new GradientStop(C(stops[i]), stops.Length == 1 ? 0 : (double)i / (stops.Length - 1)));
            g.Freeze();
            res[key] = g;
            if (old[key] is Brush ob) map[ob] = g;
        }

        res["PopupShadow"] = Shadow(light ? "#1B1F3B" : "#000000", light ? 26 : 22, light ? 8 : 6, light ? 0.16 : 0.55);
        res["CardShadow"] = Shadow(light ? "#1B1F3B" : "#000000", light ? 16 : 24, light ? 2 : 6, light ? 0.10 : 0.38);
        res["GlowShadow"] = Shadow(light ? "#6A4CF5" : "#7C5CFF", 22, 0, light ? 0.35 : 0.55);

        if (map.Count > 0)
            foreach (Window w in Application.Current.Windows) Repoint(w, map, new HashSet<DependencyObject>(ReferenceEqualityComparer.Instance));

        Changed?.Invoke();
    }

    private static object? TryFind(string key) => Application.Current.TryFindResource(key);

    private static DropShadowEffect Shadow(string color, double blur, double depth, double opacity)
    {
        var e = new DropShadowEffect { Color = C(color), BlurRadius = blur, ShadowDepth = depth, Direction = 270, Opacity = opacity };
        e.Freeze();
        return e;
    }

    /// <summary>Replaces locally-set brush values that point at an old palette brush.</summary>
    private static void Repoint(DependencyObject d, Dictionary<Brush, Brush> map, HashSet<DependencyObject> seen)
    {
        if (!seen.Add(d)) return;
        var e = d.GetLocalValueEnumerator();
        var updates = new List<(DependencyProperty, Brush)>();
        while (e.MoveNext())
            if (e.Current.Value is Brush b && map.TryGetValue(b, out var nb) && !e.Current.Property.ReadOnly)
                updates.Add((e.Current.Property, nb));
        foreach (var (p, nb) in updates) d.SetValue(p, nb);

        // text runs inside TextBlocks carry their own brushes
        if (d is System.Windows.Controls.TextBlock tb)
            foreach (var inline in tb.Inlines) Repoint(inline, map, seen);

        if (d is Visual || d is System.Windows.Media.Media3D.Visual3D)
        {
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++) Repoint(VisualTreeHelper.GetChild(d, i), map, seen);
        }
        foreach (var child in LogicalTreeHelper.GetChildren(d))
            if (child is DependencyObject cd) Repoint(cd, map, seen);
    }
}
