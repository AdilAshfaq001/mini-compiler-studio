using System.IO;

namespace CompilerStudio;

/// <summary>Tiny persisted preferences, stored next to the executable (keeps everything inside the project folder).</summary>
public static class Settings
{
    private static string FilePath => Path.Combine(AppContext.BaseDirectory, "studio.settings");

    public static bool LightTheme
    {
        get
        {
            try { return File.Exists(FilePath) && File.ReadAllText(FilePath).Contains("theme=light"); }
            catch { return false; }
        }
        set
        {
            try { File.WriteAllText(FilePath, "theme=" + (value ? "light" : "dark") + Environment.NewLine); }
            catch { /* read-only location: preference just isn't remembered */ }
        }
    }
}
