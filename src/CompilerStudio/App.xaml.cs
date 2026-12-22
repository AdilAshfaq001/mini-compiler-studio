using System.Windows;
using System.Windows.Threading;

namespace CompilerStudio;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUnhandled;
        Controls.Theme.Apply(e.Args.Contains("--light") || (!e.Args.Contains("--dark") && Settings.LightTheme));
        base.OnStartup(e);

        int i = Array.IndexOf(e.Args, "--shots");
        if (i >= 0 && i + 1 < e.Args.Length)
        {
            string dir = e.Args[i + 1];
            int Arg(string name) { int k = Array.IndexOf(e.Args, name); return k >= 0 && k + 1 < e.Args.Length && int.TryParse(e.Args[k + 1], out var v) ? v : 0; }
            Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(800);
                if (MainWindow is MainWindow mw) await mw.RunShotsAsync(dir, Arg("--preset"), Arg("--sample"));
            }, DispatcherPriority.ApplicationIdle);
        }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show("Unexpected error:\n\n" + e.Exception.Message, "Mini Compiler Studio",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
