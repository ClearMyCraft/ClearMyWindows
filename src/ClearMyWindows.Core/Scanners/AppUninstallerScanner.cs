using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// Scans installed Win32 applications across HKLM & HKCU Uninstall registry views (64-bit and WOW6432Node),
/// launches official vendor uninstallers on request, and cross-references %APPDATA% & %LOCALAPPDATA%
/// top-level folders against installed apps, running processes, and a strict system vendor allowlist
/// to surface orphaned AppData leftovers from previously uninstalled software.
/// </summary>
public sealed class AppUninstallerScanner
{
    private static readonly HashSet<string> SystemVendorAllowlist = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft",
        "Microsoft Corporation",
        "Packages",
        "ConnectedDevicesPlatform",
        "Temp",
        "Tmp",
        "Windows",
        "Intel",
        "Intel Corporation",
        "NVIDIA",
        "NVIDIA Corporation",
        "AMD",
        "ATI",
        "Realtek",
        "Google",
        "Mozilla",
        "Apple",
        "Apple Computer",
        "ClearMyWindows",
        "ClearMyCraft",
        "Comms",
        "D3DSCache",
        "Diagnostics",
        "ElevatedDiagnostics",
        "IconCache.db",
        "Identities",
        "PeerDistRepub",
        "PlaceholderTileLogoFolder",
        "ProgramData",
        "Publishers",
        "SquirrelTemp",
        "VirtualStore",
        "CEF",
        "CrashDumps",
        "NuGet",
        "pip",
        "uv",
        "npm-cache",
        "pnpm",
        "Yarn",
        "go-build",
        "Docker",
        "wsl",
        "GitHubCopilot",
        "Claude",
        "ChatGPT",
        "Cursor",
        "Windsurf",
        "Antigravity",
        "Grok",
        "xAI",
        "OpenAI"
    };

    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore? _exclusions;
    private readonly Func<IReadOnlyList<InstalledAppInfo>>? _installedAppsOverride;
    private readonly Func<IReadOnlyCollection<string>>? _runningProcessNamesOverride;

    public AppUninstallerScanner(
        EnvironmentPaths? paths = null,
        ExclusionStore? exclusions = null,
        Func<IReadOnlyList<InstalledAppInfo>>? installedAppsOverride = null,
        Func<IReadOnlyCollection<string>>? runningProcessNamesOverride = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions;
        _installedAppsOverride = installedAppsOverride;
        _runningProcessNamesOverride = runningProcessNamesOverride;
    }

    public Task<ApplicationsReport> ScanAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Scan(progress, cancellationToken), cancellationToken);
    }

    public ApplicationsReport Scan(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Stopwatch sw = Stopwatch.StartNew();

        IReadOnlyList<InstalledAppInfo> installedApps = _installedAppsOverride is not null
            ? _installedAppsOverride()
            : ReadInstalledWin32Apps(progress, cancellationToken);

        IReadOnlyCollection<string> activeProcesses = _runningProcessNamesOverride is not null
            ? _runningProcessNamesOverride()
            : GetRunningProcessNames();

        List<OrphanedAppDataItem> orphans = DetectOrphanedAppDataFolders(
            installedApps,
            activeProcesses,
            progress,
            cancellationToken);

        sw.Stop();
        return new ApplicationsReport
        {
            InstalledApps = installedApps
                .OrderByDescending(a => a.EstimatedSizeBytes)
                .ThenBy(a => a.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            OrphanedLeftovers = orphans
                .OrderByDescending(o => o.SizeBytes)
                .ToList(),
            Duration = sw.Elapsed,
            IsDemo = false
        };
    }

    public IReadOnlyList<InstalledAppInfo> ReadInstalledWin32Apps(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return [];
        }

        return ReadInstalledWin32AppsWindows(progress, cancellationToken);
    }

    [SupportedOSPlatform("windows")]
    private List<InstalledAppInfo> ReadInstalledWin32AppsWindows(
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        Dictionary<string, InstalledAppInfo> byKey = new(StringComparer.OrdinalIgnoreCase);

        (RegistryHive Hive, RegistryView View, string SubKey, string Label)[] targets =
        [
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM (x86)"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall", "HKLM (WOW64)"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Uninstall", "HKCU")
        ];

        foreach ((RegistryHive hive, RegistryView view, string subKeyPath, string label) in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"{label}\\{subKeyPath}");

            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey? uninstallRoot = baseKey.OpenSubKey(subKeyPath);
                if (uninstallRoot is null)
                {
                    continue;
                }

                foreach (string subName in uninstallRoot.GetSubKeyNames())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        using RegistryKey? appKey = uninstallRoot.OpenSubKey(subName);
                        if (appKey is null)
                        {
                            continue;
                        }

                        string? displayName = (appKey.GetValue("DisplayName") as string)?.Trim();
                        if (string.IsNullOrWhiteSpace(displayName))
                        {
                            continue;
                        }

                        if (appKey.GetValue("SystemComponent") is int sysComp && sysComp == 1)
                        {
                            continue;
                        }

                        string? releaseType = appKey.GetValue("ReleaseType") as string;
                        if (!string.IsNullOrEmpty(releaseType) &&
                            (releaseType.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
                             releaseType.Contains("Hotfix", StringComparison.OrdinalIgnoreCase)))
                        {
                            continue;
                        }

                        string? uninstallString = (appKey.GetValue("UninstallString") as string)?.Trim();
                        string? quietUninstall = (appKey.GetValue("QuietUninstallString") as string)?.Trim();
                        if (string.IsNullOrWhiteSpace(uninstallString) && string.IsNullOrWhiteSpace(quietUninstall))
                        {
                            continue;
                        }

                        string publisher = (appKey.GetValue("Publisher") as string)?.Trim() ?? "Unknown Publisher";
                        string version = (appKey.GetValue("DisplayVersion") as string)?.Trim() ?? string.Empty;
                        string? installLocation = (appKey.GetValue("InstallLocation") as string)?.Trim();

                        if (_exclusions?.IsExcluded(installLocation) == true)
                        {
                            continue;
                        }

                        long estimatedBytes = 0;
                        object? estObj = appKey.GetValue("EstimatedSize");
                        if (estObj is int kbInt && kbInt > 0)
                        {
                            estimatedBytes = kbInt * 1024L;
                        }
                        else if (estObj is long kbLong && kbLong > 0)
                        {
                            estimatedBytes = kbLong * 1024L;
                        }

                        string dedupeKey = $"{displayName}|{version}";
                        if (byKey.TryGetValue(dedupeKey, out InstalledAppInfo? existing) &&
                            existing.EstimatedSizeBytes >= estimatedBytes)
                        {
                            continue;
                        }

                        byKey[dedupeKey] = new InstalledAppInfo
                        {
                            Id = $"{label}:{subName}",
                            DisplayName = displayName,
                            Publisher = publisher,
                            DisplayVersion = version,
                            EstimatedSizeBytes = estimatedBytes,
                            InstallLocation = string.IsNullOrWhiteSpace(installLocation) ? null : installLocation,
                            UninstallString = uninstallString,
                            QuietUninstallString = quietUninstall,
                            RegistryHiveName = label
                        };
                    }
                    catch (Exception)
                    {
                        // Skip unreadable subkey
                    }
                }
            }
            catch (Exception)
            {
                // Skip inaccessible registry view
            }
        }

        return byKey.Values.ToList();
    }

    public List<OrphanedAppDataItem> DetectOrphanedAppDataFolders(
        IReadOnlyList<InstalledAppInfo> installedApps,
        IReadOnlyCollection<string> activeProcessNames,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        HashSet<string> knownNormalizedTokens = BuildKnownSoftwareSignatureSet(installedApps, activeProcessNames);
        List<OrphanedAppDataItem> orphans = [];

        (string RootPath, string ScopeLabel)[] scopes =
        [
            (_paths.RoamingAppData, "Roaming"),
            (_paths.LocalAppData, "Local")
        ];

        foreach ((string rootPath, string scopeLabel) in scopes)
        {
            if (string.IsNullOrWhiteSpace(rootPath) || !Directory.Exists(rootPath))
            {
                continue;
            }

            IEnumerable<DirectoryInfo> topFolders;
            try
            {
                topFolders = new DirectoryInfo(rootPath)
                    .EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (DirectoryInfo dir in topFolders)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string folderName = dir.Name;

                if (folderName.StartsWith('.'))
                {
                    continue;
                }

                if (SystemVendorAllowlist.Contains(folderName))
                {
                    continue;
                }

                if (_exclusions?.IsExcluded(dir.FullName) == true ||
                    SafetyPolicy.IsProtectedPath(dir.FullName, out _))
                {
                    continue;
                }

                if (MatchesInstalledOrRunningSoftware(folderName, knownNormalizedTokens))
                {
                    continue;
                }

                progress?.Report(dir.FullName);
                (long sizeBytes, _, DateTimeOffset? lastMod) = DirectorySizer.MeasureDirectory(
                    dir.FullName,
                    _exclusions,
                    cancellationToken);

                if (sizeBytes <= 0)
                {
                    continue;
                }

                orphans.Add(new OrphanedAppDataItem
                {
                    FolderName = folderName,
                    FullPath = dir.FullName,
                    Scope = scopeLabel,
                    SizeBytes = sizeBytes,
                    LastModified = lastMod
                });
            }
        }

        return orphans;
    }

    public bool LaunchOfficialUninstaller(InstalledAppInfo app, bool isDemoMode = false)
    {
        if (isDemoMode)
        {
            return true;
        }

        string? commandLine = !string.IsNullOrWhiteSpace(app.UninstallString)
            ? app.UninstallString
            : app.QuietUninstallString;

        if (string.IsNullOrWhiteSpace(commandLine))
        {
            return false;
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return false;
        }

        (string executable, string arguments) = SplitCommandLine(commandLine);
        if (string.IsNullOrWhiteSpace(executable))
        {
            return false;
        }

        ProcessStartInfo psi = new()
        {
            FileName = executable,
            Arguments = arguments,
            UseShellExecute = true
        };

        using Process? started = Process.Start(psi);
        return started is not null;
    }

    public static (string Executable, string Arguments) SplitCommandLine(string rawCommand)
    {
        string trimmed = rawCommand.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return (string.Empty, string.Empty);
        }

        if (trimmed.StartsWith('"'))
        {
            int closingQuote = trimmed.IndexOf('"', 1);
            if (closingQuote > 1)
            {
                string exe = trimmed[1..closingQuote];
                string args = trimmed[(closingQuote + 1)..].Trim();
                return (exe, args);
            }
        }

        int exeIdx = trimmed.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIdx > 0)
        {
            int splitPos = exeIdx + 4;
            string exe = trimmed[..splitPos].Trim();
            string args = splitPos < trimmed.Length ? trimmed[splitPos..].Trim() : string.Empty;
            return (exe, args);
        }

        int firstSpace = trimmed.IndexOf(' ');
        if (firstSpace > 0)
        {
            return (trimmed[..firstSpace], trimmed[(firstSpace + 1)..].Trim());
        }

        return (trimmed, string.Empty);
    }

    private static HashSet<string> BuildKnownSoftwareSignatureSet(
        IReadOnlyList<InstalledAppInfo> apps,
        IReadOnlyCollection<string> processNames)
    {
        HashSet<string> signatures = new(StringComparer.OrdinalIgnoreCase);

        foreach (string vendor in SystemVendorAllowlist)
        {
            AddSignatureVariants(signatures, vendor);
        }

        foreach (InstalledAppInfo app in apps)
        {
            AddSignatureVariants(signatures, app.DisplayName);
            AddSignatureVariants(signatures, app.Publisher);

            if (!string.IsNullOrWhiteSpace(app.InstallLocation))
            {
                string leaf = Path.GetFileName(app.InstallLocation.TrimEnd('\\', '/'));
                AddSignatureVariants(signatures, leaf);
            }
        }

        foreach (string proc in processNames)
        {
            AddSignatureVariants(signatures, proc);
        }

        return signatures;
    }

    private static void AddSignatureVariants(HashSet<string> target, string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return;
        }

        string compact = NormalizeAlphanumeric(rawText);
        if (compact.Length >= 3)
        {
            target.Add(compact);
        }

        string[] words = rawText.Split(
            [' ', '-', '_', '.', ',', '(', ')', '[', ']', '/', '\\'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        if (words.Length > 0)
        {
            string firstToken = NormalizeAlphanumeric(words[0]);
            if (firstToken.Length >= 4 && !IsGenericStopWord(firstToken))
            {
                target.Add(firstToken);
            }

            if (words.Length >= 2)
            {
                string twoWords = NormalizeAlphanumeric(words[0] + words[1]);
                if (twoWords.Length >= 4)
                {
                    target.Add(twoWords);
                }
            }
        }
    }

    private static bool MatchesInstalledOrRunningSoftware(string folderName, HashSet<string> knownSignatures)
    {
        string compactFolder = NormalizeAlphanumeric(folderName);
        if (compactFolder.Length < 2)
        {
            return true;
        }

        if (knownSignatures.Contains(compactFolder))
        {
            return true;
        }

        // Check if folder name is a versioned variant of a known app (e.g. "Blender4.3" vs "Blender" or "JetBrains" vs "JetBrains s.r.o.")
        string strippedDigits = new(compactFolder.Where(c => !char.IsDigit(c)).ToArray());
        if (strippedDigits.Length >= 4 && knownSignatures.Contains(strippedDigits))
        {
            return true;
        }

        foreach (string sig in knownSignatures)
        {
            if (sig.Length >= 5 && compactFolder.Length >= 5)
            {
                if (compactFolder.StartsWith(sig, StringComparison.OrdinalIgnoreCase) ||
                    sig.StartsWith(compactFolder, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static string NormalizeAlphanumeric(string text)
    {
        Span<char> buffer = stackalloc char[text.Length];
        int pos = 0;
        foreach (char ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                buffer[pos++] = char.ToLowerInvariant(ch);
            }
        }

        return new string(buffer[..pos]);
    }

    private static bool IsGenericStopWord(string lowerToken) =>
        lowerToken is "the" or "app" or "inc" or "llc" or "ltd" or "corp" or "software" or "studio" or "desktop" or "client" or "tools";

    private static HashSet<string> GetRunningProcessNames()
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (Process proc in Process.GetProcesses())
            {
                using (proc)
                {
                    try
                    {
                        if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                        {
                            names.Add(proc.ProcessName);
                        }
                    }
                    catch (Exception)
                    {
                        // Ignore inaccessible system process
                    }
                }
            }
        }
        catch (Exception)
        {
            // Ignore process enumeration failure
        }

        return names;
    }
}
