using ClearMyWindows.Core.Localization;

namespace ClearMyWindows.Core.Models;

public enum ToolSection
{
    SmartCare,
    AITools,
    ShieldPrivacy,
    Applications,
    SpaceLens,
    MyClutter,
    Performance,
    Assistant
}

public enum CleanupSafetyLevel
{
    Safe,
    OptIn,
    WarningDirtyWorktree,
    ReadOnlyInsight
}

public sealed record ScanItem
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Path { get; init; }
    public required long SizeBytes { get; init; }
    public required string CategoryKey { get; init; }
    public string Subtitle { get; init; } = string.Empty;
    public CleanupSafetyLevel SafetyLevel { get; init; } = CleanupSafetyLevel.Safe;
    /// <summary>A scanner has to say so when an item may be selected before the person has looked at it.</summary>
    public bool IsSelectedByDefault { get; init; }

    public string? WarningBadge { get; init; }
    public string SafetyReason { get; init; } = "Rebuildable cache or temporary file — regenerates automatically when needed.";
    public DateTimeOffset? LastModified { get; init; }

    /// <summary>The folder itself stays. Only what is inside goes, one entry at a time.</summary>
    public bool KeepsFolder { get; init; }

    /// <summary>With <see cref="KeepsFolder"/>, leaves entries alone that were touched more recently.</summary>
    public TimeSpan? OnlyOlderThan { get; init; }

    public bool IsReadOnly => SafetyLevel == CleanupSafetyLevel.ReadOnlyInsight;
}

public sealed record ScanCategoryGroup
{
    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required string AccentHex { get; init; }
    public required string IconGlyph { get; init; }
    public string SafetySummary { get; init; } = "Safe to move to the Windows Recycle Bin.";
    public required IReadOnlyList<ScanItem> Items { get; init; }

    public long ReclaimableBytes => Items.Where(i => !i.IsReadOnly).Sum(i => i.SizeBytes);
    public long DefaultSelectedBytes => Items.Where(i => !i.IsReadOnly && i.IsSelectedByDefault).Sum(i => i.SizeBytes);
    public long ReadOnlyBytes => Items.Where(i => i.IsReadOnly).Sum(i => i.SizeBytes);

    public string GetLocalizedTitle(AppLocalizer localizer) =>
        localizer.LocalizeCategoryTitle(Key, Title);

    public string GetLocalizedDescription(AppLocalizer localizer) =>
        localizer.LocalizeCategoryDescription(Key, Description);
}

public sealed record ScanReport
{
    public required ToolSection Section { get; init; }
    public required IReadOnlyList<ScanCategoryGroup> Groups { get; init; }
    public TimeSpan Duration { get; init; }
    public int ScannedLocations { get; init; }
    public bool IsDemo { get; init; }

    public IReadOnlyList<ScanItem> AllItems => Groups.SelectMany(g => g.Items).ToList();
    public long TotalReclaimableBytes => Groups.Sum(g => g.ReclaimableBytes);
    public long DefaultSelectedBytes => Groups.Sum(g => g.DefaultSelectedBytes);
    public long TotalInspectOnlyBytes => Groups.Sum(g => g.ReadOnlyBytes);
}

public sealed record InstalledAppInfo
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public string Publisher { get; init; } = "Unknown Publisher";
    public string DisplayVersion { get; init; } = string.Empty;
    public long EstimatedSizeBytes { get; init; }
    public string? InstallLocation { get; init; }
    public string? UninstallString { get; init; }
    public string? QuietUninstallString { get; init; }
    public string RegistryHiveName { get; init; } = "HKLM";
    public DateTimeOffset? InstallDate { get; init; }
}

public sealed record OrphanedAppDataItem
{
    public required string FolderName { get; init; }
    public required string FullPath { get; init; }
    public required string Scope { get; init; } // "Roaming" or "Local"
    public required long SizeBytes { get; init; }
    public DateTimeOffset? LastModified { get; init; }

    /// <summary>
    /// The row for the checklist. It is never selected in advance: that no installed program has a similar name is
    /// a guess, and the folder may hold game saves or the data of a portable or Store app.
    /// </summary>
    public ScanItem ToScanItem(string title, string subtitle, string badge) => new()
    {
        Id = $"orphan-{Scope}-{FolderName}",
        Title = title,
        Path = FullPath,
        SizeBytes = SizeBytes,
        CategoryKey = "orphans",
        Subtitle = subtitle,
        SafetyLevel = CleanupSafetyLevel.OptIn,
        IsSelectedByDefault = false,
        WarningBadge = badge,
        SafetyReason = "No installed program has a name like this folder. It may still hold game saves or data of a portable app, so look before you select it.",
        LastModified = LastModified
    };
}

public sealed record ApplicationsReport
{
    public required IReadOnlyList<InstalledAppInfo> InstalledApps { get; init; }
    public required IReadOnlyList<OrphanedAppDataItem> OrphanedLeftovers { get; init; }
    public TimeSpan Duration { get; init; }
    public bool IsDemo { get; init; }

    public long TotalInstalledBytes => InstalledApps.Sum(a => a.EstimatedSizeBytes);
    public long TotalOrphanedBytes => OrphanedLeftovers.Sum(o => o.SizeBytes);
}

public sealed class SpaceLensNode
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public long SizeBytes { get; set; }
    public long OwnFilesBytes { get; set; }
    public int FileCount { get; set; }
    public int DirectoryCount { get; set; }
    public bool IsDirectory { get; init; } = true;
    public double ProportionOfParent { get; set; } = 1.0;
    public List<SpaceLensNode> Children { get; init; } = [];
}

public sealed record StartupEntry
{
    public required string Name { get; init; }
    public required string Command { get; init; }
    public required string Source { get; init; } // "HKCU Run", "HKLM Run", "Startup Folder"
    public required string ImpactLabel { get; init; } // "High", "Medium", "Low"
    public bool IsEnabled { get; init; } = true;
}

public sealed record ProcessResourceInfo
{
    public required int ProcessId { get; init; }
    public required string ProcessName { get; init; }
    public required long WorkingSetBytes { get; init; }
    public TimeSpan TotalCpuTime { get; init; }
    public string Description { get; init; } = string.Empty;
}

public sealed record SystemHealthSnapshot
{
    public double CpuLoadPercent { get; init; }
    public long UsedMemoryBytes { get; init; }
    public long TotalMemoryBytes { get; init; }
    public long FreeDiskBytes { get; init; }
    public long TotalDiskBytes { get; init; }
    public string SystemDriveName { get; init; } = "C:";
}

public sealed record PerformanceReport
{
    public required IReadOnlyList<StartupEntry> StartupEntries { get; init; }
    public required IReadOnlyList<ProcessResourceInfo> TopProcesses { get; init; }
    public required SystemHealthSnapshot SystemHealth { get; init; }
    public TimeSpan Duration { get; init; }
    public bool IsDemo { get; init; }
}

public sealed record CleanOperationResult
{
    public int DeletedCount { get; init; }
    public long ReclaimedBytes { get; init; }
    public int SkippedProtectedCount { get; init; }
    public int SkippedExcludedCount { get; init; }
    public int SkippedLockedCount { get; init; }
    public bool UsedRecycleBin { get; init; }
    public bool WasDemoNoOp { get; init; }

    /// <summary>What was really removed, with the size that was really removed.</summary>
    public IReadOnlyList<ScanItem> CleanedItems { get; init; } = [];
    public IReadOnlyList<string> Errors { get; init; } = [];
}
