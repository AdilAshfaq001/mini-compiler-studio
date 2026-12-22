using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace CompilerStudio;

/// <summary>Collapsible sidebar and source / grammar panel.</summary>
public partial class MainWindow
{
    private const double SidebarExpanded = 232;
    private const double SidebarCollapsed = 64;

    private readonly List<TextBlock> _navTitles = new();
    private readonly List<TextBlock> _navSections = new();
    private readonly List<Border> _navDividers = new();
    private readonly Dictionary<Page, Border> _navBadges = new();
    private bool _sidebarCollapsed;
    private bool _editorCollapsed;
    private double _editorWidth = 440;
    private readonly Dictionary<ColumnDefinition, DispatcherTimer> _anims = new();

    private void SidebarToggle_Click(object sender, RoutedEventArgs e) => SetSidebar(!_sidebarCollapsed);
    private void EditorToggle_Click(object sender, RoutedEventArgs e) => SetEditor(!_editorCollapsed);

    private void SetSidebar(bool collapse)
    {
        if (collapse == _sidebarCollapsed) return;
        _sidebarCollapsed = collapse;

        var vis = collapse ? Visibility.Collapsed : Visibility.Visible;
        foreach (var t in _navTitles) t.Visibility = vis;
        foreach (var s in _navSections) s.Visibility = vis;
        foreach (var d in _navDividers) d.Visibility = collapse ? Visibility.Visible : Visibility.Collapsed;
        foreach (var dot in _dots.Values) dot.Visibility = vis;
        foreach (var b in _navBadges.Values)
        {
            b.Margin = collapse ? new Thickness(0) : new Thickness(0, 0, 10, 0);
            b.BorderThickness = collapse ? new Thickness(1) : new Thickness(0);   // status shown on the badge border
        }
        foreach (var rb in _nav.Values) ToolTipService.SetIsEnabled(rb, collapse);
        SideResultCard.Visibility = vis;
        SidebarToggle.ToolTip = collapse ? "Expand the sidebar (Ctrl+B)" : "Collapse the sidebar (Ctrl+B)";

        Animate(SidebarColumn, collapse ? SidebarCollapsed : SidebarExpanded, null);
    }

    private void SetEditor(bool collapse)
    {
        if (collapse == _editorCollapsed) return;
        _editorCollapsed = collapse;
        EditorToggle.Content = collapse ? "\uE8A0" : "\uE89F";
        EditorToggle.ToolTip = collapse ? "Show the source code & grammar panel (Ctrl+E)" : "Hide the source code & grammar panel (Ctrl+E)";

        if (collapse)
        {
            _editorWidth = EditorColumn.ActualWidth > 0 ? EditorColumn.ActualWidth : EditorColumn.Width.Value;
            EditorColumn.MinWidth = 0;
            EditorSplitter.Visibility = Visibility.Collapsed;
            SplitterColumn.Width = new GridLength(0);
            Animate(EditorColumn, 0, () => EditorPanel.Visibility = Visibility.Collapsed);
        }
        else
        {
            EditorPanel.Visibility = Visibility.Visible;
            Animate(EditorColumn, Math.Max(280, _editorWidth), () =>
            {
                EditorColumn.MinWidth = 280;
                EditorSplitter.Visibility = Visibility.Visible;
                SplitterColumn.Width = new GridLength(5);
            });
        }
    }

    // ---------------------------------------------------------------- console

    private const double ConsoleHeader = 37;
    private bool _consoleCollapsed;
    private bool _consoleUserSet;
    private double _consoleHeight = 150;
    private DispatcherTimer? _consoleAnim;

    private void ConsoleToggle_Click(object sender, RoutedEventArgs e) { _consoleUserSet = true; SetConsole(!_consoleCollapsed); }

    /// <summary>Folds the Problems panel down to its header (or opens it again).</summary>
    private void SetConsole(bool collapse)
    {
        if (collapse == _consoleCollapsed) return;
        _consoleCollapsed = collapse;
        ConsoleChevron.Text = collapse ? "\uE70E" : "\uE70D";
        ConsoleToggle.ToolTip = collapse ? "Show the Problems panel (Ctrl+J)" : "Hide the Problems panel (Ctrl+J)";
        ConsoleHint.Visibility = collapse || (_result?.AllMessages.Count ?? 0) == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (collapse)
        {
            _consoleHeight = Math.Max(90, ConsoleRowDef.ActualHeight > 0 ? ConsoleRowDef.ActualHeight : ConsoleRowDef.Height.Value);
            ConsoleRowDef.MinHeight = 0;
        }
        double from = ConsoleRowDef.ActualHeight > 0 ? ConsoleRowDef.ActualHeight : ConsoleRowDef.Height.Value;
        double to = collapse ? ConsoleHeader : _consoleHeight;
        _consoleAnim?.Stop();
        var start = DateTime.Now;
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(10) };
        _consoleAnim = timer;
        timer.Tick += (_, _) =>
        {
            double k = Math.Min(1, (DateTime.Now - start).TotalMilliseconds / 200);
            double ease = 1 - Math.Pow(1 - k, 3);
            ConsoleRowDef.Height = new GridLength(from + (to - from) * ease);
            if (k >= 1)
            {
                timer.Stop();
                ConsoleRowDef.Height = new GridLength(to);
                if (!collapse) ConsoleRowDef.MinHeight = 60;
                ConsoleSplitter.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
            }
        };
        if (!collapse) ConsoleSplitter.Visibility = Visibility.Visible;
        timer.Start();
    }

    /// <summary>Smoothly animates a grid column to a new pixel width.</summary>
    private void Animate(ColumnDefinition col, double to, Action? done)
    {
        if (_anims.TryGetValue(col, out var old)) old.Stop();
        double from = col.ActualWidth > 0 ? col.ActualWidth : col.Width.Value;
        var start = DateTime.Now;
        const double ms = 160;
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(10) };
        _anims[col] = timer;
        timer.Tick += (_, _) =>
        {
            double t = Math.Min(1, (DateTime.Now - start).TotalMilliseconds / ms);
            double ease = 1 - Math.Pow(1 - t, 3);
            col.Width = new GridLength(from + (to - from) * ease);
            if (t >= 1)
            {
                timer.Stop();
                col.Width = new GridLength(to);
                done?.Invoke();
            }
        };
        timer.Start();
    }
}
