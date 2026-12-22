using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.History;

public sealed record CleanedItemRecord(
    string Title,
    string Path,
    long SizeBytes,
    string CategoryKey,
    string SafetyReason);

public sealed record CleanupBatchRecord
{
    public required string BatchId { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string SourceSection { get; init; }
    public required bool SentToRecycleBin { get; init; }
    public required long ReclaimedBytes { get; init; }
    public required int DeletedCount { get; init; }
    public required string RestoreGuidance { get; init; }
    public required IReadOnlyList<CleanedItemRecord> Items { get; init; }
}

/// <summary>
/// Persists every cleanup batch (timestamp, section, items, exact paths, sizes, and restore guidance)
/// to %LOCALAPPDATA%\ClearMyWindows\cleanup-history.json and exports human-readable .txt audit logs.
/// </summary>
public sealed class CleanupHistoryStore
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly List<CleanupBatchRecord> _batches = [];
    private readonly object _sync = new();
    private readonly EnvironmentPaths _paths;

    public string StorageFilePath { get; }

    public CleanupHistoryStore(string? storageFilePath = null, EnvironmentPaths? paths = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        StorageFilePath = string.IsNullOrWhiteSpace(storageFilePath)
            ? Path.Combine(_paths.LocalAppData, "ClearMyWindows", "cleanup-history.json")
            : storageFilePath;

        Load();
    }

    public IReadOnlyList<CleanupBatchRecord> GetBatches()
    {
        lock (_sync)
        {
            return _batches
                .OrderByDescending(b => b.TimestampUtc)
                .ToList();
        }
    }

    public long TotalLifetimeReclaimedBytes
    {
        get
        {
            lock (_sync)
            {
                return _batches.Sum(b => b.ReclaimedBytes);
            }
        }
    }

    public CleanupBatchRecord RecordBatch(
        string sourceSection,
        IEnumerable<ScanItem> cleanedItems,
        CleanOperationResult result,
        DateTimeOffset? timestampOverride = null)
    {
        // Log what was removed, not what was asked for: files in use stay behind.
        List<CleanedItemRecord> records = (result.CleanedItems.Count > 0 ? result.CleanedItems : cleanedItems)
            .Select(i => new CleanedItemRecord(i.Title, i.Path, i.SizeBytes, i.CategoryKey, i.SafetyReason))
            .ToList();

        string restoreHint = result.UsedRecycleBin
            ? "Items were moved to the Windows Recycle Bin. Open Recycle Bin, right-click any item, and choose Restore."
            : $"Permanent removal selected. Profile/registry backups remain in {Path.Combine(_paths.LocalAppData, "ClearMyWindows", "Backups")}.";

        CleanupBatchRecord batch = new()
        {
            BatchId = Guid.NewGuid().ToString("N")[..12],
            TimestampUtc = timestampOverride ?? DateTimeOffset.UtcNow,
            SourceSection = sourceSection,
            SentToRecycleBin = result.UsedRecycleBin,
            ReclaimedBytes = result.ReclaimedBytes,
            DeletedCount = result.DeletedCount,
            RestoreGuidance = restoreHint,
            Items = records
        };

        lock (_sync)
        {
            _batches.Add(batch);
            // Keep latest 200 batches so history file stays compact
            if (_batches.Count > 200)
            {
                _batches.RemoveRange(0, _batches.Count - 200);
            }
        }

        Save();
        return batch;
    }

    public void ExportPlainTextLog(string outputFilePath)
    {
        IReadOnlyList<CleanupBatchRecord> snapshot = GetBatches();
        StringBuilder sb = new();
        sb.AppendLine("ClearMyWindows — Local Cleanup Audit & Restore Log");
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"Generated (UTC): {DateTimeOffset.UtcNow:yyyy-MM-dd HH:mm:ss}Z"));
        sb.AppendLine($"Total Batches:   {snapshot.Count}");
        sb.AppendLine($"Total Reclaimed: {ByteFormatter.Format(snapshot.Sum(b => b.ReclaimedBytes))}");
        sb.AppendLine($"Backups Folder:  {Path.Combine(_paths.LocalAppData, "ClearMyWindows", "Backups")}");
        sb.AppendLine(new string('=', 76));
        sb.AppendLine();

        foreach (CleanupBatchRecord batch in snapshot)
        {
            sb.AppendLine(string.Create(
                CultureInfo.InvariantCulture,
                $"[{batch.TimestampUtc:yyyy-MM-dd HH:mm:ss}Z] {batch.SourceSection} — {ByteFormatter.Format(batch.ReclaimedBytes)} ({batch.DeletedCount} items)"));
            sb.AppendLine($"  Mode:    {(batch.SentToRecycleBin ? "Windows Recycle Bin (FOF_ALLOWUNDO)" : "Direct deletion")}");
            sb.AppendLine($"  Restore: {batch.RestoreGuidance}");
            foreach (CleanedItemRecord item in batch.Items)
            {
                sb.AppendLine($"    - {ByteFormatter.Format(item.SizeBytes),10} | {item.Path}");
                sb.AppendLine($"                 Why safe: {item.SafetyReason}");
            }
            sb.AppendLine();
        }

        string? parent = Path.GetDirectoryName(outputFilePath);
        if (!string.IsNullOrWhiteSpace(parent))
        {
            Directory.CreateDirectory(parent);
        }

        File.WriteAllText(outputFilePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public bool OpenWindowsRecycleBin(bool isDemoMode = false)
    {
        if (isDemoMode)
        {
            return true;
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = SystemTools.Explorer,
                Arguments = "shell:RecycleBinFolder",
                UseShellExecute = true
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void Load()
    {
        lock (_sync)
        {
            _batches.Clear();
            if (!File.Exists(StorageFilePath))
            {
                return;
            }

            try
            {
                string json = File.ReadAllText(StorageFilePath);
                List<CleanupBatchRecord>? parsed = JsonSerializer.Deserialize<List<CleanupBatchRecord>>(json, JsonOpts);
                if (parsed is not null)
                {
                    _batches.AddRange(parsed);
                }
            }
            catch
            {
            }
        }
    }

    private void Save()
    {
        List<CleanupBatchRecord> copy;
        lock (_sync)
        {
            copy = _batches.ToList();
        }

        string? dir = Path.GetDirectoryName(StorageFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(StorageFilePath, JsonSerializer.Serialize(copy, JsonOpts));
    }
}
