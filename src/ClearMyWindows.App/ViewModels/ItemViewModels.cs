using System.Globalization;
using System.Windows.Media;
using ClearMyWindows.App.Themes;
using ClearMyWindows.Core.Diagnostics;
using ClearMyWindows.Core.History;
using ClearMyWindows.Core.Hygiene;
using ClearMyWindows.Core.Localization;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Updater;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.App.ViewModels;

public sealed class BentoCardViewModel : ObservableObject
{
    private string _title = string.Empty;
    private string _formattedBytes = string.Empty;
    private string _itemCountText = string.Empty;
    private bool _isActiveFilter;

    public required string Key { get; init; }

    public required string Title
    {
        get => _title;
        set => SetProperty(ref _title, value);
    }

    public required string FormattedBytes
    {
        get => _formattedBytes;
        set => SetProperty(ref _formattedBytes, value);
    }

    public required string ItemCountText
    {
        get => _itemCountText;
        set => SetProperty(ref _itemCountText, value);
    }

    public required string IconGlyph { get; init; }
    public required Brush AccentBrush { get; init; }
    public required Brush TileGlowBrush { get; init; }

    public bool IsActiveFilter
    {
        get => _isActiveFilter;
        set => SetProperty(ref _isActiveFilter, value);
    }
}

public sealed record LocalizedScanItemCopy(
    string Title,
    string SubtitleCore,
    string? WarningBadge,
    string SafetyReason);

public sealed class SelectableScanItemViewModel : ObservableObject
{
    private readonly Action _onSelectionChanged;
    private readonly Func<AppLocalizer, LocalizedScanItemCopy>? _customLocalizer;
    private bool _isSelected;

    public SelectableScanItemViewModel(
        ScanItem item,
        Action onSelectionChanged,
        Func<AppLocalizer, LocalizedScanItemCopy>? customLocalizer = null)
    {
        Item = item;
        _onSelectionChanged = onSelectionChanged;
        _customLocalizer = customLocalizer;
        _isSelected = !item.IsReadOnly && item.IsSelectedByDefault;

        (Brush bg, Brush fg) = ResolveBadgeBrushes(item.SafetyLevel);
        BadgeBackground = bg;
        BadgeForeground = fg;
    }

    public ScanItem Item { get; }

    public string Title => _customLocalizer is not null
        ? _customLocalizer(AppLocalizer.Instance).Title
        : AppLocalizer.Instance.LocalizeItemTitle(Item.Title);

    public string Path => Item.Path;

    public string Subtitle
    {
        get
        {
            AppLocalizer loc = AppLocalizer.Instance;
            if (_customLocalizer is not null)
            {
                LocalizedScanItemCopy copy = _customLocalizer(loc);
                return $"{copy.SubtitleCore} · {loc["WhySafe_Prefix"]}: {copy.SafetyReason}";
            }

            return $"{Item.Subtitle} · {loc["WhySafe_Prefix"]}: {loc.LocalizeSafetyReason(Item.SafetyReason)}";
        }
    }

    public string CategoryKey => Item.CategoryKey;
    public long SizeBytes => Item.SizeBytes;
    public string FormattedSize => ByteFormatter.Format(Item.SizeBytes);
    public bool CanToggle => !Item.IsReadOnly;

    public string? WarningBadge => _customLocalizer is not null
        ? _customLocalizer(AppLocalizer.Instance).WarningBadge
        : AppLocalizer.Instance.LocalizeWarningBadge(Item.WarningBadge);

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

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(WarningBadge));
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

public sealed class InstalledAppRowViewModel : ObservableObject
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
    public string InstallLocationText => App.InstallLocation ?? AppLocalizer.Instance["Apps_ManagedInstallerPackage"];
    public string Path => App.InstallLocation ?? App.DisplayName;

    public void RefreshLocalizedText() => OnPropertyChanged(nameof(InstallLocationText));
}

public sealed class SpaceLensRowViewModel : ObservableObject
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
        ? AppLocalizer.Instance.Format("SpaceLens_FolderCountsFormat", Node.FileCount, Node.DirectoryCount)
        : AppLocalizer.Instance["SpaceLens_FileLabel"];

    public void RefreshLocalizedText() => OnPropertyChanged(nameof(MetaSubtitle));
}

public sealed class StartupRowViewModel : ObservableObject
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
    public string Source => Entry.Source.Equals("Startup Folder", StringComparison.OrdinalIgnoreCase)
        ? AppLocalizer.Instance["Perf_SourceStartupFolder"]
        : Entry.Source;

    public string ImpactLabel => Entry.ImpactLabel switch
    {
        "High" => AppLocalizer.Instance["Perf_ImpactHigh"],
        "Medium" => AppLocalizer.Instance["Perf_ImpactMedium"],
        _ => AppLocalizer.Instance["Perf_ImpactLow"]
    };

    public Brush ImpactBackground { get; }
    public Brush ImpactForeground { get; }

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Source));
        OnPropertyChanged(nameof(ImpactLabel));
    }

    private static SolidColorBrush FreezeBrush(string hex)
    {
        SolidColorBrush b = new(SectionThemeCatalog.ColorFromHex(hex));
        b.Freeze();
        return b;
    }
}

public sealed class ProcessRowViewModel : ObservableObject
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
        (BadgeBackground, BadgeForeground) = grant.RiskLevel switch
        {
            BrowserPushRiskLevel.HighRiskScareware => (Freeze("#36EF4444"), Freeze("#FCA5A5")),
            BrowserPushRiskLevel.Suspicious => (Freeze("#36F59E0B"), Freeze("#FCD34D")),
            BrowserPushRiskLevel.Trusted => (Freeze("#2810B981"), Freeze("#6EE7B7")),
            _ => (Freeze("#2694A3B8"), Freeze("#CBD5E1"))
        };
    }

    public BrowserNotificationGrant Grant { get; }
    public string Origin => Grant.Origin;
    public string BrowserAndProfile => $"{Grant.BrowserName} ({Grant.ProfileName})";
    public string ReasonSubtitle => string.Join(" · ", Grant.RiskReasons);

    public string RiskBadgeText => Grant.RiskLevel switch
    {
        BrowserPushRiskLevel.HighRiskScareware => AppLocalizer.Instance["PushRisk_Scareware"],
        BrowserPushRiskLevel.Suspicious => AppLocalizer.Instance["PushRisk_Suspicious"],
        BrowserPushRiskLevel.Trusted => AppLocalizer.Instance["PushRisk_Trusted"],
        _ => AppLocalizer.Instance["PushRisk_Allowed"]
    };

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

    public void RefreshLocalizedText() => OnPropertyChanged(nameof(RiskBadgeText));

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

public sealed class VhdxDiskRowViewModel : ObservableObject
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

    public string Subtitle
    {
        get
        {
            string localizedReason = LocalizeDriverProtectionReason(AppLocalizer.Instance);
            return string.IsNullOrEmpty(Entry.DriverVersion)
                ? $"{Entry.OriginalInfName} · {localizedReason}"
                : $"v{Entry.DriverVersion} · {Entry.OriginalInfName} · {localizedReason}";
        }
    }

    public string FormattedSize => Entry.SizeBytes > 0
        ? ByteFormatter.Format(Entry.SizeBytes)
        : AppLocalizer.Instance["Sys_DriverSizeSystem"];

    public bool CanToggle => !Entry.IsProtectedLatest;

    public string StatusBadge => Entry.IsProtectedLatest
        ? AppLocalizer.Instance["Sys_DriverBadgeLocked"]
        : AppLocalizer.Instance["Sys_DriverBadgeSuperseded"];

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

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(FormattedSize));
        OnPropertyChanged(nameof(StatusBadge));
    }

    private string LocalizeDriverProtectionReason(AppLocalizer loc)
    {
        if (!Entry.IsProtectedLatest)
        {
            return loc["Sys_DriverReasonSuperseded"];
        }

        if (Entry.ProtectionReason.Equals("Protected Microsoft system driver", StringComparison.OrdinalIgnoreCase))
        {
            return loc["Sys_DriverReasonMicrosoft"];
        }

        if (Entry.ProtectionReason.Equals("Latest installed version for this driver INF", StringComparison.OrdinalIgnoreCase))
        {
            return loc["Sys_DriverReasonLatestInf"];
        }

        return loc.Format("Sys_DriverReasonLatestLockedFormat", Entry.ProviderName, Entry.ClassName);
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
    private DebloatRuleStatus Localized => WindowsDebloatManager.LocalizeRuleStatus(Status, AppLocalizer.Instance);

    public string Id => Status.Id;
    public string Title => Localized.Title;
    public string Description => Localized.Description;
    public string RegistryLine => Status.RegistryDisplayPath;
    public string WhySafeLine => $"{AppLocalizer.Instance["WhySafe_Prefix"]}: {Localized.SafetyReason}";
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

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Description));
        OnPropertyChanged(nameof(WhySafeLine));
    }
}

public sealed class SystemStoragePartRowViewModel : ObservableObject
{
    public SystemStoragePartRowViewModel(SystemStorageBreakdownPart part)
    {
        Part = part;
    }

    public SystemStorageBreakdownPart Part { get; }
    private SystemStorageBreakdownPart Localized => SystemDataExplainer.LocalizePart(Part, AppLocalizer.Instance);

    public string Title => Localized.Title;
    public string FormattedSize => ByteFormatter.Format(Part.SizeBytes);
    public string Explanation => $"{Localized.PlainEnglishExplanation} → {Localized.RecommendedAction}";

    public string KindBadge => Part.ManagementKind switch
    {
        SystemStorageManagementKind.OsManagedDoNotTouch => AppLocalizer.Instance["Sys_KindOsManaged"],
        SystemStorageManagementKind.SafeToClean => AppLocalizer.Instance["Sys_KindSafeCache"],
        _ => AppLocalizer.Instance["Sys_KindGuidedAction"]
    };

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Explanation));
        OnPropertyChanged(nameof(KindBadge));
    }
}

public sealed class KnownBugRowViewModel : ObservableObject
{
    public KnownBugRowViewModel(KnownStorageBugFinding bug)
    {
        Bug = bug;
    }

    public KnownStorageBugFinding Bug { get; }
    private KnownStorageBugFinding Localized => SystemDataExplainer.LocalizeBug(Bug, AppLocalizer.Instance);

    public string Title => Localized.Title;
    public string FormattedSize => ByteFormatter.Format(Bug.SizeBytes);
    public string Advice => $"{Localized.PlainEnglishDiagnosis} {Localized.SafeRemediationAdvice}";

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Advice));
    }
}

public sealed class CleanupHistoryRowViewModel : ObservableObject
{
    public CleanupHistoryRowViewModel(CleanupBatchRecord batch)
    {
        Batch = batch;
    }

    public CleanupBatchRecord Batch { get; }

    public string HeaderText => string.Create(
        CultureInfo.InvariantCulture,
        $"{Batch.TimestampUtc:yyyy-MM-dd HH:mm} · {AppLocalizer.Instance.LocalizeSectionName(Batch.SourceSection)}");

    public string FormattedSize => ByteFormatter.Format(Batch.ReclaimedBytes);

    public string Subtitle
    {
        get
        {
            AppLocalizer loc = AppLocalizer.Instance;
            string mode = Batch.SentToRecycleBin ? loc["Sys_HistoryModeRecycleBin"] : loc["Sys_HistoryModeDirect"];
            return loc.Format("Sys_HistoryRowSubFormat", Batch.DeletedCount, mode);
        }
    }

    public void RefreshLocalizedText()
    {
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(Subtitle));
    }
}

public sealed class TrendDeltaRowViewModel : ObservableObject
{
    public TrendDeltaRowViewModel(CategoryGrowthDelta delta)
    {
        Delta = delta;
    }

    public CategoryGrowthDelta Delta { get; }
    public string CategoryTitle => AppLocalizer.Instance.LocalizeCategoryTitle(Delta.CategoryTitle, Delta.CategoryTitle);
    public string FormattedDelta => Delta.DeltaBytes >= 0
        ? $"+{ByteFormatter.Format(Delta.DeltaBytes)}"
        : $"-{ByteFormatter.Format(Math.Abs(Delta.DeltaBytes))}";

    public void RefreshLocalizedText() => OnPropertyChanged(nameof(CategoryTitle));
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
    public string WhySafeLine => $"{AppLocalizer.Instance["WhySafe_Prefix"]}: {AppLocalizer.Instance.LocalizeSafetyReason(Candidate.SafetyReason)}";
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

    public void RefreshLocalizedText() => OnPropertyChanged(nameof(WhySafeLine));
}
