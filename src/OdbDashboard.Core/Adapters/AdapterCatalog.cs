namespace OdbDashboard.Adapters;

public static class AdapterCatalog
{
    /// <summary>Vgate's own BLE serial service, used across the iCar Pro BLE line.</summary>
    public static readonly BleGattLayout VgateLayout = new(
        "Vgate",
        "E7810A71-73AE-499D-8C15-FAA9AEF0C3F2",
        "BEF8D6C9-9C21-4C9E-B632-BD58C1009F9F",
        "BEF8D6C9-9C21-4C9E-B632-BD58C1009F9F"
    );

    /// <summary>The de-facto ELM327 clone layout and Shiny.Obd's default.</summary>
    public static readonly BleGattLayout Fff0Layout = new("FFF0", "FFF0", "FFF1", "FFF2");

    /// <summary>HM-10 / CC254x style single-characteristic UART.</summary>
    public static readonly BleGattLayout Ffe0Layout = new("FFE0", "FFE0", "FFE1", "FFE1");

    /// <summary>
    /// Vgate iCar Pro 2S — ELM327 v2.3-compatible, Bluetooth 5.x low-energy, iOS + Android.
    /// </summary>
    /// <remarks>
    /// Vgate does not publish the GATT layout. The Vgate service UUID is the one used across the
    /// iCar Pro BLE line; FFF0 and FFE0 are tried after it so a firmware revision that moved to a
    /// generic layout still connects. The first layout that works is persisted, so the probe only
    /// happens once. If none works, enable Debug logging — <c>BleObdDeviceScanner</c> dumps every
    /// advertisement including its service UUIDs.
    /// </remarks>
    public static AdapterProfile VgateICarPro2S { get; } = new()
    {
        Id = "vgate-icar-pro-2s",
        DisplayName = "Vgate iCar Pro 2S",
        Manufacturer = "Vgate",
        ElmVersion = "2.3",
        SupportsBle = true,
        // Some 2S units also expose classic SPP on Android ("Android-Vlink"); keep it as a fallback.
        SupportsClassicBluetooth = true,
        SupportsWifi = false,
        AdvertisedNameHints = ["vlink", "v-link", "vlinker", "icar", "vgate", "ios-vlink", "android-vlink"],
        BleLayouts = [VgateLayout, Fff0Layout, Ffe0Layout],
        Notes =
        [
            "Plug into the OBD port under the dashboard, driver's side, then switch the ignition ON (engine running for live data).",
            "Do not pair it in phone Bluetooth settings for BLE — connect from inside the app.",
            "The adapter sleeps after a few minutes with the engine off and wakes on voltage change; start the engine if it does not show up.",
            "Only one app can talk to the adapter at a time — close Torque/Car Scanner first."
        ]
    };

    /// <summary>Any ELM327-compatible adapter; tries the common layouts in turn.</summary>
    public static AdapterProfile GenericElm327 { get; } = new()
    {
        Id = "generic-elm327",
        DisplayName = "Generic ELM327",
        SupportsBle = true,
        SupportsClassicBluetooth = true,
        SupportsWifi = true,
        AdvertisedNameHints = ["obd", "elm", "vlink", "veepeak", "obdlink", "konnwei", "icar"],
        BleLayouts = [Fff0Layout, VgateLayout, Ffe0Layout]
    };

    public static IReadOnlyList<AdapterProfile> All { get; } = [VgateICarPro2S, GenericElm327];

    public static AdapterProfile Default => VgateICarPro2S;

    public static AdapterProfile? Find(string? id) => All.FirstOrDefault(x => x.Id == id);

    /// <summary>Names OBD adapters (of any make) advertise, for telling them apart from earbuds and watches in a scan.</summary>
    static readonly string[] AnyAdapterHints =
    [
        "obd", "elm", "vlink", "v-link", "vgate", "icar", "veepeak", "obdlink", "konnwei", "viecar",
        "carista", "lelink", "kiwi", "ancel", "thinkcar", "foxwell", "autel", "carly", "scantool", "bafx"
    ];

    /// <summary>True when a Bluetooth name looks like an OBD adapter of any make.</summary>
    public static bool LooksLikeAnyAdapter(string? name) =>
        !string.IsNullOrWhiteSpace(name) && AnyAdapterHints.Any(h => name.Contains(h, StringComparison.OrdinalIgnoreCase));
}
