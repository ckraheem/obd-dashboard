namespace OdbDashboard.Telemetry;

/// <summary>One timestamped reading.</summary>
public readonly record struct MetricSample(DateTimeOffset Time, double Value);

/// <summary>
/// Rolling, timestamped history per metric for real-time charts and sparklines. A metric is only
/// recorded on cycles where it was actually read, so slow-tier metrics have fewer, wider-spaced
/// samples — charts plot against time, not sample index, so that stays honest.
/// Thread-safe for one writer, many readers.
/// </summary>
public sealed class MetricHistory
{
    readonly int capacity;
    readonly Dictionary<MetricId, MetricSample[]> buffers = new();
    readonly Dictionary<MetricId, int> counts = new();
    readonly Dictionary<MetricId, int> heads = new();
    readonly Lock gate = new();

    /// <param name="capacity">Samples kept per metric. 900 ≈ 2½–3 minutes of fast-tier data.</param>
    public MetricHistory(int capacity = 900)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 2);
        this.capacity = capacity;
    }

    public int Capacity => capacity;

    public void Record(TelemetrySnapshot snapshot)
    {
        lock (gate)
        {
            foreach (var (id, value) in snapshot.Values)
            {
                if (!buffers.TryGetValue(id, out var buffer))
                {
                    buffer = new MetricSample[capacity];
                    buffers[id] = buffer;
                    counts[id] = 0;
                    heads[id] = 0;
                }
                var head = heads[id];
                buffer[head] = new MetricSample(snapshot.Timestamp, value);
                heads[id] = (head + 1) % capacity;
                counts[id] = Math.Min(counts[id] + 1, capacity);
            }
        }
    }

    /// <summary>Values only, oldest first (sparklines).</summary>
    public IReadOnlyList<double> Get(MetricId id) => GetSamples(id).Select(s => s.Value).ToArray();

    /// <summary>Timestamped samples, oldest first, optionally only those newer than <paramref name="since"/>.</summary>
    public IReadOnlyList<MetricSample> GetSamples(MetricId id, DateTimeOffset? since = null)
    {
        lock (gate)
        {
            if (!buffers.TryGetValue(id, out var buffer))
                return [];

            var count = counts[id];
            var start = (heads[id] - count + capacity) % capacity;
            var result = new List<MetricSample>(count);
            for (var i = 0; i < count; i++)
            {
                var sample = buffer[(start + i) % capacity];
                if (since is null || sample.Time >= since)
                    result.Add(sample);
            }
            return result;
        }
    }

    public void Clear()
    {
        lock (gate)
        {
            buffers.Clear();
            counts.Clear();
            heads.Clear();
        }
    }
}
