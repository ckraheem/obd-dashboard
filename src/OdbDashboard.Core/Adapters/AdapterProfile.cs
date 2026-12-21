namespace OdbDashboard.Adapters;

/// <summary>
/// What we know about one OBD-II adapter model: which radios it speaks and, for BLE, which GATT
/// layouts to try. Kept as plain data so the core library does not depend on any transport package;
/// the app maps it onto <c>BleObdConfiguration</c> / <c>BluetoothObdConfiguration</c>.
/// </summary>
public sealed record AdapterProfile
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string? Manufacturer { get; init; }

    /// <summary>ELM327 command-set level the firmware claims (e.g. "2.3").</summary>
    public string? ElmVersion { get; init; }

    public bool SupportsBle { get; init; }
    public bool SupportsClassicBluetooth { get; init; }
    public bool SupportsWifi { get; init; }

    /// <summary>
    /// Name fragments the adapter advertises. Used only to <em>rank</em> scan results — never to
    /// exclude unnamed devices (many clones advertise no name on first contact, especially on iOS).
    /// </summary>
    public IReadOnlyList<string> AdvertisedNameHints { get; init; } = [];

    /// <summary>
    /// GATT layouts to try in order. The first whose service exists after connecting wins and is
    /// remembered for next time.
    /// </summary>
    public IReadOnlyList<BleGattLayout> BleLayouts { get; init; } = [];

    /// <summary>Free-form setup notes shown in the connect screen.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];

    public bool NameLooksLikeThis(string? advertisedName) =>
        !string.IsNullOrWhiteSpace(advertisedName) &&
        AdvertisedNameHints.Any(h => advertisedName.Contains(h, StringComparison.OrdinalIgnoreCase));
}

/// <summary>A BLE serial-over-GATT layout: one service, a notify (RX) and a write (TX) characteristic.</summary>
public sealed record BleGattLayout(string Name, string ServiceUuid, string NotifyCharacteristicUuid, string WriteCharacteristicUuid);
