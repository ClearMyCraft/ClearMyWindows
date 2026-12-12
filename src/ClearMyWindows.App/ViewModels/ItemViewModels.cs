using System.Globalization;
using System.Windows.Media;
using ClearMyWindows.App.Themes;
using ClearMyWindows.Core.Diagnostics;
using ClearMyWindows.Core.History;
using ClearMyWindows.Core.Hygiene;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Updater;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.App.ViewModels;

public sealed class BentoCardViewModel : ObservableObject
{
    private bool _isActiveFilter;

    public required string Key { get; init; }
    public required string Title { get; init; }
    public required string FormattedBytes { get; init; }
    public required string ItemCountText { get; init; }
    public required string IconGlyph { get; init; }
    public required Brush AccentBrush { get; init; }
    public required Brush TileGlowBrush { get; init; }

    public bool IsActiveFilter
    {
        get => _isActiveFilter;
        set => SetProperty(ref _isActiveFilter, value);
    }
}

public sealed class SelectableScanItemViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;
    private bool _isSelected;

    public SelectableScanItemViewModel(ScanItem item, Action onSelectionChanged)
    {
        Item = item;
        _onSelectionChanged = onSelectionChanged;
        _isSelected = !item.IsReadOnly && item.IsSelectedByDefault;

        (Brush bg, Brush fg) = ResolveBadgeBrushes(item.SafetyLevel);
        BadgeBackground = bg;
        BadgeForeground = fg;
    }

    public ScanItem Item { get; }
    public string Title => Item.Title;
    public string Path => Item.Path;
    public string Subtitle => $"{Item.Subtitle} · Why safe: {Item.SafetyReason}";
    public string CategoryKey => Item.CategoryKey;
    public long SizeBytes => Item.SizeBytes;
    public string FormattedSize => ByteFormatter.Format(Item.SizeBytes);
    public bool CanToggle => !Item.IsReadOnly;
    public string? WarningBadge => Item.WarningBadge;
    public bool HasWarningBadge => !string.IsNullOrWhiteSpace(Item.WarningBadge);
    public Brush BadgeBackground { get; }
    public Brush BadgeForeground { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (Item.IsReadOnly)
            {
                return;
            }

            if (SetProperty(ref _isSelected, value))
            {
                _onSelectionChanged();
            }
        }
    }

    private static (Brush Background, Brush Foreground) ResolveBadgeBrushes(CleanupSafetyLevel level)
    {
        return level switch
        {
            CleanupSafetyLevel.WarningDirtyWorktree => (
                CreateBrush("#33F59E0B"),
                CreateBrush("#FCD34D")),
            CleanupSafetyLevel.ReadOnlyInsight => (
                CreateBrush("#2E38BDF8"),
                CreateBrush("#7DD3FC")),
            CleanupSafetyLevel.OptIn => (
                CreateBrush("#2EA855F7"),
                CreateBrush("#D8B4FE")),
            _ => (
                CreateBrush("#2610B981"),
                CreateBrush("#6EE7B7"))
        };
    }

    private static SolidColorBrush CreateBrush(string hex)
    {
        SolidColorBrush brush = new(SectionThemeCatalog.ColorFromHex(hex));
        brush.Freeze();
        return brush;
    }
}

public sealed class InstalledAppRowViewModel
{
    public InstalledAppRowViewModel(InstalledAppInfo app)
    {
        App = app;
    }

    public InstalledAppInfo App { get; }
    public string DisplayName => App.DisplayName;
    public string PublisherAndVersion => string.IsNullOrWhiteSpace(App.DisplayVersion)
        ? App.Publisher
        : $"{App.Publisher} · v{App.DisplayVersion}";
    public string HiveBadge => App.RegistryHiveName;
    public string FormattedSize => App.EstimatedSizeBytes > 0 ? ByteFormatter.Format(App.EstimatedSizeBytes) : "—";
    public string InstallLocationText => App.InstallLocation ?? "Managed Windows Installer package";
    public string Path => App.InstallLocation ?? App.DisplayName;
}

public sealed class SpaceLensRowViewModel
{
    public SpaceLensRowViewModel(SpaceLensNode node, long maxSiblingBytes)
    {
        Node = node;
        BarWidthPixels = maxSiblingBytes > 0
            ? Math.Max(8.0, 260.0 * ((double)node.SizeBytes / maxSiblingBytes))
            : 8.0;
    }

    public SpaceLensNode Node { get; }
    public string Name => Node.Name;
    public string Path => Node.FullPath;
    public string FormattedSize => ByteFormatter.Format(Node.SizeBytes);
    public string PercentText => $"{Node.ProportionOfParent * 100.0:0.0}%";
    public double BarWidthPixels { get; }
    public bool CanDrillIn => Node.IsDirectory && Node.Children.Count > 0;
    public string IconGlyph => Node.IsDirectory ? "\uE8B7" : "\uE7C3";
    public string MetaSubtitle => Node.IsDirectory
        ? $"{Node.FileCount:N0} files · {Node.DirectoryCount:N0} folders"
        : "File";
}

public sealed class StartupRowViewModel
{
    public StartupRowViewModel(StartupEntry entry)
    {
        Entry = entry;
        (ImpactBackground, ImpactForeground) = entry.ImpactLabel switch
        {
            "High" => (FreezeBrush("#33EF4444"), FreezeBrush("#FCA5A5")),
            "Medium" => (FreezeBrush("#33F59E0B"), FreezeBrush("#FCD34D")),
            _ => (FreezeBrush("#2E10B981"), FreezeBrush("#6EE7B7"))
        };
    }

    public StartupEntry Entry { get; }
    public string Name => Entry.Name;
    public string Command => Entry.Command;
    public string Path => Entry.Command;
    public string Source => Entry.Source;
    public string ImpactLabel => $"{Entry.ImpactLabel} impact";
    public Brush ImpactBackground { get; }
    public Brush ImpactForeground { get; }

    private static SolidColorBrush FreezeBrush(string hex)
    {
        SolidColorBrush b = new(SectionThemeCatalog.ColorFromHex(hex));
        b.Freeze();
        return b;
    }
}

public sealed class ProcessRowViewModel
{
    public ProcessRowViewModel(ProcessResourceInfo process, long maxWorkingSet)
    {
        Process = process;
        BarWidthPixels = maxWorkingSet > 0
            ? Math.Max(10.0, 180.0 * ((double)process.WorkingSetBytes / maxWorkingSet))
            : 10.0;
    }

    public ProcessResourceInfo Process { get; }
    public string ProcessName => Process.ProcessName;
    public string Subtitle => $"{Process.Description} · CPU {Process.TotalCpuTime.TotalMinutes:0.1}m";
    public string FormattedMemory => ByteFormatter.Format(Process.WorkingSetBytes);
    public double BarWidthPixels { get; }
}

public sealed class BrowserPushGrantRowViewModel : ObservableObject
{
    private readonly Action _onChanged;
    private bool _isSelected;

    public BrowserPushGrantRowViewModel(BrowserNotificationGrant grant, Action onChanged)
    {
        Grant = grant;
        _onChanged = onChanged;
        _isSelected = grant.IsSelectedByDefault;
        (RiskBadgeText, BadgeBackground, BadgeForeground) = grant.RiskLevel switch
        {
            BrowserPushRiskLevel.HighRiskScareware => ("Scareware / Spam", Freeze("#36EF4444"), Freeze("#FCA5A5")),
            BrowserPushRiskLevel.Suspicious => ("Suspicious", Freeze("#36F59E0B"), Freeze("#FCD34D")),
            BrowserPushRiskLevel.Trusted => ("Trusted · Keep", Freeze("#2810B981"), Freeze("#6EE7B7")),
            _ => ("Allowed", Freeze("#2694A3B8"), Freeze("#CBD5E1"))
        };
    }

    public BrowserNotificationGrant Grant { get; }
    public string Origin => Grant.Origin;
    public string BrowserAndProfile => $"{Grant.BrowserName} ({Grant.ProfileName})";
    public string ReasonSubtitle => string.Join(" · ", Grant.RiskReasons);
    public string RiskBadgeText { get; }
    public Brush BadgeBackground { get; }
    public Brush BadgeForeground { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                _onChanged();
            }
        }
    }

    private static SolidColorBrush Freeze(string hex)
    {
        SolidColorBrush b = new(SectionThemeCatalog.ColorFromHex(hex));
        b.Freeze();
        return b;
    }
}

public sealed class HygieneToggleRowViewModel : ObservableObject
{
    private readonly Action<HygieneToggleRowViewModel, bool> _onToggled;
    private bool _isDeNagEnabled;

    public HygieneToggleRowViewModel(HygieneToggleState state, Action<HygieneToggleRowViewModel, bool> onToggled)
    {
        State = state;
        _isDeNagEnabled = state.IsDeNagEnabled;
        _onToggled = onToggled;
    }

    public HygieneToggleState State { get; }
    public string Id => State.Id;
    public string Title => State.Title;
    public string Description => State.Description;

    public bool IsDeNagEnabled
    {
        get => _isDeNagEnabled;
        set
        {
            if (SetProperty(ref _isDeNagEnabled, value))
            {
                _onToggled(this, value);
            }
        }
    }
}

public sealed class ContextMenuGhostRowViewModel : ObservableObject
{
    private bool _isSelected = true;

    public ContextMenuGhostRowViewModel(ContextMenuGhostEntry entry)
    {
        Entry = entry;
    }

    public ContextMenuGhostEntry Entry { get; }
    public string MenuLabel => Entry.MenuLabel;
    public string MissingBinaryPath => Entry.MissingBinaryPath;
    public string Subtitle => $"{Entry.HandlerKind} · HKCU\\{Entry.RegistrySubKeyPath}";

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

public sealed class VhdxDiskRowViewModel
{
    public VhdxDiskRowViewModel(VhdxDiskEntry entry)
    {
        Entry = entry;
    }

    public VhdxDiskEntry Entry { get; }
    public string DisplayName => Entry.DisplayName;
    public string FilePath => Entry.FilePath;
    public string FormattedSize => ByteFormatter.Format(Entry.SizeOnDiskBytes);
    public string SourceBadge => Entry.SourceKind;
}

public sealed class DriverPackageRowViewModel : ObservableObject
{
    private bool _isSelected;

    public DriverPackageRowViewModel(DriverPackageEntry entry)
    {
        Entry = entry;
        _isSelected = entry.IsSelectedByDefault;
    }

    public DriverPackageEntry Entry { get; }
    public string Title => $"{Entry.ProviderName} · {Entry.ClassName} ({Entry.PublishedInfName})";
    public string Subtitle => string.IsNullOrEmpty(Entry.DriverVersion)
        ? $"{Entry.OriginalInfName} · {Entry.ProtectionReason}"
        : $"v{Entry.DriverVersion} · {Entry.OriginalInfName} · {Entry.ProtectionReason}";
    public string FormattedSize => Entry.SizeBytes > 0 ? ByteFormatter.Format(Entry.SizeBytes) : "System";
    public bool CanToggle => !Entry.IsProtectedLatest;
    public string StatusBadge => Entry.IsProtectedLatest ? "Locked · Latest" : "Superseded";

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (!Entry.IsProtectedLatest)
            {
                SetProperty(ref _isSelected, value);
            }
        }
    }
}

public sealed class DebloatRuleRowViewModel : ObservableObject
{
    private readonly Action<DebloatRuleRowViewModel, bool> _onToggled;
    private bool _isApplied;

    public DebloatRuleRowViewModel(DebloatRuleStatus status, Action<DebloatRuleRowViewModel, bool> onToggled)
    {
        Status = status;
        _isApplied = status.IsApplied;
        _onToggled = onToggled;
    }

    public DebloatRuleStatus Status { get; }
    public string Id => Status.Id;
    public string Title => Status.Title;
    public string RegistryLine => Status.RegistryDisplayPath;
    public string WhySafeLine => $"Why safe: {Status.SafetyReason}";
    public bool HasDrifted => Status.HasDriftedAfterUpdate;

    public bool IsApplied
    {
        get => _isApplied;
        set
        {
            if (SetProperty(ref _isApplied, value))
            {
                _onToggled(this, value);
            }
        }
    }
}

public sealed class SystemStoragePartRowViewModel
{
    public SystemStoragePartRowViewModel(SystemStorageBreakdownPart part)
    {
        Part = part;
    }

    public SystemStorageBreakdownPart Part { get; }
    public string Title => Part.Title;
    public string FormattedSize => ByteFormatter.Format(Part.SizeBytes);
    public string Explanation => $"{Part.PlainEnglishExplanation} → {Part.RecommendedAction}";
    public string KindBadge => Part.ManagementKind switch
    {
        SystemStorageManagementKind.OsManagedDoNotTouch => "OS-Managed",
        SystemStorageManagementKind.SafeToClean => "Safe Cache",
        _ => "Guided Action"
    };
}

public sealed class KnownBugRowViewModel
{
    public KnownBugRowViewModel(KnownStorageBugFinding bug)
    {
        Bug = bug;
    }

    public KnownStorageBugFinding Bug { get; }
    public string Title => Bug.Title;
    public string FormattedSize => ByteFormatter.Format(Bug.SizeBytes);
    public string Advice => $"{Bug.PlainEnglishDiagnosis} {Bug.SafeRemediationAdvice}";
}

public sealed class CleanupHistoryRowViewModel
{
    public CleanupHistoryRowViewModel(CleanupBatchRecord batch)
    {
        Batch = batch;
    }

    public CleanupBatchRecord Batch { get; }
    public string HeaderText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Batch.TimestampUtc:yyyy-MM-dd HH:mm} · {Batch.SourceSection}");
    public string FormattedSize => ByteFormatter.Format(Batch.ReclaimedBytes);
    public string Subtitle => $"{Batch.DeletedCount} items · {(Batch.SentToRecycleBin ? "Recycle Bin (restorable)" : "Direct")}";
}

public sealed class TrendDeltaRowViewModel
{
    public TrendDeltaRowViewModel(CategoryGrowthDelta delta)
    {
        Delta = delta;
    }

    public CategoryGrowthDelta Delta { get; }
    public string CategoryTitle => Delta.CategoryTitle;
    public string FormattedDelta => Delta.DeltaBytes >= 0
        ? $"+{ByteFormatter.Format(Delta.DeltaBytes)}"
        : $"-{ByteFormatter.Format(Math.Abs(Delta.DeltaBytes))}";
}

public sealed class WingetUpdateRowViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;
    private bool _isSelected;

    public WingetUpdateRowViewModel(WingetUpdateCandidate candidate, Action onSelectionChanged)
    {
        Candidate = candidate;
        _onSelectionChanged = onSelectionChanged;
        _isSelected = false;
    }

    public WingetUpdateCandidate Candidate { get; }
    public string Name => Candidate.Name;
    public string PackageId => Candidate.PackageId;
    public string VersionTransition => $"{Candidate.CurrentVersion} → {Candidate.AvailableVersion}";
    public string SourceBadge => Candidate.Source;
    public string WhySafeLine => $"Why safe: {Candidate.SafetyReason}";
    public string UpgradeCommand => Candidate.UpgradeCommand;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (SetProperty(ref _isSelected, value))
            {
                _onSelectionChanged();
            }
        }
    }
}
