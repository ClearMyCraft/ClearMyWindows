using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// Sweeps duplicate PC gaming redistributable installer packages (_CommonRedist, DirectX,
/// vcredist, PhysX, DotNet, PrereqSetup) across Steam libraryfolders.vdf (all drives),
/// Epic Games LauncherInstalled.dat, GOG, and Xbox libraries, plus Unreal/Unity game crash dumps.
/// </summary>
public sealed partial class GamingJunkScanner
{
    private static readonly string[] RedistFolderNames =
    [
        "_CommonRedist",
        "CommonRedist",
        "__redist",
        "_Redist",
        "Redist",
        "__Installer",
        "PrereqSetup"
    ];

    private static readonly HashSet<string> RedistNestedKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "DirectX",
        "vcredist",
        "VC_Redist",
        "PhysX",
        "DotNet",
        "OpenAL",
        "XNA"
    };

    [GeneratedRegex(@"""path""\s+""([^""]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VdfPathPropertyRegex();

    [GeneratedRegex(@"""\d+""\s+""([A-Za-z]:\\[^""]+|/[^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex VdfLegacyNumericPathRegex();

    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore? _exclusions;
    private readonly IReadOnlyList<string> _extraSteamRoots;
    private readonly IReadOnlyList<string> _extraEpicManifestFiles;
    private readonly IReadOnlyList<string> _extraGameRoots;

    public GamingJunkScanner(
        EnvironmentPaths? paths = null,
        ExclusionStore? exclusions = null,
        IEnumerable<string>? extraSteamRoots = null,
        IEnumerable<string>? extraEpicManifestFiles = null,
        IEnumerable<string>? extraGameRoots = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions;
        _extraSteamRoots = extraSteamRoots?.ToList() ?? [];
        _extraEpicManifestFiles = extraEpicManifestFiles?.ToList() ?? [];
        _extraGameRoots = extraGameRoots?.ToList() ?? [];
    }

    public IReadOnlyList<ScanItem> ScanGamingJunk(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        List<ScanItem> items = [];
        List<string> candidateRedistDirs = [];

        // 1. Steam libraryfolders.vdf across all drives
        foreach (string steamLibrary in DiscoverSteamLibraries())
        {
            cancellationToken.ThrowIfCancellationRequested();
            string commonDir = Path.Combine(steamLibrary, "steamapps", "common");
            if (!Directory.Exists(commonDir) || _exclusions?.IsExcluded(commonDir) == true)
            {
                continue;
            }

            try
            {
                foreach (DirectoryInfo gameDir in new DirectoryInfo(commonDir).EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                {
                    // Skip the shared "Steamworks Shared" repo which Steam deduplicates intentionally
                    if (gameDir.Name.Equals("Steamworks Shared", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    CollectRedistDirsInsideGame(gameDir, candidateRedistDirs);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        // 2. Epic Games LauncherInstalled.dat game folders
        foreach (string epicInstallDir in DiscoverEpicGameInstallations())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(epicInstallDir) || _exclusions?.IsExcluded(epicInstallDir) == true)
            {
                continue;
            }

            CollectRedistDirsInsideGame(new DirectoryInfo(epicInstallDir), candidateRedistDirs);
            string ueExtrasRedist = Path.Combine(epicInstallDir, "Engine", "Extras", "Redist");
            if (Directory.Exists(ueExtrasRedist))
            {
                candidateRedistDirs.Add(ueExtrasRedist);
            }
        }

        // 3. GOG & Xbox & custom game roots
        foreach (string gameLibraryRoot in DiscoverAdditionalGameLibraries())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(gameLibraryRoot) || _exclusions?.IsExcluded(gameLibraryRoot) == true)
            {
                continue;
            }

            try
            {
                foreach (DirectoryInfo gameDir in new DirectoryInfo(gameLibraryRoot).EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                {
                    CollectRedistDirsInsideGame(gameDir, candidateRedistDirs);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        // Deduplicate & measure all discovered redistributable folders
        int idx = 0;
        foreach (string redistPath in DirectorySizer.DeduplicateNonOverlappingRoots(candidateRedistDirs))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_exclusions?.IsExcluded(redistPath) == true || SafetyPolicy.IsProtectedPath(redistPath, out _))
            {
                continue;
            }

            progress?.Report(redistPath);
            (long bytes, int fileCount, DateTimeOffset? mod) = DirectorySizer.MeasureDirectory(
                redistPath,
                _exclusions,
                cancellationToken);

            if (bytes <= 0)
            {
                continue;
            }

            idx++;
            string gameName = ResolveGameDisplayName(redistPath);
            string folderLeaf = Path.GetFileName(redistPath);

            items.Add(new ScanItem
            {
                Id = $"gaming-redist-{idx}",
                Title = $"{gameName} · {folderLeaf}",
                Path = redistPath,
                SizeBytes = bytes,
                CategoryKey = "gaming",
                Subtitle = $"Duplicate DirectX / VC++ / PhysX setup installers · {fileCount:N0} files",
                SafetyLevel = CleanupSafetyLevel.Safe,
                IsSelectedByDefault = true,
                LastModified = mod
            });
        }

        // 4. Unreal Engine, Unity & Steam Crash Dumps
        ScanGameEngineCrashDumps(items, progress, cancellationToken);

        return items.OrderByDescending(i => i.SizeBytes).ToList();
    }

    public static IReadOnlyList<string> ParseSteamLibraryFoldersVdf(string vdfContent)
    {
        if (string.IsNullOrWhiteSpace(vdfContent))
        {
            return [];
        }

        List<string> paths = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in VdfPathPropertyRegex().Matches(vdfContent))
        {
            string unescaped = match.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal).Trim();
            if (!string.IsNullOrWhiteSpace(unescaped) && seen.Add(SafetyPolicy.NormalizeForComparison(unescaped)))
            {
                paths.Add(unescaped);
            }
        }

        foreach (Match match in VdfLegacyNumericPathRegex().Matches(vdfContent))
        {
            string unescaped = match.Groups[1].Value.Replace(@"\\", @"\", StringComparison.Ordinal).Trim();
            if (!string.IsNullOrWhiteSpace(unescaped) && seen.Add(SafetyPolicy.NormalizeForComparison(unescaped)))
            {
                paths.Add(unescaped);
            }
        }

        return paths;
    }

    public static IReadOnlyList<string> ParseEpicLauncherInstalledJson(string jsonContent)
    {
        if (string.IsNullOrWhiteSpace(jsonContent))
        {
            return [];
        }

        List<string> locations = [];
        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonContent);
            if (doc.RootElement.TryGetProperty("InstallationList", out JsonElement listElem) &&
                listElem.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement entry in listElem.EnumerateArray())
                {
                    if (entry.TryGetProperty("InstallLocation", out JsonElement locElem) &&
                        locElem.ValueKind == JsonValueKind.String)
                    {
                        string? loc = locElem.GetString()?.Trim();
                        if (!string.IsNullOrWhiteSpace(loc))
                        {
                            locations.Add(loc);
                        }
                    }
                }
            }
        }
        catch
        {
            // Ignore malformed Epic manifest
        }

        return locations;
    }

    private List<string> DiscoverSteamLibraries()
    {
        List<string> roots = [.. _extraSteamRoots];

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
        {
            string? regSteam = ReadSteamRegistryPathWindows();
            if (!string.IsNullOrWhiteSpace(regSteam))
            {
                roots.Add(regSteam);
            }
        }

        roots.Add(@"C:\Program Files (x86)\Steam");
        roots.Add(@"C:\Program Files\Steam");

        List<string> libraries = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string steamRoot in roots)
        {
            if (string.IsNullOrWhiteSpace(steamRoot) || !Directory.Exists(steamRoot))
            {
                continue;
            }

            if (seen.Add(SafetyPolicy.NormalizeForComparison(steamRoot)))
            {
                libraries.Add(steamRoot);
            }

            string vdfFile = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (File.Exists(vdfFile))
            {
                try
                {
                    string vdfText = File.ReadAllText(vdfFile);
                    foreach (string lib in ParseSteamLibraryFoldersVdf(vdfText))
                    {
                        if (seen.Add(SafetyPolicy.NormalizeForComparison(lib)))
                        {
                            libraries.Add(lib);
                        }
                    }
                }
                catch
                {
                }
            }
        }

        return libraries;
    }

    [SupportedOSPlatform("windows")]
    private static string? ReadSteamRegistryPathWindows()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            string? path = key?.GetValue("SteamPath") as string;
            return string.IsNullOrWhiteSpace(path) ? null : path.Replace('/', '\\');
        }
        catch
        {
            return null;
        }
    }

    private List<string> DiscoverEpicGameInstallations()
    {
        List<string> manifests =
        [
            .. _extraEpicManifestFiles,
            Path.Combine(_paths.ProgramData, "Epic", "UnrealEngineLauncher", "LauncherInstalled.dat")
        ];

        List<string> installs = [];
        foreach (string manifestPath in manifests)
        {
            if (!File.Exists(manifestPath))
            {
                continue;
            }

            try
            {
                string json = File.ReadAllText(manifestPath);
                installs.AddRange(ParseEpicLauncherInstalledJson(json));
            }
            catch
            {
            }
        }

        return installs;
    }

    private IEnumerable<string> DiscoverAdditionalGameLibraries()
    {
        List<string> dirs =
        [
            .. _extraGameRoots,
            @"C:\GOG Games",
            @"C:\XboxGames",
            @"D:\GOG Games",
            @"D:\XboxGames",
            @"D:\Games"
        ];
        return dirs;
    }

    private static void CollectRedistDirsInsideGame(DirectoryInfo gameDir, List<string> collector)
    {
        foreach (string redistName in RedistFolderNames)
        {
            string candidate = Path.Combine(gameDir.FullName, redistName);
            if (Directory.Exists(candidate))
            {
                collector.Add(candidate);
            }
        }

        // Check immediate child subdirectories matching DirectX / vcredist / PhysX installer folders
        try
        {
            foreach (DirectoryInfo sub in gameDir.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
            {
                if (RedistNestedKeywords.Contains(sub.Name))
                {
                    collector.Add(sub.FullName);
                }
            }
        }
        catch
        {
        }
    }

    private void ScanGameEngineCrashDumps(
        List<ScanItem> output,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        List<(string Title, string Path)> crashDirs =
        [
            ("Unreal Engine Crash Report Logs", Path.Combine(_paths.LocalAppData, "CrashReportClient", "Saved", "Logs")),
            ("Steam Crash Dumps", Path.Combine(_paths.LocalAppData, "Steam", "dumps")),
            ("Steam Chromium HTML Cache", Path.Combine(_paths.LocalAppData, "Steam", "htmlcache"))
        ];

        // Discover per-title Unreal Engine %LOCALAPPDATA%\<Game>\Saved\Crashes directories
        if (Directory.Exists(_paths.LocalAppData))
        {
            try
            {
                foreach (DirectoryInfo appDir in new DirectoryInfo(_paths.LocalAppData).EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                {
                    string ueCrashes = Path.Combine(appDir.FullName, "Saved", "Crashes");
                    if (Directory.Exists(ueCrashes))
                    {
                        crashDirs.Add(($"{appDir.Name} · Unreal Crash Dumps", ueCrashes));
                    }
                }
            }
            catch
            {
            }
        }

        int idx = 0;
        foreach ((string title, string dirPath) in crashDirs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(dirPath) ||
                _exclusions?.IsExcluded(dirPath) == true ||
                SafetyPolicy.IsProtectedPath(dirPath, out _))
            {
                continue;
            }

            progress?.Report(dirPath);
            (long bytes, int count, DateTimeOffset? mod) = DirectorySizer.MeasureDirectory(dirPath, _exclusions, cancellationToken);
            if (bytes <= 0)
            {
                continue;
            }

            idx++;
            output.Add(new ScanItem
            {
                Id = $"gaming-crash-{idx}",
                Title = title,
                Path = dirPath,
                SizeBytes = bytes,
                CategoryKey = "gaming",
                Subtitle = $"Game crash dumps & engine telemetry logs · {count:N0} files",
                SafetyLevel = CleanupSafetyLevel.Safe,
                IsSelectedByDefault = true,
                LastModified = mod
            });
        }
    }

    private static string ResolveGameDisplayName(string redistPath)
    {
        DirectoryInfo? parent = Directory.GetParent(redistPath);
        if (parent is null)
        {
            return "PC Game";
        }

        if (parent.Name.Equals("Redist", StringComparison.OrdinalIgnoreCase) ||
            parent.Name.Equals("Extras", StringComparison.OrdinalIgnoreCase))
        {
            return parent.Parent?.Parent?.Name ?? parent.Name;
        }

        return parent.Name;
    }
}
