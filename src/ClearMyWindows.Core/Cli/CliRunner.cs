using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using ClearMyWindows.Core.Cleaning;
using ClearMyWindows.Core.Demo;
using ClearMyWindows.Core.History;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Cli;

public sealed record CliOptionsParsed(
    bool IsCli,
    bool IsDryRun,
    bool IsJson,
    bool IsClean,
    bool IsNotify,
    bool IsDemo,
    int? LowStorageThresholdGb,
    string? SpaceLensTargetDir,
    IReadOnlyList<string> Problems)
{
    public static CliOptionsParsed Parse(IReadOnlyList<string> args)
    {
        bool isCli = false;
        bool explicitClean = false;
        bool isJson = false;
        bool isNotify = false;
        bool isDemo = false;
        int? lowStorageGb = null;
        string? spaceLensDir = null;
        bool explicitDryRun = false;
        List<string> problems = [];

        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            if (a.Equals("--cli", StringComparison.OrdinalIgnoreCase))
            {
                isCli = true;
            }
            else if (a.Equals("--dry-run", StringComparison.OrdinalIgnoreCase))
            {
                explicitDryRun = true;
            }
            else if (a.Equals("--json", StringComparison.OrdinalIgnoreCase))
            {
                isJson = true;
            }
            else if (a.Equals("--clean", StringComparison.OrdinalIgnoreCase))
            {
                explicitClean = true;
            }
            else if (a.Equals("--notify", StringComparison.OrdinalIgnoreCase))
            {
                isNotify = true;
            }
            else if (a.Equals("--demo", StringComparison.OrdinalIgnoreCase))
            {
                isDemo = true;
            }
            else if (a.StartsWith("--low-storage-gb=", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(a["--low-storage-gb=".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int gb) && gb > 0)
                {
                    lowStorageGb = gb;
                }
                else
                {
                    problems.Add("--low-storage-gb needs a whole number above 0.");
                }
            }
            else if (a.Equals("--low-storage-gb", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
            {
                if (int.TryParse(args[++i], NumberStyles.Integer, CultureInfo.InvariantCulture, out int gb) && gb > 0)
                {
                    lowStorageGb = gb;
                }
                else
                {
                    problems.Add("--low-storage-gb needs a whole number above 0.");
                }
            }
            else if (a.StartsWith("--space-lens=", StringComparison.OrdinalIgnoreCase))
            {
                spaceLensDir = a["--space-lens=".Length..].Trim('"');
            }
            else if (a.Equals("--space-lens", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
            {
                spaceLensDir = args[++i].Trim('"');
            }
            else
            {
                problems.Add($"Unknown option or missing value: {a}");
            }
        }

        // SAFETY INVARIANT: --notify (scheduled preview) NEVER deletes unattended, and --dry-run always wins!
        bool allowClean = explicitClean && !isNotify && !explicitDryRun;
        bool isDryRun = !allowClean;

        return new CliOptionsParsed(
            IsCli: isCli,
            IsDryRun: isDryRun,
            IsJson: isJson,
            IsClean: allowClean,
            IsNotify: isNotify,
            IsDemo: isDemo,
            LowStorageThresholdGb: lowStorageGb,
            SpaceLensTargetDir: spaceLensDir,
            Problems: problems);
    }
}

public sealed record CliJsonItem(
    string Title,
    string Path,
    long SizeBytes,
    string FormattedSize,
    bool SelectedByDefault,
    bool IsReadOnly,
    string SafetyReason);

public sealed record CliJsonCategory(
    string Key,
    string Title,
    long ReclaimableBytes,
    IReadOnlyList<CliJsonItem> Items);

public sealed record CliJsonCleanSummary(
    int DeletedCount,
    long ReclaimedBytes,
    bool SentToRecycleBin,
    int SkippedLockedCount);

public sealed record CliJsonOutput(
    string Mode,
    DateTimeOffset GeneratedAtUtc,
    bool IsDemo,
    long FreeDiskBytes,
    int? LowStorageThresholdGb,
    bool LowStorageAlertTriggered,
    long TotalReclaimableBytes,
    long DefaultSelectedSafeBytes,
    IReadOnlyList<CliJsonCategory> Categories,
    CliJsonCleanSummary? CleanResult);

/// <summary>
/// Headless command-line runner (--cli) defaulting strictly to non-destructive preview (--dry-run),
/// supporting structured --json output, Recycle-Bin-only safe --clean logged to CleanupHistoryStore,
/// --low-storage-gb threshold checks, and non-intrusive --notify preview alerts.
/// </summary>
public sealed class CliRunner
{
    /// <summary>Exit code for a wrong option, the same as the Mac app's command line.</summary>
    public const int UsageError = 64;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore _exclusions;
    private readonly CleanupHistoryStore _historyStore;
    private readonly StorageTrendStore _trendStore;
    private readonly long? _freeDiskBytesOverride;
    private readonly Action<string, string>? _notificationSinkOverride;

    public CliRunner(
        EnvironmentPaths? paths = null,
        ExclusionStore? exclusions = null,
        CleanupHistoryStore? historyStore = null,
        StorageTrendStore? trendStore = null,
        long? freeDiskBytesOverride = null,
        Action<string, string>? notificationSinkOverride = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions ?? new ExclusionStore(paths: _paths);
        _historyStore = historyStore ?? new CleanupHistoryStore(paths: _paths);
        _trendStore = trendStore ?? new StorageTrendStore(paths: _paths);
        _freeDiskBytesOverride = freeDiskBytesOverride;
        _notificationSinkOverride = notificationSinkOverride;
    }

    public async Task<int> RunAsync(
        IReadOnlyList<string> rawArgs,
        TextWriter stdout,
        TextWriter? stderr = null,
        CancellationToken cancellationToken = default)
    {
        CliOptionsParsed opts = CliOptionsParsed.Parse(rawArgs);
        if (opts.Problems.Count > 0)
        {
            // A typo next to --clean must not run with settings nobody asked for.
            await (stderr ?? stdout).WriteLineAsync("ClearMyWindows: " + string.Join(" ", opts.Problems));
            return UsageError;
        }

        ScanReport smartCare;
        ScanReport aiTools;

        if (opts.IsDemo)
        {
            smartCare = DemoData.GetSmartCareReport();
            aiTools = DemoData.GetAIToolsReport();
        }
        else
        {
            JunkScanner junk = new(_paths, _exclusions);
            AIToolsScanner ai = new(_paths, _exclusions);
            smartCare = await junk.ScanAsync(cancellationToken: cancellationToken);
            aiTools = await ai.ScanAsync(cancellationToken: cancellationToken);
        }

        List<ScanCategoryGroup> allGroups = [.. smartCare.Groups, .. aiTools.Groups];
        long totalReclaimable = allGroups.Sum(g => g.ReclaimableBytes);
        List<ScanItem> safeDefaultSelected = allGroups
            .SelectMany(g => g.Items)
            .Where(i => !i.IsReadOnly && i.IsSelectedByDefault && i.SafetyLevel == CleanupSafetyLevel.Safe)
            .ToList();
        long safeSelectedBytes = safeDefaultSelected.Sum(i => i.SizeBytes);

        SystemHealthSnapshot health = opts.IsDemo
            ? DemoData.GetSystemHealth()
            : StartupScanner.ReadSystemHealthSnapshot();

        long freeBytes = _freeDiskBytesOverride ?? health.FreeDiskBytes;
        bool lowStorageTriggered = opts.LowStorageThresholdGb.HasValue &&
                                   freeBytes < opts.LowStorageThresholdGb.Value * 1024L * 1024L * 1024L;

        if (!opts.IsDemo)
        {
            Dictionary<string, long> trendMap = allGroups
                .GroupBy(g => g.Title, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.ReclaimableBytes), StringComparer.OrdinalIgnoreCase);
            _trendStore.RecordSnapshot(freeBytes, health.TotalDiskBytes, trendMap);
        }

        CliJsonCleanSummary? cleanSummary = null;
        if (opts.IsClean && safeDefaultSelected.Count > 0)
        {
            RecycleBinCleaner cleaner = new(_exclusions, isDemoMode: opts.IsDemo);
            CleanOperationResult res = await cleaner.CleanItemsAsync(
                safeDefaultSelected,
                sendToRecycleBin: true,
                cancellationToken: cancellationToken);

            cleanSummary = new CliJsonCleanSummary(
                DeletedCount: res.DeletedCount,
                ReclaimedBytes: res.ReclaimedBytes,
                SentToRecycleBin: true,
                SkippedLockedCount: res.SkippedLockedCount);

            if (!opts.IsDemo && res.DeletedCount > 0)
            {
                _historyStore.RecordBatch("CLI (--clean)", safeDefaultSelected, res);
            }
        }

        if (opts.IsNotify)
        {
            string title = lowStorageTriggered
                ? $"Low Disk Space ({ByteFormatter.Format(freeBytes)} free) · {ByteFormatter.Format(safeSelectedBytes)} ready to reclaim"
                : $"ClearMyWindows Preview · {ByteFormatter.Format(safeSelectedBytes)} safe to reclaim";
            string body = lowStorageTriggered
                ? $"System drive dropped below {opts.LowStorageThresholdGb} GB threshold. Open ClearMyWindows to review and move caches to Recycle Bin."
                : $"Found {ByteFormatter.Format(totalReclaimable)} total caches across {allGroups.Count} categories (preview only — no files modified).";

            DispatchNotification(title, body, opts.IsDemo);
        }

        if (opts.IsJson)
        {
            CliJsonOutput payload = new(
                Mode: opts.IsDryRun ? "dry-run" : "clean",
                GeneratedAtUtc: DateTimeOffset.UtcNow,
                IsDemo: opts.IsDemo,
                FreeDiskBytes: freeBytes,
                LowStorageThresholdGb: opts.LowStorageThresholdGb,
                LowStorageAlertTriggered: lowStorageTriggered,
                TotalReclaimableBytes: totalReclaimable,
                DefaultSelectedSafeBytes: safeSelectedBytes,
                Categories: allGroups.Select(g => new CliJsonCategory(
                    Key: g.Key,
                    Title: g.Title,
                    ReclaimableBytes: g.ReclaimableBytes,
                    Items: g.Items.Select(i => new CliJsonItem(
                        Title: i.Title,
                        Path: i.Path,
                        SizeBytes: i.SizeBytes,
                        FormattedSize: ByteFormatter.Format(i.SizeBytes),
                        SelectedByDefault: i.IsSelectedByDefault && !i.IsReadOnly,
                        IsReadOnly: i.IsReadOnly,
                        SafetyReason: i.SafetyReason)).ToList())).ToList(),
                CleanResult: cleanSummary);

            await stdout.WriteLineAsync(JsonSerializer.Serialize(payload, JsonOpts));
        }
        else
        {
            string modeBanner = opts.IsDryRun
                ? "PREVIEW / DRY-RUN (zero files modified; pass --clean to move safe caches to Recycle Bin)"
                : "CLEAN (safe default-selected items moved to Windows Recycle Bin)";

            await stdout.WriteLineAsync($"ClearMyWindows CLI — {modeBanner}");
            await stdout.WriteLineAsync($"Free Disk Space:  {ByteFormatter.Format(freeBytes)}");
            if (lowStorageTriggered)
            {
                await stdout.WriteLineAsync($"LOW STORAGE ALERT: Free space is below {opts.LowStorageThresholdGb} GB threshold!");
            }
            await stdout.WriteLineAsync($"Safe Default:     {ByteFormatter.Format(safeSelectedBytes)} ({safeDefaultSelected.Count} locations)");
            await stdout.WriteLineAsync($"Total Reclaimable:{ByteFormatter.Format(totalReclaimable)}");
            await stdout.WriteLineAsync(new string('-', 74));

            foreach (ScanCategoryGroup group in allGroups)
            {
                await stdout.WriteLineAsync($"[{group.Title}] — {ByteFormatter.Format(group.ReclaimableBytes)}");
                foreach (ScanItem item in group.Items)
                {
                    string marker = item.IsReadOnly ? "[INSPECT]" : (item.IsSelectedByDefault ? "[SAFE]   " : "[OPT-IN] ");
                    await stdout.WriteLineAsync($"  {marker} {ByteFormatter.Format(item.SizeBytes),9}  {item.Path}");
                    await stdout.WriteLineAsync($"             Why safe: {item.SafetyReason}");
                }
                await stdout.WriteLineAsync();
            }

            if (cleanSummary is not null)
            {
                await stdout.WriteLineAsync(
                    $"Cleaned {ByteFormatter.Format(cleanSummary.ReclaimedBytes)} ({cleanSummary.DeletedCount} items moved to Windows Recycle Bin).");
            }
        }

        await stdout.FlushAsync(cancellationToken);
        return 0;
    }

    private void DispatchNotification(string title, string body, bool isDemo)
    {
        if (_notificationSinkOverride is not null)
        {
            _notificationSinkOverride(title, body);
            return;
        }

        if (isDemo || !RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return;
        }

        try
        {
            string safeTitle = System.Security.SecurityElement.Escape(title) ?? "ClearMyWindows";
            string safeBody = System.Security.SecurityElement.Escape(body) ?? string.Empty;

            string psScript = $$"""
                [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
                [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null
                $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
                $xml.LoadXml('<toast><visual><binding template="ToastGeneric"><text>{{safeTitle}}</text><text>{{safeBody}}</text></binding></visual></toast>')
                $toast = [Windows.UI.Notifications.ToastNotification]::new($xml)
                [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier('{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe').Show($toast)
                """;

            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.PowerShell,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add(psScript);

            using Process? p = Process.Start(psi);
            p?.WaitForExit(4000);
        }
        catch
        {
            // Silently ignore if Windows notifications are suppressed or headless
        }
    }
}
