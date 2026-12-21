using OdbDashboard.App.Services;

namespace OdbDashboard.App;

public partial class App : Application
{
    readonly AppShell shell;
    readonly ObdSession session;
    readonly AppSettings settings;
    readonly SecondScreen secondScreen;

    public App(AppShell shell, ObdSession session, AppSettings settings, SecondScreen secondScreen)
    {
        InitializeComponent();
        this.secondScreen = secondScreen;
        this.shell = shell;
        this.session = session;
        this.settings = settings;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(shell) { Title = "ODB Dashboard" };
        // Poll fast only while the app is on screen (the car screen reports itself separately).
        window.Resumed += (_, _) => session.SetPhoneVisible(true);
        window.Activated += (_, _) => session.SetPhoneVisible(true);
        window.Stopped += (_, _) => session.SetPhoneVisible(false);
        window.Created += async (_, _) =>
        {
            // Get in the car, start the engine, open the app: it finds the adapter on its own.
            // Safe mode (the previous run crashed): no auto-connect, so the app always opens.
            if (CrashLog.SafeMode)
                return;
            secondScreen.Resume();
            // A phone used as a second screen goes straight back to showing the other phone.
            if (settings.DisplaySourceAddress is not null)
            {
                try { await session.ResumeDisplay(); }
                catch (Exception ex) { CrashLog.Note($"Display resume failed: {ex}"); }
                return;
            }
            if (settings.AutoConnectOnLaunch && settings.RememberedAdapterId is not null && !session.IsActive)
            {
                try { await session.ConnectRemembered(); }
                catch (Exception ex) { CrashLog.Note($"Auto-connect failed: {ex}"); }
            }
        };
        return window;
    }
}
