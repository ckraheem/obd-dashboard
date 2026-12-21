using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OdbDashboard.Vehicles;
using Shiny.Obd;
using Shiny.Obd.Commands;

namespace OdbDashboard.Telemetry;

public sealed class PollerOptions
{
    /// <summary>On CAN, address requests to the engine ECU only after discovery (fewer replies per request).</summary>
    public bool TargetEngine { get; set; } = true;

    /// <summary>Read the medium tier every N cycles.</summary>
    public int MediumEvery { get; set; } = 3;

    /// <summary>
    /// When the engine has no fuel-level PID, ask a Honda instrument cluster (29-bit CAN) for the
    /// litres in the tank instead, this often. Read-only (service 22). Off when null.
    /// </summary>
    public TimeSpan? HondaMeterFuelEvery { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>
    /// On Honda-style 29-bit CAN, also read the extra values the car's modules share (cluster fuel
    /// level, odometer, outside temperature; engine VTEC, misfires, knock, A/C; VSA brake pressure).
    /// Read-only service 22 requests from a fixed list (<see cref="HondaDids"/>).
    /// </summary>
    public bool HondaModuleReads { get; set; } = true;

    /// <summary>Read the slow tier every N cycles.</summary>
    public int SlowEvery { get; set; } = 15;

    /// <summary>Floor on cycle length so an emulator or a very fast adapter does not spin the CPU.</summary>
    public TimeSpan MinimumCycle { get; set; } = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// Consecutive cycles in which <em>nothing</em> answered before the connection is declared lost.
    /// A BLE adapter keeps reporting <c>IsConnected</c> long after it stopped talking to the car, so
    /// this — not the transport flag — is the liveness signal.
    /// </summary>
    public int MaxDeadCycles { get; set; } = 3;

    /// <summary>A supported PID that fails this many times in a row is dropped for a while.</summary>
    public int MetricFailureLimit { get; set; } = 4;

    /// <summary>A dropped PID is retried once after this many cycles, in case the failure was transient.</summary>
    public int DroppedMetricRetryCycles { get; set; } = 100;
}

/// <summary>Thrown by <see cref="TelemetryPoller"/> when the adapter or the car has stopped answering.</summary>
public sealed class ObdConnectionLostException(string message, Exception? inner = null, bool carSilent = false) : Exception(message, inner)
{
    /// <summary>True when the adapter replied but the car did not (ignition off, wrong protocol, loose plug).</summary>
    public bool CarSilent { get; } = carSilent;
}

/// <summary>
/// Discovers what the car supports, then polls it in three tiers (fast needles, medium sensors,
/// slow counters), computes derived values, feeds the trip computer and publishes a
/// <see cref="TelemetrySnapshot"/> after every cycle.
/// </summary>
public sealed class TelemetryPoller
{
    readonly IObdConnection connection;
    readonly ILogger logger;
    readonly TimeProvider time;
    readonly Dictionary<MetricId, double> values = new();
    readonly Dictionary<MetricId, int> failures = new();
    readonly HashSet<MetricId> disabled = new();
    readonly Dictionary<MetricId, long> disabledAt = new();
    IReadOnlyList<MetricReader> readers = [];
    FuelSystemState? fuelSystem;
    long cycle;
    int deadCycles;

    public TelemetryPoller(
        IObdConnection connection,
        VehicleProfile profile,
        PollerOptions? options = null,
        ILogger<TelemetryPoller>? logger = null,
        TimeProvider? time = null,
        TripComputer? trip = null)
    {
        this.connection = connection;
        this.logger = logger ?? (ILogger)NullLogger.Instance;
        this.time = time ?? TimeProvider.System;
        Trip = trip ?? new TripComputer();
        Profile = profile;
        Options = options ?? new PollerOptions();
        Catalog = new MetricCatalog(profile);
    }

    /// <summary>
    /// What the dashboards, the trip computer and the derived values (fuel flow, km/L, range) need.
    /// These are always read; everything else only while <see cref="ReadAllMetrics"/> is on (the Live
    /// tab is open), so the dashboard values come round faster and the adapter has less to do.
    /// </summary>
    public static IReadOnlySet<MetricId> CoreMetrics { get; } = new HashSet<MetricId>
    {
        MetricId.EngineRpm, MetricId.VehicleSpeed, MetricId.RelativeThrottle, MetricId.AbsoluteThrottle,
        MetricId.AcceleratorPedal, MetricId.EngineLoad, MetricId.IntakeManifoldPressure,
        MetricId.CoolantTemperature, MetricId.IntakeAirTemperature, MetricId.MassAirFlow,
        MetricId.CommandedLambda, MetricId.ReportedFuelRate, MetricId.FuelSystemState,
        MetricId.ControlModuleVoltage, MetricId.FuelLevel, MetricId.AmbientAirTemperature,
        MetricId.EngineOilTemperature, MetricId.BarometricPressure, MetricId.Odometer,
        MetricId.ShortTermFuelTrimBank1, MetricId.LongTermFuelTrimBank1, MetricId.TimingAdvance,
        MetricId.ActualEngineTorque
    };

    /// <summary>
    /// True: read every supported value (Live tab open). False: only <see cref="CoreMetrics"/>; the
    /// others keep their last value until they are wanted again.
    /// </summary>
    public bool ReadAllMetrics { get; set; } = true;

    /// <summary>
    /// Glance mode (only the car screen, or nothing, is showing): speed and rpm stay in every cycle;
    /// the inputs of fuel flow / km/L (MAF or MAP, lambda, fuel system) every few cycles; everything
    /// else (temperatures, throttle, load, trims, voltage) rarely. Fewer Bluetooth round trips per
    /// second for the same picture.
    /// </summary>
    public bool GlanceMode { get; set; }

    /// <summary>
    /// A detailed dashboard is showing (Android Auto "Full"): the A/C and VTEC lamps are read too,
    /// although otherwise only the Live tab asks for them.
    /// </summary>
    public bool DetailedScreen { get; set; }

    static readonly IReadOnlySet<MetricId> GlanceFast = new HashSet<MetricId> { MetricId.EngineRpm, MetricId.VehicleSpeed };

    static readonly IReadOnlySet<MetricId> GlanceFuel = new HashSet<MetricId>
    {
        MetricId.MassAirFlow, MetricId.IntakeManifoldPressure, MetricId.CommandedLambda,
        MetricId.FuelSystemState, MetricId.ReportedFuelRate
    };

    static PollTier GlanceTier(MetricReader r) =>
        GlanceFast.Contains(r.Id) ? PollTier.Fast
        : GlanceFuel.Contains(r.Id) ? PollTier.Medium
        : PollTier.Slow;

    /// <summary>Probed directly when no module advertises them: coolant, MAF, intake air, fuel level, outside air.</summary>
    static readonly byte[] CorePids = [0x05, 0x10, 0x0F, 0x2F, 0x46];

    public VehicleProfile Profile { get; }
    public PollerOptions Options { get; }
    public MetricCatalog Catalog { get; }
    /// <summary>
    /// The running trip. Pass one in to keep a trip going across reconnects (a new poller is created
    /// for every connection).
    /// </summary>
    public TripComputer Trip { get; }

    /// <summary>
    /// For cars without PID 2F: given the fuel used on the trip in progress (litres), returns the
    /// estimated tank level in percent, or null when no fill-up has been recorded.
    /// </summary>
    public Func<double, double?>? FuelLevelEstimate { get; set; }

    /// <summary>
    /// Consumption (L/100 km) the range is worked out from — e.g. the recent average from the trip log.
    /// When null or it returns null, the trip in progress is used (or a default before it has one).
    /// </summary>
    public Func<double?>? RangeConsumption { get; set; }
    public MetricHistory History { get; } = new();
    public VehicleCapabilities Capabilities { get; private set; } = VehicleCapabilities.None;

    // ── Honda module reads (see HondaDids): cluster fuel level, odometer, outside temp, VTEC … ──

    sealed class ModuleRead(HondaRead read)
    {
        public HondaRead Read { get; } = read;
        public DateTimeOffset AskedAt = DateTimeOffset.MinValue;
        public DateTimeOffset ReadAt = DateTimeOffset.MinValue;
        public IReadOnlyDictionary<MetricId, double>? Values;
        public int Failures;
        public bool Unavailable;
    }

    readonly List<ModuleRead> moduleReads = HondaDids.All.Select(r => new ModuleRead(r)).ToList();

    /// <summary>A Honda read's value counts as current for this long after it was read.</summary>
    static TimeSpan FreshFor(TimeSpan every) => every * 4 + TimeSpan.FromSeconds(5);

    TimeSpan? Interval(HondaRead read) => read == HondaDids.FuelLevel ? Options.HondaMeterFuelEvery : read.Every;

    ModuleRead Module(HondaRead read) => moduleReads.First(m => m.Read == read);

    IReadOnlyDictionary<MetricId, double>? FreshValues(ModuleRead m) =>
        m.Values is { } v && Interval(m.Read) is { } every && time.GetUtcNow() - m.ReadAt < FreshFor(every) ? v : null;

    /// <summary>Litres in the tank as the car's own cluster reports them, when fresh.</summary>
    public double? MeterFuelLitres =>
        FreshValues(Module(HondaDids.FuelLevel))?.GetValueOrDefault(MetricId.FuelLevel, double.NaN) is { } l && l is >= 0 and <= 200 ? l : null;

    /// <summary>The fuel level shown is the car's own reading (PID 2F or the Honda cluster), not an estimate.</summary>
    public bool FuelFromCar => Capabilities.Supports(0x2F) || MeterFuelLitres is not null;

    /// <summary>Raised with the litres each time the Honda cluster answers.</summary>
    public event EventHandler<double>? MeterFuelRead;

    /// <summary>Raised with the decoded values each time a Honda module answers a read.</summary>
    public event EventHandler<(HondaRead Read, IReadOnlyDictionary<MetricId, double> Values)>? ModuleValuesRead;

    /// <summary>29-bit CAN with physical addressing (DA10F1): the Honda module reads can be tried.</summary>
    bool ModuleReadsPossible => Options.HondaModuleReads
        && Capabilities.EngineHeader is { Length: 6 } h && h.StartsWith("DA", StringComparison.OrdinalIgnoreCase);

    /// <summary>Wanted at all on this car: not unavailable, and no standard PID already gives the value.</summary>
    bool Wanted(ModuleRead m) =>
        ModuleReadsPossible && !m.Unavailable && Interval(m.Read) is not null
        && !(m.Read == HondaDids.FuelLevel && Capabilities.Supports(0x2F))
        && !(m.Read == HondaDids.Odometer && Capabilities.Supports(0xA6))
        && !(m.Read == HondaDids.OutsideTemperature && Capabilities.Supports(0x46));

    /// <summary>The Honda values this car will be read for (until a read turns out unavailable).</summary>
    IEnumerable<MetricId> ModuleMetrics =>
        moduleReads.Where(Wanted).SelectMany(m => m.Read.Signals.Select(x => x.Metric))
            .Where(id => id != MetricId.FuelLevel || !readers.Any(r => r.Id == MetricId.FuelLevel));

    /// <summary>Header switches cost round trips: at most this many module reads per poll cycle.</summary>
    const int ModuleReadsPerCycle = 2;

    async Task ReadModules(DateTimeOffset now, CancellationToken ct)
    {
        var due = moduleReads
            .Where(m => Wanted(m) && (m.Read.Core || ReadAllMetrics || DetailedScreen && (m.Read == HondaDids.AirCon || m.Read == HondaDids.Vtec))
                && now - m.AskedAt >= Interval(m.Read)!.Value)
            .OrderByDescending(m => m.Read.Core)
            .ThenBy(m => m.AskedAt)
            .Take(ModuleReadsPerCycle)
            // The engine's own reads first: they need no header switch.
            .OrderBy(m => !string.Equals(m.Read.Header, Capabilities.EngineHeader, StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (due.Count == 0)
            return;

        var header = Capabilities.EngineHeader!;
        try
        {
            foreach (var m in due)
            {
                m.AskedAt = now;
                string? reply = null;
                try
                {
                    if (!string.Equals(header, m.Read.Header, StringComparison.OrdinalIgnoreCase))
                    {
                        await connection.SendRaw($"ATSH{m.Read.Header}", ct);
                        header = m.Read.Header;
                    }
                    reply = await connection.SendRaw(m.Read.Request, ct);
                }
                catch (ObdException ex) { logger.LogDebug(ex, "Honda {Read} not read", m.Read.Name); }
                Record(m, reply, now);
            }
        }
        finally
        {
            // Back to the engine, whatever happened.
            if (!string.Equals(header, Capabilities.EngineHeader, StringComparison.OrdinalIgnoreCase))
            {
                try { await connection.SendRaw($"ATSH{Capabilities.EngineHeader}", ct); }
                catch (ObdException ex) { logger.LogDebug(ex, "Could not restore the engine header"); }
            }
        }
    }

    void Record(ModuleRead m, string? reply, DateTimeOffset now)
    {
        if (reply is not null && m.Read.Parse(reply) is { Count: > 0 } decoded
            && !(m.Read == HondaDids.FuelLevel && decoded.GetValueOrDefault(MetricId.FuelLevel, -1) is < 0 or > 200))
        {
            m.Failures = 0;
            m.Values = decoded;
            m.ReadAt = now;
            ModuleValuesRead?.Invoke(this, (m.Read, decoded));
            if (m.Read == HondaDids.FuelLevel)
                MeterFuelRead?.Invoke(this, decoded[MetricId.FuelLevel]);
            return;
        }
        // A positive answer whose values are all "not available" (e.g. outside temperature at start-up) is not a failure.
        if (reply is not null && m.Read.Parse(reply) is not null)
            return;
        if (++m.Failures < 3)
            return;
        m.Unavailable = true;
        foreach (var id in m.Read.Signals.Select(x => x.Metric).Where(id => id != MetricId.FuelLevel))
            values.Remove(id);
        MetricDropped?.Invoke(this, (m.Read.Signals[0].Metric, 0,
            $"the car did not answer the Honda {m.Read.Name} read (DA{m.Read.Module} 22 {m.Read.Did}){(reply is null ? "" : $": {reply.Replace("\r", " ").Trim()}")}"));
    }

    /// <summary>Copies the current Honda values into this cycle's values; stale ones are removed.</summary>
    void ApplyModuleValues()
    {
        foreach (var m in moduleReads)
        {
            if (m.Read == HondaDids.FuelLevel || !Wanted(m))
                continue;
            var fresh = FreshValues(m);
            foreach (var signal in m.Read.Signals)
            {
                if (fresh is not null && fresh.TryGetValue(signal.Metric, out var v))
                    values[signal.Metric] = v;
                else
                    values.Remove(signal.Metric);
            }
        }
    }
    public TelemetrySnapshot Latest { get; private set; } = TelemetrySnapshot.Empty;

    /// <summary>The metrics this car will actually be polled for, after discovery.</summary>
    public IReadOnlyCollection<MetricId> ActiveMetrics =>
        readers.Where(r => !disabled.Contains(r.Id)).Select(r => r.Id).Concat(ModuleMetrics).Distinct().ToArray();

    public event EventHandler<TelemetrySnapshot>? SnapshotAvailable;

    /// <summary>Raised when a supported PID keeps failing and is dropped (with the adapter's error).</summary>
    public event EventHandler<(MetricId Metric, byte Pid, string Reason)>? MetricDropped;

    /// <summary>
    /// Learns the supported PIDs, the oxygen-sensor layout, reference torque and fuel type. Call once
    /// per connection, after <c>Connect</c>, before <see cref="Run"/>.
    /// </summary>
    public async Task<VehicleCapabilities> Discover(CancellationToken ct = default)
    {
        var supported = new HashSet<byte>();
        foreach (var block in SupportedPidsCommand.BlockPids)
        {
            // Each block's last bit says whether the next block exists. Block 00 always does.
            if (block != 0x00 && !supported.Contains(block))
                break;

            try
            {
                foreach (var pid in await connection.Execute(new SupportedPidsCommand(block), ct))
                    supported.Add(pid);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException ex)
            {
                logger.LogDebug(ex, "Supported-PID block {Block:X2} did not answer", block);
                if (block == 0x00)
                    throw new ObdConnectionLostException(ex is ObdTimeoutException
                        ? "The adapter did not reply — it may be asleep. Start the engine and try again."
                        : $"The adapter is connected but the car did not answer ({ex.Message.Trim()}). Is the engine running?", ex, carSilent: true);
                break;
            }
        }

        // Ask block 00 once more and merge. The first request after a protocol search often carries
        // only the fastest module's reply (on the 2025 City that is the CVT or meter, whose mask has
        // no coolant, intake air or fuel level); by now every module on the bus is answering.
        try
        {
            foreach (var pid in await connection.Execute(new SupportedPidsCommand(0x00), ct))
                supported.Add(pid);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (ObdException ex) { logger.LogDebug(ex, "Second supported-PID read failed"); }

        // Readings a dashboard cannot do without: if no module advertises them, try each once anyway
        // (a mode 01 read, nothing else) and keep the ones the car answers.
        // Skip a classic PID when its multi-sensor twin (05→67, 0F→68, 10→66) is advertised: that one is read instead.
        static byte? Twin(byte pid) => pid switch { 0x05 => 0x67, 0x0F => 0x68, 0x10 => 0x66, _ => null };
        foreach (var pid in CorePids.Where(p => !supported.Contains(p) && !(Twin(p) is { } t && supported.Contains(t))).ToArray())
        {
            try
            {
                var reply = await connection.SendRaw($"01{pid:X2}", ct);
                if (reply.Replace(" ", "").Contains($"41{pid:X2}", StringComparison.OrdinalIgnoreCase))
                {
                    supported.Add(pid);
                    logger.LogInformation("PID {Pid:X2} answers although no module advertises it", pid);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException ex) { logger.LogDebug(ex, "Probe of PID {Pid:X2} failed", pid); }
        }

        OxygenSensorLayout? layout = null;
        byte? upstreamLambdaPid = null;
        int? upstreamIndex = null, downstreamIndex = null;
        try
        {
            if (supported.Contains(0x13))
                layout = await connection.Execute(OxygenSensorsPresentCommand.TwoBanks(), ct);
            else if (supported.Contains(0x1D))
                layout = await connection.Execute(OxygenSensorsPresentCommand.FourBanks(), ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (ObdException ex) { logger.LogDebug(ex, "Oxygen sensor layout unavailable"); }

        if (layout is { } present)
        {
            var up = present.Sensors.Where(s => s.Bank == 1 && s.Sensor == 1).Select(s => (OxygenSensorPosition?)s).FirstOrDefault();
            var down = present.Sensors.Where(s => s.Bank == 1 && s.Sensor == 2).Select(s => (OxygenSensorPosition?)s).FirstOrDefault();
            if (up is { } upSensor)
            {
                var current = (byte)(0x33 + upSensor.SensorIndex);   // 34–3B: wide-band, current
                var voltage = (byte)(0x23 + upSensor.SensorIndex);   // 24–2B: wide-band, voltage
                upstreamLambdaPid = supported.Contains(current) ? current : supported.Contains(voltage) ? voltage : null;
                if (upstreamLambdaPid is not null)
                    upstreamIndex = upSensor.SensorIndex;
            }
            if (down is { } downSensor && supported.Contains((byte)(0x13 + downSensor.SensorIndex)))
                downstreamIndex = downSensor.SensorIndex;
        }

        int? referenceTorque = null;
        if (supported.Contains(0x62) && supported.Contains(0x63))
        {
            try { referenceTorque = await connection.Execute(StandardCommands.ReferenceTorque, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException ex) { logger.LogDebug(ex, "Reference torque unavailable"); }
        }

        string? fuelType = null;
        if (supported.Contains(0x51))
        {
            try { fuelType = FuelTypes.Describe(await connection.Execute(StandardCommands.FuelType, ct)); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException ex) { logger.LogDebug(ex, "Fuel type unavailable"); }
        }

        string? protocol = null;
        // ATDPN is an adapter query; unwrap the read-only guard to reach the concrete connection.
        if (((connection as Safety.ReadOnlyObdConnection)?.Inner ?? connection) is ObdConnection obd)
        {
            try { protocol = await obd.RefreshNegotiatedProtocol(ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException ex) { logger.LogDebug(ex, "Could not read negotiated protocol"); }
        }

        // Last step, so discovery above still heard every module: from here on ask the engine alone.
        string? engineHeader = null;
        if (Options.TargetEngine && protocol is { } p && p.TrimStart('A') is "6" or "7" or "8" or "9")
        {
            try { engineHeader = await EngineAddressing.TryTargetEngine(connection, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (ObdException ex) { logger.LogDebug(ex, "Engine-only addressing not available"); }
        }

        Capabilities = new VehicleCapabilities
        {
            EngineHeader = engineHeader,
            SupportedPids = supported,
            OxygenSensorLayout = layout,
            UpstreamLambdaPid = upstreamLambdaPid,
            UpstreamSensorIndex = upstreamIndex,
            DownstreamSensorIndex = downstreamIndex,
            ReferenceTorqueNm = referenceTorque,
            FuelType = fuelType,
            NegotiatedProtocol = protocol
        };
        readers = MetricReaders.For(Capabilities);
        foreach (var m in moduleReads)
        {
            m.AskedAt = m.ReadAt = DateTimeOffset.MinValue;
            m.Values = null;
            m.Failures = 0;
            m.Unavailable = false;
        }
        values.Clear();
        failures.Clear();
        disabled.Clear();
        disabledAt.Clear();
        fuelSystem = null;

        logger.LogInformation(
            "Discovered {Count} supported PIDs; polling {Metrics} metrics; protocol {Protocol}",
            supported.Count, readers.Count, protocol ?? "?");

        return Capabilities;
    }

    /// <summary>
    /// Polls until cancelled. Throws <see cref="ObdConnectionLostException"/> when the adapter stops
    /// answering; the caller should then rebuild the connection (<c>Connect</c> re-runs the ELM
    /// initialisation) and call <see cref="Discover"/> again.
    /// </summary>
    public async Task Run(CancellationToken ct)
    {
        if (readers.Count == 0)
            await Discover(ct);

        deadCycles = 0;
        while (!ct.IsCancellationRequested)
        {
            var started = time.GetTimestamp();
            await PollCycle(ct);

            var elapsed = time.GetElapsedTime(started);
            if (elapsed < Options.MinimumCycle)
                await Task.Delay(Options.MinimumCycle - elapsed, time, ct);
        }
    }

    /// <summary>Runs exactly one poll cycle and returns its snapshot (useful for tests and single refreshes).</summary>
    public async Task<TelemetrySnapshot> PollOnce(CancellationToken ct = default)
    {
        if (readers.Count == 0)
            await Discover(ct);

        await PollCycle(ct);
        return Latest;
    }

    async Task PollCycle(CancellationToken ct)
    {
        cycle++;
        var readMedium = cycle == 1 || cycle % Options.MediumEvery == 0;
        var readSlow = cycle == 1 || cycle % Options.SlowEvery == 0;

        int attempted = 0, answered = 0;
        Exception? lastError = null;

        foreach (var reader in readers)
        {
            if (disabled.Contains(reader.Id))
            {
                if (cycle - disabledAt.GetValueOrDefault(reader.Id) < Options.DroppedMetricRetryCycles)
                    continue;
                // Give it another chance: one more failure drops it again for the same period.
                disabled.Remove(reader.Id);
                failures[reader.Id] = Options.MetricFailureLimit - 1;
            }
            if (!ReadAllMetrics && !CoreMetrics.Contains(reader.Id))
                continue;
            var tier = GlanceMode ? GlanceTier(reader) : reader.Tier;
            if (tier == PollTier.Medium && !readMedium)
                continue;
            if (tier == PollTier.Slow && !readSlow)
                continue;

            attempted++;
            try
            {
                var value = await reader.Read(connection, ct);
                answered++;
                failures[reader.Id] = 0;

                if (reader.Id == MetricId.FuelSystemState)
                {
                    fuelSystem = double.IsNaN(value) ? null : (FuelSystemState)(int)value;
                    if (double.IsNaN(value)) values.Remove(reader.Id); else values[reader.Id] = value;
                }
                else if (double.IsFinite(value))
                {
                    values[reader.Id] = value;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (ObdTimeoutException ex)
            {
                // A quiet adapter, not a missing PID — never disables the metric.
                lastError = ex;
                logger.LogDebug("Timeout reading {Metric}", reader.Id);
            }
            catch (ObdException ex)
            {
                lastError = ex;
                var count = failures[reader.Id] = failures.GetValueOrDefault(reader.Id) + 1;
                if (count >= Options.MetricFailureLimit)
                {
                    disabled.Add(reader.Id);
                    disabledAt[reader.Id] = cycle;
                    MetricDropped?.Invoke(this, (reader.Id, reader.Pid, ex.Message));
                    values.Remove(reader.Id);
                    logger.LogInformation("Dropping {Metric} (PID {Pid:X2}) after {Count} failures: {Error}", reader.Id, reader.Pid, count, ex.Message);
                }
            }
        }

        deadCycles = attempted > 0 && answered == 0 ? deadCycles + 1 : 0;
        if (deadCycles >= Options.MaxDeadCycles)
            throw new ObdConnectionLostException(lastError is ObdTimeoutException or null
                ? $"The adapter stopped replying ({deadCycles} silent cycles)."
                : $"The car stopped answering ({lastError.Message.Trim()}). Engine switched off?", lastError, carSilent: lastError is not ObdTimeoutException and not null);

        var now = time.GetUtcNow();
        await ReadModules(now, ct);
        ApplyModuleValues();
        if (MeterFuelLitres is { } meter)
        {
            // The car's own gauge reading, from the instrument cluster.
            values[MetricId.FuelLevel] = Math.Clamp(meter / Profile.FuelTankLitres * 100, 0, 100);
        }
        else if (!Capabilities.Supports(0x2F) && FuelLevelEstimate is { } estimate)
        {
            // The car does not report fuel level: use the driver's last fill-up minus the fuel measured since.
            if (estimate(Trip.Summary.FuelUsedLitres) is { } level && double.IsFinite(level))
                values[MetricId.FuelLevel] = Math.Clamp(level, 0, 100);
            else
                values.Remove(MetricId.FuelLevel);
        }
        DerivedMetrics.Apply(values, Profile, Capabilities, fuelSystem, RangeConsumption?.Invoke() ?? Trip.Summary.AverageConsumption);
        var trip = Trip.Update(now, values);

        var snapshot = new TelemetrySnapshot(now, cycle, values, trip, fuelSystem);
        Latest = snapshot;
        History.Record(snapshot);
        SnapshotAvailable?.Invoke(this, snapshot);
    }
}
