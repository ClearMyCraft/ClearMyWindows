using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using ClearMyWindows.Core.Automation;
using ClearMyWindows.Core.Cli;
using ClearMyWindows.Core.Diagnostics;
using ClearMyWindows.Core.History;
using ClearMyWindows.Core.Hygiene;
using ClearMyWindows.Core.Integration;
using ClearMyWindows.Core.Media;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Tests;

public sealed class Wave2CapabilitiesTests
{
    [Fact]
    public async Task ProjectPurgeScanner_Enforces30DayRule_DirtyGitLock_AndSiblingManifestVerification()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        DateTimeOffset now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);
        DateTime dormantTime = now.AddDays(-48).UtcDateTime;
        DateTime recentTime = now.AddDays(-5).UtcDateTime;

        string wsRoot = Path.Combine(sandbox.RootPath, "Workspaces");

        // 1. Dormant clean Node.js project (48 days old, has package.json -> MUST be selected by default)
        sandbox.CreateFile(@"Workspaces\DormantWeb\package.json", "{}"u8.ToArray(), dormantTime);
        string dormantNodeModules = Path.Combine(wsRoot, "DormantWeb", "node_modules");
        sandbox.CreateSizedFile(@"Workspaces\DormantWeb\node_modules\react\index.js", 4096, timestampUtc: dormantTime);

        // 2. Active recent Rust project (5 days old, has Cargo.toml -> MUST be found, but UNCHECKED by default)
        sandbox.CreateFile(@"Workspaces\ActiveRust\Cargo.toml", "[package]"u8.ToArray(), recentTime);
        string activeRustTarget = Path.Combine(wsRoot, "ActiveRust", "target");
        sandbox.CreateSizedFile(@"Workspaces\ActiveRust\target\debug\app.pdb", 8192, timestampUtc: recentTime);

        // 3. Dormant Node.js project inside a DIRTY git repo (48 days old, uncommitted changes -> MUST stay UNCHECKED + WarningDirtyWorktree)
        sandbox.CreateFile(@"Workspaces\DirtyRepo\.git\HEAD", "ref: refs/heads/main"u8.ToArray(), dormantTime);
        sandbox.CreateFile(@"Workspaces\DirtyRepo\package.json", "{}"u8.ToArray(), dormantTime);
        string dirtyNodeModules = Path.Combine(wsRoot, "DirtyRepo", "node_modules");
        sandbox.CreateSizedFile(@"Workspaces\DirtyRepo\node_modules\pkg\bundle.js", 4096, timestampUtc: dormantTime);

        // 4. Non-project folder named "target" with NO Cargo.toml or pom.xml -> MUST NOT be matched at all!
        sandbox.CreateSizedFile(@"Workspaces\MarketingDocs\target\q4-goals.pdf", 2048, timestampUtc: dormantTime);

        ProjectPurgeScanner scanner = new(
            paths,
            workspaceRoots: [wsRoot],
            dormantDaysThreshold: 30,
            referenceNow: now,
            gitDirtyChecker: (gitRoot, _) =>
                Task.FromResult(gitRoot.Contains("DirtyRepo", StringComparison.OrdinalIgnoreCase)));

        IReadOnlyList<ScanItem> results = await scanner.ScanAsync();

        Assert.Equal(3, results.Count);
        Assert.DoesNotContain(results, i => i.Path.Contains("MarketingDocs", StringComparison.OrdinalIgnoreCase));

        ScanItem dormantClean = Assert.Single(results, i => i.Path == dormantNodeModules);
        Assert.True(dormantClean.IsSelectedByDefault);
        Assert.Equal(CleanupSafetyLevel.Safe, dormantClean.SafetyLevel);

        ScanItem activeRecent = Assert.Single(results, i => i.Path == activeRustTarget);
        Assert.False(activeRecent.IsSelectedByDefault);
        Assert.Equal(CleanupSafetyLevel.OptIn, activeRecent.SafetyLevel);

        ScanItem dirtyItem = Assert.Single(results, i => i.Path == dirtyNodeModules);
        Assert.False(dirtyItem.IsSelectedByDefault);
        Assert.Equal(CleanupSafetyLevel.WarningDirtyWorktree, dirtyItem.SafetyLevel);
    }

    [Fact]
    public void SystemDataExplainer_DetectsCapabilityAccessManagerWalBug_AndExplainsSystemFiles()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        string fakeDriveRoot = sandbox.RootPath;
        sandbox.CreateSizedFile("hiberfil.sys", 16_384);
        sandbox.CreateSizedFile("pagefile.sys", 8_192);
        sandbox.CreateSizedFile(@"Windows.old\Windows\explorer.exe", 32_768);

        // Simulate bloated CapabilityAccessManager.db-wal exceeding threshold
        sandbox.CreateSizedFile(
            @"ProgramData\Microsoft\Windows\CapabilityAccessManager\CapabilityAccessManager.db-wal",
            65_536);

        SystemDataExplainer explainer = new(
            paths,
            camWalThresholdBytes: 32_768); // 32 KB threshold for fast unit test

        SystemDataExplanationReport report = explainer.Analyze(systemDriveRootOverride: fakeDriveRoot);

        Assert.Contains(report.Parts, p => p.Id == "sys-hiberfil" && p.SizeBytes == 16_384);
        Assert.Contains(report.Parts, p => p.Id == "sys-pagefile" && p.ManagementKind == SystemStorageManagementKind.OsManagedDoNotTouch);
        Assert.Contains(report.Parts, p => p.Id == "sys-windows-old" && p.SizeBytes == 32_768);

        KnownStorageBugFinding camBug = Assert.Single(report.KnownBugs, b => b.BugId == "win11-cam-db-wal-bloat");
        Assert.True(camBug.NeverDeleteDirectly);
        Assert.Contains("KB5095093", camBug.SafeRemediationAdvice, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DO NOT delete", camBug.SafeRemediationAdvice, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WindowsDebloatManager_SupportsJsonUndo_DetectsWindowsUpdateDrift_AndProtectsDefenderAndStore()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        InMemoryUserRegistryBackend reg = new();

        // Seed user's original OneDrive command & Copilot state
        const string originalOneDriveCmd = @"""C:\Users\Alex\AppData\Local\Microsoft\OneDrive\OneDrive.exe"" /background";
        reg.SetString(@"Software\Microsoft\Windows\CurrentVersion\Run", "OneDrive", originalOneDriveCmd);
        reg.SetDword(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 0);

        WindowsDebloatManager manager = new(
            paths,
            reg,
            backupDirectory: Path.Combine(sandbox.RootPath, "DebloatBackups"));

        // 1. Apply Copilot, Recall, and OneDrive debloat rules
        Assert.True(manager.ApplyRule("copilot-off", enableDebloat: true));
        Assert.True(manager.ApplyRule("recall-ai-off", enableDebloat: true));
        Assert.True(manager.ApplyRule("onedrive-autolaunch-off", enableDebloat: true));

        Assert.Equal(1, reg.GetDword(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot"));
        Assert.Equal(1, reg.GetDword(@"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis"));
        Assert.Null(reg.GetString(@"Software\Microsoft\Windows\CurrentVersion\Run", "OneDrive"));

        // 2. Simulate a Windows Update resetting TurnOffWindowsCopilot back to 0 -> Drift Detection MUST trigger!
        reg.SetDword(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 0);
        IReadOnlyList<DebloatRuleStatus> statuses = manager.GetRuleStatuses();
        DebloatRuleStatus driftedCopilot = Assert.Single(statuses, s => s.Id == "copilot-off");
        Assert.True(driftedCopilot.HasDriftedAfterUpdate);

        // 3. 1-click ReapplyDriftedRules restores user's desired Copilot state
        int reapplied = manager.ReapplyDriftedRules();
        Assert.Equal(1, reapplied);
        Assert.Equal(1, reg.GetDword(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot"));
        Assert.All(manager.GetRuleStatuses(), s => Assert.False(s.HasDriftedAfterUpdate));

        // 4. Toggling OneDrive back OFF restores the exact original OneDrive command string
        Assert.True(manager.ApplyRule("onedrive-autolaunch-off", enableDebloat: false));
        Assert.Equal(originalOneDriveCmd, reg.GetString(@"Software\Microsoft\Windows\CurrentVersion\Run", "OneDrive"));

        // 5. Hard security & core Appx guardrails: Defender, SmartScreen, HVCI, Store, Terminal, winget are strictly protected
        Assert.True(WindowsDebloatManager.IsForbiddenSecurityRegistryTarget(@"Software\Policies\Microsoft\Windows Defender"));
        Assert.True(WindowsDebloatManager.IsForbiddenSecurityRegistryTarget("SmartScreenEnabled"));
        Assert.True(WindowsDebloatManager.IsForbiddenSecurityRegistryTarget("HypervisorEnforcedCodeIntegrity"));

        const string sampleAppxJson = """
            [
              { "Name": "Microsoft.WindowsStore", "PackageFullName": "Microsoft.WindowsStore_22410_x64", "Publisher": "CN=Microsoft" },
              { "Name": "Microsoft.SecHealthUI", "PackageFullName": "Microsoft.SecHealthUI_1000_x64", "Publisher": "CN=Microsoft" },
              { "Name": "Microsoft.DesktopAppInstaller", "PackageFullName": "Microsoft.DesktopAppInstaller_1.24_x64", "Publisher": "CN=Microsoft" },
              { "Name": "Microsoft.WindowsTerminal", "PackageFullName": "Microsoft.WindowsTerminal_1.21_x64", "Publisher": "CN=Microsoft" },
              { "Name": "Clipchamp.Clipchamp", "PackageFullName": "Clipchamp.Clipchamp_3.1_x64", "Publisher": "CN=Clipchamp" },
              { "Name": "Microsoft.BingNews", "PackageFullName": "Microsoft.BingNews_4.8_x64", "Publisher": "CN=Microsoft" }
            ]
            """;

        IReadOnlyList<RemovableAppxPackage> removable = WindowsDebloatManager.ParseAppxPackagesJson(sampleAppxJson);
        Assert.Equal(2, removable.Count);
        Assert.Contains(removable, p => p.Name == "Clipchamp.Clipchamp");
        Assert.Contains(removable, p => p.Name == "Microsoft.BingNews");
        Assert.DoesNotContain(removable, p => p.Name == "Microsoft.WindowsStore");
        Assert.DoesNotContain(removable, p => p.Name == "Microsoft.SecHealthUI");
        Assert.DoesNotContain(removable, p => p.Name == "Microsoft.DesktopAppInstaller");
    }

    [Fact]
    public void CleanupHistoryStore_AndStorageTrendStore_PersistExportAndComputeGrowthDeltas()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        string historyPath = Path.Combine(sandbox.RootPath, "history.json");
        CleanupHistoryStore history = new(historyPath, paths);

        ScanItem cleaned = new()
        {
            Id = "1",
            Title = "NuGet HTTP Cache",
            Path = @"C:\Users\Alex\.nuget\http-cache",
            SizeBytes = 1024 * 1024 * 50,
            CategoryKey = "devtools",
            SafetyReason = "Rebuildable NuGet download cache."
        };
        CleanOperationResult opRes = new()
        {
            DeletedCount = 1,
            ReclaimedBytes = cleaned.SizeBytes,
            UsedRecycleBin = true
        };

        history.RecordBatch("Smart Care", [cleaned], opRes);

        string exportedLog = Path.Combine(sandbox.RootPath, "audit-log.txt");
        history.ExportPlainTextLog(exportedLog);
        Assert.True(File.Exists(exportedLog));
        string logText = File.ReadAllText(exportedLog);
        Assert.Contains(@"C:\Users\Alex\.nuget\http-cache", logText, StringComparison.Ordinal);
        Assert.Contains("Windows Recycle Bin", logText, StringComparison.Ordinal);
        Assert.Contains("Rebuildable NuGet download cache.", logText, StringComparison.Ordinal);

        // StorageTrendStore delta math
        string trendPath = Path.Combine(sandbox.RootPath, "trends.json");
        StorageTrendStore trends = new(trendPath, paths);
        DateTimeOffset t1 = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        DateTimeOffset t2 = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

        trends.RecordSnapshot(
            freeDiskBytes: 150_000_000_000L,
            totalDiskBytes: 500_000_000_000L,
            categoryBytes: new Dictionary<string, long>
            {
                ["Developer Toolchains"] = 4_000_000_000L,
                ["System Junk"] = 2_000_000_000L
            },
            timestampOverride: t1);

        trends.RecordSnapshot(
            freeDiskBytes: 147_500_000_000L,
            totalDiskBytes: 500_000_000_000L,
            categoryBytes: new Dictionary<string, long>
            {
                ["Developer Toolchains"] = 6_500_000_000L,
                ["System Junk"] = 1_500_000_000L
            },
            timestampOverride: t2);

        StorageTrendComparison? comparison = trends.ComputeLatestGrowthComparison();
        Assert.NotNull(comparison);
        Assert.Equal(-2_500_000_000L, comparison.FreeDiskDeltaBytes);

        CategoryGrowthDelta topGrower = comparison.CategoryDeltas[0];
        Assert.Equal("Developer Toolchains", topGrower.CategoryTitle);
        Assert.Equal(2_500_000_000L, topGrower.DeltaBytes);
    }

    [Fact]
    public void PhotoSimilarityScanner_ClustersPerceptuallySimilarPngsVia64BitDHash_AndSqueezerShrinksUncompressedPng()
    {
        using TempTestSandbox sandbox = new();
        string photosDir = Path.Combine(sandbox.RootPath, "Pictures");
        Directory.CreateDirectory(photosDir);

        // 1. High-resolution original (48x48 smooth horizontal gradient)
        string hiResOriginal = Path.Combine(photosDir, "shot_original_hires.png");
        WriteSyntheticRgbPng(hiResOriginal, 48, 48, (x, y, w, h) =>
        {
            byte v = (byte)(x * 240 / w);
            return (v, v, v);
        }, CompressionLevel.NoCompression, includeBloatedTextMetadata: true);

        // 2. Burst duplicate at 24x24 with slight brightness offset (+8) -> identical gradient direction -> dHash Hamming distance == 0!
        string burstShot = Path.Combine(photosDir, "shot_burst_lowerres.png");
        WriteSyntheticRgbPng(burstShot, 24, 24, (x, y, w, h) =>
        {
            byte v = (byte)Math.Min(255, (x * 240 / w) + 8);
            return (v, v, v);
        }, CompressionLevel.Optimal, includeBloatedTextMetadata: false);

        // 3. Completely different image (alternating vertical dark/bright columns) -> large dHash Hamming distance
        string distinctPhoto = Path.Combine(photosDir, "unrelated_pattern.png");
        WriteSyntheticRgbPng(distinctPhoto, 36, 36, (x, y, w, h) =>
        {
            byte v = ((x * 9 / w) % 2 == 0) ? (byte)20 : (byte)230;
            return (v, (byte)(255 - v), v);
        }, CompressionLevel.Optimal, includeBloatedTextMetadata: false);

        PhotoSimilarityScanner scanner = new(maxHammingDistance: 6);
        IReadOnlyList<SimilarPhotoCluster> clusters = scanner.ScanDirectories([photosDir]);

        SimilarPhotoCluster cluster = Assert.Single(clusters);
        Assert.Equal(hiResOriginal, cluster.BestKeepPhoto.FilePath);
        (PhotoHashEntry similar, int dist) = Assert.Single(cluster.SimilarPhotos);
        Assert.Equal(burstShot, similar.FilePath);
        Assert.True(dist <= 4);

        // Test MediaSqueezer lossless PNG recompression shrinking uncompressed PNG + stripping metadata
        long beforeBytes = new FileInfo(hiResOriginal).Length;
        byte[] squeezed = MediaSqueezer.RecompressPngLossless(File.ReadAllBytes(hiResOriginal));
        Assert.True(squeezed.Length < beforeBytes);
    }

    [Fact]
    public async Task CliRunner_DefaultsToDryRun_SupportsJsonAndLowStorageAlert_AndNeverDeletesWhenNotifyPassed()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        string tempJunkFile = sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\Temp\cache_blob.tmp", 4096, timestampUtc: DateTime.UtcNow.AddDays(-3));
        string historyFile = Path.Combine(sandbox.RootPath, "cli-history.json");
        string trendFile = Path.Combine(sandbox.RootPath, "cli-trends.json");
        string exclFile = Path.Combine(sandbox.RootPath, "cli-exclusions.json");

        string? notifiedTitle = null;
        CliRunner runner = new(
            paths: paths,
            exclusions: new ExclusionStore(exclFile, paths),
            historyStore: new CleanupHistoryStore(historyFile, paths),
            trendStore: new StorageTrendStore(trendFile, paths),
            freeDiskBytesOverride: 8L * 1024 * 1024 * 1024, // 8 GB free (< 20 GB threshold)
            notificationSinkOverride: (title, _) => notifiedTitle = title);

        // 1. Default --cli --json --low-storage-gb 20 must run in dry-run mode and NOT delete tempJunkFile!
        using StringWriter jsonOut = new();
        int code1 = await runner.RunAsync(["--cli", "--json", "--low-storage-gb", "20"], jsonOut);
        Assert.Equal(0, code1);
        Assert.True(File.Exists(tempJunkFile));

        using JsonDocument doc = JsonDocument.Parse(jsonOut.ToString());
        Assert.Equal("dry-run", doc.RootElement.GetProperty("mode").GetString());
        Assert.True(doc.RootElement.GetProperty("lowStorageAlertTriggered").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("totalReclaimableBytes").GetInt64() >= 4096);

        // 2. --cli --notify --clean must still force dry-run (scheduled notifications NEVER delete unattended!)
        using StringWriter notifyOut = new();
        await runner.RunAsync(["--cli", "--notify", "--clean", "--low-storage-gb=20"], notifyOut);
        Assert.True(File.Exists(tempJunkFile));
        Assert.NotNull(notifiedTitle);
        Assert.Contains("Low Disk Space", notifiedTitle, StringComparison.OrdinalIgnoreCase);

        // 3. TaskSchedulerManager command builder strictly generates --cli --dry-run --notify
        List<string> capturedSchtasksArgs = [];
        TaskSchedulerManager scheduler = new(
            paths,
            settingsFilePath: Path.Combine(sandbox.RootPath, "sched.json"),
            schtasksExecutorOverride: args =>
            {
                capturedSchtasksArgs = args.ToList();
                return (0, "SUCCESS");
            });

        (bool schedOk, _) = scheduler.ApplySchedule(PreviewScheduleFrequency.Weekly, 20, Path.Combine(sandbox.RootPath, "ClearMyWindows.exe"));
        Assert.True(schedOk);
        Assert.Contains("WEEKLY", capturedSchtasksArgs);
        Assert.Contains(capturedSchtasksArgs, a => a.Contains("--cli --dry-run --notify --low-storage-gb 20", StringComparison.Ordinal));
    }

    [Fact]
    public void PersistenceAuditor_AndExplorerIntegrationManager_BehaveDeterministically()
    {
        const string sampleTasksCsv = """
            "HostName","TaskName","Next Run Time","Status","Logon Mode","Last Run Time","Last Result","Author","Task To Run","Start In"
            "WIN11-PC","\Microsoft\Windows\Defrag\ScheduledDefrag","N/A","Ready","Interactive/Background","12/11/2026","0","Microsoft Corporation","%windir%\system32\defrag.exe -c","N/A"
            "WIN11-PC","\UpdaterAgentHelper","12/13/2026 10:00:00","Ready","Interactive only","12/12/2026","0","Unknown","powershell.exe -WindowStyle Hidden -File C:\Users\Alex\AppData\Roaming\Updater\run.ps1","N/A"
            """;

        IReadOnlyList<PersistenceFinding> findings = PersistenceAuditor.ParseScheduledTasksCsv(sampleTasksCsv);
        PersistenceFinding flagged = Assert.Single(findings);
        Assert.Equal("UpdaterAgentHelper", flagged.Name);
        Assert.Contains("AppData", flagged.FlagReason, StringComparison.OrdinalIgnoreCase);

        // Opt-In HKCU Explorer integration toggle
        InMemoryUserRegistryBackend reg = new();
        ExplorerIntegrationManager explorer = new(reg);
        Assert.False(explorer.IsEnabled());

        string fakeExe = Path.Combine(Path.GetTempPath(), "ClearMyWindows.exe");
        Assert.True(explorer.SetEnabled(true, fakeExe));
        Assert.True(explorer.IsEnabled());
        Assert.Contains("--space-lens", reg.GetDefaultString(ExplorerIntegrationManager.CommandSubKeyPath) ?? string.Empty, StringComparison.Ordinal);

        Assert.True(explorer.SetEnabled(false, fakeExe));
        Assert.False(explorer.IsEnabled());
    }

    internal static byte[] CreateSqueezablePng()
    {
        string path = Path.GetTempFileName();
        try
        {
            WriteSyntheticRgbPng(path, 48, 48, (x, y, _, _) => ((byte)x, (byte)y, 0),
                CompressionLevel.NoCompression, includeBloatedTextMetadata: true);
            return File.ReadAllBytes(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void WriteSyntheticRgbPng(
        string filePath,
        int width,
        int height,
        Func<int, int, int, int, (byte R, byte G, byte B)> pixelFn,
        CompressionLevel compressionLevel,
        bool includeBloatedTextMetadata)
    {
        using MemoryStream rawScanlines = new();
        for (int y = 0; y < height; y++)
        {
            rawScanlines.WriteByte(0); // Filter type 0 (None)
            for (int x = 0; x < width; x++)
            {
                (byte r, byte g, byte b) = pixelFn(x, y, width, height);
                rawScanlines.WriteByte(r);
                rawScanlines.WriteByte(g);
                rawScanlines.WriteByte(b);
            }
        }

        byte[] compressedIdat;
        using (MemoryStream compMs = new())
        {
            using (ZLibStream zlib = new(compMs, compressionLevel, leaveOpen: true))
            {
                zlib.Write(rawScanlines.ToArray());
            }
            compressedIdat = compMs.ToArray();
        }

        using FileStream fs = new(filePath, FileMode.Create, FileAccess.Write);
        fs.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8; // 8-bit
        ihdr[9] = 2; // RGB
        WriteChunk(fs, "IHDR", ihdr);

        if (includeBloatedTextMetadata)
        {
            WriteChunk(fs, "tEXt", Encoding.ASCII.GetBytes("Comment\0" + new string('X', 2048)));
        }

        WriteChunk(fs, "IDAT", compressedIdat);
        WriteChunk(fs, "IEND", []);
    }

    private static void WriteChunk(Stream output, string asciiType, ReadOnlySpan<byte> data)
    {
        Span<byte> len = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)data.Length);
        output.Write(len);
        output.Write(Encoding.ASCII.GetBytes(asciiType));
        output.Write(data);
        output.Write([0, 0, 0, 0]);
    }
}
