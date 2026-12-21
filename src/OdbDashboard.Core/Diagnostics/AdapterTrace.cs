using System.Text;
using Shiny.Obd;

namespace OdbDashboard.Diagnostics;

public enum TraceKind
{
    /// <summary>App → adapter.</summary>
    Sent,
    /// <summary>Adapter → app (raw ELM327 text).</summary>
    Received,
    /// <summary>Timeout, disconnect or other failure on the link.</summary>
    Error,
    /// <summary>Connection lifecycle notes from the app.</summary>
    Info
}

public sealed record TraceEntry(DateTimeOffset Time, TraceKind Kind, string Text)
{
    public string Arrow => Kind switch
    {
        TraceKind.Sent => "→",
        TraceKind.Received => "←",
        TraceKind.Error => "✕",
        _ => "·"
    };

    public override string ToString() => $"{Time:HH:mm:ss.fff} {Arrow} {Text}";
}

/// <summary>
/// Rolling log of the raw conversation with the adapter: every command sent and the exact text the
/// adapter answered (e.g. "41 0C 1A F8", "NO DATA", "UNABLE TO CONNECT", "?"). This is what tells a
/// silent car apart from a silent adapter, and it can be copied out of the app for support.
/// </summary>
public sealed class AdapterTrace(int capacity = 300)
{
    readonly Queue<TraceEntry> entries = new();
    readonly Queue<TraceEntry> notes = new();
    readonly Lock gate = new();

    /// <summary>
    /// Info and error lines (connect steps, supported PIDs, dropped readings, crashes) are also kept
    /// here, so the raw traffic scrolling past cannot push them out of an exported log.
    /// </summary>
    public IReadOnlyList<TraceEntry> Notes()
    {
        lock (gate)
            return notes.ToArray();
    }

    public event EventHandler<TraceEntry>? EntryAdded;

    public void Add(TraceKind kind, string text)
    {
        var entry = new TraceEntry(DateTimeOffset.Now, kind, Clean(text));
        lock (gate)
        {
            entries.Enqueue(entry);
            while (entries.Count > capacity)
                entries.Dequeue();
            if (kind is TraceKind.Info or TraceKind.Error)
            {
                notes.Enqueue(entry);
                while (notes.Count > 60)
                    notes.Dequeue();
            }
        }
        EntryAdded?.Invoke(this, entry);
    }

    public IReadOnlyList<TraceEntry> Snapshot()
    {
        lock (gate)
            return entries.ToArray();
    }

    public void Clear()
    {
        lock (gate)
        {
            entries.Clear();
            notes.Clear();
        }
    }

    /// <summary>The whole log as plain text, newest last — for "Copy log".</summary>
    public string Export()
    {
        var sb = new StringBuilder();
        sb.AppendLine("== Summary (connect steps, supported PIDs, dropped readings, errors) ==");
        foreach (var e in Notes())
            sb.AppendLine(e.ToString());
        sb.AppendLine();
        sb.AppendLine("== Recent adapter traffic ==");
        foreach (var e in Snapshot())
            sb.AppendLine(e.ToString());
        return sb.ToString();
    }

    /// <summary>The adapter's last reply that was not data — usually the reason a connection failed.</summary>
    public string? LastAdapterComplaint()
    {
        foreach (var e in Snapshot().Reverse())
        {
            if (e.Kind == TraceKind.Error)
                return e.Text;
            if (e.Kind == TraceKind.Received && LooksLikeComplaint(e.Text))
                return e.Text;
        }
        return null;
    }

    static bool LooksLikeComplaint(string reply)
    {
        var r = reply.ToUpperInvariant();
        return r.Contains("UNABLE TO CONNECT") || r.Contains("NO DATA") || r.Contains("ERROR") ||
               r.Contains("STOPPED") || r.Contains("CAN ERROR") || r.Contains("BUS INIT") ||
               r.Contains("BUFFER FULL") || r.Contains("LV RESET") || r.Trim() == "?";
    }

    static string Clean(string text) => text.Replace("\r", " ⏎ ").Replace("\n", " ").Trim();
}

/// <summary>Wraps any Shiny.Obd transport and records the raw exchange into an <see cref="AdapterTrace"/>.</summary>
public sealed class TracingObdTransport(IObdTransport inner, AdapterTrace trace) : IObdTransport, IDisposable
{
    public IObdTransport Inner => inner;

    public bool IsConnected => inner.IsConnected;

    public async Task Connect(CancellationToken ct = default)
    {
        trace.Add(TraceKind.Info, "Opening link to adapter…");
        try
        {
            await inner.Connect(ct);
            trace.Add(TraceKind.Info, "Link open");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            trace.Add(TraceKind.Error, $"Link failed: {ex.Message}");
            throw;
        }
    }

    public async Task Disconnect()
    {
        trace.Add(TraceKind.Info, "Closing link");
        await inner.Disconnect();
    }

    public async Task<string> Send(string command, CancellationToken ct = default)
    {
        trace.Add(TraceKind.Sent, command);
        try
        {
            var reply = await inner.Send(command, ct);
            trace.Add(TraceKind.Received, string.IsNullOrWhiteSpace(reply) ? "(empty)" : reply);
            return reply;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            trace.Add(TraceKind.Error, ex is ObdTimeoutException t
                ? $"No reply to '{t.Command}' within {t.Timeout.TotalSeconds:0.#} s"
                : ex.Message);
            throw;
        }
    }

    public ValueTask DisposeAsync() => inner.DisposeAsync();

    public void Dispose() => (inner as IDisposable)?.Dispose();
}
