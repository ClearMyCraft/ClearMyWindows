using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using ClearMyWindows.Core.Localization;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Hygiene;

public sealed record DebloatRuleStatus
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Category { get; init; }
    public required string Description { get; init; }
    public required string RegistryDisplayPath { get; init; }
    public required string SafetyReason { get; init; }
    public required bool IsApplied { get; init; }
    public required bool DesiredByUser { get; init; }
    public required bool HasDriftedAfterUpdate { get; init; }
}

public sealed record RemovableAppxPackage
{
    public required string Name { get; init; }
    public required string PackageFullName { get; init; }
    public required string DisplayTitle { get; init; }
    public required string Publisher { get; init; }
    public required string SafetyReason { get; init; }
}

/// <summary>
/// Expanded reversible offline Windows 10/11 HKCU Debloat & Consumer Appx manager.
/// - Every toggle displays its exact HKCU registry key and "Why this is safe" reason.
/// - Saves timestamped JSON undo snapshots AND tracks user desired-state to detect post-Windows-Update drift.
/// - Strictly forbids touching Windows Defender, SmartScreen, Firewall, Windows Update, or Core Isolation / HVCI.
/// - Hard-protects Microsoft Store, Terminal, Calculator, winget, SecHealthUI, and runtime frameworks from Appx removal.
/// </summary>
public sealed class WindowsDebloatManager
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly string[] ForbiddenSecurityRegistryFragments =
    [
        "Windows Defender",
        "WinDefend",
        "SecHealth",
        "SecurityHealth",
        "SmartScreen",
        "DeviceGuard",
        "HypervisorEnforcedCodeIntegrity",
        "FirewallPolicy",
        "WindowsUpdate\\AU"
    ];

    private static readonly string[] ProtectedAppxPrefixes =
    [
        "Microsoft.WindowsStore",
        "Microsoft.StorePurchaseApp",
        "Microsoft.DesktopAppInstaller",
        "Microsoft.Winget",
        "Microsoft.WindowsTerminal",
        "Microsoft.WindowsCalculator",
        "Microsoft.SecHealthUI",
        "Windows.Defender",
        "Microsoft.Windows.SecHealthUI",
        "Microsoft.NET.",
        "Microsoft.VCLibs.",
        "Microsoft.UI.Xaml.",
        "Microsoft.WindowsAppRuntime",
        "Microsoft.DirectXRuntime",
        "Microsoft.Edge",
        "Microsoft.MicrosoftEdge",
        "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.StartMenuExperienceHost",
        "Microsoft.AAD.BrokerPlugin",
        "Microsoft.AccountsControl",
        "Microsoft.XboxIdentityProvider"
    ];

    private static readonly Dictionary<string, string> KnownConsumerBloatwareTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Clipchamp.Clipchamp"] = "Clipchamp Video Editor (Consumer Preload)",
        ["Microsoft.BingNews"] = "MSN News Feed App",
        ["Microsoft.BingWeather"] = "MSN Weather App",
        ["Microsoft.BingFinance"] = "MSN Money & Finance",
        ["Microsoft.BingSports"] = "MSN Sports",
        ["Microsoft.MicrosoftSolitaireCollection"] = "Solitaire & Casual Games",
        ["Microsoft.WindowsFeedbackHub"] = "Windows Feedback Hub",
        ["Microsoft.GetHelp"] = "Get Help Tips App",
        ["Microsoft.Getstarted"] = "Windows Tips & Upsell Tour",
        ["Microsoft.Todos"] = "Microsoft To Do",
        ["Microsoft.PowerAutomateDesktop"] = "Power Automate Desktop",
        ["Microsoft.People"] = "Windows People Bar",
        ["Microsoft.ZuneMusic"] = "Media Player Legacy Promotional App",
        ["Microsoft.ZuneVideo"] = "Movies & TV Store App",
        ["Microsoft.MixedReality.Portal"] = "Mixed Reality Portal",
        ["Microsoft.549981C3F5F10"] = "Cortana Legacy Assistant",
        ["SpotifyAB.SpotifyMusic"] = "Spotify Store Stub",
        ["Disney.37853FC22B2CE"] = "Disney+ Store Stub",
        ["BytedancePte.Ltd.TikTok"] = "TikTok Store Stub"
    };

    private sealed record DwordMutation(string SubKeyPath, string ValueName, int AppliedValue, int DefaultValue);
    private sealed record RunStringRemovalMutation(string SubKeyPath, string ValueName, string FallbackRestoreCommand);

    private sealed record DebloatRuleSpec(
        string Id,
        string Title,
        string Category,
        string Description,
        string RegistryDisplayPath,
        string SafetyReason,
        IReadOnlyList<DwordMutation> Dwords,
        RunStringRemovalMutation? StringRemoval = null);

    public sealed record DebloatSnapshotValue(
        string SubKeyPath,
        string ValueName,
        string ValueKind, // "dword" or "string"
        bool Existed,
        int? DwordValue,
        string? StringValue);

    public sealed record DebloatSnapshotFile(
        DateTimeOffset CreatedAtUtc,
        IReadOnlyList<DebloatSnapshotValue> Values);

    private sealed class DesiredDebloatStateFile
    {
        public Dictionary<string, bool> DesiredApplied { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> SavedRunCommands { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    private static readonly IReadOnlyList<DebloatRuleSpec> Rules =
    [
        new(
            "copilot-off",
            "Disable Windows Copilot & Taskbar Button",
            "AI & Recall",
            "Turns off the Windows Copilot sidebar and hides its taskbar icon for the current user.",
            @"HKCU\Software\Policies\Microsoft\Windows\WindowsCopilot\TurnOffWindowsCopilot = 1",
            "Documented HKCU user policy — completely reversible without affecting Windows Update.",
            [
                new(@"Software\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1, 0),
                new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCopilotButton", 0, 1)
            ]),
        new(
            "recall-ai-off",
            "Disable Windows Recall & Screen AI Analysis",
            "AI & Recall",
            "Disables continuous background AI screen snapshot indexing for your user account.",
            @"HKCU\Software\Policies\Microsoft\Windows\WindowsAI\DisableAIDataAnalysis = 1",
            "Official documented WindowsAI user policy — protects local screen privacy and is 100% reversible.",
            [
                new(@"Software\Policies\Microsoft\Windows\WindowsAI", "DisableAIDataAnalysis", 1, 0)
            ]),
        new(
            "onedrive-autolaunch-off",
            "Disable OneDrive Sign-In Auto-Launch",
            "Cloud & Browser",
            "Stops OneDrive from launching automatically on every Windows login while keeping OneDrive installed.",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Run\OneDrive",
            "Saves your exact OneDrive startup command in a JSON snapshot so it can be restored in 1 click.",
            [],
            new RunStringRemovalMutation(
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                "OneDrive",
                @"""C:\Program Files\Microsoft OneDrive\OneDrive.exe"" /background")),
        new(
            "edge-background-sidebar-off",
            "Disable Edge Background Startup, Sidebar & Shopping Nag",
            "Cloud & Browser",
            "Prevents Edge processes from pre-launching at boot and turns off the promotional shopping/hubs sidebar.",
            @"HKCU\Software\Policies\Microsoft\Edge (StartupBoostEnabled, HubsSidebarEnabled, EdgeShoppingAssistantEnabled = 0)",
            "Standard Edge user policy flags — Edge continues to browse and update normally when opened.",
            [
                new(@"Software\Policies\Microsoft\Edge", "StartupBoostEnabled", 0, 1),
                new(@"Software\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0, 1),
                new(@"Software\Policies\Microsoft\Edge", "HubsSidebarEnabled", 0, 1),
                new(@"Software\Policies\Microsoft\Edge", "StandaloneHubsSidebarEnabled", 0, 1),
                new(@"Software\Policies\Microsoft\Edge", "EdgeShoppingAssistantEnabled", 0, 1)
            ]),
        new(
            "start-bing-search-off",
            "Disable Start Menu Bing Web Search Results",
            "Shell & Search",
            "Keeps Start Menu search 100% local and instant (files, apps, settings) without sending keystrokes to Bing.",
            @"HKCU\Software\Policies\Microsoft\Windows\Explorer\DisableSearchBoxSuggestions = 1",
            "Official Explorer policy disabling web search suggestions in Start while keeping local Windows Search intact.",
            [
                new(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1, 0),
                new(@"Software\Microsoft\Windows\CurrentVersion\Search", "BingSearchEnabled", 0, 1)
            ]),
        new(
            "start-recommendations",
            "Hide Start Menu App Promotions & Ads",
            "Shell & Search",
            "Disables promoted third-party app tiles and suggestions in the Windows 11 Start Menu.",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\Start_IrisRecommendations = 0",
            "User-level Start Menu preference stored in HKCU.",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 0, 1)
            ]),
        new(
            "lockscreen-tips",
            "Silence Lock Screen Tips & Overlay Ads",
            "Shell & Search",
            "Turns off promotional 'fun facts, tips, and tricks' ad overlays on the Windows lock screen.",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager\RotatingLockScreenOverlayEnabled = 0",
            "Standard user ContentDeliveryManager preference; reversible anytime.",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "RotatingLockScreenOverlayEnabled", 0, 1),
                new(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338387Enabled", 0, 1)
            ]),
        new(
            "explorer-sync-ads",
            "Disable File Explorer Cloud Sync Banner Ads",
            "Shell & Search",
            "Hides cloud-storage subscription promotional banners inside File Explorer windows.",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\ShowSyncProviderNotifications = 0",
            "Matches File Explorer Folder Options 'Show sync provider notifications' checkbox.",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 0, 1)
            ]),
        new(
            "finish-setup-nag",
            "Stop 'Finish Setting Up Your PC' Full-Screen Nag",
            "Shell & Search",
            "Suppresses full-screen post-update prompts pushing cloud subscriptions after sign-in.",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement\ScoobeSystemSettingEnabled = 0",
            "Matches Windows Settings → Notifications → 'Offer suggestions on how I can set up my device'.",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0, 1),
                new(@"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-310093Enabled", 0, 1)
            ]),
        new(
            "taskbar-widgets",
            "Hide Taskbar News & Widgets Feed",
            "Shell & Search",
            "Hides the background MSN news & ad-supported Widgets feed from the taskbar.",
            @"HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDa = 0",
            "Matches Windows Settings → Personalization → Taskbar → Widgets toggle.",
            [
                new(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0, 1)
            ])
    ];

    private readonly EnvironmentPaths _paths;
    private readonly IUserRegistryBackend _registry;
    private readonly string _backupDir;
    private readonly string _desiredStatePath;

    public WindowsDebloatManager(
        EnvironmentPaths? paths = null,
        IUserRegistryBackend? registryBackend = null,
        string? backupDirectory = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _registry = registryBackend ?? new WindowsHkcuRegistryBackend();
        _backupDir = backupDirectory
            ?? Path.Combine(_paths.LocalAppData, "ClearMyWindows", "Backups", "Debloat");
        _desiredStatePath = Path.Combine(_backupDir, "desired-debloat-state.json");
    }

    public string BackupDirectory => _backupDir;

    public static bool IsForbiddenSecurityRegistryTarget(string subKeyOrValue)
    {
        if (string.IsNullOrWhiteSpace(subKeyOrValue))
        {
            return false;
        }

        foreach (string forbidden in ForbiddenSecurityRegistryFragments)
        {
            if (subKeyOrValue.Contains(forbidden, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static bool IsProtectedSystemOrSecurityAppx(string? packageName)
    {
        if (string.IsNullOrWhiteSpace(packageName))
        {
            return true;
        }

        foreach (string prefix in ProtectedAppxPrefixes)
        {
            if (packageName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public IReadOnlyList<DebloatRuleStatus> GetRuleStatuses(AppLocalizer? localizer = null)
    {
        DesiredDebloatStateFile desired = LoadDesiredState();
        List<DebloatRuleStatus> statuses = [];

        foreach (DebloatRuleSpec spec in Rules)
        {
            bool currentlyApplied = IsRuleCurrentlyApplied(spec);
            bool desiredApplied = desired.DesiredApplied.TryGetValue(spec.Id, out bool d) && d;
            bool hasDrifted = desiredApplied && !currentlyApplied;

            DebloatRuleStatus rawStatus = new()
            {
                Id = spec.Id,
                Title = spec.Title,
                Category = spec.Category,
                Description = spec.Description,
                RegistryDisplayPath = spec.RegistryDisplayPath,
                SafetyReason = spec.SafetyReason,
                IsApplied = currentlyApplied,
                DesiredByUser = desiredApplied,
                HasDriftedAfterUpdate = hasDrifted
            };

            statuses.Add(localizer is null ? rawStatus : LocalizeRuleStatus(rawStatus, localizer));
        }

        return statuses;
    }

    public static DebloatRuleStatus LocalizeRuleStatus(DebloatRuleStatus status, AppLocalizer localizer)
    {
        ArgumentNullException.ThrowIfNull(status);
        ArgumentNullException.ThrowIfNull(localizer);

        string slug = status.Id.Replace('-', '_');
        string titleKey = $"Debloat_{slug}_Title";
        string descKey = $"Debloat_{slug}_Desc";
        string safeKey = $"Debloat_{slug}_Safe";

        string localizedCategory = status.Category switch
        {
            "AI & Recall" => localizer["Debloat_Cat_AIRecall"],
            "Cloud & Browser" => localizer["Debloat_Cat_CloudBrowser"],
            "Shell & Search" => localizer["Debloat_Cat_ShellSearch"],
            _ => status.Category
        };

        return status with
        {
            Title = AppLocalizer.HasKeyInLocale(titleKey, localizer.CurrentLanguage) ? localizer[titleKey] : status.Title,
            Category = localizedCategory,
            Description = AppLocalizer.HasKeyInLocale(descKey, localizer.CurrentLanguage) ? localizer[descKey] : status.Description,
            SafetyReason = AppLocalizer.HasKeyInLocale(safeKey, localizer.CurrentLanguage) ? localizer[safeKey] : status.SafetyReason
        };
    }

    public bool ApplyRule(string ruleId, bool enableDebloat, bool isDemoMode = false)
    {
        DebloatRuleSpec? spec = Rules.FirstOrDefault(r => r.Id.Equals(ruleId, StringComparison.OrdinalIgnoreCase));
        if (spec is null)
        {
            return false;
        }

        // Verify hard security boundary
        foreach (DwordMutation dw in spec.Dwords)
        {
            if (IsForbiddenSecurityRegistryTarget(dw.SubKeyPath) || IsForbiddenSecurityRegistryTarget(dw.ValueName))
            {
                throw new InvalidOperationException("Security-critical Windows settings cannot be modified.");
            }
        }

        if (isDemoMode)
        {
            return true;
        }

        SaveUndoSnapshot();

        DesiredDebloatStateFile desired = LoadDesiredState();
        desired.DesiredApplied[spec.Id] = enableDebloat;

        foreach (DwordMutation dw in spec.Dwords)
        {
            _registry.SetDword(dw.SubKeyPath, dw.ValueName, enableDebloat ? dw.AppliedValue : dw.DefaultValue);
        }

        if (spec.StringRemoval is not null)
        {
            RunStringRemovalMutation rm = spec.StringRemoval;
            if (enableDebloat)
            {
                string? existingCmd = _registry.GetString(rm.SubKeyPath, rm.ValueName);
                if (!string.IsNullOrWhiteSpace(existingCmd))
                {
                    desired.SavedRunCommands[spec.Id] = existingCmd;
                }
                _registry.DeleteValue(rm.SubKeyPath, rm.ValueName);
            }
            else
            {
                string restoreCmd = desired.SavedRunCommands.TryGetValue(spec.Id, out string? saved) && !string.IsNullOrWhiteSpace(saved)
                    ? saved
                    : rm.FallbackRestoreCommand;
                _registry.SetString(rm.SubKeyPath, rm.ValueName, restoreCmd);
            }
        }

        SaveDesiredState(desired);
        return true;
    }

    public int ReapplyDriftedRules(bool isDemoMode = false)
    {
        List<DebloatRuleStatus> drifted = GetRuleStatuses()
            .Where(r => r.HasDriftedAfterUpdate)
            .ToList();

        if (drifted.Count == 0)
        {
            return 0;
        }

        if (isDemoMode)
        {
            return drifted.Count;
        }

        foreach (DebloatRuleStatus rule in drifted)
        {
            ApplyRule(rule.Id, enableDebloat: true, isDemoMode: false);
        }

        return drifted.Count;
    }

    public string SaveUndoSnapshot()
    {
        List<DebloatSnapshotValue> values = [];
        foreach (DebloatRuleSpec spec in Rules)
        {
            foreach (DwordMutation dw in spec.Dwords)
            {
                int? cur = _registry.GetDword(dw.SubKeyPath, dw.ValueName);
                values.Add(new DebloatSnapshotValue(
                    SubKeyPath: dw.SubKeyPath,
                    ValueName: dw.ValueName,
                    ValueKind: "dword",
                    Existed: cur.HasValue,
                    DwordValue: cur,
                    StringValue: null));
            }

            if (spec.StringRemoval is not null)
            {
                string? curStr = _registry.GetString(spec.StringRemoval.SubKeyPath, spec.StringRemoval.ValueName);
                values.Add(new DebloatSnapshotValue(
                    SubKeyPath: spec.StringRemoval.SubKeyPath,
                    ValueName: spec.StringRemoval.ValueName,
                    ValueKind: "string",
                    Existed: curStr is not null,
                    DwordValue: null,
                    StringValue: curStr));
            }
        }

        Directory.CreateDirectory(_backupDir);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);
        string filePath = Path.Combine(_backupDir, $"debloat-snapshot-{stamp}.json");
        DebloatSnapshotFile doc = new(DateTimeOffset.UtcNow, values);
        File.WriteAllText(filePath, JsonSerializer.Serialize(doc, JsonOpts));
        return filePath;
    }

    public (bool Succeeded, string Message) RestoreLatestSnapshot(bool isDemoMode = false)
    {
        if (isDemoMode)
        {
            return (true, "Demo Mode: Simulated restoring previous HKCU debloat snapshot.");
        }

        if (!Directory.Exists(_backupDir))
        {
            return (false, "No saved debloat snapshot found.");
        }

        FileInfo? latest = new DirectoryInfo(_backupDir)
            .EnumerateFiles("debloat-snapshot-*.json", DirectorySizer.SafeFlatEnumeration)
            .OrderByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();

        if (latest is null)
        {
            return (false, "No saved debloat snapshot found.");
        }

        try
        {
            DebloatSnapshotFile? doc = JsonSerializer.Deserialize<DebloatSnapshotFile>(
                File.ReadAllText(latest.FullName),
                JsonOpts);

            if (doc?.Values is null)
            {
                return (false, "Snapshot JSON could not be parsed.");
            }

            foreach (DebloatSnapshotValue entry in doc.Values)
            {
                if (IsForbiddenSecurityRegistryTarget(entry.SubKeyPath))
                {
                    continue;
                }

                if (entry.ValueKind == "string")
                {
                    if (entry.Existed && entry.StringValue is not null)
                    {
                        _registry.SetString(entry.SubKeyPath, entry.ValueName, entry.StringValue);
                    }
                    else
                    {
                        _registry.DeleteValue(entry.SubKeyPath, entry.ValueName);
                    }
                }
                else
                {
                    if (entry.Existed && entry.DwordValue.HasValue)
                    {
                        _registry.SetDword(entry.SubKeyPath, entry.ValueName, entry.DwordValue.Value);
                    }
                    else
                    {
                        _registry.DeleteValue(entry.SubKeyPath, entry.ValueName);
                    }
                }
            }

            // Clear desired-state drift tracking when user restores pre-debloat snapshot
            if (File.Exists(_desiredStatePath))
            {
                File.Delete(_desiredStatePath);
            }

            return (true, $"Restored HKCU settings from {latest.Name}.");
        }
        catch (Exception ex)
        {
            return (false, $"Failed to restore snapshot: {ex.Message}");
        }
    }

    public async Task<IReadOnlyList<RemovableAppxPackage>> ScanRemovableAppxPackagesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.PowerShell,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-Command");
            psi.ArgumentList.Add("Get-AppxPackage | Where-Object { -not $_.NonRemovable -and -not $_.IsFramework } | Select-Object Name,PackageFullName,Publisher | ConvertTo-Json -Compress");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return [];
            }

            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(15));

            string json = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);

            return ParseAppxPackagesJson(json);
        }
        catch
        {
            return [];
        }
    }

    public static IReadOnlyList<RemovableAppxPackage> ParseAppxPackagesJson(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return [];
        }

        List<RemovableAppxPackage> results = [];
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawJson);
            IEnumerable<JsonElement> elements = doc.RootElement.ValueKind switch
            {
                JsonValueKind.Array => doc.RootElement.EnumerateArray(),
                JsonValueKind.Object => [doc.RootElement],
                _ => []
            };

            foreach (JsonElement elem in elements)
            {
                string? name = elem.TryGetProperty("Name", out JsonElement n) ? n.GetString() : null;
                string? fullName = elem.TryGetProperty("PackageFullName", out JsonElement fn) ? fn.GetString() : null;
                string publisher = (elem.TryGetProperty("Publisher", out JsonElement pub) ? pub.GetString() : null) ?? "Microsoft";

                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(fullName))
                {
                    continue;
                }

                // Hard-coded protection for Store, Terminal, Calculator, winget, Defender/SecHealthUI, Edge, .NET/VCLibs!
                if (IsProtectedSystemOrSecurityAppx(name))
                {
                    continue;
                }

                if (!KnownConsumerBloatwareTitles.TryGetValue(name, out string? friendlyTitle))
                {
                    continue;
                }

                results.Add(new RemovableAppxPackage
                {
                    Name = name,
                    PackageFullName = fullName,
                    DisplayTitle = friendlyTitle,
                    Publisher = publisher,
                    SafetyReason = "Optional preinstalled consumer Store app — removable per-user and reinstallable anytime from Microsoft Store."
                });
            }
        }
        catch
        {
        }

        return results
            .OrderBy(p => p.DisplayTitle, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public async Task<(bool Succeeded, string Message)> RemoveUserAppxPackageAsync(
        RemovableAppxPackage pkg,
        bool isDemoMode = false,
        CancellationToken cancellationToken = default)
    {
        if (IsProtectedSystemOrSecurityAppx(pkg.Name))
        {
            return (false, $"Refused to remove protected system/security package '{pkg.Name}'.");
        }

        if (isDemoMode)
        {
            return (true, $"Demo Mode: Simulated removing optional Appx package '{pkg.DisplayTitle}'.");
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return (false, "Appx package removal requires Windows.");
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.PowerShell,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-NoProfile");
            psi.ArgumentList.Add("-NonInteractive");
            psi.ArgumentList.Add("-Command");
            string escapedFull = pkg.PackageFullName.Replace("'", "''", StringComparison.Ordinal);
            psi.ArgumentList.Add($"Remove-AppxPackage -Package '{escapedFull}'");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return (false, "Could not start PowerShell.");
            }

            await proc.WaitForExitAsync(cancellationToken);
            return proc.ExitCode == 0
                ? (true, $"Removed {pkg.DisplayTitle} for current user.")
                : (false, $"Remove-AppxPackage exited with code {proc.ExitCode}.");
        }
        catch (Exception ex)
        {
            return (false, $"Appx removal failed: {ex.Message}");
        }
    }

    private bool IsRuleCurrentlyApplied(DebloatRuleSpec spec)
    {
        bool dwordsMatch = spec.Dwords.All(dw => _registry.GetDword(dw.SubKeyPath, dw.ValueName) == dw.AppliedValue);
        if (!dwordsMatch)
        {
            return false;
        }

        if (spec.StringRemoval is not null)
        {
            string? val = _registry.GetString(spec.StringRemoval.SubKeyPath, spec.StringRemoval.ValueName);
            return string.IsNullOrEmpty(val);
        }

        return true;
    }

    private DesiredDebloatStateFile LoadDesiredState()
    {
        if (!File.Exists(_desiredStatePath))
        {
            return new DesiredDebloatStateFile();
        }

        try
        {
            return JsonSerializer.Deserialize<DesiredDebloatStateFile>(
                       File.ReadAllText(_desiredStatePath),
                       JsonOpts)
                   ?? new DesiredDebloatStateFile();
        }
        catch
        {
            return new DesiredDebloatStateFile();
        }
    }

    private void SaveDesiredState(DesiredDebloatStateFile state)
    {
        Directory.CreateDirectory(_backupDir);
        File.WriteAllText(_desiredStatePath, JsonSerializer.Serialize(state, JsonOpts));
    }
}
