using OdbDashboard.Diagnostics;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;
using Shiny.Obd;

namespace OdbDashboard.Core.Tests;

/// <summary>
/// The 2025 City case: the supported-PID reply that arrives during the protocol search carries only
/// a module without coolant / intake air / fuel level, yet the engine answers those PIDs.
/// </summary>
public class DiscoveryProbeTests
{
    sealed class ScriptedCar : IObdTransport
    {
        int pid00Calls;
        public bool IsConnected => true;
        public Task Connect(CancellationToken ct = default) => Task.CompletedTask;
        public Task Disconnect() => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<string> Send(string command, CancellationToken ct = default)
        {
            var c = command.Trim().Replace(" ", "").ToUpperInvariant();
            string reply = c switch
            {
                "ATI" => "ELM327 v2.3",
                _ when c.StartsWith("AT") => "OK",
                // First block-00 read: only the CVT (no 05/0F/2F). Later: CVT + engine.
                "0100" => ++pid00Calls == 1
                    ? "SEARCHING...\r41 00 98 18 80 00"
                    : "41 00 98 18 80 00\r41 00 BE 1F A8 13",
                "0105" => "41 05 7B\r7F 01 12",       // engine answers coolant, CVT refuses
                "010F" => "41 0F 46",
                "012F" => "41 2F 80",
                "0110" => "NO DATA",
                "0146" => "NO DATA",
                "010C" => "41 0C 0B 98\r41 0C 0B 94",
                "010D" => "41 0D 00\r41 0D 00",
                _ => "NO DATA"
            };
            return Task.FromResult(reply);
        }
    }

    [Fact]
    public async Task Discovery_FindsCoolantIntakeAndFuelLevel_EvenWhenTheFirstMaskMissesThem()
    {
        await using var connection = new ObdConnection(new MultiEcuResponseFilter(new ScriptedCar()), new Shiny.Obd.Elm327AdapterProfile());
        await connection.Connect();
        var poller = new TelemetryPoller(connection, VehicleProfileCatalog.HondaCity2025GccLx, new PollerOptions { MinimumCycle = TimeSpan.Zero });

        var caps = await poller.Discover();

        Assert.True(caps.Supports(0x05), "coolant");
        Assert.True(caps.Supports(0x0F), "intake air");
        Assert.True(caps.Supports(0x2F), "fuel level");
        Assert.False(caps.Supports(0x46), "outside air does not answer");

        var snapshot = await poller.PollOnce();
        Assert.Equal(83, snapshot[MetricId.CoolantTemperature]);
        Assert.Equal(30, snapshot[MetricId.IntakeAirTemperature]);
        Assert.Equal(50.2, snapshot[MetricId.FuelLevel]!.Value, 1);
    }
}
