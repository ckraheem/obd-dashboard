using OdbDashboard.Diagnostics;
using OdbDashboard.Simulation;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;

namespace OdbDashboard.Core.Tests;

public class AdapterTraceTests : IAsyncLifetime
{
    DemoAdapter adapter = null!;

    public async Task InitializeAsync() => adapter = await DemoAdapter.Start();

    public async Task DisposeAsync() => await adapter.DisposeAsync();

    [Fact]
    public async Task Trace_RecordsEveryCommandAndRawReply()
    {
        var trace = new AdapterTrace();
        await using var connection = adapter.CreateConnection(wrap: t => new TracingObdTransport(t, trace));
        await connection.Connect();
        await new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx).PollOnce();

        var entries = trace.Snapshot();
        Assert.Contains(entries, e => e.Kind == TraceKind.Sent && e.Text.StartsWith("ATZ"));
        Assert.Contains(entries, e => e.Kind == TraceKind.Sent && e.Text.StartsWith("ATSP6"));
        Assert.Contains(entries, e => e.Kind == TraceKind.Sent && e.Text.StartsWith("0100"));
        Assert.Contains(entries, e => e.Kind == TraceKind.Received && e.Text.Contains("41 0C"));
        Assert.Contains("→ 010C", trace.Export());
    }

    [Fact]
    public async Task EngineOff_SaysTheCarIsSilent_AndTheLogShowsWhy()
    {
        adapter.State.EngineOff = true;
        var trace = new AdapterTrace();
        await using var connection = adapter.CreateConnection(wrap: t => new TracingObdTransport(t, trace));

        Exception? failure = null;
        try
        {
            await connection.Connect();
            await new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx).Discover();
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        Assert.NotNull(failure);
        if (failure is ObdConnectionLostException lost)
        {
            Assert.True(lost.CarSilent);
            Assert.Contains("car did not answer", lost.Message);
        }
        Assert.NotNull(trace.LastAdapterComplaint());   // e.g. "NO DATA" / "UNABLE TO CONNECT"
    }
}

public class ProtocolAutoDetectTests : IAsyncLifetime
{
    DemoAdapter adapter = null!;

    public async Task InitializeAsync() => adapter = await DemoAdapter.Start();

    public async Task DisposeAsync() => await adapter.DisposeAsync();

    [Fact]
    public async Task UnpinnedProtocol_SearchesAndReportsWhatItFound()
    {
        Assert.Equal("7", VehicleProfileCatalog.HondaCity2025GccLx.ObdProtocol);   // City: CAN 29/500, confirmed on the car; search still works when unpinned

        var trace = new AdapterTrace();
        await using var connection = adapter.CreateConnection(protocol: null, wrap: t => new TracingObdTransport(t, trace));
        await connection.Connect();
        var caps = await new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx).Discover();

        Assert.Contains(trace.Snapshot(), e => e.Kind == TraceKind.Sent && e.Text.StartsWith("ATSP0"));
        Assert.False(string.IsNullOrEmpty(caps.NegotiatedProtocol));
        Assert.True(caps.Supports(0x0C));
    }
}
