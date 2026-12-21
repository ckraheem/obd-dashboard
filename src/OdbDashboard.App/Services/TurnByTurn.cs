using OdbDashboard.Graphics;

namespace OdbDashboard.App.Services;

/// <summary>
/// The next turn from Google Maps or Waze while they navigate in the background, so the dashboard
/// can show it on the car screen. On Android it is read from the navigation app's own ongoing
/// notification (the same notification access as now playing); nothing is stored or sent anywhere.
/// </summary>
public static class TurnByTurn
{
    static TurnInfo? current;
    static DateTime updatedUtc;

    /// <summary>A turn older than this without an update is dropped (navigation ended without a removal).</summary>
    static readonly TimeSpan Stale = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Switched off for now (it works with Waze only; Google Maps sends no turns to the phone while
    /// on Android Auto). Set to true to bring the turn card back.
    /// </summary>
    public const bool Enabled = false;

    public static TurnInfo? Current => !Enabled ? null : current is not null && DateTime.UtcNow - updatedUtc < Stale ? current : null;

    public static event EventHandler? Changed;

    public static void Update(TurnInfo? turn)
    {
        updatedUtc = DateTime.UtcNow;
        if (Equals(turn, current))
            return;
        current = turn;
        Changed?.Invoke(null, EventArgs.Empty);
    }
}
