using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using static CompilerStudio.Controls.Ui;

namespace CompilerStudio;

/// <summary>Native window polish (Windows 11 rounded corners, dark frame), key hints and file status.</summary>
public partial class MainWindow
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWA_BORDER_COLOR = 34;

    private bool _dirty;

    private void ApplyNativeChrome()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            int on = Controls.Theme.IsLight ? 0 : 1;
            DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref on, sizeof(int));
            int round = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            var lc = Controls.Theme.Tone("Line");
            int border = lc.R | (lc.G << 8) | (lc.B << 16); // COLORREF is BGR
            DwmSetWindowAttribute(hwnd, DWMWA_BORDER_COLOR, ref border, sizeof(int));
        }
        catch
        {
            // older Windows: keep the default frame
        }
    }

    private void BuildKeyHints()
    {
        FrameworkElement Hints()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var keys = new[] { ("F5", "Compile"), ("Ctrl B", "Toggle sidebar"), ("Ctrl E", "Toggle editor"), ("Ctrl J", "Toggle Problems"), ("Ctrl T", "Switch theme"), ("Ctrl O", "Open file"), ("Ctrl S", "Save file") };
            for (int i = 0; i < keys.Length; i++)
            {
                g.RowDefinitions.Add(new RowDefinition());
                var k = new Border
                {
                    Background = B("Bg3"), BorderBrush = B("Bg4"), BorderThickness = new Thickness(1, 1, 1, 2),
                    CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(0, 3, 12, 3),
                    HorizontalAlignment = HorizontalAlignment.Left,
                    Child = Txt(keys[i].Item1, 10, B("TextDim"), bold: true, mono: true)
                };
                var w = Txt(keys[i].Item2, 12, B("Text"));
                w.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(k, i); Grid.SetRow(w, i); Grid.SetColumn(w, 1);
                g.Children.Add(k); g.Children.Add(w);
            }
            return g;
        }
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Background = System.Windows.Media.Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Help };
        var ic = Icon("\uE765", 12, B("TextFaint"));
        ic.Margin = new Thickness(0, 0, 6, 0);
        sp.Children.Add(ic);
        sp.Children.Add(Txt("Shortcuts", 11.5, B("TextFaint")));
        WithTip(sp, () => RichTip("Keyboard shortcuts", "", Hints()));
        KeyHints.Children.Add(sp);

        GrammarHelpHost.Content = InfoTip("Grammar syntax",
            "Edit freely — tables are rebuilt on every compile. Use  A -> α | β, symbols separated by spaces, ε (or eps) for empty, # for comments. Symbols on a left side are non-terminals; identifiers match id and literals match num.");
    }
    private void UpdateFileStatus()
    {
        FileNameText.Text = _currentFile != null ? System.IO.Path.GetFileName(_currentFile) : "untitled.mc";
        FileNameText.ToolTip = _currentFile ?? "Not saved yet";
        DirtyDot.Visibility = _dirty ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MarkDirty(bool dirty)
    {
        if (_dirty == dirty) return;
        _dirty = dirty;
        UpdateFileStatus();
    }
}
