using Shiny.Obd;

namespace OdbDashboard.Safety;

/// <summary>Thrown when something tries to send a command that would change state in the car.</summary>
public sealed class ReadOnlyViolationException(string command)
    : ObdException($"Blocked '{command}': the app is in read-only mode and never sends commands that change anything in the car.")
{
    public string Command { get; } = command;
}

/// <summary>
/// Wraps the connection every screen uses and lets through only OBD-II service modes that <em>read</em>:
/// <list type="bullet">
/// <item>01 — current data</item>
/// <item>02 — freeze frame</item>
/// <item>03 / 07 / 0A — stored, pending and permanent trouble codes</item>
/// <item>06 — on-board monitor test results</item>
/// <item>09 — vehicle information (VIN, calibration IDs)</item>
/// </list>
/// Mode 04 (clear trouble codes — also resets emissions readiness) is the only standard OBD-II
/// service that changes the car, and it is blocked unless <c>allowClearCodes</c> says otherwise.
/// Everything else — mode 08 (actuator control) and any manufacturer/UDS service (10, 11, 14, 22, 27,
/// 2E, 2F, 31, 34+ …) — is always blocked. ELM327/STN adapter commands (AT…/ST…) configure the adapter
/// itself and never reach the car, so they are allowed.
/// </summary>
public sealed class ReadOnlyObdConnection(IObdConnection inner, Func<bool>? allowClearCodes = null) : IObdConnection
{
    public static readonly IReadOnlySet<byte> ReadModes = new HashSet<byte> { 0x01, 0x02, 0x03, 0x06, 0x07, 0x09, 0x0A };
    public const byte ClearCodesMode = 0x04;
    public const byte ReadDataByIdentifierService = 0x22;

    /// <summary>The service 22 reads the app makes, verbatim.</summary>
    public static IReadOnlySet<string> AllowedDataIdentifiers => Telemetry.HondaDids.Requests;

    public IObdConnection Inner => inner;

    public bool IsConnected => inner.IsConnected;

    public Task Connect(CancellationToken ct = default) => inner.Connect(ct);

    public Task Disconnect() => inner.Disconnect();

    public Task<T> Execute<T>(IObdCommand<T> command, CancellationToken ct = default)
    {
        Check(command.RawCommand);
        return inner.Execute(command, ct);
    }

    public Task<string> SendRaw(string command, CancellationToken ct = default)
    {
        Check(command);
        return inner.SendRaw(command, ct);
    }

    public ValueTask DisposeAsync() => inner.DisposeAsync();

    /// <summary>True when <paramref name="raw"/> would be let through.</summary>
    public bool IsAllowed(string raw)
    {
        var command = raw.Trim().Replace(" ", "");
        if (command.Length == 0)
            return false;

        // Adapter-local configuration (ATZ, ATE0, ATSP6, ATDPN, STFAC …) never reaches the car's bus.
        if (command.StartsWith("AT", StringComparison.OrdinalIgnoreCase) ||
            command.StartsWith("ST", StringComparison.OrdinalIgnoreCase))
            return true;

        if (command.Length < 2 || !byte.TryParse(command[..2], System.Globalization.NumberStyles.HexNumber, null, out var mode))
            return false;

        if (ReadModes.Contains(mode))
            return true;

        // UDS ReadDataByIdentifier only reads, but only identifiers the app actually uses are let
        // through (the fixed Honda reads in HondaDids: fuel level, odometer, …) — nothing exploratory.
        if (mode == ReadDataByIdentifierService)
            return AllowedDataIdentifiers.Contains(command);

        return mode == ClearCodesMode && (allowClearCodes?.Invoke() ?? false);
    }

    void Check(string raw)
    {
        if (!IsAllowed(raw))
            throw new ReadOnlyViolationException(raw.Trim());
    }
}
