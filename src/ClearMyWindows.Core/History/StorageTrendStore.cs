using System.Text.Json;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.History;

public sealed record StorageTrendSnapshot
{
    public required DateTimeOffset TimestampUtc { get; init; }
    public required long FreeDiskBytes { get; init; }
    public required long TotalDiskBytes { get; init; }
    public required Dictionary<string, long> CategoryBytes { get; init; }
}

public sealed record CategoryGrowthDelta(
    string CategoryTitle,
    long PreviousBytes,
    long CurrentBytes,
    long DeltaBytes);

public sealed record StorageTrendComparison(
    DateTimeOffset PreviousScanUtc,
    DateTimeOffset LatestScanUtc,
    long FreeDiskDeltaBytes,
    IReadOnlyList<CategoryGrowthDelta> CategoryDeltas);

/// <summary>
/// Persists scan & drive footprints across time in %LOCALAPPDATA%\ClearMyWindows\storage-trends.json
/// and computes "What Grew Since Last Scan" deltas per category and system free disk space.
/// </summary>
public sealed class StorageTrendStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly List<StorageTrendSnapshot> _snapshots = [];
    private readonly object _sync = new();

    public string StorageFilePath { get; }

    public StorageTrendStore(string? storageFilePath = null, EnvironmentPaths? paths = null)
    {
        EnvironmentPaths env = paths ?? new EnvironmentPaths();
        StorageFilePath = string.IsNullOrWhiteSpace(storageFilePath)
            ? Path.Combine(env.LocalAppData, "ClearMyWindows", "storage-trends.json")
            : storageFilePath;

        Load();
    }

    public IReadOnlyList<StorageTrendSnapshot> GetSnapshots()
    {
        lock (_sync)
        {
            return _snapshots.OrderBy(s => s.TimestampUtc).ToList();
        }
    }

    public void RecordSnapshot(
        long freeDiskBytes,
        long totalDiskBytes,
        IReadOnlyDictionary<string, long> categoryBytes,
        DateTimeOffset? timestampOverride = null)
    {
        StorageTrendSnapshot snap = new()
        {
            TimestampUtc = timestampOverride ?? DateTimeOffset.UtcNow,
            FreeDiskBytes = freeDiskBytes,
            TotalDiskBytes = totalDiskBytes,
            CategoryBytes = new Dictionary<string, long>(categoryBytes, StringComparer.OrdinalIgnoreCase)
        };

        lock (_sync)
        {
            _snapshots.Add(snap);
            if (_snapshots.Count > 120)
            {
                _snapshots.RemoveRange(0, _snapshots.Count - 120);
            }
        }

        Save();
    }

    public StorageTrendComparison? ComputeLatestGrowthComparison()
    {
        List<StorageTrendSnapshot> ordered;
        lock (_sync)
        {
            ordered = _snapshots.OrderBy(s => s.TimestampUtc).ToList();
        }

        if (ordered.Count < 2)
        {
            return null;
        }

        StorageTrendSnapshot prev = ordered[^2];
        StorageTrendSnapshot curr = ordered[^1];

        HashSet<string> allCategories = new(prev.CategoryBytes.Keys, StringComparer.OrdinalIgnoreCase);
        allCategories.UnionWith(curr.CategoryBytes.Keys);

        List<CategoryGrowthDelta> deltas = [];
        foreach (string cat in allCategories)
        {
            prev.CategoryBytes.TryGetValue(cat, out long pBytes);
            curr.CategoryBytes.TryGetValue(cat, out long cBytes);
            deltas.Add(new CategoryGrowthDelta(
                CategoryTitle: cat,
                PreviousBytes: pBytes,
                CurrentBytes: cBytes,
                DeltaBytes: cBytes - pBytes));
        }

        deltas.Sort((a, b) => b.DeltaBytes.CompareTo(a.DeltaBytes));

        return new StorageTrendComparison(
            PreviousScanUtc: prev.TimestampUtc,
            LatestScanUtc: curr.TimestampUtc,
            FreeDiskDeltaBytes: curr.FreeDiskBytes - prev.FreeDiskBytes,
            CategoryDeltas: deltas);
    }

    private void Load()
    {
        lock (_sync)
        {
            _snapshots.Clear();
            if (!File.Exists(StorageFilePath))
            {
                return;
            }

            try
            {
                string json = File.ReadAllText(StorageFilePath);
                List<StorageTrendSnapshot>? loaded = JsonSerializer.Deserialize<List<StorageTrendSnapshot>>(json, JsonOpts);
                if (loaded is not null)
                {
                    _snapshots.AddRange(loaded);
                }
            }
            catch
            {
            }
        }
    }

    private void Save()
    {
        List<StorageTrendSnapshot> copy;
        lock (_sync)
        {
            copy = _snapshots.ToList();
        }

        string? dir = Path.GetDirectoryName(StorageFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(StorageFilePath, JsonSerializer.Serialize(copy, JsonOpts));
    }
}
