using Shiny.Obd;

namespace OdbDashboard.Telemetry;

/// <summary>
/// After discovery, sends every request to the engine ECU alone instead of broadcasting it.
/// On the City three modules (engine, CVT, meter) answer each broadcast, so most of the adapter's
/// traffic is replies nobody uses. A physically addressed request is answered by the engine only.
/// Only adapter (AT) commands are used, and the change is verified and undone if the engine does
/// not answer that way.
/// </summary>
public static class EngineAddressing
{
    /// <summary>The header to send to (e.g. "7E0" or "DA10F1"), parsed from a headers-on reply; null when unknown.</summary>
    public static string? RequestHeaderFor(string headersOnReply, string pidEcho)
    {
        var candidates = new List<(string Header, int Rank)>();
        foreach (var raw in headersOnReply.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var t = raw.ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var joined = string.Concat(t);
            if (!joined.Contains(pidEcho, StringComparison.Ordinal))
                continue;
            if (t.Length >= 2 && t[0].Length == 3 && int.TryParse(t[0], System.Globalization.NumberStyles.HexNumber, null, out var id11)
                && id11 is >= 0x7E8 and <= 0x7EF)
            {
                // 11-bit: ECU n replies on 7E8+n and listens on 7E0+n. 7E8 is the engine by convention.
                candidates.Add(($"{id11 - 8:X3}", id11 == 0x7E8 ? 0 : 1));
            }
            else if (t.Length >= 5 && t[0] == "18" && t[1] == "DA" && t[2] == "F1" && t[3].Length == 2)
            {
                // 29-bit: 18 DA F1 xx = reply from ECU xx to the tester; request with DA xx F1. 10 is the engine.
                candidates.Add(($"DA{t[3]}F1", t[3] == "10" ? 0 : 1));
            }
        }
        return candidates.OrderBy(c => c.Rank).Select(c => c.Header).FirstOrDefault();
    }

    /// <summary>
    /// Points the adapter at the engine. Returns the header now in use, or null when it stayed on
    /// broadcast (unknown layout, or the engine did not answer the addressed request).
    /// </summary>
    public static async Task<string?> TryTargetEngine(IObdConnection connection, CancellationToken ct = default)
    {
        string? header;
        try
        {
            await connection.SendRaw("ATH1", ct);
            header = RequestHeaderFor(await connection.SendRaw("010C", ct), "410C");
        }
        finally
        {
            await connection.SendRaw("ATH0", ct);
        }
        if (header is null)
            return null;

        await connection.SendRaw($"ATSH{header}", ct);
        var check = await connection.SendRaw("010C", ct);
        if (check.Replace(" ", "").Contains("410C", StringComparison.OrdinalIgnoreCase))
            return header;

        // Back to the functional (broadcast) address for this protocol.
        await connection.SendRaw(header.Length == 3 ? "ATSH7DF" : "ATSHDB33F1", ct);
        return null;
    }
}
