using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CompilerCore.Grammars;
using CompilerStudio.Controls;

namespace CompilerStudio;

/// <summary>
/// Screenshot mode for documentation: MiniCompilerStudio.exe --shots &lt;folder&gt; [--preset N] [--sample N]
/// [--grammar file] [--source file] [--collapsed] [--light|--dark] [--toggle]
/// renders every page (and each inner tab) to PNG files and exits.
/// </summary>
public partial class MainWindow
{
    public async Task RunShotsAsync(string dir, int preset, int sample)
    {
        Directory.CreateDirectory(dir);
        PresetCombo.SelectedIndex = preset;
        if (sample > 0 && sample < SampleCombo.Items.Count) SampleCombo.SelectedIndex = sample;
        // optional: --grammar <file> / --source <file> render a custom grammar or program (for testing edge cases)
        var cl = Environment.GetCommandLineArgs();
        string? ArgFile(string name) { int k = Array.IndexOf(cl, name); return k >= 0 && k + 1 < cl.Length && File.Exists(cl[k + 1]) ? File.ReadAllText(cl[k + 1]) : null; }
        _loading = true;
        if (ArgFile("--grammar") is { } gtext) GrammarEditor.Text = gtext;
        if (ArgFile("--source") is { } stext) SourceEditor.Text = stext;
        _loading = false;
        var perf = new System.Text.StringBuilder();
        var swc = System.Diagnostics.Stopwatch.StartNew();
        await CompileAsync();
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        perf.AppendLine($"compile+dashboard {swc.ElapsedMilliseconds} ms (pipeline {_lastElapsed.TotalMilliseconds:0} ms: " +
            string.Join(", ", _result!.Phases.Select(p => $"{p.Name} {p.Milliseconds:0}")) + ")");
        if (Environment.GetCommandLineArgs().Contains("--collapsed"))
        {
            SetSidebar(true);
            SetEditor(true);
            await Task.Delay(400);
        }

        if (Environment.GetCommandLineArgs().Contains("--toggle"))
        {
            ToggleTheme();          // exercises the live theme switch (brush re-pointing + reveal)
            await Task.Delay(900);
        }

        int[] tabs = { 4, 1, 3, 5, 6, 4, 3, 2, 1 };
        var pages = Enum.GetValues<Page>();
        for (int i = 0; i < pages.Length; i++)
        {
            int tabCount = i == 0 ? 1 : tabs[i - 1];
            for (int t = 0; t < tabCount; t++)
            {
                _innerTab[pages[i]] = t;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Navigate(pages[i]);
                await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                perf.AppendLine($"{pages[i]}-{t}: {sw.ElapsedMilliseconds} ms");
                await Task.Delay(i == 0 ? 1400 : 500);
                Save(Path.Combine(dir, $"{i:00}-{pages[i]}-{t}.png"));
                if (Environment.GetCommandLineArgs().Contains("--hover") && Ui.FindChild<AutomatonView>(this) is { } fa && fa.IsVisible)
                {
                    fa.SavePng(Path.Combine(dir, $"{i:00}-{pages[i]}-{t}-full.png"));
                    fa.HoverState(fa.Automaton!.States[Math.Min(2, fa.Automaton.States.Count - 1)].Id);
                    await Task.Delay(300);
                    Save(Path.Combine(dir, $"{i:00}-{pages[i]}-{t}-hover.png"));
                    fa.HoverState(null);
                }
            }
        }
        perf.AppendLine($"working set {Environment.WorkingSet / 1048576} MB, managed {GC.GetTotalMemory(true) / 1048576} MB");
        if (Environment.GetCommandLineArgs().Contains("--stress"))
        {
            // recompile and visit every page and tab repeatedly; managed memory must stay flat (no page leaks)
            var built = new List<(string Name, WeakReference Ref)>();
            for (int round = 1; round <= 30; round++)
            {
                await CompileAsync();
                for (int i = 0; i < pages.Length; i++)
                    for (int t = 0; t < (i == 0 ? 1 : tabs[i - 1]); t++)
                    {
                        _innerTab[pages[i]] = t;
                        Navigate(pages[i]);
                        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                        built.Add(($"{pages[i]}-{t}", new WeakReference(PageHost.Content)));
                    }
                if (round % 10 == 0) perf.AppendLine($"stress round {round}: managed {GC.GetTotalMemory(true) / 1048576} MB, working set {Environment.WorkingSet / 1048576} MB");
            }
            Navigate(Page.Dashboard);
            await Task.Delay(1500);
            await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            for (int g = 0; g < 3; g++) { GC.Collect(); GC.WaitForPendingFinalizers(); }
            var alive = built.Where(b => b.Ref.IsAlive).GroupBy(b => b.Name).Select(g => $"{g.Key}Ã—{g.Count()}");
            perf.AppendLine($"pages built {built.Count}, still alive after GC: {built.Count(b => b.Ref.IsAlive)}  [{string.Join(", ", alive)}]");
        }
        if (Environment.GetCommandLineArgs().Contains("--perf")) File.WriteAllText(Path.Combine(dir, "perf.txt"), perf.ToString());
        Close();
    }

    private void Save(string path)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(Snapshot()));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    /// <summary>Pixel snapshot of the window content (RootBorder), independent of its layout offset.</summary>
    private BitmapSource Snapshot(FrameworkElement? target = null)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        var root = (FrameworkElement)GetVisualChild(0);
        int ww = (int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), wh = (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY);
        var full = new RenderTargetBitmap(Math.Max(1, ww), Math.Max(1, wh), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        full.Render(root);
        var el = target ?? RootBorder;
        var o = el.TransformToAncestor(root).Transform(new Point(0, 0));
        var rect = new Int32Rect((int)Math.Round(o.X * dpi.DpiScaleX), (int)Math.Round(o.Y * dpi.DpiScaleY),
            (int)(el.ActualWidth * dpi.DpiScaleX), (int)(el.ActualHeight * dpi.DpiScaleY));
        rect.Width = Math.Min(rect.Width, full.PixelWidth - rect.X);
        rect.Height = Math.Min(rect.Height, full.PixelHeight - rect.Y);
        var crop = new CroppedBitmap(full, rect);
        crop.Freeze();
        return crop;
    }}
