using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ClearMyWindows.App.Themes;
using ClearMyWindows.Core.Automation;
using ClearMyWindows.Core.Cleaning;
using ClearMyWindows.Core.Demo;
using ClearMyWindows.Core.Diagnostics;
using ClearMyWindows.Core.History;
using ClearMyWindows.Core.Hygiene;
using ClearMyWindows.Core.Integration;
using ClearMyWindows.Core.Localization;
using ClearMyWindows.Core.Media;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Privacy;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Updater;
using ClearMyWindows.Core.Utilities;
using ClearMyWindows.Core.VirtualDisks;

namespace ClearMyWindows.App.ViewModels;

public enum SectionViewStage
{
    Hero,
    Scanning,
    Results
}

public sealed class MainViewModel : ObservableObject
{
    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore _exclusionStore;
    private readonly JunkScanner _junkScanner;
    private readonly AIToolsScanner _aiToolsScanner;
    private readonly AppUninstallerScanner _appScanner;
    private readonly SpaceLensScanner _spaceLensScanner;
    private readonly ClutterScanner _clutterScanner;
    private readonly StartupScanner _startupScanner;
    private readonly BrowserPushScanner _browserPushScanner;
    private readonly WindowsHygieneManager _hygieneManager;
    private readonly WindowsDebloatManager _debloatManager;
    private readonly CleanupHistoryStore _historyStore;
    private readonly StorageTrendStore _trendStore;
    private readonly SystemDataExplainer _systemExplainer;
    private readonly TaskSchedulerManager _schedulerManager;
    private readonly ExplorerIntegrationManager _explorerIntegration;
    private readonly UninstallLeftoverSnapshotTracker _leftoverSnapshotTracker;
    private readonly WingetUpdaterManager _wingetUpdater;
    private readonly MediaSqueezer _mediaSqueezer;
    private readonly VhdxCompactor _vhdxCompactor;
    private readonly DriverStoreScanner _driverStoreScanner;
    private readonly PrivacyScrubber _privacyScrubber;
    private readonly RecycleBinCleaner _cleaner;

    private readonly Dictionary<ToolSection, ScanReport> _cachedScanReports = [];
    private readonly Stack<SpaceLensNode> _spaceLensHistory = [];
    private readonly List<SelectableScanItemViewModel> _allCurrentChecklistItems = [];
    private readonly List<InstalledAppRowViewModel> _allInstalledApps = [];

    private ApplicationsReport? _cachedAppsReport;
    private SpaceLensNode? _cachedSpaceLensRoot;
    private SpaceLensNode? _currentSpaceLensNode;
    private PerformanceReport? _cachedPerformanceReport;
    private ShieldPrivacyReport? _cachedShieldPrivacyReport;
    private DriverStoreReport? _cachedDriverStoreReport;
    private CancellationTokenSource? _scanCts;

    private ToolSection _currentSection = ToolSection.SmartCare;
    private SectionViewStage _currentStage = SectionViewStage.Hero;
    private string _scanningPathSubtitle = @"Initializing local Windows scanner…";
    private string _searchQuery = string.Empty;
    private string? _activeCategoryFilter;
    private bool _useRecycleBin = true;
    private string _headlineNumber = "0";
    private string _headlineUnit = "B";
    private string _headlineSuffix = "ready to scan";
    private string _headlineDetail = string.Empty;
    private string _selectedSummaryText = "No items selected";
    private string _cleanButtonText = "Clean";
    private string? _statusBannerText;
    private string _cpuPillText = "CPU 14%";
    private string _ramPillText = "RAM 18.4 / 32.0 GB";
    private string _diskPillText = "C: 143.6 GB free";
    private string _spaceLensBreadcrumb = @"Local Disk (C:\)";
    private string _scheduleButtonLabel = "Schedule: Off";
    private bool _isExplorerMenuEnabled;
    private bool _hasDriftedDebloatRules;
    private bool _isWingetOptInEnabled;
    private bool _isAppsUpdaterTabSelected;
    private bool _isWingetBusy;
    private string _wingetStatusLine = string.Empty;

    public MainViewModel(bool isDemoMode = false)
    {
        IsDemoMode = isDemoMode;
        _paths = new EnvironmentPaths();

        string? demoExclusionsPath = isDemoMode
            ? Path.Combine(Path.GetTempPath(), $"ClearMyWindows_DemoExclusions_{Environment.ProcessId}.json")
            : null;

        _exclusionStore = new ExclusionStore(storageFilePath: demoExclusionsPath, paths: _paths);
        _junkScanner = new JunkScanner(_paths, _exclusionStore);
        _aiToolsScanner = new AIToolsScanner(_paths, _exclusionStore);
        _appScanner = new AppUninstallerScanner(_paths, _exclusionStore);
        _spaceLensScanner = new SpaceLensScanner(_exclusionStore);
        _clutterScanner = new ClutterScanner(_paths, _exclusionStore);
        _startupScanner = new StartupScanner(_paths);
        _browserPushScanner = new BrowserPushScanner(_paths);
        _hygieneManager = new WindowsHygieneManager(_paths);
        _debloatManager = new WindowsDebloatManager(_paths);
        _historyStore = new CleanupHistoryStore(
            storageFilePath: isDemoMode ? Path.Combine(Path.GetTempPath(), $"ClearMyWindows_DemoHistory_{Environment.ProcessId}.json") : null,
            paths: _paths);
        _trendStore = new StorageTrendStore(
            storageFilePath: isDemoMode ? Path.Combine(Path.GetTempPath(), $"ClearMyWindows_DemoTrends_{Environment.ProcessId}.json") : null,
            paths: _paths);
        _systemExplainer = new SystemDataExplainer(_paths);
        _schedulerManager = new TaskSchedulerManager(
            paths: _paths,
            settingsFilePath: isDemoMode ? Path.Combine(Path.GetTempPath(), $"ClearMyWindows_DemoSched_{Environment.ProcessId}.json") : null);
        _explorerIntegration = new ExplorerIntegrationManager();
        _leftoverSnapshotTracker = new UninstallLeftoverSnapshotTracker(
            paths: _paths,
            snapshotFilePath: isDemoMode ? Path.Combine(Path.GetTempPath(), $"ClearMyWindows_DemoUninstallSnap_{Environment.ProcessId}.json") : null,
            exclusions: _exclusionStore);
        _wingetUpdater = new WingetUpdaterManager(
            paths: _paths,
            settingsFilePath: isDemoMode ? Path.Combine(Path.GetTempPath(), $"ClearMyWindows_DemoWinget_{Environment.ProcessId}.json") : null);
        _vhdxCompactor = new VhdxCompactor(_paths, _exclusionStore);
        _driverStoreScanner = new DriverStoreScanner(_paths);
        _cleaner = new RecycleBinCleaner(_exclusionStore, isDemoMode);
        _privacyScrubber = new PrivacyScrubber(_cleaner);
        _mediaSqueezer = new MediaSqueezer(_cleaner);
        _isExplorerMenuEnabled = !isDemoMode && _explorerIntegration.IsEnabled();
        _isWingetOptInEnabled = _wingetUpdater.IsOptInEnabled;
        _wingetStatusLine = AppLocalizer.Instance["Updater_OfflineHint"];
        AppLocalizer.Instance.LanguageChanged += OnLanguageChanged;
        UpdateScheduleLabelFromSettings(_schedulerManager.LoadSettings());

        SelectSectionCommand = new RelayCommand(param =>
        {
            if (param is ToolSection section)
            {
                SwitchSection(section);
            }
            else if (param is SectionVisualDescriptor desc)
            {
                SwitchSection(desc.Section);
            }
            else if (param is string name && TryParseSection(name, out ToolSection parsed))
            {
                SwitchSection(parsed);
            }
        });

        StartScanCommand = new RelayCommand(() => _ = RunScanForCurrentSectionAsync());
        StopScanCommand = new RelayCommand(() => _scanCts?.Cancel());
        CleanSelectedCommand = new RelayCommand(() => _ = ExecuteCleanSelectedAsync(), () => CanExecuteClean);
        SelectCategoryFilterCommand = new RelayCommand(param => ToggleCategoryFilter(param as string));
        DrillSpaceLensCommand = new RelayCommand(param =>
        {
            if (param is SpaceLensRowViewModel row && row.CanDrillIn)
            {
                DrillIntoSpaceLens(row.Node);
            }
        });
        NavigateUpSpaceLensCommand = new RelayCommand(NavigateUpSpaceLens, () => CanNavigateUpSpaceLens);
        LaunchUninstallerCommand = new RelayCommand(param =>
        {
            if (param is InstalledAppRowViewModel row)
            {
                LaunchAppUninstaller(row.App);
            }
        });
        RevealInExplorerCommand = new RelayCommand(param => RevealPathInExplorer(ExtractPath(param)));
        CopyPathCommand = new RelayCommand(param => CopyPathToClipboard(ExtractPath(param)));
        AddExclusionCommand = new RelayCommand(param => AddPathToExclusions(ExtractPath(param)));
        DismissBannerCommand = new RelayCommand(() => StatusBannerText = null);
        EmptyRecycleBinCommand = new RelayCommand(ExecuteEmptyRecycleBin);
        CopyWslCompactCommand = new RelayCommand(() =>
        {
            CopyPathToClipboard("wsl --shutdown");
            StatusBannerText = "Copied 'wsl --shutdown' command. Use Guided VHDX Compactor below to shrink sparse virtual disks directly via VirtDisk.dll.";
        });
        BlockSelectedPushGrantsCommand = new RelayCommand(ExecuteBlockSelectedPushGrants);
        RemoveSelectedContextGhostsCommand = new RelayCommand(ExecuteRemoveSelectedContextGhosts);
        RestoreHygieneSnapshotCommand = new RelayCommand(ExecuteRestoreHygieneSnapshot);
        SanitizeClipboardUrlsCommand = new RelayCommand(ExecuteSanitizeClipboardUrls);
        ScrubMetadataFilesCommand = new RelayCommand(ExecuteScrubMetadataFiles);
        CompactVhdxDiskCommand = new RelayCommand(param =>
        {
            if (param is VhdxDiskRowViewModel row)
            {
                _ = ExecuteCompactVhdxAsync(row);
            }
        });
        CleanSupersededDriversCommand = new RelayCommand(() => _ = ExecuteCleanSupersededDriversAsync());
        ReapplyDriftedDebloatCommand = new RelayCommand(ExecuteReapplyDriftedDebloat);
        SqueezeMediaFilesCommand = new RelayCommand(ExecuteSqueezeMediaFiles);
        ExportHistoryLogCommand = new RelayCommand(ExecuteExportHistoryLog);
        OpenRecycleBinFolderCommand = new RelayCommand(() =>
        {
            _historyStore.OpenWindowsRecycleBin(IsDemoMode);
            if (IsDemoMode)
            {
                StatusBannerText = "Demo Mode: Simulated opening Windows Recycle Bin folder.";
            }
        });
        CyclePreviewScheduleCommand = new RelayCommand(ExecuteCyclePreviewSchedule);
        ShowInstalledAppsTabCommand = new RelayCommand(() => IsAppsUpdaterTabSelected = false);
        ShowAppUpdatesTabCommand = new RelayCommand(() => IsAppsUpdaterTabSelected = true);
        CheckWingetUpdatesCommand = new RelayCommand(() => _ = ExecuteCheckWingetUpdatesAsync(), () => CanCheckWingetUpdates);
        UpgradeSelectedWingetCommand = new RelayCommand(() => _ = ExecuteUpgradeSelectedWingetAsync(), () => CanUpgradeSelectedWinget);
        CopyWingetCommand = new RelayCommand(param => ExecuteCopyWingetCommand(param));

        RefreshSystemHealthPill();
    }

    public event Action<SectionVisualDescriptor>? SectionThemeChanged;

    public bool IsDemoMode { get; }
    public AppLocalizer Localizer => AppLocalizer.Instance;
    public ExclusionStore ExclusionStore => _exclusionStore;
    public IReadOnlyList<SectionVisualDescriptor> SidebarItems =>
        SectionThemeCatalog.GetLocalizedPrimarySidebarSections(Localizer);

    public ObservableCollection<BentoCardViewModel> BentoCards { get; } = [];
    public ObservableCollection<SelectableScanItemViewModel> FilteredChecklistItems { get; } = [];
    public ObservableCollection<InstalledAppRowViewModel> FilteredInstalledApps { get; } = [];
    public ObservableCollection<SpaceLensRowViewModel> SpaceLensRows { get; } = [];
    public ObservableCollection<StartupRowViewModel> StartupRows { get; } = [];
    public ObservableCollection<ProcessRowViewModel> TopProcessRows { get; } = [];
    public ObservableCollection<BrowserPushGrantRowViewModel> BrowserPushRows { get; } = [];
    public ObservableCollection<HygieneToggleRowViewModel> HygieneToggleRows { get; } = [];
    public ObservableCollection<ContextMenuGhostRowViewModel> ContextMenuGhostRows { get; } = [];
    public ObservableCollection<VhdxDiskRowViewModel> VhdxDiskRows { get; } = [];
    public ObservableCollection<DriverPackageRowViewModel> DriverPackageRows { get; } = [];
    public ObservableCollection<DebloatRuleRowViewModel> DebloatRuleRows { get; } = [];
    public ObservableCollection<SystemStoragePartRowViewModel> SystemStoragePartRows { get; } = [];
    public ObservableCollection<KnownBugRowViewModel> KnownStorageBugRows { get; } = [];
    public ObservableCollection<CleanupHistoryRowViewModel> CleanupHistoryRows { get; } = [];
    public ObservableCollection<TrendDeltaRowViewModel> TrendDeltaRows { get; } = [];
    public ObservableCollection<WingetUpdateRowViewModel> WingetUpdateRows { get; } = [];

    public RelayCommand SelectSectionCommand { get; }
    public RelayCommand StartScanCommand { get; }
    public RelayCommand StopScanCommand { get; }
    public RelayCommand CleanSelectedCommand { get; }
    public RelayCommand SelectCategoryFilterCommand { get; }
    public RelayCommand DrillSpaceLensCommand { get; }
    public RelayCommand NavigateUpSpaceLensCommand { get; }
    public RelayCommand LaunchUninstallerCommand { get; }
    public RelayCommand RevealInExplorerCommand { get; }
    public RelayCommand CopyPathCommand { get; }
    public RelayCommand AddExclusionCommand { get; }
    public RelayCommand DismissBannerCommand { get; }
    public RelayCommand EmptyRecycleBinCommand { get; }
    public RelayCommand CopyWslCompactCommand { get; }
    public RelayCommand BlockSelectedPushGrantsCommand { get; }
    public RelayCommand RemoveSelectedContextGhostsCommand { get; }
    public RelayCommand RestoreHygieneSnapshotCommand { get; }
    public RelayCommand SanitizeClipboardUrlsCommand { get; }
    public RelayCommand ScrubMetadataFilesCommand { get; }
    public RelayCommand CompactVhdxDiskCommand { get; }
    public RelayCommand CleanSupersededDriversCommand { get; }
    public RelayCommand ReapplyDriftedDebloatCommand { get; }
    public RelayCommand SqueezeMediaFilesCommand { get; }
    public RelayCommand ExportHistoryLogCommand { get; }
    public RelayCommand OpenRecycleBinFolderCommand { get; }
    public RelayCommand CyclePreviewScheduleCommand { get; }
    public RelayCommand ShowInstalledAppsTabCommand { get; }
    public RelayCommand ShowAppUpdatesTabCommand { get; }
    public RelayCommand CheckWingetUpdatesCommand { get; }
    public RelayCommand UpgradeSelectedWingetCommand { get; }
    public RelayCommand CopyWingetCommand { get; }

    public ToolSection CurrentSection
    {
        get => _currentSection;
        private set
        {
            if (SetProperty(ref _currentSection, value))
            {
                OnPropertyChanged(nameof(CurrentDescriptor));
                OnPropertyChanged(nameof(IsSmartCareHeroLogoVisible));
                OnPropertyChanged(nameof(IsAssistantSelected));
                OnPropertyChanged(nameof(SidebarSelectedIndex));
                OnPropertyChanged(nameof(AccentPrimaryBrush));
                OnPropertyChanged(nameof(AccentGradientBrush));
                UpdateResultsVisibilityFlags();
            }
        }
    }

    public SectionVisualDescriptor CurrentDescriptor => SectionThemeCatalog.GetLocalized(_currentSection, Localizer);
    public bool IsSmartCareHeroLogoVisible => _currentSection == ToolSection.SmartCare;
    public bool IsAssistantSelected => _currentSection == ToolSection.Assistant;

    public int SidebarSelectedIndex
    {
        get
        {
            for (int i = 0; i < SidebarItems.Count; i++)
            {
                if (SidebarItems[i].Section == _currentSection)
                {
                    return i;
                }
            }
            return -1;
        }
    }

    public Brush AccentPrimaryBrush => new SolidColorBrush(SectionThemeCatalog.ColorFromHex(CurrentDescriptor.AccentHex));

    public Brush AccentGradientBrush
    {
        get
        {
            LinearGradientBrush brush = new(
                SectionThemeCatalog.ColorFromHex(CurrentDescriptor.AccentHex),
                SectionThemeCatalog.ColorFromHex(CurrentDescriptor.SecondaryAccentHex),
                new Point(0, 0),
                new Point(1, 1));
            brush.Freeze();
            return brush;
        }
    }

    public SectionViewStage CurrentStage
    {
        get => _currentStage;
        private set
        {
            if (SetProperty(ref _currentStage, value))
            {
                OnPropertyChanged(nameof(IsHeroStage));
                OnPropertyChanged(nameof(IsScanningStage));
                OnPropertyChanged(nameof(IsResultsStage));
                UpdateResultsVisibilityFlags();
            }
        }
    }

    public bool IsHeroStage => _currentStage == SectionViewStage.Hero;
    public bool IsScanningStage => _currentStage == SectionViewStage.Scanning;
    public bool IsResultsStage => _currentStage == SectionViewStage.Results;

    public bool IsChecklistResultsVisible =>
        IsResultsStage && _currentSection is ToolSection.SmartCare or ToolSection.AITools or ToolSection.MyClutter;
    public bool IsMyClutterResultsVisible => IsResultsStage && _currentSection == ToolSection.MyClutter;
    public bool IsShieldPrivacyResultsVisible => IsResultsStage && _currentSection == ToolSection.ShieldPrivacy;
    public bool IsApplicationsResultsVisible => IsResultsStage && _currentSection == ToolSection.Applications;
    public bool IsSpaceLensResultsVisible => IsResultsStage && _currentSection == ToolSection.SpaceLens;
    public bool IsPerformanceResultsVisible => IsResultsStage && _currentSection == ToolSection.Performance;
    public bool IsAssistantResultsVisible => IsResultsStage && _currentSection == ToolSection.Assistant;
    public bool IsBottomCleanBarVisible =>
        IsResultsStage && _currentSection is ToolSection.SmartCare or ToolSection.AITools or ToolSection.MyClutter or ToolSection.Applications;

    public string ScanningPathSubtitle
    {
        get => _scanningPathSubtitle;
        private set => SetProperty(ref _scanningPathSubtitle, value);
    }

    public string SearchQuery
    {
        get => _searchQuery;
        set
        {
            if (SetProperty(ref _searchQuery, value))
            {
                ApplyActiveFilters();
            }
        }
    }

    public bool UseRecycleBin
    {
        get => _useRecycleBin;
        set
        {
            if (SetProperty(ref _useRecycleBin, value))
            {
                RecalculateSelectionSummary();
            }
        }
    }

    public string HeadlineNumber
    {
        get => _headlineNumber;
        private set => SetProperty(ref _headlineNumber, value);
    }

    public string HeadlineUnit
    {
        get => _headlineUnit;
        private set => SetProperty(ref _headlineUnit, value);
    }

    public string HeadlineSuffix
    {
        get => _headlineSuffix;
        private set => SetProperty(ref _headlineSuffix, value);
    }

    public string HeadlineDetail
    {
        get => _headlineDetail;
        private set => SetProperty(ref _headlineDetail, value);
    }

    public string SelectedSummaryText
    {
        get => _selectedSummaryText;
        private set => SetProperty(ref _selectedSummaryText, value);
    }

    public string CleanButtonText
    {
        get => _cleanButtonText;
        private set => SetProperty(ref _cleanButtonText, value);
    }

    public string? StatusBannerText
    {
        get => _statusBannerText;
        private set
        {
            if (SetProperty(ref _statusBannerText, value))
            {
                OnPropertyChanged(nameof(HasStatusBanner));
            }
        }
    }

    public bool HasStatusBanner => !string.IsNullOrWhiteSpace(_statusBannerText);

    public string CpuPillText
    {
        get => _cpuPillText;
        private set => SetProperty(ref _cpuPillText, value);
    }

    public string RamPillText
    {
        get => _ramPillText;
        private set => SetProperty(ref _ramPillText, value);
    }

    public string DiskPillText
    {
        get => _diskPillText;
        private set => SetProperty(ref _diskPillText, value);
    }

    public string SpaceLensBreadcrumb
    {
        get => _spaceLensBreadcrumb;
        private set => SetProperty(ref _spaceLensBreadcrumb, value);
    }

    public string ScheduleButtonLabel
    {
        get => _scheduleButtonLabel;
        private set => SetProperty(ref _scheduleButtonLabel, value);
    }

    public bool HasDriftedDebloatRules
    {
        get => _hasDriftedDebloatRules;
        private set => SetProperty(ref _hasDriftedDebloatRules, value);
    }

    public bool HasKnownStorageBugs => KnownStorageBugRows.Count > 0;

    public bool IsAppsInstalledTabVisible => !_isAppsUpdaterTabSelected;

    public bool IsAppsUpdaterTabSelected
    {
        get => _isAppsUpdaterTabSelected;
        set
        {
            if (SetProperty(ref _isAppsUpdaterTabSelected, value))
            {
                OnPropertyChanged(nameof(IsAppsInstalledTabVisible));
            }
        }
    }

    public bool IsWingetOptInEnabled
    {
        get => _isWingetOptInEnabled;
        set
        {
            if (SetProperty(ref _isWingetOptInEnabled, value))
            {
                _wingetUpdater.SetOptInEnabled(value);
                WingetStatusLine = value
                    ? "Opt-in enabled. Click 'Check Without Installing' to preview available updates via winget."
                    : Localizer["Updater_OfflineHint"];
                RefreshWingetCommandStates();
            }
        }
    }

    public bool IsWingetBusy
    {
        get => _isWingetBusy;
        private set
        {
            if (SetProperty(ref _isWingetBusy, value))
            {
                RefreshWingetCommandStates();
            }
        }
    }

    public string WingetStatusLine
    {
        get => _wingetStatusLine;
        private set => SetProperty(ref _wingetStatusLine, value);
    }

    public bool CanCheckWingetUpdates => _isWingetOptInEnabled && !_isWingetBusy;

    public bool CanUpgradeSelectedWinget =>
        _isWingetOptInEnabled && !_isWingetBusy && WingetUpdateRows.Any(r => r.IsSelected);

    public bool IsExplorerMenuEnabled
    {
        get => _isExplorerMenuEnabled;
        set
        {
            if (SetProperty(ref _isExplorerMenuEnabled, value))
            {
                string exePath = Environment.ProcessPath ?? string.Empty;
                _explorerIntegration.SetEnabled(value, exePath, IsDemoMode);
                StatusBannerText = value
                    ? "Enabled HKCU Explorer folder context-menu ('Scan Folder with ClearMyWindows')."
                    : "Removed HKCU Explorer folder context-menu key cleanly.";
            }
        }
    }

    public bool CanNavigateUpSpaceLens => _spaceLensHistory.Count > 0;

    public bool CanExecuteClean =>
        _allCurrentChecklistItems.Any(i => i.IsSelected && i.CanToggle);

    public void RefreshSystemHealthPill()
    {
        SystemHealthSnapshot snap = IsDemoMode
            ? DemoData.GetSystemHealth()
            : StartupScanner.ReadSystemHealthSnapshot();

        CpuPillText = $"CPU {snap.CpuLoadPercent:0}%";
        RamPillText = $"RAM {ByteFormatter.Format(snap.UsedMemoryBytes)} / {ByteFormatter.Format(snap.TotalMemoryBytes)}";
        DiskPillText = $"{snap.SystemDriveName} {ByteFormatter.Format(snap.FreeDiskBytes)} {Localizer["Header_FreeSuffix"]}";
    }

    private void OnLanguageChanged(string _)
    {
        OnPropertyChanged(nameof(SidebarItems));
        OnPropertyChanged(nameof(CurrentDescriptor));
        if (!_isWingetOptInEnabled)
        {
            WingetStatusLine = Localizer["Updater_OfflineHint"];
        }
        RefreshSystemHealthPill();
        RecalculateSelectionSummary();
    }

    public void SwitchSection(ToolSection targetSection)
    {
        _scanCts?.Cancel();
        CurrentSection = targetSection;
        _searchQuery = string.Empty;
        _activeCategoryFilter = null;
        OnPropertyChanged(nameof(SearchQuery));
        SectionThemeChanged?.Invoke(CurrentDescriptor);

        if (targetSection == ToolSection.Assistant)
        {
            PresentAssistantStage();
            return;
        }

        if (TryPresentCachedResults(targetSection))
        {
            return;
        }

        CurrentStage = SectionViewStage.Hero;
    }

    public void HydrateInstantDemoSnapshot(string? sectionName, string? stageName = null)
    {
        ToolSection target = ToolSection.SmartCare;
        if (!string.IsNullOrWhiteSpace(sectionName) && TryParseSection(sectionName, out ToolSection parsed))
        {
            target = parsed;
        }

        CurrentSection = target;
        SectionThemeChanged?.Invoke(CurrentDescriptor);

        if (string.Equals(stageName, "hero", StringComparison.OrdinalIgnoreCase))
        {
            CurrentStage = SectionViewStage.Hero;
            return;
        }

        switch (target)
        {
            case ToolSection.SmartCare:
                _cachedScanReports[ToolSection.SmartCare] = DemoData.GetSmartCareReport();
                PresentChecklistReport(_cachedScanReports[ToolSection.SmartCare]);
                break;
            case ToolSection.AITools:
                _cachedScanReports[ToolSection.AITools] = DemoData.GetAIToolsReport();
                PresentChecklistReport(_cachedScanReports[ToolSection.AITools]);
                break;
            case ToolSection.ShieldPrivacy:
                _cachedShieldPrivacyReport = DemoData.GetShieldPrivacyReport();
                PresentShieldPrivacyReport(_cachedShieldPrivacyReport);
                break;
            case ToolSection.Applications:
                _cachedAppsReport = DemoData.GetApplicationsReport();
                PresentApplicationsReport(_cachedAppsReport);
                break;
            case ToolSection.SpaceLens:
                _cachedSpaceLensRoot = DemoData.GetSpaceLensRoot();
                PresentSpaceLensRoot(_cachedSpaceLensRoot);
                break;
            case ToolSection.MyClutter:
                _cachedScanReports[ToolSection.MyClutter] = DemoData.GetMyClutterReport();
                PresentChecklistReport(_cachedScanReports[ToolSection.MyClutter]);
                break;
            case ToolSection.Performance:
                _cachedPerformanceReport = DemoData.GetPerformanceReport();
                PresentPerformanceReport(_cachedPerformanceReport);
                break;
            case ToolSection.Assistant:
                PresentAssistantStage();
                break;
        }
    }

    public async Task RunScanForCurrentSectionAsync()
    {
        if (_currentSection == ToolSection.Assistant)
        {
            RefreshSystemHealthPill();
            PresentAssistantStage();
            return;
        }

        _scanCts?.Cancel();
        _scanCts = new CancellationTokenSource();
        CancellationToken token = _scanCts.Token;

        StatusBannerText = null;
        _activeCategoryFilter = null;
        CurrentStage = SectionViewStage.Scanning;
        ScanningPathSubtitle = IsDemoMode
            ? @"C:\Users\Alex\AppData\Local\…"
            : _paths.LocalAppData;

        Progress<string> progress = new(path =>
        {
            if (!string.IsNullOrWhiteSpace(path))
            {
                ScanningPathSubtitle = path;
            }
        });

        try
        {
            if (IsDemoMode)
            {
                string[] demoPaths =
                [
                    @"C:\Users\Alex\AppData\Local\Temp",
                    @"C:\Users\Alex\AppData\Local\NVIDIA\DXCache",
                    @"C:\Users\Alex\.nuget\http-cache",
                    @"C:\Users\Alex\AppData\Roaming\Claude\Cache"
                ];
                foreach (string demoStep in demoPaths)
                {
                    ScanningPathSubtitle = demoStep;
                    await Task.Delay(95, token);
                }
            }

            switch (_currentSection)
            {
                case ToolSection.SmartCare:
                {
                    ScanReport report = IsDemoMode
                        ? DemoData.GetSmartCareReport()
                        : await _junkScanner.ScanAsync(progress, token);
                    _cachedScanReports[ToolSection.SmartCare] = report;
                    PresentChecklistReport(report);
                    break;
                }
                case ToolSection.AITools:
                {
                    ScanReport report = IsDemoMode
                        ? DemoData.GetAIToolsReport()
                        : await _aiToolsScanner.ScanAsync(progress, token);
                    _cachedScanReports[ToolSection.AITools] = report;
                    PresentChecklistReport(report);
                    break;
                }
                case ToolSection.ShieldPrivacy:
                {
                    ShieldPrivacyReport report = IsDemoMode
                        ? DemoData.GetShieldPrivacyReport()
                        : await Task.Run(() => BuildLiveShieldPrivacyReport(token), token);
                    _cachedShieldPrivacyReport = report;
                    PresentShieldPrivacyReport(report);
                    break;
                }
                case ToolSection.Applications:
                {
                    ApplicationsReport report = IsDemoMode
                        ? DemoData.GetApplicationsReport()
                        : await _appScanner.ScanAsync(progress, token);
                    _cachedAppsReport = report;
                    PresentApplicationsReport(report);
                    break;
                }
                case ToolSection.SpaceLens:
                {
                    SpaceLensNode root = IsDemoMode
                        ? DemoData.GetSpaceLensRoot()
                        : await _spaceLensScanner.ScanAsync(_paths.UserProfile, progress, token);
                    _cachedSpaceLensRoot = root;
                    PresentSpaceLensRoot(root);
                    break;
                }
                case ToolSection.MyClutter:
                {
                    ScanReport report = IsDemoMode
                        ? DemoData.GetMyClutterReport()
                        : await _clutterScanner.ScanAsync(progress: progress, cancellationToken: token);
                    _cachedScanReports[ToolSection.MyClutter] = report;
                    PresentChecklistReport(report);
                    break;
                }
                case ToolSection.Performance:
                {
                    PerformanceReport report = IsDemoMode
                        ? DemoData.GetPerformanceReport()
                        : await _startupScanner.ScanAsync(14, progress, token);
                    _cachedPerformanceReport = report;
                    PresentPerformanceReport(report);
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            CurrentStage = SectionViewStage.Hero;
        }
        catch (Exception ex)
        {
            StatusBannerText = $"Scan encountered an error: {ex.Message}";
            CurrentStage = SectionViewStage.Hero;
        }
    }

    private bool TryPresentCachedResults(ToolSection section)
    {
        switch (section)
        {
            case ToolSection.SmartCare:
            case ToolSection.AITools:
            case ToolSection.MyClutter:
                if (_cachedScanReports.TryGetValue(section, out ScanReport? report))
                {
                    PresentChecklistReport(report);
                    return true;
                }
                return false;

            case ToolSection.Applications:
                if (_cachedAppsReport is not null)
                {
                    PresentApplicationsReport(_cachedAppsReport);
                    return true;
                }
                return false;

            case ToolSection.SpaceLens:
                if (_cachedSpaceLensRoot is not null)
                {
                    PresentSpaceLensRoot(_cachedSpaceLensRoot);
                    return true;
                }
                return false;

            case ToolSection.Performance:
                if (_cachedPerformanceReport is not null)
                {
                    PresentPerformanceReport(_cachedPerformanceReport);
                    return true;
                }
                return false;

            case ToolSection.ShieldPrivacy:
                if (_cachedShieldPrivacyReport is not null)
                {
                    PresentShieldPrivacyReport(_cachedShieldPrivacyReport);
                    return true;
                }
                return false;

            default:
                return false;
        }
    }

    private void PresentChecklistReport(ScanReport report)
    {
        _allCurrentChecklistItems.Clear();
        BentoCards.Clear();

        if (!IsDemoMode && report.Groups.Count > 0)
        {
            SystemHealthSnapshot snap = StartupScanner.ReadSystemHealthSnapshot();
            Dictionary<string, long> catMap = report.Groups
                .ToDictionary(g => g.Title, g => g.ReclaimableBytes, StringComparer.OrdinalIgnoreCase);
            _trendStore.RecordSnapshot(snap.FreeDiskBytes, snap.TotalDiskBytes, catMap);
        }

        foreach (ScanCategoryGroup group in report.Groups)
        {
            long displayBytes = group.ReclaimableBytes > 0 ? group.ReclaimableBytes : group.ReadOnlyBytes;
            Color accent = SectionThemeCatalog.ColorFromHex(group.AccentHex);
            SolidColorBrush accentBrush = new(accent);
            accentBrush.Freeze();
            SolidColorBrush glowBrush = new(Color.FromArgb(46, accent.R, accent.G, accent.B));
            glowBrush.Freeze();

            BentoCards.Add(new BentoCardViewModel
            {
                Key = group.Key,
                Title = group.Title,
                FormattedBytes = ByteFormatter.Format(displayBytes),
                ItemCountText = group.ReadOnlyBytes > 0 && group.ReclaimableBytes == 0
                    ? $"{group.Items.Count} inspect-only"
                    : $"{group.Items.Count} locations",
                IconGlyph = group.IconGlyph,
                AccentBrush = accentBrush,
                TileGlowBrush = glowBrush
            });

            foreach (ScanItem item in group.Items)
            {
                if (_exclusionStore.IsExcluded(item.Path))
                {
                    continue;
                }

                _allCurrentChecklistItems.Add(new SelectableScanItemViewModel(item, RecalculateSelectionSummary));
            }
        }

        if (report.Section == ToolSection.AITools)
        {
            (string num, string unit) = ByteFormatter.SplitParts(report.DefaultSelectedBytes);
            long optInBytes = Math.Max(0, report.TotalReclaimableBytes - report.DefaultSelectedBytes);
            HeadlineNumber = num;
            HeadlineUnit = unit;
            HeadlineSuffix = "of safe AI caches found";
            HeadlineDetail = optInBytes > 0
                ? $"Plus {ByteFormatter.Format(optInBytes)} of opt-in local LLM weights & git worktrees (unchecked by default)."
                : "Logins, API tokens, and CLAUDE.md / AGENTS.md rules are strictly preserved.";
        }
        else if (report.Section == ToolSection.MyClutter)
        {
            (string num, string unit) = ByteFormatter.SplitParts(report.TotalReclaimableBytes);
            HeadlineNumber = num;
            HeadlineUnit = unit;
            HeadlineSuffix = "of clutter & duplicates located";
            HeadlineDetail = $"Verified SHA-256 duplicates keep oldest originals unselected · {report.ScannedLocations:N0} files inspected.";
        }
        else
        {
            (string num, string unit) = ByteFormatter.SplitParts(report.TotalReclaimableBytes);
            HeadlineNumber = num;
            HeadlineUnit = unit;
            HeadlineSuffix = "of junk found";
            HeadlineDetail = report.TotalInspectOnlyBytes > 0
                ? $"Scanned {report.ScannedLocations} system & developer paths in {report.Duration.TotalSeconds:0.1}s · {ByteFormatter.Format(report.TotalInspectOnlyBytes)} WSL2/ThumbCache inspect-only."
                : $"Scanned {report.ScannedLocations} system, GPU shader, and developer toolchain paths in {report.Duration.TotalSeconds:0.1}s.";
        }

        ApplyActiveFilters();
        RecalculateSelectionSummary();
        CurrentStage = SectionViewStage.Results;
    }

    private void PresentApplicationsReport(ApplicationsReport report)
    {
        _allCurrentChecklistItems.Clear();
        _allInstalledApps.Clear();
        BentoCards.Clear();

        Dictionary<string, NewlyUninstalledLeftoverFinding> recentDiffByPath = new(StringComparer.OrdinalIgnoreCase);
        if (!IsDemoMode)
        {
            UninstallSnapshotDiffResult diff = _leftoverSnapshotTracker.CompareAndUpdateSnapshot(report.InstalledApps);
            foreach (NewlyUninstalledLeftoverFinding finding in diff.NewlyUninstalledLeftovers)
            {
                recentDiffByPath[finding.FullPath] = finding;
            }
        }

        HashSet<string> addedOrphanPaths = new(StringComparer.OrdinalIgnoreCase);

        foreach (OrphanedAppDataItem orphan in report.OrphanedLeftovers)
        {
            if (_exclusionStore.IsExcluded(orphan.FullPath))
            {
                continue;
            }

            addedOrphanPaths.Add(orphan.FullPath);
            bool isNewlyUninstalled = recentDiffByPath.TryGetValue(orphan.FullPath, out NewlyUninstalledLeftoverFinding? diffInfo);

            ScanItem orphanItem = new()
            {
                Id = $"orphan-{orphan.Scope}-{orphan.FolderName}",
                Title = $"{orphan.FolderName} (Orphaned {orphan.Scope} AppData)",
                Path = orphan.FullPath,
                SizeBytes = orphan.SizeBytes,
                CategoryKey = "orphans",
                Subtitle = isNewlyUninstalled && diffInfo is not null
                    ? $"Left behind after uninstalling '{diffInfo.UninstalledDisplayName}' · AppData\\{orphan.Scope}"
                    : $"No matching installed Win32 app or running process · AppData\\{orphan.Scope}",
                SafetyLevel = CleanupSafetyLevel.Safe,
                IsSelectedByDefault = true,
                WarningBadge = isNewlyUninstalled ? $"Recently Uninstalled · {orphan.Scope}" : $"Orphaned · {orphan.Scope}",
                SafetyReason = isNewlyUninstalled && diffInfo is not null
                    ? diffInfo.SafetyReason
                    : "Orphaned AppData directory with no matching installed Win32 app or active process — moves safely to Recycle Bin.",
                LastModified = orphan.LastModified
            };
            _allCurrentChecklistItems.Add(new SelectableScanItemViewModel(orphanItem, RecalculateSelectionSummary));
        }

        foreach (NewlyUninstalledLeftoverFinding extraDiff in recentDiffByPath.Values)
        {
            if (addedOrphanPaths.Contains(extraDiff.FullPath) || _exclusionStore.IsExcluded(extraDiff.FullPath))
            {
                continue;
            }

            ScanItem diffItem = new()
            {
                Id = $"orphan-diff-{extraDiff.Scope}-{extraDiff.FolderName}",
                Title = $"{extraDiff.FolderName} (Leftover from {extraDiff.UninstalledDisplayName})",
                Path = extraDiff.FullPath,
                SizeBytes = extraDiff.SizeBytes,
                CategoryKey = "orphans",
                Subtitle = $"Newly uninstalled since last snapshot · AppData\\{extraDiff.Scope}",
                SafetyLevel = CleanupSafetyLevel.Safe,
                IsSelectedByDefault = true,
                WarningBadge = $"Recently Uninstalled · {extraDiff.Scope}",
                SafetyReason = extraDiff.SafetyReason,
                LastModified = extraDiff.LastModified
            };
            _allCurrentChecklistItems.Add(new SelectableScanItemViewModel(diffItem, RecalculateSelectionSummary));
        }

        foreach (InstalledAppInfo app in report.InstalledApps)
        {
            _allInstalledApps.Add(new InstalledAppRowViewModel(app));
        }

        if (IsDemoMode && WingetUpdateRows.Count == 0)
        {
            foreach (WingetUpdateCandidate demoCandidate in DemoData.GetWingetDemoCandidates())
            {
                WingetUpdateRows.Add(new WingetUpdateRowViewModel(demoCandidate, RefreshWingetCommandStates));
            }
            WingetStatusLine = $"Demo Preview ({WingetUpdaterManager.NetworkBoundaryBadge}): {WingetUpdateRows.Count} synthetic update(s) shown without touching the network.";
        }

        long totalOrphanBytes = _allCurrentChecklistItems.Sum(i => i.SizeBytes);

        AddStaticBentoCard("orphans", Localizer["Apps_OrphanedHeader"], ByteFormatter.Format(totalOrphanBytes),
            $"{_allCurrentChecklistItems.Count} leftover folders", "\uE74D", "#06B6D4");
        AddStaticBentoCard("installed", Localizer["Apps_TabInstalled"], ByteFormatter.Format(report.TotalInstalledBytes),
            $"{report.InstalledApps.Count} registered apps", "\uE71D", "#38BDF8");
        AddStaticBentoCard("updates", Localizer["Apps_TabUpdates"],
            WingetUpdateRows.Count > 0 ? $"{WingetUpdateRows.Count} available" : (_isWingetOptInEnabled ? "Opt-In Ready" : "Offline · Off"),
            WingetUpdaterManager.NetworkBoundaryBadge, "\uE895", "#818CF8");

        (string num, string unit) = ByteFormatter.SplitParts(totalOrphanBytes);
        HeadlineNumber = num;
        HeadlineUnit = unit;
        HeadlineSuffix = "of orphaned AppData leftovers";
        HeadlineDetail = $"{report.InstalledApps.Count} installed Win32 applications audited across HKLM & HKCU ({ByteFormatter.Format(report.TotalInstalledBytes)} total footprint).";

        ApplyActiveFilters();
        RecalculateSelectionSummary();
        RefreshWingetCommandStates();
        CurrentStage = SectionViewStage.Results;
    }

    private void PresentSpaceLensRoot(SpaceLensNode root)
    {
        _spaceLensHistory.Clear();
        _currentSpaceLensNode = root;
        BentoCards.Clear();

        foreach (SpaceLensNode topChild in root.Children.Take(4))
        {
            AddStaticBentoCard(
                topChild.FullPath,
                topChild.Name,
                ByteFormatter.Format(topChild.SizeBytes),
                $"{topChild.ProportionOfParent * 100.0:0.0}% of parent",
                topChild.IsDirectory ? "\uE8B7" : "\uE7C3",
                "#14B8A6");
        }

        RenderCurrentSpaceLensNode();
        CurrentStage = SectionViewStage.Results;
    }

    private void RenderCurrentSpaceLensNode()
    {
        if (_currentSpaceLensNode is null)
        {
            return;
        }

        (string num, string unit) = ByteFormatter.SplitParts(_currentSpaceLensNode.SizeBytes);
        HeadlineNumber = num;
        HeadlineUnit = unit;
        HeadlineSuffix = $"mapped in {_currentSpaceLensNode.Name}";
        HeadlineDetail = $"{_currentSpaceLensNode.FileCount:N0} files across {_currentSpaceLensNode.DirectoryCount:N0} folders · Reparse points & NTFS junctions safely skipped.";
        SpaceLensBreadcrumb = _currentSpaceLensNode.FullPath;

        SpaceLensRows.Clear();
        long maxSibling = _currentSpaceLensNode.Children.Count > 0
            ? _currentSpaceLensNode.Children.Max(c => c.SizeBytes)
            : 1;

        foreach (SpaceLensNode child in _currentSpaceLensNode.Children)
        {
            if (!string.IsNullOrWhiteSpace(_searchQuery) &&
                !child.Name.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase) &&
                !child.FullPath.Contains(_searchQuery, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            SpaceLensRows.Add(new SpaceLensRowViewModel(child, maxSibling));
        }

        OnPropertyChanged(nameof(CanNavigateUpSpaceLens));
        NavigateUpSpaceLensCommand.RaiseCanExecuteChanged();
    }

    private void DrillIntoSpaceLens(SpaceLensNode target)
    {
        if (_currentSpaceLensNode is not null)
        {
            _spaceLensHistory.Push(_currentSpaceLensNode);
        }

        _currentSpaceLensNode = target;
        RenderCurrentSpaceLensNode();
    }

    private void NavigateUpSpaceLens()
    {
        if (_spaceLensHistory.Count == 0)
        {
            return;
        }

        _currentSpaceLensNode = _spaceLensHistory.Pop();
        RenderCurrentSpaceLensNode();
    }

    private void PresentPerformanceReport(PerformanceReport report)
    {
        BentoCards.Clear();
        int highCount = report.StartupEntries.Count(e => e.ImpactLabel == "High");
        long topRamSum = report.TopProcesses.Sum(p => p.WorkingSetBytes);

        AddStaticBentoCard("startup", "Boot Startup Entries", $"{report.StartupEntries.Count} items",
            $"{highCount} high-impact boot apps", "\uE7E8", "#F97316");
        AddStaticBentoCard("ram", "Top Active Processes", ByteFormatter.Format(topRamSum),
            $"{report.TopProcesses.Count} heaviest processes", "\uE9D9", "#F59E0B");
        AddStaticBentoCard("health", "Physical Memory Load",
            $"{ByteFormatter.Format(report.SystemHealth.UsedMemoryBytes)}",
            $"of {ByteFormatter.Format(report.SystemHealth.TotalMemoryBytes)} total RAM", "\uE950", "#FB7185");

        HeadlineNumber = report.StartupEntries.Count.ToString();
        HeadlineUnit = "apps";
        HeadlineSuffix = "configured at Windows sign-in";
        HeadlineDetail = $"{highCount} high-impact startup items across Registry Run keys · Live top processes using {ByteFormatter.Format(topRamSum)} RAM.";

        ApplyActiveFilters();
        CurrentStage = SectionViewStage.Results;
    }

    private void PresentAssistantStage()
    {
        RefreshSystemHealthPill();
        BentoCards.Clear();

        SystemHealthSnapshot snap = IsDemoMode ? DemoData.GetSystemHealth() : StartupScanner.ReadSystemHealthSnapshot();
        int exclusionCount = _exclusionStore.GetAll().Count;

        VhdxDiskRows.Clear();
        IReadOnlyList<VhdxDiskEntry> vhdxList = IsDemoMode
            ?
            [
                new VhdxDiskEntry
                {
                    Id = "demo-vhdx-ubuntu",
                    DisplayName = "WSL2 (Ubuntu-24.04)",
                    SourceKind = "WSL2",
                    FilePath = @"C:\Users\Alex\AppData\Local\Packages\CanonicalGroupLimited.Ubuntu24.04LTS\LocalState\ext4.vhdx",
                    SizeOnDiskBytes = 28L * 1024 * 1024 * 1024
                },
                new VhdxDiskEntry
                {
                    Id = "demo-vhdx-docker",
                    DisplayName = "Docker Engine (docker_data)",
                    SourceKind = "Docker",
                    FilePath = @"C:\Users\Alex\AppData\Local\Docker\wsl\disk\docker_data.vhdx",
                    SizeOnDiskBytes = 16L * 1024 * 1024 * 1024
                }
            ]
            : _vhdxCompactor.DiscoverVirtualDisks();

        foreach (VhdxDiskEntry d in vhdxList)
        {
            VhdxDiskRows.Add(new VhdxDiskRowViewModel(d));
        }

        DriverPackageRows.Clear();
        _cachedDriverStoreReport ??= IsDemoMode
            ? DemoData.GetDriverStoreDemoReport()
            : new DriverStoreReport { Packages = [], IsProcessElevated = DriverStoreScanner.CheckIsAdministrator() };

        foreach (DriverPackageEntry pkg in _cachedDriverStoreReport.Packages)
        {
            DriverPackageRows.Add(new DriverPackageRowViewModel(pkg));
        }

        if (!IsDemoMode && DriverPackageRows.Count == 0)
        {
            _ = LoadLiveDriversForAssistantAsync();
        }

        SystemStoragePartRows.Clear();
        KnownStorageBugRows.Clear();
        SystemDataExplanationReport sysExp = IsDemoMode
            ? DemoData.GetSystemExplanationDemoReport()
            : _systemExplainer.Analyze();

        foreach (KnownStorageBugFinding bug in sysExp.KnownBugs)
        {
            KnownStorageBugRows.Add(new KnownBugRowViewModel(bug));
        }
        OnPropertyChanged(nameof(HasKnownStorageBugs));

        foreach (SystemStorageBreakdownPart part in sysExp.Parts)
        {
            SystemStoragePartRows.Add(new SystemStoragePartRowViewModel(part));
        }

        CleanupHistoryRows.Clear();
        IReadOnlyList<CleanupBatchRecord> historyList = IsDemoMode
            ? DemoData.GetCleanupHistoryDemoBatches()
            : _historyStore.GetBatches();
        foreach (CleanupBatchRecord b in historyList.Take(10))
        {
            CleanupHistoryRows.Add(new CleanupHistoryRowViewModel(b));
        }

        TrendDeltaRows.Clear();
        IReadOnlyList<CategoryGrowthDelta> deltas = IsDemoMode
            ? DemoData.GetStorageTrendDemoDeltas()
            : (_trendStore.ComputeLatestGrowthComparison()?.CategoryDeltas ?? []);
        foreach (CategoryGrowthDelta delta in deltas.Take(4))
        {
            TrendDeltaRows.Add(new TrendDeltaRowViewModel(delta));
        }

        AddStaticBentoCard("disk", $"System Drive ({snap.SystemDriveName})", ByteFormatter.Format(snap.FreeDiskBytes),
            $"free of {ByteFormatter.Format(snap.TotalDiskBytes)}", "\uEDA2", "#38BDF8");
        AddStaticBentoCard("explained", "System & Reserved", ByteFormatter.Format(sysExp.TotalExplainedBytes),
            $"{sysExp.Parts.Count} named OS storage parts", "\uE950", "#818CF8");
        AddStaticBentoCard("drivers", "Superseded Drivers", ByteFormatter.Format(_cachedDriverStoreReport.TotalSupersededBytes),
            "Active & latest drivers locked", "\uE7F4", "#2DD4BF");
        AddStaticBentoCard("history", "Cleanup History", $"{historyList.Count} batches",
            $"{ByteFormatter.Format(historyList.Sum(h => h.ReclaimedBytes))} logged · .txt export", "\uE81C", "#A78BFA");

        (string freeNum, string freeUnit) = ByteFormatter.SplitParts(snap.FreeDiskBytes);
        HeadlineNumber = freeNum;
        HeadlineUnit = freeUnit;
        HeadlineSuffix = $"available on {snap.SystemDriveName}";
        HeadlineDetail = "Plain-English 'System & Reserved' breakdown · Storage-bug detector · Cleanup audit history & scheduled preview scans.";

        CurrentStage = SectionViewStage.Results;
    }

    private async Task LoadLiveDriversForAssistantAsync()
    {
        try
        {
            _cachedDriverStoreReport = await _driverStoreScanner.ScanAsync();
            DriverPackageRows.Clear();
            foreach (DriverPackageEntry pkg in _cachedDriverStoreReport.Packages)
            {
                DriverPackageRows.Add(new DriverPackageRowViewModel(pkg));
            }
        }
        catch
        {
        }
    }

    private ShieldPrivacyReport BuildLiveShieldPrivacyReport(CancellationToken cancellationToken)
    {
        Stopwatch sw = Stopwatch.StartNew();
        BrowserPushScanReport push = _browserPushScanner.Scan(cancellationToken);
        IReadOnlyList<HygieneToggleState> toggles = _hygieneManager.ReadToggleStates();
        IReadOnlyList<ContextMenuGhostEntry> ghosts = _hygieneManager.ScanContextMenuGhosts();
        IReadOnlyList<SystemSpaceGiantEntry> giants = _hygieneManager.InspectSystemSpaceGiants();
        sw.Stop();

        return new ShieldPrivacyReport
        {
            BrowserPush = push,
            HygieneToggles = toggles,
            ContextMenuGhosts = ghosts,
            SpaceGiants = giants,
            Duration = sw.Elapsed,
            IsDemo = false
        };
    }

    private void PresentShieldPrivacyReport(ShieldPrivacyReport report)
    {
        BentoCards.Clear();
        BrowserPushRows.Clear();
        HygieneToggleRows.Clear();
        DebloatRuleRows.Clear();
        ContextMenuGhostRows.Clear();

        foreach (BrowserNotificationGrant grant in report.BrowserPush.Grants)
        {
            BrowserPushRows.Add(new BrowserPushGrantRowViewModel(grant, () => { }));
        }

        IReadOnlyList<DebloatRuleStatus> debloatRules = IsDemoMode
            ? DemoData.GetDebloatDemoStatuses()
            : _debloatManager.GetRuleStatuses();

        foreach (DebloatRuleStatus rule in debloatRules)
        {
            DebloatRuleRows.Add(new DebloatRuleRowViewModel(rule, OnDebloatRuleSwitched));
        }

        HasDriftedDebloatRules = debloatRules.Any(r => r.HasDriftedAfterUpdate);

        foreach (ContextMenuGhostEntry ghost in report.ContextMenuGhosts)
        {
            ContextMenuGhostRows.Add(new ContextMenuGhostRowViewModel(ghost));
        }

        int riskyPushCount = report.BrowserPush.Grants.Count(g =>
            g.RiskLevel is BrowserPushRiskLevel.HighRiskScareware or BrowserPushRiskLevel.Suspicious);
        int policyHijacks = report.BrowserPush.PolicyFindings.Count(p => p.IsSuspiciousHijack);
        int appliedDebloatCount = debloatRules.Count(r => r.IsApplied);
        int driftedCount = debloatRules.Count(r => r.HasDriftedAfterUpdate);

        AddStaticBentoCard("push", "Browser Push Nuker", $"{riskyPushCount} risky",
            $"{report.BrowserPush.Grants.Count} total grants · {policyHijacks} forced policies", "\uEA18", "#10B981");
        AddStaticBentoCard("denag", "Copilot, Recall & Debloat", $"{appliedDebloatCount} / {debloatRules.Count} active",
            driftedCount > 0 ? $"{driftedCount} drifted after update · JSON undo" : "Transparent HKCU JSON snapshots", "\uE713", "#06B6D4");
        AddStaticBentoCard("ghosts", "Context-Menu Ghosts", $"{report.ContextMenuGhosts.Count} orphaned",
            "Missing right-click .exe / .dll targets", "\uE8B7", "#38BDF8");
        AddStaticBentoCard("scrubber", "Privacy & URL Sanitizer", "Offline",
            "EXIF / Office scrubber & utm_* cleaner", "\uE72E", "#34D399");

        HeadlineNumber = (riskyPushCount + report.ContextMenuGhosts.Count + policyHijacks).ToString();
        HeadlineUnit = "exposures";
        HeadlineSuffix = "detected across browser push & shell hygiene";
        HeadlineDetail = $"{riskyPushCount} scareware/spam push notification grants · {policyHijacks} forced browser policy alerts · {report.ContextMenuGhosts.Count} orphaned Explorer menu ghosts.";

        CurrentStage = SectionViewStage.Results;
    }

    private void ExecuteBlockSelectedPushGrants()
    {
        List<BrowserPushGrantRowViewModel> selected = BrowserPushRows.Where(r => r.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusBannerText = "Select at least one browser notification origin to block.";
            return;
        }

        BrowserPushRevokeResult res = _browserPushScanner.RevokeGrants(
            selected.Select(s => s.Grant),
            deleteInsteadOfBlock: false,
            allowWhileBrowserRunning: false,
            isDemoMode: IsDemoMode);

        if (res.WasDemoNoOp)
        {
            StatusBannerText = $"Demo Mode: Simulated backing up profiles & blocking {res.RevokedCount} notification sender(s).";
            return;
        }

        if (res.BlockedRunningBrowsers.Count > 0)
        {
            StatusBannerText = $"Close {string.Join(", ", res.BlockedRunningBrowsers)} first so profile changes are not overwritten on exit.";
            return;
        }

        foreach (BrowserPushGrantRowViewModel done in selected)
        {
            BrowserPushRows.Remove(done);
        }

        StatusBannerText = $"Backed up browser profile(s) and blocked {res.RevokedCount} notification origin(s).";
    }

    private void ExecuteRemoveSelectedContextGhosts()
    {
        List<ContextMenuGhostRowViewModel> selected = ContextMenuGhostRows.Where(g => g.IsSelected).ToList();
        if (selected.Count == 0)
        {
            StatusBannerText = "No orphaned context-menu items selected.";
            return;
        }

        int removed = _hygieneManager.RemoveContextMenuGhosts(selected.Select(s => s.Entry), IsDemoMode);
        if (IsDemoMode)
        {
            StatusBannerText = $"Demo Mode: Simulated backing up & removing {removed} orphaned Explorer context-menu key(s).";
            return;
        }

        foreach (ContextMenuGhostRowViewModel item in selected)
        {
            ContextMenuGhostRows.Remove(item);
        }

        StatusBannerText = $"Backed up HKCU snapshot and removed {removed} orphaned Explorer context-menu key(s).";
    }

    private void ExecuteRestoreHygieneSnapshot()
    {
        (bool ok, string msg) = _debloatManager.RestoreLatestSnapshot(IsDemoMode);
        if (!ok && !IsDemoMode)
        {
            (ok, msg) = _hygieneManager.RestoreLatestSnapshot(IsDemoMode);
        }

        if (ok && !IsDemoMode)
        {
            ReloadLiveDebloatRows();
        }
        StatusBannerText = msg;
    }

    private void OnDebloatRuleSwitched(DebloatRuleRowViewModel row, bool enabled)
    {
        bool ok = _debloatManager.ApplyRule(row.Id, enabled, IsDemoMode);
        if (ok)
        {
            if (!IsDemoMode)
            {
                HasDriftedDebloatRules = _debloatManager.GetRuleStatuses().Any(r => r.HasDriftedAfterUpdate);
            }
            StatusBannerText = IsDemoMode
                ? $"Demo Mode: Simulated HKCU toggle '{row.Title}' ({(enabled ? "Applied" : "Default")})."
                : $"Saved JSON undo snapshot and updated '{row.Title}'.";
        }
    }

    private void ExecuteReapplyDriftedDebloat()
    {
        int count = IsDemoMode ? 1 : _debloatManager.ReapplyDriftedRules(IsDemoMode);
        HasDriftedDebloatRules = false;
        if (!IsDemoMode)
        {
            ReloadLiveDebloatRows();
        }
        StatusBannerText = count > 0
            ? $"Re-applied {count} setting(s) that drifted after a Windows Update."
            : "All saved debloat preferences match current HKCU registry state.";
    }

    private void ReloadLiveDebloatRows()
    {
        DebloatRuleRows.Clear();
        IReadOnlyList<DebloatRuleStatus> updated = _debloatManager.GetRuleStatuses();
        foreach (DebloatRuleStatus rule in updated)
        {
            DebloatRuleRows.Add(new DebloatRuleRowViewModel(rule, OnDebloatRuleSwitched));
        }
        HasDriftedDebloatRules = updated.Any(r => r.HasDriftedAfterUpdate);
    }

    private void ExecuteSqueezeMediaFiles()
    {
        OpenFileDialog dlg = new()
        {
            Title = "Select JPEG or PNG Photos to Squeeze (Originals Backed Up to Recycle Bin)",
            Filter = "Photos (*.jpg;*.jpeg;*.png)|*.jpg;*.jpeg;*.png",
            Multiselect = true
        };

        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0)
        {
            return;
        }

        long savedTotal = 0;
        int squeezedCount = 0;
        foreach (string path in dlg.FileNames)
        {
            MediaSqueezeResult res = _mediaSqueezer.SqueezeImageFile(path, jpegQuality: 82, sendOriginalToRecycleBin: true);
            if (res.Succeeded && res.SavedBytes > 0)
            {
                squeezedCount++;
                savedTotal += res.SavedBytes;
            }
        }

        StatusBannerText = squeezedCount > 0
            ? $"Squeezed {squeezedCount} photo(s) and saved {ByteFormatter.Format(savedTotal)} (originals moved safely to Recycle Bin)."
            : "Selected photos are already optimally compressed.";
    }

    private void ExecuteExportHistoryLog()
    {
        SaveFileDialog dlg = new()
        {
            Title = "Export ClearMyWindows Cleanup Audit Log",
            Filter = "Plain Text Audit Log (*.txt)|*.txt",
            FileName = $"ClearMyWindows-CleanupLog-{DateTime.Now:yyyyMMdd}.txt"
        };

        if (dlg.ShowDialog() != true || string.IsNullOrWhiteSpace(dlg.FileName))
        {
            return;
        }

        _historyStore.ExportPlainTextLog(dlg.FileName);
        StatusBannerText = $"Exported cleanup audit & restore log to {dlg.FileName}.";
    }

    private void ExecuteCyclePreviewSchedule()
    {
        PreviewScheduleSettings cur = _schedulerManager.LoadSettings();
        (PreviewScheduleFrequency nextFreq, int nextGb) = (cur.Frequency, cur.LowStorageThresholdGb) switch
        {
            (PreviewScheduleFrequency.Off, _) => (PreviewScheduleFrequency.Daily, 20),
            (PreviewScheduleFrequency.Daily, 20) => (PreviewScheduleFrequency.Weekly, 20),
            (PreviewScheduleFrequency.Weekly, 20) => (PreviewScheduleFrequency.Daily, 40),
            (PreviewScheduleFrequency.Daily, 40) => (PreviewScheduleFrequency.Daily, 10),
            _ => (PreviewScheduleFrequency.Off, 20)
        };

        string exe = Environment.ProcessPath ?? "ClearMyWindows.exe";
        (_, string msg) = _schedulerManager.ApplySchedule(nextFreq, nextGb, exe, IsDemoMode);
        UpdateScheduleLabelFromSettings(new PreviewScheduleSettings(nextFreq, nextGb));
        StatusBannerText = msg;
    }

    private void UpdateScheduleLabelFromSettings(PreviewScheduleSettings s)
    {
        ScheduleButtonLabel = s.Frequency == PreviewScheduleFrequency.Off
            ? "Preview Schedule: Off"
            : $"Schedule: {s.Frequency} (< {s.LowStorageThresholdGb} GB alert)";
    }

    public async Task OpenCustomSpaceLensFolderAsync(string targetFolderPath)
    {
        if (string.IsNullOrWhiteSpace(targetFolderPath) || !Directory.Exists(targetFolderPath))
        {
            return;
        }

        CurrentSection = ToolSection.SpaceLens;
        SectionThemeChanged?.Invoke(CurrentDescriptor);
        CurrentStage = SectionViewStage.Scanning;
        ScanningPathSubtitle = targetFolderPath;

        SpaceLensNode root = await _spaceLensScanner.ScanAsync(
            targetFolderPath,
            new Progress<string>(p => ScanningPathSubtitle = p));
        _cachedSpaceLensRoot = root;
        PresentSpaceLensRoot(root);
    }

    private void ExecuteSanitizeClipboardUrls()
    {
        try
        {
            string current = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
            if (string.IsNullOrWhiteSpace(current))
            {
                StatusBannerText = "Clipboard does not currently contain text or URLs.";
                return;
            }

            ClipboardSanitizeResult result = ClipboardSanitizer.SanitizeText(current);
            if (!result.WasModified)
            {
                StatusBannerText = "Clipboard URLs are already clean (0 tracking parameters found).";
                return;
            }

            Clipboard.SetText(result.SanitizedText);
            StatusBannerText = $"Stripped {result.ParametersStrippedCount} tracking parameter(s) ({string.Join(", ", result.StrippedParameterNames.Take(5))}) across {result.UrlsCleanedCount} URL(s).";
        }
        catch (Exception ex)
        {
            StatusBannerText = $"Clipboard access error: {ex.Message}";
        }
    }

    private void ExecuteScrubMetadataFiles()
    {
        OpenFileDialog dlg = new()
        {
            Title = "Select Images or Office Documents to Scrub Metadata Offline",
            Filter = "Images & Office Files (*.jpg;*.jpeg;*.png;*.webp;*.docx;*.xlsx;*.pptx)|*.jpg;*.jpeg;*.png;*.webp;*.docx;*.xlsx;*.pptx",
            Multiselect = true
        };

        if (dlg.ShowDialog() != true || dlg.FileNames.Length == 0)
        {
            return;
        }

        int filesScrubbed = 0;
        int totalFields = 0;
        foreach (string file in dlg.FileNames)
        {
            MetadataScrubFileResult res = _privacyScrubber.ScrubFile(file, replaceInPlaceViaRecycleBin: false);
            if (res.Succeeded)
            {
                filesScrubbed++;
                totalFields += res.StrippedFieldsCount;
            }
        }

        StatusBannerText = $"Wrote {filesScrubbed} clean '.clean' copy/copies ({totalFields} EXIF/GPS/XMP/Office metadata fields stripped).";
    }

    private async Task ExecuteCompactVhdxAsync(VhdxDiskRowViewModel row)
    {
        StatusBannerText = $"Compacting {row.DisplayName} via Win32 VirtDisk.dll…";
        VhdxCompactResult res = await _vhdxCompactor.CompactVirtualDiskAsync(
            row.FilePath,
            shutdownWslFirst: true,
            isDemoMode: IsDemoMode);
        StatusBannerText = res.Message;
    }

    private async Task ExecuteCleanSupersededDriversAsync()
    {
        List<DriverPackageRowViewModel> selected = DriverPackageRows
            .Where(d => d.IsSelected && d.CanToggle)
            .ToList();

        if (selected.Count == 0)
        {
            StatusBannerText = "No superseded DriverStore packages selected.";
            return;
        }

        int removed = 0;
        string? lastMsg = null;
        foreach (DriverPackageRowViewModel row in selected)
        {
            (bool ok, bool needsAdmin, string msg) = await _driverStoreScanner.DeleteSupersededDriverAsync(row.Entry, IsDemoMode);
            lastMsg = msg;
            if (needsAdmin)
            {
                StatusBannerText = msg;
                return;
            }

            if (ok)
            {
                removed++;
                if (!IsDemoMode)
                {
                    DriverPackageRows.Remove(row);
                }
            }
        }

        StatusBannerText = IsDemoMode
            ? $"Demo Mode: Simulated removing {removed} superseded DriverStore package(s) via pnputil (latest active driver remained locked)."
            : (removed > 0 ? $"Removed {removed} superseded driver package(s) via pnputil." : (lastMsg ?? "No driver packages removed."));
    }

    private void AddStaticBentoCard(string key, string title, string valueText, string subText, string glyph, string accentHex)
    {
        Color accent = SectionThemeCatalog.ColorFromHex(accentHex);
        SolidColorBrush accentBrush = new(accent);
        accentBrush.Freeze();
        SolidColorBrush glowBrush = new(Color.FromArgb(44, accent.R, accent.G, accent.B));
        glowBrush.Freeze();

        BentoCards.Add(new BentoCardViewModel
        {
            Key = key,
            Title = title,
            FormattedBytes = valueText,
            ItemCountText = subText,
            IconGlyph = glyph,
            AccentBrush = accentBrush,
            TileGlowBrush = glowBrush
        });
    }

    private void ToggleCategoryFilter(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return;
        }

        if (_currentSection == ToolSection.Applications)
        {
            if (string.Equals(key, "updates", StringComparison.OrdinalIgnoreCase))
            {
                IsAppsUpdaterTabSelected = true;
            }
            else if (string.Equals(key, "installed", StringComparison.OrdinalIgnoreCase))
            {
                IsAppsUpdaterTabSelected = false;
            }
            return;
        }

        if (_currentSection is ToolSection.SpaceLens or ToolSection.Performance or ToolSection.Assistant or ToolSection.ShieldPrivacy)
        {
            return;
        }

        _activeCategoryFilter = string.Equals(_activeCategoryFilter, key, StringComparison.OrdinalIgnoreCase)
            ? null
            : key;

        foreach (BentoCardViewModel card in BentoCards)
        {
            card.IsActiveFilter = string.Equals(card.Key, _activeCategoryFilter, StringComparison.OrdinalIgnoreCase);
        }

        ApplyActiveFilters();
    }

    private void ApplyActiveFilters()
    {
        string query = _searchQuery.Trim();

        if (_currentSection is ToolSection.SmartCare or ToolSection.AITools or ToolSection.MyClutter or ToolSection.Applications)
        {
            FilteredChecklistItems.Clear();
            foreach (SelectableScanItemViewModel vm in _allCurrentChecklistItems)
            {
                if (!string.IsNullOrEmpty(_activeCategoryFilter) &&
                    !string.Equals(vm.CategoryKey, _activeCategoryFilter, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(query) &&
                    !vm.Title.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !vm.Path.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !vm.Subtitle.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                FilteredChecklistItems.Add(vm);
            }
        }

        if (_currentSection == ToolSection.Applications)
        {
            FilteredInstalledApps.Clear();
            foreach (InstalledAppRowViewModel app in _allInstalledApps)
            {
                if (!string.IsNullOrEmpty(query) &&
                    !app.DisplayName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !app.PublisherAndVersion.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !app.InstallLocationText.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                FilteredInstalledApps.Add(app);
            }
        }

        if (_currentSection == ToolSection.SpaceLens)
        {
            RenderCurrentSpaceLensNode();
        }

        if (_currentSection == ToolSection.Performance && _cachedPerformanceReport is not null)
        {
            StartupRows.Clear();
            foreach (StartupEntry entry in _cachedPerformanceReport.StartupEntries)
            {
                if (!string.IsNullOrEmpty(query) &&
                    !entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !entry.Command.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                StartupRows.Add(new StartupRowViewModel(entry));
            }

            TopProcessRows.Clear();
            long maxWs = _cachedPerformanceReport.TopProcesses.Count > 0
                ? _cachedPerformanceReport.TopProcesses.Max(p => p.WorkingSetBytes)
                : 1;
            foreach (ProcessResourceInfo proc in _cachedPerformanceReport.TopProcesses)
            {
                if (!string.IsNullOrEmpty(query) &&
                    !proc.ProcessName.Contains(query, StringComparison.OrdinalIgnoreCase) &&
                    !proc.Description.Contains(query, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                TopProcessRows.Add(new ProcessRowViewModel(proc, maxWs));
            }
        }
    }

    private void RecalculateSelectionSummary()
    {
        List<SelectableScanItemViewModel> selected = _allCurrentChecklistItems
            .Where(i => i.IsSelected && i.CanToggle)
            .ToList();

        long selectedBytes = selected.Sum(i => i.SizeBytes);
        string modeNote = _useRecycleBin ? "Moves safely to Recycle Bin" : "Permanent deletion";

        if (selected.Count == 0)
        {
            SelectedSummaryText = Localizer["Summary_ZeroSelected"];
            CleanButtonText = Localizer["Btn_Clean"];
        }
        else
        {
            string formatted = ByteFormatter.Format(selectedBytes);
            SelectedSummaryText = $"{formatted} selected ({selected.Count} items) · {modeNote}";
            CleanButtonText = $"{Localizer["Btn_Clean"]} {formatted}";
        }

        OnPropertyChanged(nameof(CanExecuteClean));
        CleanSelectedCommand.RaiseCanExecuteChanged();
    }

    private async Task ExecuteCleanSelectedAsync()
    {
        List<SelectableScanItemViewModel> toClean = _allCurrentChecklistItems
            .Where(i => i.IsSelected && i.CanToggle)
            .ToList();

        if (toClean.Count == 0)
        {
            return;
        }

        CleanOperationResult result = await _cleaner.CleanItemsAsync(
            toClean.Select(vm => vm.Item),
            sendToRecycleBin: _useRecycleBin);

        if (result.WasDemoNoOp)
        {
            StatusBannerText = $"Demo Mode: Simulated cleaning {ByteFormatter.Format(result.ReclaimedBytes)} ({result.DeletedCount} items) to Recycle Bin — zero files touched.";
            return;
        }

        HashSet<string> cleanedPaths = new(
            toClean.Where(vm => !File.Exists(vm.Path) && !Directory.Exists(vm.Path)).Select(vm => vm.Path),
            StringComparer.OrdinalIgnoreCase);

        if (result.DeletedCount > 0)
        {
            _historyStore.RecordBatch(CurrentDescriptor.NavTitle, toClean.Select(vm => vm.Item), result);
        }

        _allCurrentChecklistItems.RemoveAll(vm => cleanedPaths.Contains(vm.Path));
        ApplyActiveFilters();
        RecalculateSelectionSummary();
        RefreshSystemHealthPill();

        string binSuffix = result.UsedRecycleBin ? "to the Windows Recycle Bin" : "permanently";
        string lockedNote = result.SkippedLockedCount > 0 ? $" ({result.SkippedLockedCount} active/locked items skipped)" : string.Empty;
        StatusBannerText = $"Reclaimed {ByteFormatter.Format(result.ReclaimedBytes)} ({result.DeletedCount} items moved {binSuffix}){lockedNote}.";
    }

    private void RefreshWingetCommandStates()
    {
        OnPropertyChanged(nameof(CanCheckWingetUpdates));
        OnPropertyChanged(nameof(CanUpgradeSelectedWinget));
        CheckWingetUpdatesCommand.RaiseCanExecuteChanged();
        UpgradeSelectedWingetCommand.RaiseCanExecuteChanged();
    }

    private async Task ExecuteCheckWingetUpdatesAsync()
    {
        if (!_isWingetOptInEnabled)
        {
            StatusBannerText = "Enable 'Opt-In App Updater' first — network access is strictly disabled by default.";
            return;
        }

        IsWingetBusy = true;
        WingetStatusLine = $"Running '{WingetUpdaterManager.CheckPreviewCommandText}'…";
        try
        {
            WingetCheckResult res = await _wingetUpdater.CheckWithoutInstallingAsync(
                isDemoMode: IsDemoMode,
                demoCandidatesProvider: DemoData.GetWingetDemoCandidates);

            WingetUpdateRows.Clear();
            foreach (WingetUpdateCandidate candidate in res.Candidates)
            {
                WingetUpdateRows.Add(new WingetUpdateRowViewModel(candidate, RefreshWingetCommandStates));
            }

            WingetStatusLine = res.Message;
            StatusBannerText = res.Message;
        }
        catch (Exception ex)
        {
            WingetStatusLine = $"winget preview error: {ex.Message}";
            StatusBannerText = WingetStatusLine;
        }
        finally
        {
            IsWingetBusy = false;
        }
    }

    private async Task ExecuteUpgradeSelectedWingetAsync()
    {
        if (!_isWingetOptInEnabled)
        {
            StatusBannerText = "Enable 'Opt-In App Updater' first before running winget upgrades.";
            return;
        }

        List<WingetUpdateRowViewModel> selectedRows = WingetUpdateRows.Where(r => r.IsSelected).ToList();
        if (selectedRows.Count == 0)
        {
            StatusBannerText = "Check at least one package update to upgrade.";
            return;
        }

        IsWingetBusy = true;
        WingetStatusLine = $"Upgrading {selectedRows.Count} selected package(s) via winget…";
        try
        {
            WingetUpgradeResult res = await _wingetUpdater.UpgradeSelectedAsync(
                selectedRows.Select(r => r.Candidate),
                isDemoMode: IsDemoMode);

            if (!IsDemoMode && res.UpgradedPackageIds.Count > 0)
            {
                HashSet<string> upgradedSet = new(res.UpgradedPackageIds, StringComparer.OrdinalIgnoreCase);
                foreach (WingetUpdateRowViewModel row in selectedRows.Where(r => upgradedSet.Contains(r.PackageId)))
                {
                    WingetUpdateRows.Remove(row);
                }
            }

            WingetStatusLine = res.Message;
            StatusBannerText = res.Message;
        }
        catch (Exception ex)
        {
            WingetStatusLine = $"winget upgrade error: {ex.Message}";
            StatusBannerText = WingetStatusLine;
        }
        finally
        {
            IsWingetBusy = false;
        }
    }

    private void ExecuteCopyWingetCommand(object? param)
    {
        if (param is string singleCmd && !string.IsNullOrWhiteSpace(singleCmd))
        {
            CopyPathToClipboard(singleCmd);
            return;
        }

        if (param is WingetUpdateRowViewModel row && !string.IsNullOrWhiteSpace(row.UpgradeCommand))
        {
            CopyPathToClipboard(row.UpgradeCommand);
            return;
        }

        List<WingetUpdateRowViewModel> targetRows = WingetUpdateRows.Where(r => r.IsSelected).ToList();
        if (targetRows.Count == 0)
        {
            targetRows = WingetUpdateRows.ToList();
        }

        string cmdToCopy = targetRows.Count > 0
            ? WingetUpdaterManager.BuildBatchUpgradeCommands(targetRows.Select(r => r.PackageId))
            : WingetUpdaterManager.CheckPreviewCommandText;

        CopyPathToClipboard(cmdToCopy);
    }

    private void LaunchAppUninstaller(InstalledAppInfo app)
    {
        if (IsDemoMode)
        {
            StatusBannerText = $"Demo Mode: Simulated launching official uninstaller for {app.DisplayName}.";
            return;
        }

        bool started = _appScanner.LaunchOfficialUninstaller(app, isDemoMode: false);
        StatusBannerText = started
            ? $"Launched official vendor uninstaller for {app.DisplayName}."
            : $"Could not launch uninstaller for {app.DisplayName}.";
    }

    private void ExecuteEmptyRecycleBin()
    {
        if (IsDemoMode)
        {
            StatusBannerText = "Demo Mode: Simulated emptying Windows Recycle Bin (no files modified).";
            return;
        }

        bool ok = _cleaner.EmptySystemRecycleBin();
        RefreshSystemHealthPill();
        StatusBannerText = ok
            ? "Windows Recycle Bin emptied."
            : "Recycle Bin is already empty.";
    }

    public void AddPathToExclusions(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (_exclusionStore.Add(path, "Added from ClearMyWindows UI"))
        {
            _allCurrentChecklistItems.RemoveAll(i => _exclusionStore.IsExcluded(i.Path));
            ApplyActiveFilters();
            RecalculateSelectionSummary();
            StatusBannerText = $"Added '{path}' to persistent exclusions.";
        }
        else
        {
            StatusBannerText = $"'{path}' is already in exclusions.";
        }
    }

    public void RefreshAfterExclusionsEdited()
    {
        _allCurrentChecklistItems.RemoveAll(i => _exclusionStore.IsExcluded(i.Path));
        ApplyActiveFilters();
        RecalculateSelectionSummary();
        if (_currentSection == ToolSection.Assistant)
        {
            PresentAssistantStage();
        }
    }

    private void RevealPathInExplorer(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (IsDemoMode && !File.Exists(path) && !Directory.Exists(path))
        {
            StatusBannerText = $"Demo Mode path: {path}";
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
            else if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{path}\"",
                    UseShellExecute = true
                });
            }
        }
        catch (Exception ex)
        {
            StatusBannerText = $"Unable to open Explorer: {ex.Message}";
        }
    }

    private void CopyPathToClipboard(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        try
        {
            Clipboard.SetText(text);
            StatusBannerText = $"Copied to clipboard: {text}";
        }
        catch (Exception)
        {
            // Headless clipboard lock fallback
        }
    }

    private static string? ExtractPath(object? param) => param switch
    {
        string s => s,
        SelectableScanItemViewModel s => s.Path,
        InstalledAppRowViewModel a => a.Path,
        SpaceLensRowViewModel l => l.Path,
        StartupRowViewModel st => st.Path,
        _ => null
    };

    private void UpdateResultsVisibilityFlags()
    {
        OnPropertyChanged(nameof(IsChecklistResultsVisible));
        OnPropertyChanged(nameof(IsMyClutterResultsVisible));
        OnPropertyChanged(nameof(IsShieldPrivacyResultsVisible));
        OnPropertyChanged(nameof(IsApplicationsResultsVisible));
        OnPropertyChanged(nameof(IsSpaceLensResultsVisible));
        OnPropertyChanged(nameof(IsPerformanceResultsVisible));
        OnPropertyChanged(nameof(IsAssistantResultsVisible));
        OnPropertyChanged(nameof(IsBottomCleanBarVisible));
    }

    public static bool TryParseSection(string raw, out ToolSection section)
    {
        string normalized = raw.Trim().Replace("-", "").Replace("_", "").Replace(" ", "").ToLowerInvariant();
        section = normalized switch
        {
            "smartcare" or "junk" => ToolSection.SmartCare,
            "aitools" or "ai" => ToolSection.AITools,
            "shieldprivacy" or "shield" or "privacy" => ToolSection.ShieldPrivacy,
            "applications" or "apps" or "uninstaller" => ToolSection.Applications,
            "spacelens" or "disk" or "lens" => ToolSection.SpaceLens,
            "myclutter" or "clutter" or "duplicates" => ToolSection.MyClutter,
            "performance" or "startup" => ToolSection.Performance,
            "assistant" => ToolSection.Assistant,
            _ => ToolSection.SmartCare
        };
        return normalized is "smartcare" or "junk" or "aitools" or "ai" or "shieldprivacy" or "shield" or "privacy"
            or "applications" or "apps" or "uninstaller" or "spacelens" or "disk" or "lens"
            or "myclutter" or "clutter" or "duplicates" or "performance" or "startup" or "assistant";
    }
}
