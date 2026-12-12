using ClearMyWindows.Core.Cleaning;
using ClearMyWindows.Core.Demo;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Tests;

public sealed class SafetyAndExclusionsTests
{
    [Theory]
    [InlineData(@"C:\Windows\System32\kernel32.dll")]
    [InlineData(@"C:\Windows\System32\drivers\etc\hosts")]
    [InlineData(@"C:\Windows\SysWOW64\ntdll.dll")]
    [InlineData(@"C:\Program Files\Docker\Docker\Docker Desktop.exe")]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe")]
    [InlineData(@"C:\Users\Alex\NTUSER.DAT")]
    [InlineData(@"C:\")]
    public void SafetyPolicy_Blocks_CriticalWindowsSystemPaths(string protectedPath)
    {
        bool isBlocked = SafetyPolicy.IsProtectedPath(protectedPath, out string reason);

        Assert.True(isBlocked);
        Assert.False(string.IsNullOrWhiteSpace(reason));
        Assert.False(SafetyPolicy.IsAllowedForDeletion(protectedPath));
    }

    [Theory]
    [InlineData(@"C:\Users\Alex\.codex\auth.json")]
    [InlineData(@"C:\Users\Alex\.claude\.credentials.json")]
    [InlineData(@"C:\Users\Alex\Projects\App\.env")]
    [InlineData(@"C:\Users\Alex\Projects\App\.env.production")]
    [InlineData(@"C:\Users\Alex\.ssh\id_ed25519")]
    [InlineData(@"C:\Users\Alex\Projects\App\CLAUDE.md")]
    [InlineData(@"C:\Users\Alex\Projects\App\AGENTS.md")]
    public void SafetyPolicy_Blocks_AICredentialsSecretsAndAgentRuleFiles(string protectedPath)
    {
        bool isBlocked = SafetyPolicy.IsProtectedPath(protectedPath, out string reason);

        Assert.True(isBlocked);
        Assert.False(string.IsNullOrWhiteSpace(reason));
    }

    [Theory]
    [InlineData(@"C:\Users\Alex\AppData\Local\Temp\scratch.tmp")]
    [InlineData(@"C:\Users\Alex\AppData\Local\NVIDIA\DXCache\shader01.bin")]
    [InlineData(@"C:\Users\Alex\AppData\Roaming\Claude\Cache\data_1")]
    public void SafetyPolicy_Allows_LegitimateCacheAndTempPaths(string cachePath)
    {
        bool isBlocked = SafetyPolicy.IsProtectedPath(cachePath, out _);

        Assert.False(isBlocked);
        Assert.True(SafetyPolicy.IsAllowedForDeletion(cachePath));
    }

    [Fact]
    public void ExclusionStore_Persists_AndMatchesExactAndBoundarySafePrefixes()
    {
        using TempTestSandbox sandbox = new();
        string jsonPath = Path.Combine(sandbox.RootPath, "exclusions.json");

        ExclusionStore store = new(storageFilePath: jsonPath);
        Assert.True(store.Add(@"C:\Users\Alex\Projects", "Keep workspaces"));
        Assert.True(store.Add(@"C:\Users\Alex\Downloads\keep.iso"));

        // Reload from disk to verify JSON persistence
        ExclusionStore reloaded = new(storageFilePath: jsonPath);

        Assert.Equal(2, reloaded.GetAll().Count);
        Assert.True(reloaded.IsExcluded(@"C:\Users\Alex\Projects"));
        Assert.True(reloaded.IsExcluded(@"C:\Users\Alex\Projects\MyService\bin\Debug"));
        Assert.True(reloaded.IsExcluded(@"c:/users/alex/downloads/keep.iso"));

        // Must NOT match sibling directory with shared prefix string
        Assert.False(reloaded.IsExcluded(@"C:\Users\Alex\ProjectsArchive\old.zip"));
        Assert.False(reloaded.IsExcluded(@"C:\Users\Alex\Downloads\other.iso"));
    }

    [Fact]
    public void RecycleBinCleaner_FormatsDoubleNullTerminatedWin32Path()
    {
        using TempTestSandbox sandbox = new();
        string sample = sandbox.CreateSizedFile("sample.tmp", 128);

        string formatted = RecycleBinCleaner.BuildDoubleNullTerminatedPath(sample);

        Assert.EndsWith("\0\0", formatted, StringComparison.Ordinal);
        Assert.Equal(Path.GetFullPath(sample).Length + 2, formatted.Length);
    }

    [Fact]
    public void RecycleBinCleaner_NeverDeletesProtectedOrExcludedItems_AndRespectsDemoMode()
    {
        using TempTestSandbox sandbox = new();
        string envFile = sandbox.CreateSizedFile(@"workspace\.env", 256);
        string excludedFile = sandbox.CreateSizedFile(@"cache\keep.bin", 512);
        string normalCacheFile = sandbox.CreateSizedFile(@"cache\delete-me.bin", 1024);

        ExclusionStore exclusions = new(Path.Combine(sandbox.RootPath, "exclusions.json"));
        exclusions.Add(excludedFile);

        ScanItem[] items =
        [
            new() { Id = "1", Title = "Env", Path = envFile, SizeBytes = 256, CategoryKey = "test" },
            new() { Id = "2", Title = "Keep", Path = excludedFile, SizeBytes = 512, CategoryKey = "test" },
            new() { Id = "3", Title = "Normal", Path = normalCacheFile, SizeBytes = 1024, CategoryKey = "test" }
        ];

        // 1. Demo mode must touch ZERO files on disk
        RecycleBinCleaner demoCleaner = new(exclusions, isDemoMode: true);
        CleanOperationResult demoResult = demoCleaner.CleanItems(items, sendToRecycleBin: false);
        Assert.True(demoResult.WasDemoNoOp);
        Assert.True(File.Exists(normalCacheFile));
        Assert.True(File.Exists(envFile));
        Assert.True(File.Exists(excludedFile));

        // 2. Live cleaner must still preserve protected .env and excluded keep.bin, deleting only delete-me.bin
        RecycleBinCleaner liveCleaner = new(exclusions, isDemoMode: false);
        CleanOperationResult liveResult = liveCleaner.CleanItems(items, sendToRecycleBin: false);

        Assert.Equal(1, liveResult.DeletedCount);
        Assert.Equal(1, liveResult.SkippedProtectedCount);
        Assert.Equal(1, liveResult.SkippedExcludedCount);
        Assert.False(File.Exists(normalCacheFile));
        Assert.True(File.Exists(envFile));
        Assert.True(File.Exists(excludedFile));
    }

    [Fact]
    public void DirectorySizer_DeduplicatesOverlappingAndNestedCacheRoots()
    {
        List<string> deduped = DirectorySizer.DeduplicateNonOverlappingRoots(
        [
            @"C:\Users\Alex\AppData\Local\Temp\SubFolder",
            @"C:\Users\Alex\AppData\Local\Temp",
            @"c:/users/alex/appdata/local/temp/",
            @"C:\Users\Alex\.nuget\http-cache"
        ]);

        Assert.Equal(2, deduped.Count);
        Assert.Contains(deduped, p => p.EndsWith("Temp", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(deduped, p => p.Contains(".nuget", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AppUninstallerScanner_SplitsQuotedAndUnquotedUninstallStrings()
    {
        (string exe1, string args1) = AppUninstallerScanner.SplitCommandLine(
            @"""C:\Program Files\Docker\Docker\Docker Desktop Installer.exe"" uninstall --quiet");
        Assert.Equal(@"C:\Program Files\Docker\Docker\Docker Desktop Installer.exe", exe1);
        Assert.Equal("uninstall --quiet", args1);

        (string exe2, string args2) = AppUninstallerScanner.SplitCommandLine(
            "MsiExec.exe /I{7F8E24B1-4301-4A8D-B912-1042FA98C011}");
        Assert.Equal("MsiExec.exe", exe2);
        Assert.Equal("/I{7F8E24B1-4301-4A8D-B912-1042FA98C011}", args2);
    }

    [Fact]
    public void ByteFormatter_FormatsBytesMegabytesAndGigabytes()
    {
        Assert.Equal("0 B", ByteFormatter.Format(0));
        Assert.Equal("512 B", ByteFormatter.Format(512));
        Assert.Equal("1.5 MB", ByteFormatter.Format((long)(1.5 * 1024 * 1024)));
        Assert.Equal("14.8 GB", ByteFormatter.Format((long)Math.Round(14.8 * 1024 * 1024 * 1024)));
    }
}
