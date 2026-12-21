namespace OdbDashboard.App.Services;

/// <summary>
/// Locks the screen to landscape for the clean dashboard, and releases it again. The Android part
/// lives in Platforms/Android; on iOS there is no per-page lock without a custom view controller, so
/// the clean dashboard simply lays itself out for whichever way the phone is held.
/// </summary>
public static partial class ScreenOrientationLock
{
    public static void Landscape(bool locked) => SetLandscape(locked);

    static partial void SetLandscape(bool locked);
}
