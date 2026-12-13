using ClearMyWindows.Core.Localization;
using ClearMyWindows.Core.Utilities;
using ClearMyWindows.Core.VirtualDisks;

namespace ClearMyWindows.Core.Diagnostics;

public enum SystemStorageManagementKind
{
    OsManagedDoNotTouch,
    GuidedSystemCommand,
    SafeToClean
}

public sealed record SystemStorageBreakdownPart
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Path { get; init; }
    public required long SizeBytes { get; init; }
    public required SystemStorageManagementKind ManagementKind { get; init; }
    public required string PlainEnglishExplanation { get; init; }
    public required string RecommendedAction { get; init; }
}

public sealed record KnownStorageBugFinding
{
    public required string BugId { get; init; }
    public required string Title { get; init; }
    public required string AffectedPath { get; init; }
    public required long SizeBytes { get; init; }
    public required bool NeverDeleteDirectly { get; init; }
    public required string PlainEnglishDiagnosis { get; init; }
    public required string SafeRemediationAdvice { get; init; }
}

public sealed record SystemDataExplanationReport
{
    public required IReadOnlyList<SystemStorageBreakdownPart> Parts { get; init; }
    public required IReadOnlyList<KnownStorageBugFinding> KnownBugs { get; init; }
    public long TotalExplainedBytes => Parts.Sum(p => p.SizeBytes);
}

/// <summary>
/// Splits opaque Windows "System & Reserved" storage into plain-English named components
/// and detects known Windows storage-exhaustion bugs (such as runaway CapabilityAccessManager.db-wal
/// growth resolved by KB5095093 and CBS/makecab Windows\Temp cab_* loops).
/// </summary>
public sealed class SystemDataExplainer
{
    public const long DefaultCamWalBugThresholdBytes = 512L * 1024 * 1024; // 512 MB
    public const long DefaultCbsLogBugThresholdBytes = 1024L * 1024 * 1024; // 1 GB

    private readonly EnvironmentPaths _paths;
    private readonly long _camWalThresholdBytes;
    private readonly long _cbsLogThresholdBytes;

    public SystemDataExplainer(
        EnvironmentPaths? paths = null,
        long camWalThresholdBytes = DefaultCamWalBugThresholdBytes,
        long cbsLogThresholdBytes = DefaultCbsLogBugThresholdBytes)
    {
        _paths = paths ?? new EnvironmentPaths();
        _camWalThresholdBytes = Math.Max(1024, camWalThresholdBytes);
        _cbsLogThresholdBytes = Math.Max(1024, cbsLogThresholdBytes);
    }

    public SystemDataExplanationReport Analyze(
        string? systemDriveRootOverride = null,
        CancellationToken cancellationToken = default,
        AppLocalizer? localizer = null)
    {
        string driveRoot = systemDriveRootOverride
            ?? Path.GetPathRoot(_paths.WindowsDir)
            ?? @"C:\";

        List<SystemStorageBreakdownPart> parts = [];

        // 1. Hibernation Reserve (hiberfil.sys)
        long hiberBytes = TryReadSpecialFileLength(driveRoot, "hiberfil.sys");
        if (hiberBytes > 0)
        {
            parts.Add(new SystemStorageBreakdownPart
            {
                Id = "sys-hiberfil",
                Title = "Hibernation & Fast Startup (hiberfil.sys)",
                Path = Path.Combine(driveRoot, "hiberfil.sys"),
                SizeBytes = hiberBytes,
                ManagementKind = SystemStorageManagementKind.GuidedSystemCommand,
                PlainEnglishExplanation = "Reserves ~40% of physical RAM on disk so Windows can hibernate or fast-boot.",
                RecommendedAction = "Safe to reclaim via elevated 'powercfg /hibernate off' if you only use Sleep and full Shutdown."
            });
        }

        // 2. Virtual Memory Swap (pagefile.sys)
        long pagefileBytes = TryReadSpecialFileLength(driveRoot, "pagefile.sys");
        if (pagefileBytes > 0)
        {
            parts.Add(new SystemStorageBreakdownPart
            {
                Id = "sys-pagefile",
                Title = "Virtual Memory Swap (pagefile.sys)",
                Path = Path.Combine(driveRoot, "pagefile.sys"),
                SizeBytes = pagefileBytes,
                ManagementKind = SystemStorageManagementKind.OsManagedDoNotTouch,
                PlainEnglishExplanation = "Active kernel virtual memory backing store required for system stability and crash dumps.",
                RecommendedAction = "OS-managed — leave automatic sizing enabled in Windows System Properties."
            });
        }

        // 3. Previous Windows Installation (Windows.old)
        string windowsOld = Path.Combine(driveRoot, "Windows.old");
        if (Directory.Exists(windowsOld))
        {
            (long oldBytes, _, _) = DirectorySizer.MeasureDirectory(windowsOld, cancellationToken: cancellationToken);
            if (oldBytes > 0)
            {
                parts.Add(new SystemStorageBreakdownPart
                {
                    Id = "sys-windows-old",
                    Title = "Previous Windows Installation (Windows.old)",
                    Path = windowsOld,
                    SizeBytes = oldBytes,
                    ManagementKind = SystemStorageManagementKind.GuidedSystemCommand,
                    PlainEnglishExplanation = "Backup of your previous Windows build saved during a feature upgrade (auto-expires after 10 days).",
                    RecommendedAction = "Safe to remove in Windows Settings → System → Storage → Temporary files once your PC runs smoothly."
                });
            }
        }

        // 4. WSL2 & Docker Virtual Disks (.vhdx)
        VhdxCompactor vhdx = new(_paths);
        IReadOnlyList<Models.VhdxDiskEntry> disks = vhdx.DiscoverVirtualDisks(cancellationToken);
        long totalVhdx = disks.Sum(d => d.SizeOnDiskBytes);
        if (totalVhdx > 0)
        {
            parts.Add(new SystemStorageBreakdownPart
            {
                Id = "sys-vhdx",
                Title = $"WSL2 & Docker Virtual Disks ({disks.Count} .vhdx)",
                Path = disks[0].FilePath,
                SizeBytes = totalVhdx,
                ManagementKind = SystemStorageManagementKind.GuidedSystemCommand,
                PlainEnglishExplanation = "Linux and container virtual disks grow automatically as files are written, but do not auto-shrink when files are deleted inside Linux.",
                RecommendedAction = "Use ClearMyWindows Guided VHDX Compactor (VirtDisk.dll) to shrink unused sparse blocks without losing Linux files."
            });
        }

        // 5. Delivery Optimization Cache
        string doPath = Path.Combine(
            _paths.WindowsDir,
            "ServiceProfiles",
            "NetworkService",
            "AppData",
            "Local",
            "Microsoft",
            "Windows",
            "DeliveryOptimization",
            "Cache");
        if (Directory.Exists(doPath))
        {
            (long doBytes, _, _) = DirectorySizer.MeasureDirectory(doPath, cancellationToken: cancellationToken);
            if (doBytes > 0)
            {
                parts.Add(new SystemStorageBreakdownPart
                {
                    Id = "sys-delivery-opt",
                    Title = "Delivery Optimization Update Cache",
                    Path = doPath,
                    SizeBytes = doBytes,
                    ManagementKind = SystemStorageManagementKind.SafeToClean,
                    PlainEnglishExplanation = "Cached Windows Update & Store chunks kept for local peer sharing.",
                    RecommendedAction = "Safe to clean via Smart Care."
                });
            }
        }

        // 6. WinSxS Component Store (bounded shallow sample or direct folder check)
        string winSxs = Path.Combine(_paths.WindowsDir, "WinSxS");
        if (Directory.Exists(winSxs))
        {
            long sxsTempBytes = MeasureDirectoryFastBounded(Path.Combine(winSxs, "Temp"), maxFiles: 4000, cancellationToken);
            if (sxsTempBytes > 0)
            {
                parts.Add(new SystemStorageBreakdownPart
                {
                    Id = "sys-winsxs",
                    Title = "Windows Component Store Staging (WinSxS)",
                    Path = winSxs,
                    SizeBytes = sxsTempBytes,
                    ManagementKind = SystemStorageManagementKind.OsManagedDoNotTouch,
                    PlainEnglishExplanation = "OS servicing component repository (many files are NTFS hard-links to System32, so Explorer overstates real disk use).",
                    RecommendedAction = "Never delete files manually; run 'Dism.exe /Online /Cleanup-Image /StartComponentCleanup' if servicing staging grows."
                });
            }
        }

        // 7. DriverStore FileRepository
        string driverRepo = Path.Combine(_paths.WindowsDir, "System32", "DriverStore", "FileRepository");
        if (Directory.Exists(driverRepo))
        {
            long repoBytes = MeasureDirectoryFastBounded(driverRepo, maxFiles: 10000, cancellationToken);
            if (repoBytes > 0)
            {
                parts.Add(new SystemStorageBreakdownPart
                {
                    Id = "sys-driverstore",
                    Title = "DriverStore Package Repository",
                    Path = driverRepo,
                    SizeBytes = repoBytes,
                    ManagementKind = SystemStorageManagementKind.GuidedSystemCommand,
                    PlainEnglishExplanation = "Holds current and older versions of GPU, chipset, audio, and peripheral driver packages.",
                    RecommendedAction = "Remove only superseded older packages via ClearMyWindows DriverStore Cleaner (pnputil); never delete active drivers."
                });
            }
        }

        List<KnownStorageBugFinding> bugs = DetectKnownBugs(cancellationToken);

        SystemDataExplanationReport report = new()
        {
            Parts = parts.OrderByDescending(p => p.SizeBytes).ToList(),
            KnownBugs = bugs
        };

        return localizer is null ? report : LocalizeReport(report, localizer);
    }

    public static SystemDataExplanationReport LocalizeReport(
        SystemDataExplanationReport report,
        AppLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(localizer);

        return new SystemDataExplanationReport
        {
            Parts = report.Parts.Select(p => LocalizePart(p, localizer)).ToList(),
            KnownBugs = report.KnownBugs.Select(b => LocalizeBug(b, localizer)).ToList()
        };
    }

    public static SystemStorageBreakdownPart LocalizePart(
        SystemStorageBreakdownPart part,
        AppLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(part);
        ArgumentNullException.ThrowIfNull(localizer);

        string? slug = part.Id switch
        {
            "sys-hiberfil" or "demo-sys-hiber" => "hiberfil",
            "sys-pagefile" or "demo-sys-pagefile" => "pagefile",
            "sys-windows-old" or "demo-sys-old" => "windows_old",
            "sys-vhdx" or "demo-sys-vhdx" => "vhdx",
            "sys-delivery-opt" => "delivery_opt",
            "sys-winsxs" => "winsxs",
            "sys-driverstore" => "driverstore",
            _ => null
        };

        if (slug is null)
        {
            return part;
        }

        return part with
        {
            Title = localizer[$"SysPart_{slug}_Title"],
            PlainEnglishExplanation = localizer[$"SysPart_{slug}_Explain"],
            RecommendedAction = localizer[$"SysPart_{slug}_Action"]
        };
    }

    public static KnownStorageBugFinding LocalizeBug(
        KnownStorageBugFinding bug,
        AppLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(bug);
        ArgumentNullException.ThrowIfNull(localizer);

        string formattedSize = ByteFormatter.Format(bug.SizeBytes);
        return bug.BugId switch
        {
            "win11-cam-db-wal-bloat" => bug with
            {
                Title = localizer.Format("SysBug_cam_wal_TitleFormat", formattedSize),
                PlainEnglishDiagnosis = localizer.Format("SysBug_cam_wal_DiagFormat", formattedSize),
                SafeRemediationAdvice = localizer["SysBug_cam_wal_Advice"]
            },
            "win-cbs-makecab-temp-loop" => bug with
            {
                Title = localizer["SysBug_cbs_Title"],
                PlainEnglishDiagnosis = localizer.Format("SysBug_cbs_DiagFormat", formattedSize),
                SafeRemediationAdvice = localizer["SysBug_cbs_Advice"]
            },
            _ => bug
        };
    }

    public List<KnownStorageBugFinding> DetectKnownBugs(CancellationToken cancellationToken = default)
    {
        List<KnownStorageBugFinding> findings = [];

        // Bug 1: Windows 11 CapabilityAccessManager.db-wal runaway SQLite Write-Ahead Log bug (fixed in KB5095093)
        string camDir = Path.Combine(_paths.ProgramData, "Microsoft", "Windows", "CapabilityAccessManager");
        string camWalPath = Path.Combine(camDir, "CapabilityAccessManager.db-wal");
        long camWalBytes = TryReadDirectFileLength(camWalPath);
        if (camWalBytes >= _camWalThresholdBytes)
        {
            findings.Add(new KnownStorageBugFinding
            {
                BugId = "win11-cam-db-wal-bloat",
                Title = "Windows 11 CapabilityAccessManager.db-wal Storage Leak Detected",
                AffectedPath = camWalPath,
                SizeBytes = camWalBytes,
                NeverDeleteDirectly = true,
                PlainEnglishDiagnosis =
                    $"CapabilityAccessManager.db-wal has grown to {ByteFormatter.Format(camWalBytes)} due to a known Windows 11 SQLite WAL checkpoint bug in the OS privacy-access service.",
                SafeRemediationAdvice =
                    "DO NOT delete CapabilityAccessManager.db-wal manually while Windows is running. Install Windows Update KB5095093 (or the latest Windows 11 cumulative update) and restart your PC so Windows checkpoints and shrinks this database safely."
            });
        }

        // Bug 2: CBS.log + Windows\Temp\cab_* servicing compression loop
        string cbsLogPath = Path.Combine(_paths.WindowsDir, "Logs", "CBS", "CBS.log");
        long cbsBytes = TryReadDirectFileLength(cbsLogPath);
        string winTemp = Path.Combine(_paths.WindowsDir, "Temp");
        (int cabCount, long cabBytes) = MeasureOrphanedCabTempFiles(winTemp, cancellationToken);

        if (cbsBytes >= _cbsLogThresholdBytes || (cabCount >= 25 && cabBytes >= 256L * 1024 * 1024))
        {
            findings.Add(new KnownStorageBugFinding
            {
                BugId = "win-cbs-makecab-temp-loop",
                Title = "Windows Servicing CBS Log / cab_* Temp Accumulation",
                AffectedPath = cbsBytes >= _cbsLogThresholdBytes ? cbsLogPath : winTemp,
                SizeBytes = cbsBytes + cabBytes,
                NeverDeleteDirectly = false,
                PlainEnglishDiagnosis =
                    $"CBS servicing log ({ByteFormatter.Format(cbsBytes)}) and {cabCount:N0} cab_* files ({ByteFormatter.Format(cabBytes)}) indicate repeated makecab log-archival retries.",
                SafeRemediationAdvice =
                    "Install the latest Windows Cumulative Update, reboot so Windows Modules Installer rotates CBS.log cleanly, then sweep Windows Temp via Smart Care."
            });
        }

        return findings;
    }

    private static long TryReadSpecialFileLength(string directoryPath, string fileName)
    {
        try
        {
            DirectoryInfo dir = new(directoryPath);
            if (!dir.Exists)
            {
                return 0;
            }

            EnumerationOptions opts = new()
            {
                IgnoreInaccessible = true,
                AttributesToSkip = 0,
                RecurseSubdirectories = false
            };

            return dir.EnumerateFiles(fileName, opts).FirstOrDefault()?.Length ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    private static long TryReadDirectFileLength(string fullPath)
    {
        try
        {
            string? dir = Path.GetDirectoryName(fullPath);
            string leaf = Path.GetFileName(fullPath);
            if (string.IsNullOrEmpty(dir) || string.IsNullOrEmpty(leaf))
            {
                return 0;
            }
            return TryReadSpecialFileLength(dir, leaf);
        }
        catch
        {
            return 0;
        }
    }

    private static (int Count, long TotalBytes) MeasureOrphanedCabTempFiles(string winTempDir, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(winTempDir))
        {
            return (0, 0);
        }

        int count = 0;
        long bytes = 0;
        try
        {
            foreach (FileInfo f in new DirectoryInfo(winTempDir).EnumerateFiles("cab_*", DirectorySizer.SafeFlatEnumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    count++;
                    bytes += f.Length;
                }
                catch
                {
                }
            }
        }
        catch
        {
        }

        return (count, bytes);
    }

    private static long MeasureDirectoryFastBounded(string rootDir, int maxFiles, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(rootDir))
        {
            return 0;
        }

        long total = 0;
        int seen = 0;
        Stack<DirectoryInfo> stack = new();
        stack.Push(new DirectoryInfo(rootDir));

        while (stack.Count > 0 && seen < maxFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DirectoryInfo cur = stack.Pop();
            try
            {
                foreach (FileInfo f in cur.EnumerateFiles("*", DirectorySizer.SafeFlatEnumeration))
                {
                    try
                    {
                        total += f.Length;
                        seen++;
                        if (seen >= maxFiles)
                        {
                            break;
                        }
                    }
                    catch
                    {
                    }
                }

                foreach (DirectoryInfo sub in cur.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        stack.Push(sub);
                    }
                }
            }
            catch
            {
            }
        }

        return total;
    }
}
