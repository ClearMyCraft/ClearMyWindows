using System.Globalization;
using ClearMyWindows.Core.Demo;
using ClearMyWindows.Core.Localization;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Tests;

public sealed class ScannersTests
{
    [Fact]
    public async Task ClutterScanner_ThreeStageDuplicates_DistinguishesMiddleDiffs_AndKeepsOldestUnselected()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        // Create 72 KB payload (> 2 * 16 KB head/tail chunks)
        byte[] basePayload = new byte[72 * 1024];
        Random rng = new(42);
        rng.NextBytes(basePayload);

        // Middle-mutated payload: identical 16 KB head and 16 KB tail, different byte at offset 36 KB!
        byte[] middleDiffPayload = (byte[])basePayload.Clone();
        middleDiffPayload[36 * 1024] ^= 0xFF;

        DateTime oldestTime = new(2025, 01, 10, 8, 0, 0, DateTimeKind.Utc);
        DateTime newerTime1 = new(2026, 03, 15, 9, 0, 0, DateTimeKind.Utc);
        DateTime newerTime2 = new(2026, 06, 20, 10, 0, 0, DateTimeKind.Utc);

        string origPath = sandbox.CreateFile(@"Users\TestUser\Documents\master.bin", basePayload, oldestTime);
        string copy1Path = sandbox.CreateFile(@"Users\TestUser\Downloads\master-copy1.bin", basePayload, newerTime1);
        string copy2Path = sandbox.CreateFile(@"Users\TestUser\Desktop\master-copy2.bin", basePayload, newerTime2);
        string nearMissPath = sandbox.CreateFile(@"Users\TestUser\Documents\same-head-tail-diff-mid.bin", middleDiffPayload, newerTime1);

        ClutterScanner scanner = new(paths);
        ScanReport report = await scanner.ScanAsync(
        [
            Path.Combine(paths.UserProfile, "Documents"),
            paths.Downloads,
            Path.Combine(paths.UserProfile, "Desktop")
        ]);

        ScanCategoryGroup dupGroup = Assert.Single(report.Groups, g => g.Key == "duplicates");

        // Must NOT include the file that differed in the middle (Stage 3 full SHA-256 catches Stage 2 collision)
        Assert.DoesNotContain(dupGroup.Items, i => i.Path == nearMissPath);

        // Oldest original must be unselected by default
        ScanItem originalItem = Assert.Single(dupGroup.Items, i => i.Path == origPath);
        Assert.False(originalItem.IsSelectedByDefault);

        // Newer exact copies must be selected by default
        ScanItem copy1Item = Assert.Single(dupGroup.Items, i => i.Path == copy1Path);
        ScanItem copy2Item = Assert.Single(dupGroup.Items, i => i.Path == copy2Path);
        Assert.True(copy1Item.IsSelectedByDefault);
        Assert.True(copy2Item.IsSelectedByDefault);
    }

    [Fact]
    public async Task ClutterScanner_DetectsStaleDownloadsAndLargeFiles()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        DateTimeOffset now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

        string staleFile = sandbox.CreateSizedFile(
            @"Users\TestUser\Downloads\old-installer.exe",
            4096,
            timestampUtc: now.AddDays(-120).UtcDateTime);
        string freshFile = sandbox.CreateSizedFile(
            @"Users\TestUser\Downloads\today.exe",
            4096,
            timestampUtc: now.AddDays(-3).UtcDateTime);
        string largeFile = sandbox.CreateSizedFile(
            @"Users\TestUser\Videos\big-capture.mkv",
            32 * 1024,
            timestampUtc: now.AddDays(-5).UtcDateTime);

        ClutterScanner scanner = new(
            paths,
            largeFileThresholdBytes: 16 * 1024, // 16 KB threshold for fast unit test
            staleDownloadDays: 90,
            referenceNow: now);

        ScanReport report = await scanner.ScanAsync();

        ScanCategoryGroup staleGroup = Assert.Single(report.Groups, g => g.Key == "stale-downloads");
        Assert.Contains(staleGroup.Items, i => i.Path == staleFile);
        Assert.DoesNotContain(staleGroup.Items, i => i.Path == freshFile);

        ScanCategoryGroup largeGroup = Assert.Single(report.Groups, g => g.Key == "large-files");
        Assert.Contains(largeGroup.Items, i => i.Path == largeFile && !i.IsSelectedByDefault);
    }

    [Fact]
    public async Task AIToolsScanner_SelectsSafeCaches_LeavesModelsAndWorktreesUnchecked_AndFlagsDirtyWorktrees()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        // Safe caches
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Roaming\Claude\Cache\entry1.bin", 2048);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Roaming\Cursor\CachedData\v8.bin", 4096);

        // Protected files inside .claude and .codex that must NEVER be selected
        string claudeRules = sandbox.CreateSizedFile(@"Users\TestUser\.claude\CLAUDE.md", 512);
        string codexAuth = sandbox.CreateSizedFile(@"Users\TestUser\.codex\auth.json", 512);

        // Opt-in local LLM models
        sandbox.CreateSizedFile(@"Users\TestUser\.ollama\models\blobs\sha256-model", 8192);
        sandbox.CreateSizedFile(@"Users\TestUser\.cache\huggingface\hub\models--qwen\weights.safetensors", 8192);

        // Parallel agent git worktrees (one clean, one dirty)
        string cleanWorktree = Path.Combine(paths.UserProfile, ".claude", "worktrees", "clean-branch");
        string dirtyWorktree = Path.Combine(paths.UserProfile, ".codex", "worktrees", "dirty-branch");
        sandbox.CreateSizedFile(@"Users\TestUser\.claude\worktrees\clean-branch\src\app.cs", 1024);
        sandbox.CreateSizedFile(@"Users\TestUser\.codex\worktrees\dirty-branch\src\auth.cs", 1024);

        AIToolsScanner scanner = new(
            paths,
            gitDirtyChecker: (wtPath, _) => Task.FromResult(wtPath.Contains("dirty-branch", StringComparison.OrdinalIgnoreCase)));

        ScanReport report = await scanner.ScanAsync();

        // Safe caches are selected by default
        ScanCategoryGroup assistants = Assert.Single(report.Groups, g => g.Key == "assistants");
        Assert.All(assistants.Items, item => Assert.True(item.IsSelectedByDefault));

        ScanCategoryGroup ides = Assert.Single(report.Groups, g => g.Key == "ai-ides");
        Assert.All(ides.Items, item => Assert.True(item.IsSelectedByDefault));

        // Local LLM weights are opt-in (unchecked by default)
        ScanCategoryGroup llmGroup = Assert.Single(report.Groups, g => g.Key == "llm-models");
        Assert.Equal(2, llmGroup.Items.Count);
        Assert.All(llmGroup.Items, item =>
        {
            Assert.False(item.IsSelectedByDefault);
            Assert.Equal(CleanupSafetyLevel.OptIn, item.SafetyLevel);
        });

        // Worktrees are unchecked by default, and dirty worktree carries WarningDirtyWorktree
        ScanCategoryGroup wtGroup = Assert.Single(report.Groups, g => g.Key == "worktrees");
        ScanItem cleanItem = Assert.Single(wtGroup.Items, i => i.Path == cleanWorktree);
        ScanItem dirtyItem = Assert.Single(wtGroup.Items, i => i.Path == dirtyWorktree);

        Assert.False(cleanItem.IsSelectedByDefault);
        Assert.Equal(CleanupSafetyLevel.OptIn, cleanItem.SafetyLevel);

        Assert.False(dirtyItem.IsSelectedByDefault);
        Assert.Equal(CleanupSafetyLevel.WarningDirtyWorktree, dirtyItem.SafetyLevel);
        Assert.Contains("Uncommitted", dirtyItem.WarningBadge);

        // Protected CLAUDE.md and auth.json never appear anywhere in scan items
        Assert.DoesNotContain(report.AllItems, i => i.Path == claudeRules || i.Path == codexAuth);
    }

    [Fact]
    public void SpaceLensScanner_ComputesHierarchicalSizes_AndSkipsSymbolicLinkLoops()
    {
        using TempTestSandbox sandbox = new();
        sandbox.CreateSizedFile(@"drive\Projects\AppA\bin\app.dll", 4000);
        sandbox.CreateSizedFile(@"drive\Projects\AppB\assets.pak", 6000);
        sandbox.CreateSizedFile(@"drive\Downloads\archive.zip", 10000);

        string driveRoot = Path.Combine(sandbox.RootPath, "drive");
        string loopLinkPath = Path.Combine(driveRoot, "Projects", "LoopBackToRoot");

        // Attempt creating a directory symbolic link pointing back to ancestor root (if OS allows without elevation)
        bool symlinkCreated = false;
        try
        {
            Directory.CreateSymbolicLink(loopLinkPath, driveRoot);
            symlinkCreated = true;
        }
        catch
        {
            // On locked-down Windows without Developer Mode, symlink creation requires elevation
        }

        SpaceLensScanner lens = new();
        SpaceLensNode root = lens.Scan(driveRoot);

        // Total must equal 4000 + 6000 + 10000 = 20000 even when recursive symlink exists
        Assert.Equal(20_000, root.SizeBytes);
        Assert.Equal(3, root.FileCount);

        SpaceLensNode downloads = Assert.Single(root.Children, c => c.Name == "Downloads");
        SpaceLensNode projects = Assert.Single(root.Children, c => c.Name == "Projects");
        Assert.Equal(10_000, downloads.SizeBytes);
        Assert.Equal(10_000, projects.SizeBytes);
        Assert.Equal(0.5, downloads.ProportionOfParent, precision: 3);

        if (symlinkCreated)
        {
            Assert.DoesNotContain(projects.Children, c => c.Name == "LoopBackToRoot");
        }
    }

    [Fact]
    public void AppUninstallerScanner_DetectsOrphanedAppData_WhileIgnoringInstalledRunningAndVendorFolders()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        // Vendor allowlisted folders (must NOT be flagged)
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\Microsoft\Windows\cache.dat", 2048);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\NVIDIA\DXCache\shader.bin", 2048);

        // Installed app folder (Blender -> must NOT be flagged)
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Roaming\Blender Foundation\prefs.ini", 2048);

        // Currently running process folder (Spotify -> must NOT be flagged)
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Roaming\Spotify\prefs", 2048);

        // Uninstalled orphaned app folders (OldUninstallApp & RemovedChatClient -> MUST be flagged!)
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Roaming\RemovedChatClient\cache.db", 4096);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\OldVideoEditor2023\index.bin", 8192);

        InstalledAppInfo[] installed =
        [
            new()
            {
                Id = "HKLM:Blender",
                DisplayName = "Blender 4.3",
                Publisher = "Blender Foundation",
                EstimatedSizeBytes = 1_200_000_000,
                UninstallString = "MsiExec.exe /X{0000}"
            }
        ];

        AppUninstallerScanner scanner = new(
            paths,
            installedAppsOverride: () => installed,
            runningProcessNamesOverride: () => ["Spotify", "explorer"]);

        ApplicationsReport report = scanner.Scan();

        Assert.Single(report.InstalledApps);
        Assert.Equal(2, report.OrphanedLeftovers.Count);
        Assert.Contains(report.OrphanedLeftovers, o => o.FolderName == "RemovedChatClient" && o.Scope == "Roaming");
        Assert.Contains(report.OrphanedLeftovers, o => o.FolderName == "OldVideoEditor2023" && o.Scope == "Local");

        AppLocalizer german = new(paths, detectedCultureOverride: new CultureInfo("de-DE"));
        // A missing program is a guess, so the person decides, and is told why in their own language.
        Assert.All(report.OrphanedLeftovers.Select(o => o.ToScanItem("", "", "")), item =>
        {
            Assert.False(item.IsSelectedByDefault);
            Assert.Equal(CleanupSafetyLevel.OptIn, item.SafetyLevel);
            Assert.NotEqual(item.SafetyReason, german.LocalizeSafetyReason(item.SafetyReason));
        });
        Assert.Equal(12_288, report.TotalOrphanedBytes);
    }

    [Fact]
    public void JunkScanner_DeduplicatesOverlappingTemp_AndMarksWslVhdxAsReadOnlyInsight()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        // Note: paths.TempPath == LocalAppData\Temp, so User Temp and %TEMP% overlap -> must only be counted once!
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\Temp\build.tmp", 3000, timestampUtc: DateTime.UtcNow.AddDays(-3));
        // A running installer may still need this one, so it must not be counted or offered.
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\Temp\setup-in-progress.tmp", 900);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\NVIDIA\DXCache\pipeline.bin", 5000);
        sandbox.CreateSizedFile(@"Users\TestUser\.nuget\http-cache\pkg.dat", 7000);
        sandbox.CreateSizedFile(@"Users\TestUser\AppData\Local\Packages\Canonical.Ubuntu\LocalState\ext4.vhdx", 32_768);

        JunkScanner scanner = new(paths);
        ScanReport report = scanner.Scan();

        // Reclaimable bytes = 3000 + 5000 + 7000 = 15000 (Temp counted once, WSL2 vhdx excluded from reclaimable!)
        Assert.Equal(15_000, report.TotalReclaimableBytes);
        Assert.Equal(32_768, report.TotalInspectOnlyBytes);

        ScanCategoryGroup wslGroup = Assert.Single(report.Groups, g => g.Key == "wsl");
        ScanItem vhdxItem = Assert.Single(wslGroup.Items);
        Assert.True(vhdxItem.IsReadOnly);
        Assert.False(vhdxItem.IsSelectedByDefault);
        Assert.Equal(CleanupSafetyLevel.ReadOnlyInsight, vhdxItem.SafetyLevel);
    }

    [Fact]
    public void DemoData_ProvidesRichNonDestructiveSyntheticWindowsDatasets()
    {
        ScanReport smartCare = DemoData.GetSmartCareReport();
        ScanReport aiTools = DemoData.GetAIToolsReport();
        ApplicationsReport apps = DemoData.GetApplicationsReport();
        SpaceLensNode spaceLens = DemoData.GetSpaceLensRoot();
        ScanReport clutter = DemoData.GetMyClutterReport();
        PerformanceReport perf = DemoData.GetPerformanceReport();

        Assert.True(smartCare.IsDemo);
        Assert.Equal("14.8 GB", ByteFormatter.Format(smartCare.TotalReclaimableBytes));
        Assert.True(smartCare.TotalInspectOnlyBytes > 0);

        Assert.True(aiTools.IsDemo);
        Assert.Contains(aiTools.AllItems, i => i.SafetyLevel == CleanupSafetyLevel.WarningDirtyWorktree && !i.IsSelectedByDefault);
        Assert.Contains(aiTools.AllItems, i => i.CategoryKey == "llm-models" && !i.IsSelectedByDefault);

        Assert.NotEmpty(apps.InstalledApps);
        Assert.NotEmpty(apps.OrphanedLeftovers);
        Assert.NotEmpty(spaceLens.Children);
        Assert.NotEmpty(clutter.Groups);
        Assert.NotEmpty(perf.StartupEntries);
        Assert.NotEmpty(perf.TopProcesses);
    }

    [Fact]
    public async Task AIToolsScanner_CodingAgents_SelectCachesByDefault_AndKeepHistoryOptIn()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);

        string Make(string root, int size, params string[] parts)
        {
            string full = Path.Combine([root, .. parts]);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllBytes(full, new byte[size]);
            return full;
        }

        Make(paths.UserProfile, 2048, ".aider", "caches", "model_prices_and_context_window.json");
        string oauthKeys = Make(paths.UserProfile, 256, ".aider", "oauth-keys.env");
        Make(paths.UserProfile, 4096, ".continue", "index", "lancedb", "chunks.lance");
        Make(paths.UserProfile, 1024, ".continue", "sessions", "s1.json");
        Make(paths.RoamingAppData, 3072, "Block", "goose", "data", "logs", "cli", "run.log");
        Make(paths.RoamingAppData, 4096, "Code", "User", "globalStorage", "saoudrizwan.claude-dev", "tasks", "171", "ui_messages.json");
        Make(paths.RoamingAppData, 2048, "Cursor", "User", "globalStorage", "rooveterinaryinc.roo-cline", "checkpoints", "9f", "HEAD");

        AIToolsScanner scanner = new(paths, gitDirtyChecker: (_, _) => Task.FromResult(false));
        ScanReport report = await scanner.ScanAsync();

        ScanCategoryGroup agents = Assert.Single(report.Groups, g => g.Key == "coding-agents");
        ScanItem Find(string title) => Assert.Single(agents.Items, i => i.Title == title);

        Assert.True(Find("Aider Model & Help Cache").IsSelectedByDefault);
        Assert.True(Find("Continue Codebase Index").IsSelectedByDefault);
        Assert.True(Find("goose CLI & Server Logs").IsSelectedByDefault);

        foreach (string optIn in new[] { "Continue Chat Sessions", "Cline Task History (Code)", "Roo Code Workspace Checkpoints (Cursor)" })
        {
            ScanItem item = Find(optIn);
            Assert.False(item.IsSelectedByDefault);
            Assert.Equal(CleanupSafetyLevel.OptIn, item.SafetyLevel);
            Assert.Equal("Opt-in · Agent history", item.WarningBadge);
        }

        Assert.DoesNotContain(report.Groups.SelectMany(g => g.Items), i => i.Path == oauthKeys);
        Assert.True(SafetyPolicy.IsProtectedPath(oauthKeys, out _));
    }
}
