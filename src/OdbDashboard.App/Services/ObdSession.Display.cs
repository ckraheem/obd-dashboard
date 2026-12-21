using Microsoft.Extensions.Logging;
using OdbDashboard.Diagnostics;
using OdbDashboard.Graphics;
using OdbDashboard.Telemetry;
using OdbDashboard.Vehicles;
#if ANDROID
using Shiny;
using Shiny.Bluetooth;
#endif

namespace OdbDashboard.App.Services;

/// <summary>
/// Second screen: this phone shows the dashboard of another phone (the one connected to the car),
/// received over Bluetooth from its <see cref="SecondScreen"/> sender. Nothing is read from a car
/// here and no trips are recorded; every dashboard, the Live tab and Android Auto draw the frames.
/// </summary>
public sealed partial class ObdSession
{
    CancellationTokenSource? displayCts;
    Task? displayTask;
    DashboardState? remoteState;
    readonly MetricHistory remoteHistory = new();

    /// <summary>This phone is showing another phone's dashboard.</summary>
    public bool IsDisplayMode => displayTask is { IsCompleted: false };

    /// <summary>Name of the phone being shown, while in display mode.</summary>
    public string? DisplaySourceName { get; private set; }

    public async Task StartDisplay(string address, string? name)
    {
        await Stop();
        settings.DisplaySourceAddress = address;
        settings.DisplaySourceName = name;
        DisplaySourceName = name ?? address;
        remoteHistory.Clear();
        displayCts = new CancellationTokenSource();
        var ct = displayCts.Token;
        displayTask = Task.Run(() => DisplayLoop(address, DisplaySourceName, ct), ct);
        OnUi(() => OnPropertyChanged(nameof(IsDisplayMode)));
    }

    /// <summary>Back to a normal phone (forgets the display source, so it does not start on its own again).</summary>
    public async Task StopDisplay()
    {
        settings.DisplaySourceAddress = null;
        await StopDisplayCore();
        ClearLiveState();
        SetLink(LinkState.Disconnected, "Not connected");
    }

    async Task StopDisplayCore()
    {
        if (displayCts is null)
            return;
        await displayCts.CancelAsync();
        try { if (displayTask is not null) await displayTask; }
        catch (Exception ex) { log.LogDebug(ex, "Display loop ended"); }
        displayCts.Dispose();
        displayCts = null;
        displayTask = null;
        remoteState = null;
        DisplaySourceName = null;
        OnUi(() => OnPropertyChanged(nameof(IsDisplayMode)));
    }

    /// <summary>A display shows no frame for this long: the link is taken as lost and reopened.</summary>
    static readonly TimeSpan DisplayTimeout = TimeSpan.FromSeconds(6);

    async Task DisplayLoop(string address, string name, CancellationToken ct)
    {
#if ANDROID
        var bluetooth = services.GetService<IBluetoothManager>();
        if (bluetooth is null)
        {
            SetLink(LinkState.Disconnected, "Bluetooth is not available on this phone");
            return;
        }
        var attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            SetLink(attempt++ == 0 ? LinkState.Connecting : LinkState.Lost, $"Connecting to {name}…");
            try
            {
                if (await bluetooth.RequestAccess(ct) != AccessState.Available)
                {
                    SetLink(LinkState.Disconnected, "Bluetooth is off — turn it on to show the dashboard");
                    await Task.Delay(TimeSpan.FromSeconds(5), ct);
                    continue;
                }
                var device = await bluetooth.GetDevice(address, ct);
                await using var connection = await device.Connect(SecondScreen.ServiceId, ct: ct);
                Trace.Add(TraceKind.Info, $"Second screen: connected to {name}");
                using var reader = new StreamReader(connection.Stream);
                while (!ct.IsCancellationRequested)
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(DisplayTimeout);
                    string? line;
                    try { line = await reader.ReadLineAsync(timeout.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        Trace.Add(TraceKind.Error, $"Second screen: nothing from {name} for {DisplayTimeout.TotalSeconds:0} s");
                        break;
                    }
                    if (line is null)
                        break;   // the other phone closed the link
                    if (DashboardFrame.FromJson(line) is { } frame)
                    {
                        attempt = 1;
                        ApplyFrame(frame, name);
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                Trace.Add(TraceKind.Error, $"Second screen: {ex.Message}");
            }
            if (remoteState is { } last)
            {
                remoteState = last with { Link = LinkState.Lost };
                SnapshotUpdated?.Invoke(this, Latest);
            }
            SetLink(LinkState.Lost, $"Waiting for {name} — is sharing on there?");
            try { await Task.Delay(TimeSpan.FromSeconds(3), ct); }
            catch (OperationCanceledException) { break; }
        }
#else
        await Task.CompletedTask;
        SetLink(LinkState.Disconnected, "Second screen needs Android");
#endif
    }

    void ApplyFrame(DashboardFrame frame, string name)
    {
        if (frame.VehicleId is { } id && id != Vehicle.Id && VehicleProfileCatalog.Find(id) is { } profile)
            MainThread.BeginInvokeOnMainThread(() => SelectVehicle(profile));
        var snapshot = frame.ToSnapshot();
        remoteHistory.Record(snapshot);
        Latest = snapshot;
        remoteState = frame.ToState(Catalog, remoteHistory, snapshot);
        if (Link != LinkState.Live)
        {
            SetLink(LinkState.Live, $"Showing {name}'s dashboard");
            KeepAwake(settings.KeepScreenOn);
        }
        SnapshotUpdated?.Invoke(this, snapshot);
    }

    /// <summary>On launch: carry on showing the phone this one was last a display for.</summary>
    public async Task ResumeDisplay()
    {
        if (settings.DisplaySourceAddress is { } address && !IsDisplayMode && !IsActive)
            await StartDisplay(address, settings.DisplaySourceName);
    }
}
