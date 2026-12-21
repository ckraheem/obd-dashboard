namespace OdbDashboard.App.Services;

/// <summary>
/// Keeps the last crash (or serious failure) on disk so it survives the app closing. On the next start
/// it appears at the top of the adapter log ("Copy log"); on Android it is also written to the phone's
/// Download folder as odb-dashboard-crash.txt, readable in the Files app even if the app cannot start.
/// </summary>
public static partial class CrashLog
{
    static string FilePath => Path.Combine(FileSystem.AppDataDirectory, "last-crash.txt");

    /// <summary>
    /// True when the previous run ended in a crash that has not been shown yet. The app then starts in
    /// safe mode: no auto-connect and the full (not clean) dashboard, so a crash loop is broken.
    /// </summary>
    public static bool SafeMode { get; private set; }

    public static void Install()
    {
        try { SafeMode = File.Exists(FilePath); }
        catch { SafeMode = false; }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Note($"CRASH: {e.ExceptionObject}", export: true);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Note($"Unobserved task error: {e.Exception}");
            e.SetObserved();
        };
    }

    public static void Note(string text, bool export = false)
    {
        var entry = $"--- {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss} · build {AppInfo.Current.BuildString} · Android {DeviceInfo.Current.VersionString} ---\n{text}\n";
        try { File.AppendAllText(FilePath, entry); }
        catch { /* nothing sensible to do */ }
        if (export)
        {
            try { ExportToDownloads(entry); }
            catch { /* best effort */ }
        }
    }

    static partial void ExportToDownloads(string text);

    /// <summary>Returns and clears whatever was recorded since the last call.</summary>
    public static string? Take()
    {
        try
        {
            if (!File.Exists(FilePath))
                return null;
            var text = File.ReadAllText(FilePath);
            File.Delete(FilePath);
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch
        {
            return null;
        }
    }
}
