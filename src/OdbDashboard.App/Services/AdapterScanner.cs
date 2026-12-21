using Microsoft.Extensions.Logging;
using OdbDashboard.Adapters;
using Shiny;
using Shiny.BluetoothLE;
using Shiny.Obd;
using Shiny.Obd.Ble;
#if ANDROID
using Shiny.Bluetooth;
using Shiny.Obd.Bluetooth;
#endif

namespace OdbDashboard.App.Services;

/// <summary>An adapter found by a scan, with which radio it was seen on.</summary>
public sealed record DiscoveredAdapter(ObdDiscoveredDevice Device, AdapterLink Link, bool MatchesProfile)
{
    public string Id => Device.Id;

    /// <summary>Unnamed adapters are common (especially on iOS before first connect) — show the id instead of hiding them.</summary>
    public string DisplayName => string.IsNullOrWhiteSpace(Device.Name)
        ? $"Unnamed adapter ({ShortId})"
        : Device.Name;

    public string ShortId => Device.Id.Length > 8 ? Device.Id[^8..] : Device.Id;

    public string Detail => Link == AdapterLink.Ble ? $"Bluetooth LE · {ShortId}" : $"Bluetooth Classic · {Device.Id}";

    /// <summary>The name says OBD adapter (this profile's or any make's). Unnamed devices, earbuds, watches and phones do not.</summary>
    public bool LooksLikeAdapter => MatchesProfile || Adapters.AdapterCatalog.LooksLikeAnyAdapter(Device.Name);

    /// <summary>For the list: what the device most likely is.</summary>
    public string Kind => LooksLikeAdapter ? "OBD adapter" : string.IsNullOrWhiteSpace(Device.Name) ? "Unnamed device" : "Other device";
}

/// <summary>
/// Scans BLE (all platforms) and classic Bluetooth (Android) at once. Nothing is filtered out by
/// name: adapters that look like the selected adapter profile are flagged and sorted first instead.
/// </summary>
public sealed class AdapterScanner(IServiceProvider services, ILoggerFactory loggers)
{
    public async Task Scan(AdapterProfile profile, Action<DiscoveredAdapter> found, CancellationToken ct,
        bool useBle = true, bool useClassic = true, bool discoverUnpaired = true)
    {
        var seen = new HashSet<string>();
        var gate = new Lock();
        void Report(ObdDiscoveredDevice device, AdapterLink link)
        {
            lock (gate)
            {
                if (!seen.Add($"{link}:{device.Id}"))
                    return;
            }
            found(new DiscoveredAdapter(device, link, profile.NameLooksLikeThis(device.Name)));
        }

        var scans = new List<Task>();

        if (useBle && profile.SupportsBle && services.GetService<IBleManager>() is { } ble)
        {
            var access = await ble.RequestAccessAsync();
            if (access != AccessState.Available)
                throw new InvalidOperationException($"Bluetooth is not available ({access}). Turn Bluetooth on and allow the Nearby devices / Bluetooth permission.");

            // No service-UUID or name filter: clones rarely advertise their service, and many advertise no name.
            var scanner = new BleObdDeviceScanner(ble, new BleObdConfiguration(), loggers.CreateLogger<BleObdDeviceScanner>());
            scans.Add(scanner.Scan(d => Report(d, AdapterLink.Ble), ct));
        }

#if ANDROID
        if (useClassic && profile.SupportsClassicBluetooth && services.GetService<IBluetoothManager>() is { } classic)
        {
            var config = new BluetoothObdConfiguration { DeviceNameFilters = [], DiscoverUnpaired = discoverUnpaired };
            var scanner = new BluetoothObdDeviceScanner(classic, config, loggers.CreateLogger<BluetoothObdDeviceScanner>());
            scans.Add(scanner.Scan(d => Report(d, AdapterLink.Classic), ct));
        }
#endif

        try
        {
            await Task.WhenAll(scans);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Finds the remembered adapter on its own radio only. A classic adapter is looked up in the
    /// paired list first (instant, no inquiry) and only searched for if it is not paired; no BLE scan
    /// is started for it — asking for BLE access needs a window on the phone, and with the app opened
    /// from the car there is none, which held the reconnect (and the car screen) for half a minute.
    /// </summary>
    public async Task<DiscoveredAdapter?> FindRemembered(AdapterProfile profile, string id, AdapterLink link, TimeSpan timeout, CancellationToken ct)
    {
        var classic = link == AdapterLink.Classic;
        if (classic)
        {
            // Paired devices: listed straight away; a short timeout is plenty.
            if (await Find(TimeSpan.FromSeconds(4), discoverUnpaired: false) is { } paired)
                return paired;
        }
        return await Find(timeout, discoverUnpaired: true);

        async Task<DiscoveredAdapter?> Find(TimeSpan limit, bool discoverUnpaired)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(limit);
            DiscoveredAdapter? match = null;
            await Scan(profile, a =>
            {
                if (a.Id == id && a.Link == link)
                {
                    match = a;
                    cts.Cancel();   // stop scanning before connecting — a live scan slows the connect
                }
            }, cts.Token, useBle: !classic, useClassic: classic, discoverUnpaired: discoverUnpaired);
            ct.ThrowIfCancellationRequested();
            return match;
        }
    }
}
