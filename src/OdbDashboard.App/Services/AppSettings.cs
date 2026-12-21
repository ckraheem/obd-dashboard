namespace OdbDashboard.App.Services;

public enum AdapterLink
{
    Ble,
    Classic
}

/// <summary>Small persisted settings, kept in platform Preferences.</summary>
public sealed class AppSettings(IPreferences preferences)
{
    public string VehicleProfileId
    {
        get => preferences.Get(nameof(VehicleProfileId), Vehicles.VehicleProfileCatalog.Default.Id);
        set => preferences.Set(nameof(VehicleProfileId), value);
    }

    /// <summary>The driver's own figures for the generic car profile (null = profile default).</summary>
    public double? GenericTankLitres
    {
        get => preferences.Get(nameof(GenericTankLitres), 0.0) is > 0 and var v ? v : null;
        set => preferences.Set(nameof(GenericTankLitres), value ?? 0.0);
    }

    public double? GenericDisplacementLitres
    {
        get => preferences.Get(nameof(GenericDisplacementLitres), 0.0) is > 0 and var v ? v : null;
        set => preferences.Set(nameof(GenericDisplacementLitres), value ?? 0.0);
    }

    public int? GenericRedlineRpm
    {
        get => preferences.Get(nameof(GenericRedlineRpm), 0) is > 0 and var v ? v : null;
        set => preferences.Set(nameof(GenericRedlineRpm), value ?? 0);
    }

    public string AdapterProfileId
    {
        get => preferences.Get(nameof(AdapterProfileId), Adapters.AdapterCatalog.Default.Id);
        set => preferences.Set(nameof(AdapterProfileId), value);
    }

    /// <summary>Peripheral UUID (BLE) or MAC address (classic) of the adapter last used.</summary>
    public string? RememberedAdapterId
    {
        get => Nullable(preferences.Get<string?>(nameof(RememberedAdapterId), null));
        set => Store(nameof(RememberedAdapterId), value);
    }

    public string? RememberedAdapterName
    {
        get => Nullable(preferences.Get<string?>(nameof(RememberedAdapterName), null));
        set => Store(nameof(RememberedAdapterName), value);
    }

    public AdapterLink RememberedAdapterLink
    {
        get => (AdapterLink)preferences.Get(nameof(RememberedAdapterLink), (int)AdapterLink.Ble);
        set => preferences.Set(nameof(RememberedAdapterLink), (int)value);
    }

    /// <summary>Name of the BLE GATT layout that worked last time, so it is tried first.</summary>
    public string? RememberedBleLayout
    {
        get => Nullable(preferences.Get<string?>(nameof(RememberedBleLayout), null));
        set => Store(nameof(RememberedBleLayout), value);
    }

    /// <summary>ELM protocol number the car answered on; pinned on reconnect to skip the search.</summary>
    public string? RememberedProtocol
    {
        get => Nullable(preferences.Get<string?>(nameof(RememberedProtocol), null));
        set => Store(nameof(RememberedProtocol), value);
    }

    public bool AutoConnectOnLaunch
    {
        get => preferences.Get(nameof(AutoConnectOnLaunch), true);
        set => preferences.Set(nameof(AutoConnectOnLaunch), value);
    }

    /// <summary>Warn (sound, voice, banner on phone and car screen) when the coolant reaches <see cref="CoolantAlertLimit"/>.</summary>
    public bool CoolantAlertOn
    {
        get => preferences.Get(nameof(CoolantAlertOn), true);
        set => preferences.Set(nameof(CoolantAlertOn), value);
    }

    /// <summary>Coolant temperature (°C) that triggers the warning.</summary>
    public int CoolantAlertLimit
    {
        get => Math.Clamp(preferences.Get(nameof(CoolantAlertLimit), 105), 80, 130);
        set => preferences.Set(nameof(CoolantAlertLimit), Math.Clamp(value, 80, 130));
    }

    /// <summary>Second screen, sending side: share the dashboard with another phone over Bluetooth.</summary>
    public bool ShareDisplay
    {
        get => preferences.Get(nameof(ShareDisplay), false);
        set => preferences.Set(nameof(ShareDisplay), value);
    }

    /// <summary>Second screen, display side: the phone (Bluetooth address) whose dashboard this one shows.</summary>
    public string? DisplaySourceAddress
    {
        get => Nullable(preferences.Get<string?>(nameof(DisplaySourceAddress), null));
        set => Store(nameof(DisplaySourceAddress), value);
    }

    public string? DisplaySourceName
    {
        get => Nullable(preferences.Get<string?>(nameof(DisplaySourceName), null));
        set => Store(nameof(DisplaySourceName), value);
    }

    /// <summary>Experiment: speed from the phone's GPS while no adapter is connected.</summary>
    public bool GpsSpeedFallback
    {
        get => preferences.Get(nameof(GpsSpeedFallback), false);
        set => preferences.Set(nameof(GpsSpeedFallback), value);
    }

    /// <summary>Dashboard look: Chill, Sport, Track or Vibrant.</summary>
    public Graphics.DashboardStyle DashboardStyle
    {
        get => Enum.TryParse<Graphics.DashboardStyle>(preferences.Get(nameof(DashboardStyle), "Chill"), out var v) ? v : Graphics.DashboardStyle.Chill;
        set => preferences.Set(nameof(DashboardStyle), value.ToString());
    }

    /// <summary>Round gauges: Digital (big number, default — readable in daylight) or Classic (needle and scale).</summary>
    public Graphics.GaugeFace GaugeFace
    {
        get => Enum.TryParse<Graphics.GaugeFace>(preferences.Get(nameof(GaugeFace), "Digital"), out var v) ? v : Graphics.GaugeFace.Digital;
        set => preferences.Set(nameof(GaugeFace), value.ToString());
    }

    /// <summary>Drive tab shows the clean landscape dashboard (two large gauges) instead of the full one.</summary>
    public bool CleanDashboard
    {
        get => preferences.Get(nameof(CleanDashboard), false);
        set => preferences.Set(nameof(CleanDashboard), value);
    }

    public bool KeepScreenOn
    {
        get => preferences.Get(nameof(KeepScreenOn), true);
        set => preferences.Set(nameof(KeepScreenOn), value);
    }

    /// <summary>
    /// Off by default: the app is strictly read-only. When on, the Health tab may send OBD mode 04
    /// (clear trouble codes), the only standard OBD-II command that changes anything in the car.
    /// </summary>
    public bool AllowClearCodes
    {
        get => preferences.Get(nameof(AllowClearCodes), false);
        set => preferences.Set(nameof(AllowClearCodes), value);
    }

    public void ForgetAdapter()
    {
        RememberedAdapterId = null;
        RememberedAdapterName = null;
        RememberedBleLayout = null;
        RememberedProtocol = null;
    }

    static string? Nullable(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    void Store(string key, string? value)
    {
        if (value is null)
            preferences.Remove(key);
        else
            preferences.Set(key, value);
    }
}
