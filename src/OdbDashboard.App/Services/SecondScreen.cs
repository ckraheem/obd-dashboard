using CommunityToolkit.Mvvm.ComponentModel;
using OdbDashboard.Diagnostics;
using OdbDashboard.Graphics;
#if ANDROID
using Shiny;
using Shiny.Bluetooth;
#endif

namespace OdbDashboard.App.Services;

/// <summary>
/// Second screen, sending side: while sharing is on, this phone offers its dashboard over Bluetooth
/// (an RFCOMM service any paired phone running the app in display mode can connect to) and sends
/// every connected display a <see cref="DashboardFrame"/> five times a second — the readings, not
/// pixels, about a kilobyte each. The phone keeps the adapter and Android Auto as before.
/// </summary>
public sealed partial class SecondScreen(ObdSession session, AppSettings settings, IServiceProvider services) : ObservableObject
{
    /// <summary>The app's own Bluetooth service id for the dashboard link.</summary>
    public static readonly Guid ServiceId = Guid.Parse("6f1d2c3a-8b4e-4f1a-9c3d-0db0a5d15c01");

    const string ServiceName = "ODB Dashboard display";
    static readonly TimeSpan FrameInterval = TimeSpan.FromMilliseconds(200);

    [ObservableProperty] string status = "Off";
    [ObservableProperty] int displays;

    CancellationTokenSource? cts;

    public bool Sharing => cts is not null;

    /// <summary>Starts sharing if it was on when the app last ran.</summary>
    public void Resume()
    {
        if (settings.ShareDisplay)
            Start();
    }

    public void SetSharing(bool on)
    {
        settings.ShareDisplay = on;
        if (on) Start(); else Stop();
    }

    void Start()
    {
        if (cts is not null)
            return;
        cts = new CancellationTokenSource();
        _ = Task.Run(() => Host(cts.Token));
        OnPropertyChanged(nameof(Sharing));
    }

    void Stop()
    {
        cts?.Cancel();
        cts = null;
        SetStatus("Off", 0);
        OnPropertyChanged(nameof(Sharing));
    }

    void SetStatus(string text, int count) => MainThread.BeginInvokeOnMainThread(() =>
    {
        Status = text;
        Displays = count;
    });

    async Task Host(CancellationToken ct)
    {
#if ANDROID
        var bluetooth = services.GetService<IBluetoothManager>();
        if (bluetooth is null)
        {
            SetStatus("Bluetooth is not available", 0);
            return;
        }
        var clients = new List<Stream>();
        var gate = new Lock();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (await bluetooth.RequestAccess(ct) != AccessState.Available)
                {
                    SetStatus("Bluetooth is off", 0);
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    continue;
                }
                await using var listener = await bluetooth.Listen(ServiceId, ServiceName, ct: ct);
                SetStatus("Waiting for a display…", 0);
                session.Trace.Add(TraceKind.Info, "Second screen: sharing on, waiting for a display");
                var sender = Task.Run(() => SendFrames(clients, gate, ct), ct);
                while (!ct.IsCancellationRequested)
                {
                    var connection = await listener.Accept(ct);
                    int count;
                    lock (gate)
                    {
                        clients.Add(connection.Stream);
                        count = clients.Count;
                    }
                    session.Trace.Add(TraceKind.Info, $"Second screen: {connection.Device.Name ?? connection.Device.Address} connected");
                    SetStatus(count == 1 ? "1 display connected" : $"{count} displays connected", count);
                }
                await sender;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                session.Trace.Add(TraceKind.Error, $"Second screen: {ex.Message}");
                SetStatus($"Not sharing: {ex.Message}", 0);
                try { await Task.Delay(TimeSpan.FromSeconds(5), ct); }
                catch (OperationCanceledException) { break; }
            }
        }
        lock (gate)
        {
            foreach (var c in clients)
                try { c.Dispose(); } catch { /* already closed */ }
            clients.Clear();
        }
#else
        await Task.CompletedTask;
        SetStatus("Second screen needs Android", 0);
#endif
    }

    async Task SendFrames(List<Stream> clients, Lock gate, CancellationToken ct)
    {
        using var timer = new PeriodicTimer(FrameInterval);
        while (await timer.WaitForNextTickAsync(ct))
        {
            Stream[] targets;
            lock (gate)
                targets = [.. clients];
            if (targets.Length == 0)
                continue;
            byte[] bytes;
            try
            {
                var frame = DashboardFrame.From(session.CurrentDashboardState(), session.Vehicle.Id);
                bytes = System.Text.Encoding.UTF8.GetBytes(frame.ToJson() + "\n");
            }
            catch (Exception ex)
            {
                session.Trace.Add(TraceKind.Error, $"Second screen: frame not built: {ex.Message}");
                continue;
            }
            foreach (var stream in targets)
            {
                try
                {
                    using var writeTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    writeTimeout.CancelAfter(TimeSpan.FromSeconds(3));
                    await stream.WriteAsync(bytes, writeTimeout.Token);
                    await stream.FlushAsync(writeTimeout.Token);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception)
                {
                    // The display went away (out of range, app closed): drop it.
                    int count;
                    lock (gate)
                    {
                        clients.Remove(stream);
                        count = clients.Count;
                    }
                    try { stream.Dispose(); } catch { /* already closed */ }
                    session.Trace.Add(TraceKind.Info, "Second screen: a display disconnected");
                    SetStatus(count == 0 ? "Waiting for a display…" : count == 1 ? "1 display connected" : $"{count} displays connected", count);
                }
            }
        }
    }
}
