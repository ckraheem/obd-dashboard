using Microsoft.Extensions.Logging;
using OdbDashboard.App.Pages;
using OdbDashboard.App.Services;
using OdbDashboard.App.ViewModels;
using Shiny;
using Shiny.Obd.Ble;
#if ANDROID
using Shiny.Obd.Bluetooth;
#endif

namespace OdbDashboard.App;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        CrashLog.Install();
        if (CrashLog.SafeMode)
            Preferences.Default.Set(nameof(AppSettings.CleanDashboard), false);   // start on the plain dashboard after a crash
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseShiny()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("Inter-Medium.otf", "InterMedium");
                fonts.AddFont("Inter-SemiBold.otf", "InterSemiBold");
                fonts.AddFont("InterDisplay-Bold.otf", "InterDisplayBold");
                fonts.AddFont("InterDisplay-Light.otf", "InterDisplayLight");
                fonts.AddFont("Rajdhani-Bold.ttf", "RajdhaniBold");
                fonts.AddFont("PlayfairDisplay-Bold.ttf", "PlayfairBold");     // Vintage style
                fonts.AddFont("DSEG7Classic-Bold.ttf", "Dseg7Bold");           // Retro style (seven-segment LCD)
            });

#if DEBUG
        // Shiny.Obd logs every BLE advertisement at Debug — the first thing to read if the adapter is not found.
        builder.Logging.AddDebug().SetMinimumLevel(LogLevel.Debug);
#endif

        var s = builder.Services;

        // Registers Shiny's IBleManager on iOS/Android. We build transports ourselves (one per GATT
        // layout tried), so the IObdTransport/IObdConnection singletons this also adds go unused.
        s.AddShinyObdBluetoothLE(new BleObdConfiguration());
#if ANDROID
        // Classic Bluetooth (SPP) for adapters that are not BLE. On Android this also registers Shiny's
        // IBluetoothManager; its transport singletons lose to the BLE ones above (TryAdd) and go unused.
        s.AddShinyObdBluetooth(config => config.DeviceNameFilters = []);
#endif

        s.AddSingleton(Preferences.Default);
        s.AddSingleton<AppSettings>();
        s.AddSingleton<AdapterScanner>();
        s.AddSingleton(_ => new OdbDashboard.Telemetry.TripLog(Path.Combine(FileSystem.AppDataDirectory, "trips.json")));
        s.AddSingleton<ObdSession>();
        s.AddSingleton<SecondScreen>();
        s.AddAppFunctions();   // generated: the car questions in AppFunctions/CarFunctions.cs

        s.AddSingleton<DriveViewModel>();
        s.AddSingleton<SensorsViewModel>();
        s.AddSingleton<DiagnosticsViewModel>();
        s.AddSingleton<TripViewModel>();
        s.AddSingleton<ConnectViewModel>();

        s.AddSingleton<DrivePage>();
        s.AddSingleton<SensorsPage>();
        s.AddSingleton<DiagnosticsPage>();
        s.AddSingleton<TripPage>();
        s.AddSingleton<ConnectPage>();
        s.AddSingleton<AppShell>();

        return builder.Build();
    }
}
