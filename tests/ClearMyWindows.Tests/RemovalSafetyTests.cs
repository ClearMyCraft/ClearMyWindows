using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ClearMyWindows.Core.Cleaning;
using ClearMyWindows.Core.Cli;
using ClearMyWindows.Core.History;
using ClearMyWindows.Core.Media;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Tests;

/// <summary>One test for each rule in .claude/rules/safety.md that code can check.</summary>
public sealed class RemovalSafetyTests
{
    private static readonly DateTime Old = DateTime.UtcNow.AddDays(-10);

    private static ScanItem Item(string path, long size = 1, bool keepsFolder = false, TimeSpan? onlyOlderThan = null) => new()
    {
        Id = path,
        Title = Path.GetFileName(path),
        Path = path,
        SizeBytes = size,
        CategoryKey = "test",
        KeepsFolder = keepsFolder,
        OnlyOlderThan = onlyOlderThan
    };

    [Theory]
    [InlineData(@"C:\Users\Alex")]
    [InlineData(@"C:\Users\Alex\Documents")]
    [InlineData(@"D:\Users\Alex\Desktop\")]
    [InlineData(@"C:\Users\Alex\AppData\Roaming")]
    [InlineData(@"C:\Users\Alex\OneDrive - Contoso")]
    [InlineData(@"C:\Users\Alex\Documents\Work\..")]
    [InlineData(@"\\?\C:\Users\Alex\Pictures")]
    public void SharedFolders_CanBeScanned_ButNeverRemoved(string folder)
    {
        Assert.True(SafetyPolicy.IsRemovalBlocked(folder, out string reason), folder);
        Assert.NotEmpty(reason);
        Assert.False(SafetyPolicy.IsProtectedPath(folder, out _));
        Assert.True(SafetyPolicy.IsAllowedForDeletion(folder.TrimEnd('\\') + @"\old-export.zip"));
    }

    [Theory]
    [InlineData(@"D:\Windows\System32\kernel32.dll")]
    [InlineData(@"E:\Program Files\App\app.exe")]
    [InlineData(@"D:\Windows")]
    [InlineData(@"C:\Users\Alex\..\..\Windows\System32\cmd.exe")]
    [InlineData(@"C:\Users\Alex\.kube\config")]
    [InlineData(@"C:\Users\Alex\AppData\Local\Google\Chrome\User Data\Default\Login Data")]
    public void SystemAndCredentialPaths_AreProtectedOnEveryDrive(string path) =>
        Assert.True(SafetyPolicy.IsProtectedPath(path, out _), path);

    [Fact]
    public void Exclusion_InsideAnItem_KeepsTheWholeItem()
    {
        using TempTestSandbox sandbox = new();
        string keep = sandbox.CreateSizedFile(@"cache\models\keep.bin", 10);
        string other = sandbox.CreateSizedFile(@"cache\models\other.bin", 10);
        string junk = sandbox.CreateSizedFile(@"cache\junk.bin", 10);
        string cache = Path.Combine(sandbox.RootPath, "cache");
        ExclusionStore exclusions = new(Path.Combine(sandbox.RootPath, "exclusions.json"));
        exclusions.Add(keep);
        RecycleBinCleaner cleaner = new(exclusions);

        CleanOperationResult whole = cleaner.CleanItems([Item(cache)], sendToRecycleBin: false);
        Assert.Equal(1, whole.SkippedExcludedCount);
        Assert.True(File.Exists(junk));

        CleanOperationResult contents = cleaner.CleanItems([Item(cache, keepsFolder: true)], sendToRecycleBin: false);
        Assert.False(File.Exists(junk));
        Assert.True(File.Exists(keep));
        Assert.True(File.Exists(other), "the folder around an exclusion stays as it is");
        Assert.Equal(10, contents.ReclaimedBytes);
    }

    [Fact]
    public void TempFolder_Stays_AndRecentFilesStayInIt()
    {
        using TempTestSandbox sandbox = new();
        string old = sandbox.CreateSizedFile(@"Temp\old.tmp", 100, timestampUtc: Old);
        string fresh = sandbox.CreateSizedFile(@"Temp\installer\payload.msi", 200);
        string temp = Path.Combine(sandbox.RootPath, "Temp");

        CleanOperationResult result = new RecycleBinCleaner().CleanItems(
            [Item(temp, size: 300, keepsFolder: true, onlyOlderThan: TimeSpan.FromDays(1))], sendToRecycleBin: false);

        Assert.True(Directory.Exists(temp));
        Assert.False(File.Exists(old));
        Assert.True(File.Exists(fresh));
        Assert.Equal(100, result.ReclaimedBytes);
        Assert.Equal(100, Assert.Single(result.CleanedItems).SizeBytes);
    }

    [Fact]
    public void History_RecordsWhatWasRemoved_NotWhatWasSelected()
    {
        using TempTestSandbox sandbox = new();
        string file = sandbox.CreateSizedFile("junk.bin", 10);
        ScanItem[] selected = [Item(file, 10), Item(@"C:\Windows\System32\kernel32.dll", 99)];
        CleanOperationResult result = new RecycleBinCleaner().CleanItems(selected, sendToRecycleBin: false);

        CleanupHistoryStore history = new(
            Path.Combine(sandbox.RootPath, "history.json"), EnvironmentPaths.CreateForRoot(sandbox.RootPath));
        CleanupBatchRecord batch = history.RecordBatch("Test", selected, result);
        Assert.Equal(file, Assert.Single(batch.Items).Path);
    }

    [Fact]
    public void Squeezer_KeepsTheOriginal_WhenItCannotBeBackedUp()
    {
        using TempTestSandbox sandbox = new();
        byte[] png = Wave2CapabilitiesTests.CreateSqueezablePng();
        string photo = sandbox.CreateFile("photo.png", png);

        // The demo cleaner never moves anything, like a Recycle Bin that refuses.
        MediaSqueezer squeezer = new(new RecycleBinCleaner(isDemoMode: true));
        MediaSqueezeResult refused = squeezer.SqueezeImageFile(photo);
        Assert.False(refused.Succeeded);
        Assert.Equal(png, File.ReadAllBytes(photo));
        Assert.Single(Directory.GetFiles(sandbox.RootPath));

        MediaSqueezeResult done = squeezer.SqueezeImageFile(photo, sendOriginalToRecycleBin: false);
        Assert.True(done.Succeeded);
        Assert.True(new FileInfo(photo).Length < png.Length);
        Assert.Single(Directory.GetFiles(sandbox.RootPath));
    }

    [Fact]
    public async Task Git_AnyDoubtCountsAsUncommittedWork()
    {
        using TempTestSandbox sandbox = new();
        CancellationToken none = CancellationToken.None;
        string plain = Path.GetDirectoryName(sandbox.CreateSizedFile(@"plain\file.txt", 1))!;
        Assert.False(await GitWorkingTree.MayHaveUncommittedChangesAsync(plain, none));

        // A ".git" that Git cannot read, seen from a folder far below it.
        sandbox.CreateSizedFile(@"repo\.git", 1);
        string deep = Path.GetDirectoryName(sandbox.CreateSizedFile(@"repo\a\b\c\d\e\f\g\h\i\file.txt", 1))!;
        Assert.True(await GitWorkingTree.MayHaveUncommittedChangesAsync(deep, none));
        Assert.True(await GitWorkingTree.MayHaveUncommittedChangesAsync(deep, gitPath: null, TimeSpan.FromSeconds(5), none));
        Assert.True(await GitWorkingTree.MayHaveUncommittedChangesAsync(
            deep, Path.Combine(sandbox.RootPath, "no-git.exe"), TimeSpan.FromSeconds(5), none));
    }

    [Fact]
    public async Task GeminiChats_AreHistory_NotACache()
    {
        using TempTestSandbox sandbox = new();
        EnvironmentPaths paths = EnvironmentPaths.CreateForRoot(sandbox.RootPath);
        sandbox.CreateSizedFile(@"Users\TestUser\.gemini\tmp\a1b2\chats\session-1.json", 500);

        ScanReport report = await new AIToolsScanner(paths).ScanAsync();
        ScanItem chats = Assert.Single(report.AllItems, i => i.Path.Contains(".gemini", StringComparison.Ordinal));
        Assert.Equal(CleanupSafetyLevel.OptIn, chats.SafetyLevel);
        Assert.False(chats.IsSelectedByDefault);
    }

    [Fact]
    public async Task CommandLine_RejectsTypos_AndDryRunWins()
    {
        Assert.False(CliOptionsParsed.Parse(["--cli", "--clean", "--dry-run"]).IsClean);
        Assert.True(CliOptionsParsed.Parse(["--cli", "--clean"]).IsClean);

        using StringWriter output = new();
        using StringWriter errors = new();
        Assert.Equal(CliRunner.UsageError, await new CliRunner().RunAsync(["--cli", "--clean", "--drry-run"], output, errors));
        Assert.Contains("--drry-run", errors.ToString(), StringComparison.Ordinal);
        Assert.Empty(output.ToString());
        Assert.NotEmpty(CliOptionsParsed.Parse(["--cli", "--low-storage-gb", "ten"]).Problems);
    }

    [Fact]
    public void Programs_AreFoundOnlyInAbsoluteFolders()
    {
        using TempTestSandbox sandbox = new();
        string tool = sandbox.CreateSizedFile(@"tools\tool.exe", 1);
        string folder = Path.GetDirectoryName(tool)!;
        Assert.Equal(tool, SystemTools.FindOnPath("tool.exe", string.Join(Path.PathSeparator, ".", "relative", folder)));
        Assert.Null(SystemTools.FindOnPath("tool.exe", string.Join(Path.PathSeparator, ".", "relative")));
    }

    [Fact]
    public void Version_MatchesTheNewestRelease()
    {
        string root = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(SourcePath())!, "..", ".."));
        string version = XDocument.Load(Path.Combine(root, "Directory.Build.props")).Descendants("Version").Single().Value;
        string newest = File.ReadLines(Path.Combine(root, "CHANGELOG.md")).First(line => Regex.IsMatch(line, @"^## \[\d"));
        Assert.StartsWith($"## [{version}]", newest, StringComparison.Ordinal);
    }

    private static string SourcePath([CallerFilePath] string path = "") => path;
}
