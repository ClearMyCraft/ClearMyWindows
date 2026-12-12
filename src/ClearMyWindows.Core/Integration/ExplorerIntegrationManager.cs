using System.Text.Json;
using ClearMyWindows.Core.Hygiene;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Integration;

/// <summary>
/// Strictly opt-in HKCU-only Windows Explorer folder context-menu integration
/// ("Scan Folder with ClearMyWindows"). Requires zero administrator privileges
/// and deletes its subkey cleanly when turned off so no ghost entries ever remain.
/// </summary>
public sealed class ExplorerIntegrationManager
{
    public const string MenuSubKeyPath = @"Software\Classes\Directory\shell\ClearMyWindows";
    public const string CommandSubKeyPath = @"Software\Classes\Directory\shell\ClearMyWindows\command";

    private readonly IUserRegistryBackend _registry;

    public ExplorerIntegrationManager(IUserRegistryBackend? registryBackend = null)
    {
        _registry = registryBackend ?? new WindowsHkcuRegistryBackend();
    }

    public bool IsEnabled()
    {
        string? cmd = _registry.GetDefaultString(CommandSubKeyPath);
        return !string.IsNullOrWhiteSpace(cmd);
    }

    public bool SetEnabled(bool enable, string executablePath, bool isDemoMode = false)
    {
        if (isDemoMode)
        {
            return true;
        }

        if (enable)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                return false;
            }

            string fullExe = Path.GetFullPath(executablePath);
            _registry.SetString(MenuSubKeyPath, "MUIVerb", "Scan Folder with ClearMyWindows");
            _registry.SetString(MenuSubKeyPath, "Icon", $"\"{fullExe}\",0");
            _registry.SetString(CommandSubKeyPath, string.Empty, $"\"{fullExe}\" --space-lens \"%V\"");
            return true;
        }

        _registry.DeleteSubKeyTree(MenuSubKeyPath);
        return true;
    }
}

public sealed record InstalledAppsSnapshotDocument
{
    public required DateTimeOffset CapturedAtUtc { get; init; }
    public required IReadOnlyList<string> DisplayNames { get; init; }
}

public sealed record NewlyUninstalledLeftoverFinding
{
    public required string UninstalledDisplayName { get; init; }
    public required string FolderName { get; init; }
    public required string FullPath { get; init; }
    public required string Scope { get; init; } // "Roaming" or "Local"
    public required long SizeBytes { get; init; }
    public DateTimeOffset? LastModified { get; init; }
    public required string SafetyReason { get; init; }
}

public sealed record UninstallSnapshotDiffResult
{
    public bool HasPreviousSnapshot { get; init; }
    public DateTimeOffset? PreviousSnapshotUtc { get; init; }
    public IReadOnlyList<string> NewlyUninstalledDisplayNames { get; init; } = [];
    public IReadOnlyList<NewlyUninstalledLeftoverFinding> NewlyUninstalledLeftovers { get; init; } = [];
}

/// <summary>
/// Persists lightweight snapshots of installed Registry Uninstall display names and diffs
/// the current inventory against the last saved snapshot to surface newly uninstalled apps
/// that left behind orphaned %APPDATA% or %LOCALAPPDATA% directories.
/// </summary>
public sealed class UninstallLeftoverSnapshotTracker
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly HashSet<string> ProtectedVendorFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft",
        "Microsoft Corporation",
        "Packages",
        "ConnectedDevicesPlatform",
        "Temp",
        "Tmp",
        "Windows",
        "Intel",
        "NVIDIA",
        "AMD",
        "Realtek",
        "Google",
        "Mozilla",
        "Apple",
        "ClearMyWindows",
        "ClearMyCraft",
        "D3DSCache",
        "CrashDumps",
        "Diagnostics",
        "Publishers",
        "VirtualStore"
    };

    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore? _exclusions;
    private readonly string _snapshotFilePath;

    public UninstallLeftoverSnapshotTracker(
        EnvironmentPaths? paths = null,
        string? snapshotFilePath = null,
        ExclusionStore? exclusions = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions;
        _snapshotFilePath = snapshotFilePath
            ?? Path.Combine(_paths.LocalAppData, "ClearMyWindows", "uninstall-snapshot.json");
    }

    public string SnapshotFilePath => _snapshotFilePath;

    public InstalledAppsSnapshotDocument? LoadLastSnapshot()
    {
        try
        {
            if (!File.Exists(_snapshotFilePath))
            {
                return null;
            }

            string json = File.ReadAllText(_snapshotFilePath);
            return JsonSerializer.Deserialize<InstalledAppsSnapshotDocument>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public void SaveSnapshot(IEnumerable<string> installedDisplayNames, DateTimeOffset? timestampOverride = null)
    {
        List<string> distinct = installedDisplayNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        InstalledAppsSnapshotDocument doc = new()
        {
            CapturedAtUtc = timestampOverride ?? DateTimeOffset.UtcNow,
            DisplayNames = distinct
        };

        try
        {
            string? dir = Path.GetDirectoryName(_snapshotFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_snapshotFilePath, JsonSerializer.Serialize(doc, JsonOptions));
        }
        catch
        {
        }
    }

    public UninstallSnapshotDiffResult CompareAndUpdateSnapshot(
        IEnumerable<InstalledAppInfo> currentInstalledApps,
        bool persistUpdatedSnapshot = true)
    {
        return CompareAndUpdateSnapshot(
            currentInstalledApps.Select(a => a.DisplayName),
            persistUpdatedSnapshot);
    }

    public UninstallSnapshotDiffResult CompareAndUpdateSnapshot(
        IEnumerable<string> currentInstalledDisplayNames,
        bool persistUpdatedSnapshot = true)
    {
        List<string> currentList = currentInstalledDisplayNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        HashSet<string> currentSet = new(currentList, StringComparer.OrdinalIgnoreCase);
        InstalledAppsSnapshotDocument? previous = LoadLastSnapshot();

        if (previous is null)
        {
            if (persistUpdatedSnapshot)
            {
                SaveSnapshot(currentList);
            }

            return new UninstallSnapshotDiffResult
            {
                HasPreviousSnapshot = false
            };
        }

        List<string> newlyUninstalled = previous.DisplayNames
            .Where(prevName => !string.IsNullOrWhiteSpace(prevName) && !currentSet.Contains(prevName.Trim()))
            .Select(n => n.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<NewlyUninstalledLeftoverFinding> leftoverFindings = [];
        if (newlyUninstalled.Count > 0)
        {
            leftoverFindings = FindLeftoverFoldersForUninstalledApps(newlyUninstalled, currentList);
        }

        if (persistUpdatedSnapshot)
        {
            SaveSnapshot(currentList);
        }

        return new UninstallSnapshotDiffResult
        {
            HasPreviousSnapshot = true,
            PreviousSnapshotUtc = previous.CapturedAtUtc,
            NewlyUninstalledDisplayNames = newlyUninstalled,
            NewlyUninstalledLeftovers = leftoverFindings
                .OrderByDescending(f => f.SizeBytes)
                .ToList()
        };
    }

    private List<NewlyUninstalledLeftoverFinding> FindLeftoverFoldersForUninstalledApps(
        IReadOnlyList<string> newlyUninstalledNames,
        IReadOnlyList<string> stillInstalledNames)
    {
        List<NewlyUninstalledLeftoverFinding> findings = [];
        HashSet<string> activeInstalledTokens = BuildSignatureTokens(stillInstalledNames);

        List<(string DisplayName, HashSet<string> Tokens)> uninstalledSignatures = newlyUninstalledNames
            .Select(name => (name, BuildSignatureTokens([name])))
            .Where(entry => entry.Item2.Count > 0)
            .ToList();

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

            IEnumerable<DirectoryInfo> topDirs;
            try
            {
                topDirs = new DirectoryInfo(rootPath)
                    .EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration)
                    .ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (DirectoryInfo dir in topDirs)
            {
                string folderName = dir.Name;
                if (folderName.StartsWith('.') || ProtectedVendorFolders.Contains(folderName))
                {
                    continue;
                }

                if (_exclusions?.IsExcluded(dir.FullName) == true ||
                    SafetyPolicy.IsProtectedPath(dir.FullName, out _))
                {
                    continue;
                }

                // Never flag folders matching any application that is still installed
                if (MatchesTokens(folderName, activeInstalledTokens))
                {
                    continue;
                }

                string? matchedUninstalledApp = uninstalledSignatures
                    .FirstOrDefault(u => MatchesTokens(folderName, u.Tokens))
                    .DisplayName;

                if (string.IsNullOrWhiteSpace(matchedUninstalledApp))
                {
                    continue;
                }

                (long sizeBytes, _, DateTimeOffset? lastMod) = DirectorySizer.MeasureDirectory(
                    dir.FullName,
                    _exclusions);

                if (sizeBytes <= 0)
                {
                    continue;
                }

                findings.Add(new NewlyUninstalledLeftoverFinding
                {
                    UninstalledDisplayName = matchedUninstalledApp,
                    FolderName = folderName,
                    FullPath = dir.FullName,
                    Scope = scopeLabel,
                    SizeBytes = sizeBytes,
                    LastModified = lastMod,
                    SafetyReason = $"'{matchedUninstalledApp}' was uninstalled since the last snapshot, leaving behind this {scopeLabel} AppData directory."
                });
            }
        }

        return findings;
    }

    private static HashSet<string> BuildSignatureTokens(IEnumerable<string> displayNames)
    {
        HashSet<string> tokens = new(StringComparer.OrdinalIgnoreCase);

        foreach (string raw in displayNames)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            string compact = NormalizeAlphanumeric(raw);
            if (compact.Length >= 3)
            {
                tokens.Add(compact);
            }

            string strippedDigits = new(compact.Where(c => !char.IsDigit(c)).ToArray());
            if (strippedDigits.Length >= 4)
            {
                tokens.Add(strippedDigits);
            }

            string[] words = raw.Split(
                [' ', '-', '_', '.', ',', '(', ')', '[', ']', '/', '\\'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            if (words.Length > 0)
            {
                string first = NormalizeAlphanumeric(words[0]);
                if (first.Length >= 4 && !IsGenericStopWord(first))
                {
                    tokens.Add(first);
                }

                if (words.Length >= 2)
                {
                    string pair = NormalizeAlphanumeric(words[0] + words[1]);
                    if (pair.Length >= 4)
                    {
                        tokens.Add(pair);
                    }
                }
            }
        }

        return tokens;
    }

    private static bool MatchesTokens(string folderName, HashSet<string> tokens)
    {
        string compactFolder = NormalizeAlphanumeric(folderName);
        if (compactFolder.Length < 3)
        {
            return false;
        }

        if (tokens.Contains(compactFolder))
        {
            return true;
        }

        string folderNoDigits = new(compactFolder.Where(c => !char.IsDigit(c)).ToArray());
        if (folderNoDigits.Length >= 4 && tokens.Contains(folderNoDigits))
        {
            return true;
        }

        foreach (string token in tokens)
        {
            if (token.Length >= 4 && compactFolder.Length >= 4)
            {
                if (compactFolder.StartsWith(token, StringComparison.OrdinalIgnoreCase) ||
                    token.StartsWith(compactFolder, StringComparison.OrdinalIgnoreCase))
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
}
