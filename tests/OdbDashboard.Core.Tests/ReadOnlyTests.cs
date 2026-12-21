using OdbDashboard.Diagnostics;
using OdbDashboard.Safety;
using OdbDashboard.Simulation;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;
using Shiny.Obd;
using Shiny.Obd.Commands;

namespace OdbDashboard.Core.Tests;

/// <summary>Proves the app only ever reads from the car.</summary>
public class ReadOnlyTests : IAsyncLifetime
{
    DemoAdapter adapter = null!;

    public async Task InitializeAsync() => adapter = await DemoAdapter.Start();

    public async Task DisposeAsync() => await adapter.DisposeAsync();

    /// <summary>Records every command that gets past the guard to the real connection.</summary>
    sealed class Recorder(IObdConnection inner) : IObdConnection
    {
        public List<string> Sent { get; } = [];
        public bool IsConnected => inner.IsConnected;
        public Task Connect(CancellationToken ct = default) => inner.Connect(ct);
        public Task Disconnect() => inner.Disconnect();
        public Task<T> Execute<T>(IObdCommand<T> command, CancellationToken ct = default)
        {
            lock (Sent) Sent.Add(command.RawCommand);
            return inner.Execute(command, ct);
        }
        public Task<string> SendRaw(string command, CancellationToken ct = default)
        {
            lock (Sent) Sent.Add(command);
            return inner.SendRaw(command, ct);
        }
        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    [Fact]
    public async Task EverythingTheAppDoes_OnlyUsesReadModes()
    {
        adapter.Drive(DemoScenarios.GccCommute);
        adapter.State.StoredDtcs.Add("P0420");

        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var recorder = new Recorder(connection);
        var guarded = new ReadOnlyObdConnection(recorder);

        // Everything the app does on the bus: discover, poll every tier, full health report.
        var poller = new TelemetryPoller(guarded, VehicleProfileCatalog.HondaCity2025GccLx, new PollerOptions { MinimumCycle = TimeSpan.Zero });
        await poller.Discover();
        for (var i = 0; i < 16; i++)
            await poller.PollOnce();
        var report = await new DiagnosticsService(guarded).ReadHealthReport(poller.Capabilities.SupportedPids);

        Assert.Contains(report.TroubleCodes, c => c.Code == "P0420");
        Assert.NotEmpty(recorder.Sent);
        foreach (var command in recorder.Sent)
        {
            var mode = Convert.ToByte(command[..2], 16);
            Assert.True(ReadOnlyObdConnection.ReadModes.Contains(mode) || mode == ReadOnlyObdConnection.ReadDataByIdentifierService,
                $"'{command}' is not a read-only mode");
        }
        Assert.DoesNotContain(recorder.Sent, c => c.StartsWith("04"));
    }

    [Fact]
    public async Task ClearCodes_IsBlocked_AndNeverReachesTheCar()
    {
        adapter.State.StoredDtcs.Clear();
        adapter.State.StoredDtcs.Add("P0301");

        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var recorder = new Recorder(connection);
        var guarded = new ReadOnlyObdConnection(recorder);   // no permission to clear

        await Assert.ThrowsAsync<ReadOnlyViolationException>(() =>
            new DiagnosticsService(guarded).ClearTroubleCodes(userConfirmedReadinessReset: true));

        Assert.Empty(recorder.Sent);
        Assert.Contains("P0301", adapter.State.StoredDtcs);   // still there — the car was not touched
    }

    [Fact]
    public async Task ClearCodes_PassesOnlyWhenTheUserAllowedIt()
    {
        adapter.State.StoredDtcs.Clear();
        adapter.State.StoredDtcs.Add("P0301");

        await using var connection = adapter.CreateConnection();
        await connection.Connect();
        var allowed = false;
        var guarded = new ReadOnlyObdConnection(connection, () => allowed);

        await Assert.ThrowsAsync<ReadOnlyViolationException>(() => guarded.Execute(ClearDtcCommand.Instance));
        allowed = true;
        Assert.True(await guarded.Execute(ClearDtcCommand.Instance));
    }

    [Theory]
    [InlineData("0100", true)]     // current data
    [InlineData("020C00", true)]   // freeze frame
    [InlineData("03", true)]       // stored codes
    [InlineData("0600", true)]     // monitor tests
    [InlineData("07", true)]       // pending codes
    [InlineData("0902", true)]     // VIN
    [InlineData("0A", true)]       // permanent codes
    [InlineData("ATZ", true)]      // adapter reset — adapter only
    [InlineData("ATSP6", true)]    // adapter protocol — adapter only
    [InlineData("STFAC", true)]    // OBDLink adapter defaults — adapter only
    [InlineData("04", false)]      // clear codes
    [InlineData("0801", false)]    // actuator control (EVAP test etc.)
    [InlineData("1003", false)]    // UDS diagnostic session
    [InlineData("1101", false)]    // ECU reset
    [InlineData("14FFFFFF", false)] // UDS clear DTCs
    [InlineData("22F190", false)]  // manufacturer read-by-id (blocked too: not standard OBD-II)
    [InlineData("2701", false)]    // security access
    [InlineData("2EF190", false)]  // write data by identifier
    [InlineData("2F", false)]      // I/O control
    [InlineData("3101", false)]    // routine control
    [InlineData("", false)]
    public void Guard_AllowsOnlyReads(string command, bool allowed)
    {
        var guard = new ReadOnlyObdConnection(new Recorder(null!));
        Assert.Equal(allowed, guard.IsAllowed(command));
    }
}
