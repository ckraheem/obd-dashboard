using System.Text.RegularExpressions;
using Shiny.Obd;

namespace OdbDashboard.Diagnostics;

/// <summary>
/// Cleans replies when several modules answer one broadcast request.
/// </summary>
/// <remarks>
/// OBD-II requests are broadcast, so on a modern car the engine ECU, the transmission (CVT) ECU and
/// others may all reply. With headers off, the adapter returns one line per module, e.g.
/// <c>7F 01 12 ⏎ 41 05 7B</c>: the CVT ECU's "sub-function not supported" followed by the engine's
/// coolant reading. The parser checks the first line's mode byte, sees 0x7F and rejects the whole
/// reply. After a few rejections the poller would drop coolant, intake-air and fuel-level entirely
/// (seen on the 2025 Honda City GCC).
///
/// This filter removes negative responses (<c>7F …</c>) and <c>NO DATA</c> lines whenever at least one
/// positive line is present, leaving the module(s) that actually answered. Multi-frame replies
/// (a byte-count line followed by <c>0:</c>, <c>1:</c> … frames — VIN, trouble-code lists) are left
/// untouched. Reads only: it never changes what is sent.
/// </remarks>
public sealed partial class MultiEcuResponseFilter(IObdTransport inner) : IObdTransport, IDisposable
{
    [GeneratedRegex(@"^[0-9A-F]:", RegexOptions.IgnoreCase)]
    private static partial Regex FrameIndex();

    public IObdTransport Inner => inner;

    public bool IsConnected => inner.IsConnected;

    public Task Connect(CancellationToken ct = default) => inner.Connect(ct);

    public Task Disconnect() => inner.Disconnect();

    public async Task<string> Send(string command, CancellationToken ct = default)
    {
        var reply = await inner.Send(command, ct);
        var cmd = command.Trim().Replace(" ", "").ToUpperInvariant();
        if (cmd.StartsWith("AT"))
            return reply;
        var cleaned = Clean(reply);
        return cmd is "03" or "07" or "0A" ? MergeTroubleCodeReplies(cleaned) : cleaned;
    }

    /// <summary>
    /// Mode 03/07/0A answered by several modules, e.g. <c>43 00 ⏎ 43 00</c> (engine: no codes, CVT: no
    /// codes). Concatenated, the second module's echo byte and count are read as a code pair, and
    /// "43 00" decodes as the phantom code C0300 (47 00 → C0700 for pending). Each line is decoded
    /// separately here and the codes are merged into one CAN-format reply: echo, count, pairs.
    /// Pre-CAN or multi-frame replies are left untouched.
    /// </summary>
    public static string MergeTroubleCodeReplies(string reply)
    {
        var lines = reply.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2 || lines.Any(l => FrameIndex().IsMatch(l)))
            return reply;

        string? echo = null;
        var pairs = new List<string>();
        foreach (var line in lines)
        {
            var bytes = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (bytes.Length < 2 || bytes.Any(b => b.Length != 2))
                return reply;
            echo ??= bytes[0];
            if (!string.Equals(bytes[0], echo, StringComparison.OrdinalIgnoreCase))
                return reply;
            var payload = bytes.Skip(1).ToArray();
            if (payload.Length % 2 == 0)
                return reply;   // even payload = pre-CAN pairs without a count; not the case this fixes
            for (var i = 1; i + 1 < payload.Length; i += 2)
            {
                if (payload[i] == "00" && payload[i + 1] == "00")
                    continue;   // padding
                pairs.Add($"{payload[i]} {payload[i + 1]}");
            }
        }

        var distinct = pairs.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        return distinct.Length == 0
            ? $"{echo} 00"
            : $"{echo} {distinct.Length:X2} {string.Join(' ', distinct)}";
    }

    public static string Clean(string reply)
    {
        var lines = reply.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length < 2 || lines.Any(l => FrameIndex().IsMatch(l)))
            return reply;   // single line, or a multi-frame message: leave as is

        static bool IsNegative(string l) => l.StartsWith("7F", StringComparison.OrdinalIgnoreCase);
        static bool IsNoData(string l) => l.Contains("NO DATA", StringComparison.OrdinalIgnoreCase);
        static bool IsNoise(string l) => l.StartsWith("SEARCHING", StringComparison.OrdinalIgnoreCase) || l.StartsWith("BUS INIT", StringComparison.OrdinalIgnoreCase);

        var positive = lines.Where(l => !IsNegative(l) && !IsNoData(l) && !IsNoise(l)).ToArray();
        if (positive.Length == 0 || positive.Length == lines.Length)
            return reply;

        return string.Join('\r', positive);
    }

    public ValueTask DisposeAsync() => inner.DisposeAsync();

    public void Dispose() => (inner as IDisposable)?.Dispose();
}
