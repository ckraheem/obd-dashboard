using Android.Content.PM;

namespace OdbDashboard.App.Services;

public static partial class ScreenOrientationLock
{
    static partial void SetLandscape(bool locked)
    {
        if (Platform.CurrentActivity is { } activity)
            activity.RequestedOrientation = locked ? ScreenOrientation.SensorLandscape : ScreenOrientation.Unspecified;
    }
}
