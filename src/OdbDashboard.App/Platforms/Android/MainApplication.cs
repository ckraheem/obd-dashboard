using Android.App;
using Android.Runtime;

namespace OdbDashboard.App;

[Application]
public class MainApplication(IntPtr handle, JniHandleOwnership ownership) : MauiApplication(handle, ownership)
{
    protected override MauiApp CreateMauiApp()
    {
        // Java-side crashes (e.g. a refused service) are recorded too, so they can be copied from the app.
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => OdbDashboard.App.Services.CrashLog.Note($"CRASH (Android): {e.Exception}", export: true);
        return MauiProgram.CreateMauiApp();
    }
}
