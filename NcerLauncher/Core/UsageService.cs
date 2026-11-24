using System.Text.Json;

namespace NcerLauncher.Core;

public sealed record UsageEntry(double Score, DateTimeOffset ScoreUpdatedUtc, DateTimeOffset LastLaunchUtc);
public sealed class UsageDocument
{
    public int Version { get; set; } = 1;
    public DateTimeOffset HistoryStartedUtc { get; set; }
    public Dictionary<string, UsageEntry> Entries { get; set; } = [];
}
public sealed record UsageSnapshot(DateTimeOffset HistoryStartedUtc, DateTimeOffset Now, IReadOnlyDictionary<string, UsageEntry> Entries)
{
    public double Score(string id) => Entries.TryGetValue(id, out var e) ? Decay(e.Score, e.ScoreUpdatedUtc, Now) : 0;
    public static double Decay(double score, DateTimeOffset updated, DateTimeOffset now) => score * Math.Pow(2, -Math.Max(0, (now - updated).TotalDays) / 14);
}

public sealed class UsageService
{
    private readonly object gate = new();
    private readonly SemaphoreSlim writer = new(1);
    private readonly string path;
    private readonly TimeProvider clock;
    private UsageDocument document;
    private CancellationTokenSource? debounce;
    private long revision, savedRevision;
    public string? LastError { get; private set; }
    public UsageService(string? directory = null, TimeProvider? clock = null)
    {
        this.clock = clock ?? TimeProvider.System;
        path = Path.Combine(directory ?? StateStore.DataDirectory, "usage.json");
        document = new() { HistoryStartedUtc = this.clock.GetUtcNow() };
        foreach (string candidate in new[] { path, path + ".bak" })
        {
            if (!File.Exists(candidate)) continue;
            try
            {
                var loaded = JsonSerializer.Deserialize<UsageDocument>(File.ReadAllText(candidate));
                if (loaded is null || loaded.Version != 1 || loaded.HistoryStartedUtc == default || loaded.Entries is null || loaded.Entries.Values.Any(e => e is null || !double.IsFinite(e.Score) || e.Score < 0 || e.ScoreUpdatedUtc == default || e.LastLaunchUtc == default)) throw new JsonException("Invalid usage history.");
                document = loaded;
                if (candidate != path) { revision = 1; LastError = "UsageRecovered"; }
                return;
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { LastError = "UsageRestarted"; }
        }
        revision = 1;
        _ = FlushAsync(); // Persist the initial/recovery epoch even before the first recorded launch.
    }
    public UsageSnapshot Snapshot()
    {
        lock (gate) return new(document.HistoryStartedUtc, clock.GetUtcNow(), new Dictionary<string, UsageEntry>(document.Entries));
    }
    public void RecordLaunch(string id)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            document.Entries.TryGetValue(id, out var old);
            bool count = old is null || now - old.ScoreUpdatedUtc >= TimeSpan.FromSeconds(60);
            document.Entries[id] = count ? new((old is null ? 0 : UsageSnapshot.Decay(old.Score, old.ScoreUpdatedUtc, now)) + 1, now, now) : old! with { LastLaunchUtc = now };
            ++revision;
            debounce?.Cancel(); debounce?.Dispose(); debounce = new();
            _ = SaveAfterDelayAsync(debounce.Token);
        }
    }
    private async Task SaveAfterDelayAsync(CancellationToken token)
    {
        try { await Task.Delay(1000, token).ConfigureAwait(false); await FlushAsync().ConfigureAwait(false); } catch (OperationCanceledException) { }
    }
    public async Task FlushAsync()
    {
        lock (gate) debounce?.Cancel();
        await writer.WaitAsync().ConfigureAwait(false);
        try
        {
            string json; long current;
            lock (gate)
            {
                if (revision == savedRevision) return;
                current = revision; json = JsonSerializer.Serialize(document);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path + ".tmp", json).ConfigureAwait(false);
            if (File.Exists(path))
            {
                try { var previous = JsonSerializer.Deserialize<UsageDocument>(await File.ReadAllTextAsync(path).ConfigureAwait(false)); if (previous?.Version == 1 && previous.HistoryStartedUtc != default && previous.Entries is not null && previous.Entries.Values.All(e => e is not null && double.IsFinite(e.Score) && e.Score >= 0 && e.ScoreUpdatedUtc != default && e.LastLaunchUtc != default)) File.Copy(path, path + ".bak", true); }
                catch (JsonException) { }
            }
            File.Move(path + ".tmp", path, true);
            lock (gate) savedRevision = current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.TraceError("Usage save failed: {0}", ex); LastError = "UsageSaveFailed"; }
        finally { writer.Release(); }
    }
}
