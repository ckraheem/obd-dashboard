using Shiny.Obd;
using Shiny.Obd.Emulator;
using Shiny.Obd.Wifi;

namespace OdbDashboard.Simulation;

/// <summary>
/// An ELM327 adapter and a car, both in-process: Shiny's emulator listens on a loopback TCP port and
/// the app talks to it through the real <see cref="WifiObdTransport"/> + <see cref="ObdConnection"/>
/// stack, so demo mode exercises exactly the code a real drive does.
/// </summary>
public sealed class DemoAdapter : IAsyncDisposable
{
    readonly ObdEmulatorHost host;
    readonly TcpObdServer server;

    DemoAdapter(ObdEmulatorHost host, TcpObdServer server, ObdEmulatorState state, DrivingScenarioPlayer player)
    {
        this.host = host;
        this.server = server;
        State = state;
        Player = player;
    }

    public ObdEmulatorState State { get; }
    public DrivingScenarioPlayer Player { get; }
    public int Port => server.BoundPort;

    /// <summary>Starts the emulator with the given vehicle. Call <see cref="Drive"/> to make it move.</summary>
    public static async Task<DemoAdapter> Start(EmulatedVehicle? vehicle = null, CancellationToken ct = default)
    {
        var config = new ObdEmulatorConfiguration { TcpPort = 0 };
        var state = new ObdEmulatorState { Vehicle = vehicle ?? DemoVehicles.HondaCity2025Gcc };
        var dispatcher = new SynchronizationContextDispatcher(null);   // run inline, no UI thread needed
        var server = new TcpObdServer(new Elm327Responder(state), config);
        var host = new ObdEmulatorHost([server], config, dispatcher);
        await host.Start(ct);

        var player = new DrivingScenarioPlayer(state, dispatcher);
        return new DemoAdapter(host, server, state, player);
    }

    /// <summary>Plays a looping driving scenario (default: GCC commute).</summary>
    public void Drive(DrivingScenario? scenario = null)
    {
        Player.Scenario = scenario ?? DemoScenarios.GccCommute;
        if (!Player.IsRunning)
            Player.Start();
    }

    public void Park()
    {
        if (Player.IsRunning)
            Player.Stop();
    }

    /// <summary>A fresh connection to this emulator, pinned to CAN 11-bit 500k like the real car.</summary>
    /// <param name="wrap">Optional decorator for the transport (e.g. a tracing wrapper).</param>
    public ObdConnection CreateConnection(string? protocol = "6", Func<IObdTransport, IObdTransport>? wrap = null)
    {
        IObdTransport transport = new WifiObdTransport("127.0.0.1", Port);
        return new ObdConnection(wrap?.Invoke(transport) ?? transport) { Protocol = protocol };
    }

    public async ValueTask DisposeAsync()
    {
        Park();
        await host.Stop();
    }
}
