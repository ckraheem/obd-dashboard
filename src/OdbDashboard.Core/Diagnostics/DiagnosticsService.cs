using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Shiny.Obd;
using Shiny.Obd.Commands;

namespace OdbDashboard.Diagnostics;

/// <summary>
/// One-shot diagnostic reads: identity, readiness, trouble codes, freeze frame. Not for polling —
/// pause the <c>TelemetryPoller</c> while this runs, because both share one adapter.
/// </summary>
public sealed class DiagnosticsService(IObdConnection connection, ILogger<DiagnosticsService>? logger = null)
{
    readonly ILogger log = logger ?? (ILogger)NullLogger.Instance;

    public async Task<VehicleHealthReport> ReadHealthReport(IReadOnlySet<byte>? supportedPids = null, CancellationToken ct = default)
    {
        var unavailable = new List<string>();
        bool Supports(byte pid) => supportedPids is null || supportedPids.Contains(pid);

        async Task<T?> TryRead<T>(string what, Func<Task<T>> read) where T : class
        {
            try { return await read(); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException ex)
            {
                log.LogDebug(ex, "{What} unavailable", what);
                unavailable.Add(what);
                return null;
            }
        }

        async Task<T?> TryReadValue<T>(string what, Func<Task<T>> read) where T : struct
        {
            try { return await read(); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException ex)
            {
                log.LogDebug(ex, "{What} unavailable", what);
                unavailable.Add(what);
                return null;
            }
        }

        var vin = await TryRead("VIN", () => connection.Execute(StandardCommands.Vin, ct));
        var calIds = await TryRead("Calibration ID", () => connection.Execute(StandardCommands.CalibrationId, ct));
        var cvns = await TryRead("Calibration verification number", () => connection.Execute(StandardCommands.CalibrationVerificationNumber, ct));
        var ecuName = await TryRead("ECU name", () => connection.Execute(StandardCommands.EcuName, ct));

        string? obdStandard = null;
        if (Supports(0x1C))
            obdStandard = ObdStandards.Describe(await TryReadValue("OBD standard", () => connection.Execute(StandardCommands.ObdStandards, ct)) ?? 0);

        string? fuelType = null;
        if (Supports(0x51))
            fuelType = FuelTypes.Describe(await TryReadValue("Fuel type", () => connection.Execute(StandardCommands.FuelType, ct)) ?? 0);

        var monitors = await TryReadValue("Readiness monitors", () => connection.Execute(StandardCommands.MonitorStatus, ct));

        var codes = new List<TroubleCode>();
        async Task ReadCodes(DtcReadCommand command, DtcKind kind)
        {
            var list = await TryRead($"{kind} codes", () => connection.Execute(command, ct));
            if (list is null)
                return;
            foreach (var code in list.Distinct())
                codes.Add(new TroubleCode(code, kind, DtcDescriptions.Describe(code)));
        }
        await ReadCodes(DtcReadCommand.Stored, DtcKind.Stored);
        await ReadCodes(DtcReadCommand.Pending, DtcKind.Pending);
        await ReadCodes(DtcReadCommand.Permanent, DtcKind.Permanent);

        var freezeFrame = await ReadFreezeFrame(ct);

        TimeSpan? sinceCleared = Supports(0x4E) ? await TryReadValue("Time since codes cleared", () => connection.Execute(StandardCommands.TimeSinceCodesCleared, ct)) : null;
        int? distanceCleared = Supports(0x31) ? await TryReadValue("Distance since codes cleared", () => connection.Execute(StandardCommands.DistanceSinceCodesCleared, ct)) : null;
        int? warmUps = Supports(0x30) ? await TryReadValue("Warm-ups since codes cleared", () => connection.Execute(StandardCommands.WarmUpsSinceCodesCleared, ct)) : null;
        int? milDistance = Supports(0x21) ? await TryReadValue("Distance with MIL on", () => connection.Execute(StandardCommands.DistanceWithMilOn, ct)) : null;

        return new VehicleHealthReport
        {
            ReadAt = DateTimeOffset.UtcNow,
            Vin = string.IsNullOrWhiteSpace(vin) ? null : vin.Trim(),
            CalibrationIds = calIds ?? [],
            CalibrationVerificationNumbers = cvns ?? [],
            EcuName = string.IsNullOrWhiteSpace(ecuName) ? null : ecuName.Trim(),
            ObdStandard = obdStandard,
            FuelType = fuelType,
            Monitors = monitors,
            TroubleCodes = codes.OrderBy(c => c.Kind).ThenBy(c => c.Code).ToArray(),
            FreezeFrame = freezeFrame,
            TimeSinceCodesCleared = sinceCleared,
            DistanceSinceCodesClearedKm = distanceCleared,
            WarmUpsSinceCodesCleared = warmUps,
            DistanceWithMilOnKm = milDistance,
            Unavailable = unavailable
        };
    }

    /// <summary>
    /// Reads freeze frame 0 — only when a code actually stored one. Without a causal code the frame is
    /// zero-filled and every value would look like a real measurement.
    /// </summary>
    public async Task<FreezeFrameSnapshot?> ReadFreezeFrame(CancellationToken ct = default)
    {
        string? causal;
        try { causal = await connection.Execute(FreezeFrameCommands.CausalDtc(), ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (ObdException) { return null; }

        if (causal is null)
            return null;

        async Task<T?> Read<T>(IObdCommand<T> command) where T : struct
        {
            try { return await connection.Execute(command, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException) { return null; }
        }

        return new FreezeFrameSnapshot(
            causal,
            await Read(StandardCommands.EngineRpm.AsFreezeFrame()),
            await Read(StandardCommands.VehicleSpeed.AsFreezeFrame()),
            await Read(StandardCommands.CoolantTemperature.AsFreezeFrame()),
            await Read(StandardCommands.CalculatedEngineLoad.AsFreezeFrame()),
            await Read(FuelTrimCommand.ShortTermBank1().AsFreezeFrame()),
            await Read(FuelTrimCommand.LongTermBank1().AsFreezeFrame()),
            await Read(StandardCommands.IntakeManifoldPressure.AsFreezeFrame()));
    }

    /// <summary>
    /// Mode 04. Clears stored/pending codes and the freeze frame AND resets every readiness monitor —
    /// the car will fail an emissions/registration inspection until it has completed several drive
    /// cycles. Only call after the user has explicitly confirmed exactly that.
    /// </summary>
    public Task<bool> ClearTroubleCodes(bool userConfirmedReadinessReset, CancellationToken ct = default)
    {
        if (!userConfirmedReadinessReset)
            throw new InvalidOperationException("Clearing codes resets readiness monitors; the user must confirm that first.");
        return connection.Execute(ClearDtcCommand.Instance, ct);
    }
}
