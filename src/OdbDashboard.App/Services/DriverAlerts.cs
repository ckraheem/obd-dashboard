using OdbDashboard.Graphics;

namespace OdbDashboard.App.Services;

/// <summary>
/// Warnings the driver must hear, not just see: a high-priority notification with sound (it pops up
/// on the phone and, as a heads-up card, on Android Auto), a spoken sentence through the car's
/// speakers, and a red banner on every dashboard while the condition lasts.
/// </summary>
public static partial class DriverAlerts
{
    /// <summary>Raised on the caller's thread each time an alert is announced (the car screen shows a toast).</summary>
    public static event EventHandler<DashboardAlert>? Raised;

    public static void Announce(DashboardAlert alert, string speech)
    {
        Raised?.Invoke(null, alert);
        try { PlatformNotify(alert); }
        catch (Exception ex) { CrashLog.Note($"Alert notification failed: {ex.Message}"); }
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            try { await TextToSpeech.Default.SpeakAsync(speech); }
            catch (Exception ex) { CrashLog.Note($"Alert speech failed: {ex.Message}"); }
        });
    }

    static partial void PlatformNotify(DashboardAlert alert);
}
