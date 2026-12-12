using System.Windows.Media;
using ClearMyWindows.App.Themes;
using ClearMyWindows.Core.Models;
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
    public string Subtitle => Item.Subtitle;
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
