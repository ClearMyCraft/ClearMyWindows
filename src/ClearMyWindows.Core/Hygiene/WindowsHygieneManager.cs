using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using Microsoft.Win32;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Scanners;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Hygiene;

public interface IUserRegistryBackend
{
    int? GetDword(string subKeyPath, string valueName);
    void SetDword(string subKeyPath, string valueName, int value);
    void SetString(string subKeyPath, string valueName, string value);
    void DeleteValue(string subKeyPath, string valueName);
    IReadOnlyList<string> GetSubKeyNames(string subKeyPath);
    string? GetDefaultString(string subKeyPath);
    string? GetString(string subKeyPath, string valueName);
    bool DeleteSubKeyTree(string subKeyPath);
}

public sealed class InMemoryUserRegistryBackend : IUserRegistryBackend
{
    private readonly Dictionary<string, Dictionary<string, object>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public int? GetDword(string subKeyPath, string valueName)
    {
        if (_keys.TryGetValue(Norm(subKeyPath), out Dictionary<string, object>? vals) &&
            vals.TryGetValue(valueName, out object? obj) &&
            obj is int i)
        {
            return i;
        }
        return null;
    }

    public void SetDword(string subKeyPath, string valueName, int value)
    {
        string k = Norm(subKeyPath);
        if (!_keys.TryGetValue(k, out Dictionary<string, object>? vals))
        {
            vals = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            _keys[k] = vals;
        }
        vals[valueName] = value;
    }

    public void DeleteValue(string subKeyPath, string valueName)
    {
        if (_keys.TryGetValue(Norm(subKeyPath), out Dictionary<string, object>? vals))
        {
            vals.Remove(valueName);
        }
    }

    public void SetString(string subKeyPath, string valueName, string value)
    {
        string k = Norm(subKeyPath);
        if (!_keys.TryGetValue(k, out Dictionary<string, object>? vals))
        {
            vals = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            _keys[k] = vals;
        }
        vals[valueName] = value;
    }

    public IReadOnlyList<string> GetSubKeyNames(string subKeyPath)
    {
        string prefix = Norm(subKeyPath) + "\\";
        HashSet<string> immediate = new(StringComparer.OrdinalIgnoreCase);
        foreach (string key in _keys.Keys)
        {
            if (key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                string rest = key[prefix.Length..];
                int slash = rest.IndexOf('\\');
                immediate.Add(slash >= 0 ? rest[..slash] : rest);
            }
        }
        return immediate.ToList();
    }

    public string? GetDefaultString(string subKeyPath) => GetString(subKeyPath, string.Empty);

    public string? GetString(string subKeyPath, string valueName)
    {
        if (_keys.TryGetValue(Norm(subKeyPath), out Dictionary<string, object>? vals) &&
            vals.TryGetValue(valueName, out object? obj))
        {
            return obj?.ToString();
        }
        return null;
    }

    public bool DeleteSubKeyTree(string subKeyPath)
    {
        string target = Norm(subKeyPath);
        List<string> matching = _keys.Keys
            .Where(k => k.Equals(target, StringComparison.OrdinalIgnoreCase) ||
                        k.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase))
            .ToList();

        foreach (string k in matching)
        {
            _keys.Remove(k);
        }

        return matching.Count > 0;
    }

    private static string Norm(string path) => path.Trim().Trim('\\').Replace('/', '\\');
}

internal sealed class WindowsHkcuRegistryBackend : IUserRegistryBackend
{
    public int? GetDword(string subKeyPath, string valueName)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return null;
        }

        return GetDwordWindows(subKeyPath, valueName);
    }

    [SupportedOSPlatform("windows")]
    private static int? GetDwordWindows(string subKeyPath, string valueName)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        object? raw = key?.GetValue(valueName);
        return raw switch
        {
            int i => i,
            long l => (int)l,
            _ => null
        };
    }

    public void SetDword(string subKeyPath, string valueName, int value)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return;
        }

        SetDwordWindows(subKeyPath, valueName, value);
    }

    [SupportedOSPlatform("windows")]
    private static void SetDwordWindows(string subKeyPath, string valueName, int value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true);
        key.SetValue(valueName, value, RegistryValueKind.DWord);
    }

    public void SetString(string subKeyPath, string valueName, string value)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return;
        }

        SetStringWindows(subKeyPath, valueName, value);
    }

    [SupportedOSPlatform("windows")]
    private static void SetStringWindows(string subKeyPath, string valueName, string value)
    {
        using RegistryKey key = Registry.CurrentUser.CreateSubKey(subKeyPath, writable: true);
        key.SetValue(string.IsNullOrEmpty(valueName) ? null : valueName, value, RegistryValueKind.String);
    }

    public void DeleteValue(string subKeyPath, string valueName)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return;
        }

        DeleteValueWindows(subKeyPath, valueName);
    }

    [SupportedOSPlatform("windows")]
    private static void DeleteValueWindows(string subKeyPath, string valueName)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    public IReadOnlyList<string> GetSubKeyNames(string subKeyPath)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return [];
        }

        return GetSubKeyNamesWindows(subKeyPath);
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<string> GetSubKeyNamesWindows(string subKeyPath)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        return key?.GetSubKeyNames() ?? [];
    }

    public string? GetDefaultString(string subKeyPath) => GetString(subKeyPath, string.Empty);

    public string? GetString(string subKeyPath, string valueName)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return null;
        }

        return GetStringWindows(subKeyPath, valueName);
    }

    [SupportedOSPlatform("windows")]
    private static string? GetStringWindows(string subKeyPath, string valueName)
    {
        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        if (key is not null)
        {
            object? val = key.GetValue(string.IsNullOrEmpty(valueName) ? null : valueName);
            if (val is not null)
            {
                return val.ToString();
            }
        }

        // Fallback read-only lookup in HKLM for CLSID InprocServer32 resolution
        if (subKeyPath.StartsWith(@"Software\Classes\CLSID\", StringComparison.OrdinalIgnoreCase))
        {
            using RegistryKey? hklmKey = Registry.LocalMachine.OpenSubKey(subKeyPath, writable: false);
            object? hklmVal = hklmKey?.GetValue(string.IsNullOrEmpty(valueName) ? null : valueName);
            return hklmVal?.ToString();
        }

        return null;
    }

    public bool DeleteSubKeyTree(string subKeyPath)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return false;
        }

        return DeleteSubKeyTreeWindows(subKeyPath);
    }

    [SupportedOSPlatform("windows")]
    private static bool DeleteSubKeyTreeWindows(string subKeyPath)
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
            return true;
        }
        catch
        {
            return false;
        }
    }
}

/// <summary>
/// Manages reversible Windows 11 HKCU "De-Nag & OS Ad" hygiene switches (backed by automatic
/// JSON snapshots + 1-click restore), System Space Giants (hiberfil.sys, Windows.old, Delivery Optimization),
/// and orphaned Explorer right-click Context-Menu Ghosts.
/// </summary>
public sealed class WindowsHygieneManager
{
    private static readonly JsonSerializerOptions SnapshotJsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private sealed record ToggleDefinition(
        string Id,
        string Title,
        string Description,
        IReadOnlyList<RegistryDwordTarget> Targets);

    public sealed record RegistryValueSnapshotEntry(
        string SubKeyPath,
        string ValueName,
        bool Existed,
        int? PreviousValue);

    public sealed record HygieneSnapshotDocument(
        DateTimeOffset CreatedAtUtc,
        IReadOnlyList<RegistryValueSnapshotEntry> Entries);

    private static readonly IReadOnlyList<ToggleDefinition> Definitions =
    [
        new(
            "start-recommendations",
            "Hide Start Menu Promotions & App Ads",
            @"Disables promoted app suggestions in the Windows 11 Start Menu (HKCU\...\Explorer\Advanced\Start_IrisRecommendations = 0).",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 0, 1)
            ]),
        new(
            "lockscreen-tips",
            "Silence Lock Screen Tips & Overlay Ads",
            @"Turns off 'Get fun facts, tips, and tricks' ad overlays on the lock screen (HKCU\...\ContentDeliveryManager).",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "RotatingLockScreenOverlayEnabled", 0, 1),
                new(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338387Enabled", 0, 1)
            ]),
        new(
            "explorer-sync-ads",
            "Disable File Explorer Sync Banner Ads",
            @"Stops cloud-subscription promotional banners inside File Explorer folders (ShowSyncProviderNotifications = 0).",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 0, 1)
            ]),
        new(
            "finish-setup-nag",
            "Stop 'Finish Setting Up Your PC' Full-Screen Nag",
            @"Suppresses post-update full-screen account & service upsell prompts (ScoobeSystemSettingEnabled = 0).",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1),
                new(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-310093Enabled", 0, 1)
            ]),
        new(
            "taskbar-widgets",
            "Hide Taskbar News & Widgets Feed",
            @"Removes the background news & ad-supported Widgets button from the Windows 11 taskbar (TaskbarDa = 0).",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0, 1)
            ])
    ];

    private readonly EnvironmentPaths _paths;
    private readonly IUserRegistryBackend _registry;
    private readonly string _snapshotDirectory;

    public WindowsHygieneManager(
        EnvironmentPaths? paths = null,
        IUserRegistryBackend? registryBackend = null,
        string? snapshotDirectory = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _registry = registryBackend ?? new WindowsHkcuRegistryBackend();
        _snapshotDirectory = snapshotDirectory
            ?? Path.Combine(_paths.LocalAppData, "ClearMyWindows", "Backups", "Hygiene");
    }

    public string SnapshotDirectory => _snapshotDirectory;

    public IReadOnlyList<HygieneToggleState> ReadToggleStates()
    {
        List<HygieneToggleState> states = [];
        foreach (ToggleDefinition def in Definitions)
        {
            bool allQuiet = def.Targets.All(t => _registry.GetDword(t.SubKeyPath, t.ValueName) == t.QuietDeNagValue);
            states.Add(new HygieneToggleState
            {
                Id = def.Id,
                Title = def.Title,
                Description = def.Description,
                IsDeNagEnabled = allQuiet,
                Targets = def.Targets
            });
        }
        return states;
    }

    public string SaveCurrentStateSnapshot()
    {
        List<RegistryValueSnapshotEntry> entries = [];
        foreach (RegistryDwordTarget target in Definitions.SelectMany(d => d.Targets))
        {
            int? cur = _registry.GetDword(target.SubKeyPath, target.ValueName);
            entries.Add(new RegistryValueSnapshotEntry(
                SubKeyPath: target.SubKeyPath,
                ValueName: target.ValueName,
                Existed: cur.HasValue,
                PreviousValue: cur));
        }

        Directory.CreateDirectory(_snapshotDirectory);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
        string filePath = Path.Combine(_snapshotDirectory, $"hygiene-snapshot-{stamp}.json");
        HygieneSnapshotDocument doc = new(DateTimeOffset.UtcNow, entries);
        File.WriteAllText(filePath, JsonSerializer.Serialize(doc, SnapshotJsonOptions));
        return filePath;
    }

    public bool SetToggle(string toggleId, bool enableQuietDeNag, bool isDemoMode = false)
    {
        ToggleDefinition? def = Definitions.FirstOrDefault(d => d.Id.Equals(toggleId, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            return false;
        }

        if (isDemoMode)
        {
            return true;
        }

        SaveCurrentStateSnapshot();

        foreach (RegistryDwordTarget target in def.Targets)
        {
            int desired = enableQuietDeNag ? target.QuietDeNagValue : target.DefaultAdEnabledValue;
            _registry.SetDword(target.SubKeyPath, target.ValueName, desired);
        }

        return true;
    }

    public (bool Succeeded, string Message) RestoreLatestSnapshot(bool isDemoMode = false)
    {
        if (isDemoMode)
        {
            return (true, "Demo Mode: Simulated restoring previous HKCU hygiene snapshot.");
        }

        if (!Directory.Exists(_snapshotDirectory))
        {
            return (false, "No saved hygiene snapshot found to restore.");
        }

        FileInfo? latestFile = new DirectoryInfo(_snapshotDirectory)
            .EnumerateFiles("hygiene-snapshot-*.json", DirectorySizer.SafeFlatEnumeration)
            .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        if (latestFile is null)
        {
            return (false, "No saved hygiene snapshot found to restore.");
        }

        try
        {
            string json = File.ReadAllText(latestFile.FullName);
            HygieneSnapshotDocument? doc = JsonSerializer.Deserialize<HygieneSnapshotDocument>(json, SnapshotJsonOptions);
            if (doc?.Entries is null)
            {
                return (false, "Snapshot file could not be parsed.");
            }

            foreach (RegistryValueSnapshotEntry entry in doc.Entries)
            {
                if (entry.Existed && entry.PreviousValue.HasValue)
                {
                    _registry.SetDword(entry.SubKeyPath, entry.ValueName, entry.PreviousValue.Value);
                }
                else
                {
                    _registry.DeleteValue(entry.SubKeyPath, entry.ValueName);
                }
            }

            return (true, $"Restored previous HKCU settings from {latestFile.Name}.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to restore snapshot: {ex.Message}");
        }
    }

    public IReadOnlyList<ContextMenuGhostEntry> ScanContextMenuGhosts()
    {
        List<ContextMenuGhostEntry> ghosts = [];

        string[] shellRoots =
        [
            @"Software\Classes\*\shell",
            @"Software\Classes\Directory\shell",
            @"Software\Classes\Directory\Background\shell"
        ];

        foreach (string shellRoot in shellRoots)
        {
            foreach (string verbKeyName in _registry.GetSubKeyNames(shellRoot))
            {
                string verbSubKey = $"{shellRoot}\\{verbKeyName}";
                string commandSubKey = $"{verbSubKey}\\command";
                string? rawCmd = _registry.GetDefaultString(commandSubKey);
                if (string.IsNullOrWhiteSpace(rawCmd))
                {
                    continue;
                }

                string? binaryPath = ExtractReferencedBinaryPath(rawCmd);
                if (IsMissingUserInstalledBinary(binaryPath))
                {
                    string label = _registry.GetString(verbSubKey, "MUIVerb")
                        ?? _registry.GetDefaultString(verbSubKey)
                        ?? verbKeyName;

                    ghosts.Add(new ContextMenuGhostEntry
                    {
                        Id = $"ghost-shell:{verbSubKey}",
                        MenuLabel = label.Trim(),
                        RegistrySubKeyPath = verbSubKey,
                        MissingBinaryPath = binaryPath!,
                        HandlerKind = "Shell Command"
                    });
                }
            }
        }

        string[] handlerRoots =
        [
            @"Software\Classes\*\shellex\ContextMenuHandlers",
            @"Software\Classes\Directory\shellex\ContextMenuHandlers"
        ];

        foreach (string handlerRoot in handlerRoots)
        {
            foreach (string handlerName in _registry.GetSubKeyNames(handlerRoot))
            {
                string handlerKey = $"{handlerRoot}\\{handlerName}";
                string? clsid = handlerName.StartsWith('{')
                    ? handlerName
                    : _registry.GetDefaultString(handlerKey)?.Trim();

                if (string.IsNullOrWhiteSpace(clsid) || !clsid.StartsWith('{'))
                {
                    continue;
                }

                string inprocKey = $@"Software\Classes\CLSID\{clsid}\InprocServer32";
                string? rawDll = _registry.GetDefaultString(inprocKey);
                string? dllPath = ExtractReferencedBinaryPath(rawDll);
                if (IsMissingUserInstalledBinary(dllPath))
                {
                    ghosts.Add(new ContextMenuGhostEntry
                    {
                        Id = $"ghost-com:{handlerKey}",
                        MenuLabel = handlerName,
                        RegistrySubKeyPath = handlerKey,
                        MissingBinaryPath = dllPath!,
                        HandlerKind = "COM ContextMenuHandler"
                    });
                }
            }
        }

        return ghosts;
    }

    public int RemoveContextMenuGhosts(IEnumerable<ContextMenuGhostEntry> selectedGhosts, bool isDemoMode = false)
    {
        List<ContextMenuGhostEntry> list = selectedGhosts.ToList();
        if (list.Count == 0)
        {
            return 0;
        }

        if (isDemoMode)
        {
            return list.Count;
        }

        Directory.CreateDirectory(_snapshotDirectory);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
        string backupPath = Path.Combine(_snapshotDirectory, $"context-ghosts-backup-{stamp}.json");
        File.WriteAllText(backupPath, JsonSerializer.Serialize(list, SnapshotJsonOptions));

        int removed = 0;
        foreach (ContextMenuGhostEntry ghost in list)
        {
            if (!ghost.RegistrySubKeyPath.StartsWith(@"Software\Classes\", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (_registry.DeleteSubKeyTree(ghost.RegistrySubKeyPath))
            {
                removed++;
            }
        }

        return removed;
    }

    public IReadOnlyList<SystemSpaceGiantEntry> InspectSystemSpaceGiants(string? systemRootDriveOverride = null)
    {
        List<SystemSpaceGiantEntry> giants = [];

        string driveRoot = systemRootDriveOverride
            ?? Path.GetPathRoot(_paths.WindowsDir)
            ?? @"C:\";

        // 1. hiberfil.sys (inspected via directory enumeration so locked system file handle is never opened!)
        long hiberBytes = TryReadRootSystemFileSize(driveRoot, "hiberfil.sys");
        if (hiberBytes > 0)
        {
            giants.Add(new SystemSpaceGiantEntry
            {
                Id = "giant-hiberfil",
                Title = "Windows Hibernation File (hiberfil.sys)",
                Path = Path.Combine(driveRoot, "hiberfil.sys"),
                SizeBytes = hiberBytes,
                Explanation = "Reserves ~40% of physical RAM on disk for Hibernate and Fast Startup.",
                SafeActionHint = "Run 'powercfg /hibernate off' as Administrator if you only use Sleep & full Shutdown.",
                CanToggleHibernation = true
            });
        }

        // 2. C:\Windows.old (previous Windows feature update backup)
        string windowsOld = Path.Combine(driveRoot, "Windows.old");
        if (Directory.Exists(windowsOld))
        {
            (long oldBytes, _, _) = DirectorySizer.MeasureDirectory(windowsOld);
            if (oldBytes > 0)
            {
                giants.Add(new SystemSpaceGiantEntry
                {
                    Id = "giant-windows-old",
                    Title = "Previous Windows Installation (Windows.old)",
                    Path = windowsOld,
                    SizeBytes = oldBytes,
                    Explanation = "Rollback backup from a major Windows feature upgrade (auto-expires after 10 days).",
                    SafeActionHint = "Remove safely via Windows Settings → System → Storage → Temporary files once your upgrade is stable."
                });
            }
        }

        // 3. Delivery Optimization peer cache
        string deliveryOpt = Path.Combine(
            _paths.WindowsDir,
            "ServiceProfiles",
            "NetworkService",
            "AppData",
            "Local",
            "Microsoft",
            "Windows",
            "DeliveryOptimization",
            "Cache");

        if (Directory.Exists(deliveryOpt))
        {
            (long doBytes, _, _) = DirectorySizer.MeasureDirectory(deliveryOpt);
            if (doBytes > 0)
            {
                giants.Add(new SystemSpaceGiantEntry
                {
                    Id = "giant-delivery-opt",
                    Title = "Delivery Optimization Peer Cache",
                    Path = deliveryOpt,
                    SizeBytes = doBytes,
                    Explanation = "Peer-to-peer cached Windows Update & Store installation chunks.",
                    SafeActionHint = "Safe to clear via Smart Care or Windows Storage Sense."
                });
            }
        }

        return giants.OrderByDescending(g => g.SizeBytes).ToList();
    }

    public async Task<(bool Succeeded, bool RequiresElevation, string Message)> SetHibernationEnabledAsync(
        bool enable,
        bool isDemoMode = false,
        CancellationToken cancellationToken = default)
    {
        string modeArg = enable ? "on" : "off";
        if (isDemoMode)
        {
            return (true, false, $"Demo Mode: Simulated 'powercfg.exe /hibernate {modeArg}'.");
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return (false, false, "Hibernation management requires Windows.");
        }

        if (!DriverStoreScanner.CheckIsAdministrator())
        {
            return (false, true, $"Running 'powercfg /hibernate {modeArg}' requires Administrator privileges.");
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.InSystem32("powercfg.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/hibernate");
            psi.ArgumentList.Add(modeArg);

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return (false, false, "Could not start powercfg.exe.");
            }

            await proc.WaitForExitAsync(cancellationToken);
            return proc.ExitCode == 0
                ? (true, false, enable ? "Enabled Windows Hibernation." : "Disabled Windows Hibernation and freed hiberfil.sys.")
                : (false, false, $"powercfg exited with code {proc.ExitCode}.");
        }
        catch (Exception ex)
        {
            return (false, false, $"powercfg error: {ex.Message}");
        }
    }

    public static string? ExtractReferencedBinaryPath(string? rawCommand)
    {
        if (string.IsNullOrWhiteSpace(rawCommand))
        {
            return null;
        }

        string expanded = Environment.ExpandEnvironmentVariables(rawCommand.Trim());

        // Strip trailing icon index if formatted like "C:\App\tool.dll,-101"
        int commaIdx = expanded.LastIndexOf(',');
        if (commaIdx > 3 && expanded[(commaIdx + 1)..].Trim().All(c => char.IsDigit(c) || c == '-'))
        {
            expanded = expanded[..commaIdx].Trim();
        }

        (string exe, _) = AppUninstallerScanner.SplitCommandLine(expanded);
        return string.IsNullOrWhiteSpace(exe) ? null : exe.Trim('"');
    }

    private bool IsMissingUserInstalledBinary(string? binaryPath)
    {
        if (string.IsNullOrWhiteSpace(binaryPath))
        {
            return false;
        }

        // Only evaluate explicit rooted paths ending in .exe or .dll
        if (!binaryPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
            !binaryPath.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        bool looksRooted = Path.IsPathRooted(binaryPath) ||
                           (binaryPath.Length >= 3 && char.IsLetter(binaryPath[0]) && binaryPath[1] == ':');
        if (!looksRooted)
        {
            return false;
        }

        // Never flag core OS system binaries under Windows dir
        string norm = binaryPath.Replace('/', '\\');
        if (norm.StartsWith(_paths.WindowsDir, StringComparison.OrdinalIgnoreCase) ||
            norm.StartsWith(@"C:\Windows\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return !File.Exists(binaryPath);
    }

    private static long TryReadRootSystemFileSize(string driveRoot, string fileName)
    {
        try
        {
            DirectoryInfo dir = new(driveRoot);
            EnumerationOptions opts = new()
            {
                IgnoreInaccessible = true,
                AttributesToSkip = 0, // Do NOT skip Hidden or System attributes!
                RecurseSubdirectories = false
            };

            FileInfo? match = dir.EnumerateFiles(fileName, opts).FirstOrDefault();
            return match?.Length ?? 0;
        }
        catch
        {
            return 0;
        }
    }
}
