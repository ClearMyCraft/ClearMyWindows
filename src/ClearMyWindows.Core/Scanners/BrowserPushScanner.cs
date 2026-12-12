using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// Scans browser profiles across Chrome, Edge, Brave, Opera, Vivaldi, Arc, and Firefox / Zen / LibreWolf
/// for allowed desktop push notification grants, scores each origin offline for scareware and ad-spam patterns,
/// audits forced enterprise browser policies in HKCU/HKLM, and safely revokes selected notification permissions
/// with automatic timestamped profile backups.
/// </summary>
public sealed class BrowserPushScanner
{
    private static readonly HashSet<string> TrustedDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "google.com",
        "calendar.google.com",
        "mail.google.com",
        "meet.google.com",
        "chat.google.com",
        "docs.google.com",
        "drive.google.com",
        "outlook.live.com",
        "outlook.office.com",
        "outlook.office365.com",
        "teams.microsoft.com",
        "teams.live.com",
        "github.com",
        "gitlab.com",
        "slack.com",
        "discord.com",
        "web.whatsapp.com",
        "web.telegram.org",
        "linear.app",
        "notion.so",
        "figma.com",
        "proton.me",
        "mail.proton.me"
    };

    private static readonly string[] ScarewareKeywords =
    [
        "virus-detected",
        "virus-alert",
        "virus-scan",
        "security-warning",
        "security-alert",
        "security-check",
        "pc-protection",
        "pc-security",
        "pc-infected",
        "system-warning",
        "system-alert",
        "system-infected",
        "trojan",
        "malware-alert",
        "antivirus-alert",
        "antivirus-scan",
        "defender-alert",
        "windows-security-alert",
        "threat-detected",
        "tech-support",
        "clean-your-pc",
        "fix-your-pc"
    ];

    private static readonly string[] CaptchaAndLureKeywords =
    [
        "captcha",
        "verify-human",
        "human-check",
        "robot-check",
        "not-a-robot",
        "click-allow",
        "press-allow",
        "allow-notification",
        "allow-to-continue",
        "fast-news",
        "breaking-push",
        "prize-claim",
        "winner-alert",
        "sweepstakes",
        "free-spin",
        "download-ready",
        "player-update",
        "codec-update",
        "flash-update"
    ];

    private static readonly HashSet<string> HighAbuseTlds = new(StringComparer.OrdinalIgnoreCase)
    {
        ".xyz",
        ".top",
        ".click",
        ".buzz",
        ".loan",
        ".work",
        ".gq",
        ".cf",
        ".tk",
        ".ml",
        ".ga",
        ".icu",
        ".monster",
        ".rest",
        ".cam",
        ".sbs",
        ".cfd",
        ".cyou",
        ".bid",
        ".win",
        ".vip"
    };

    private static readonly HashSet<string> SuspiciousPolicyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ExtensionInstallForcelist",
        "ExtensionSettings",
        "DefaultNotificationsSetting",
        "NotificationsAllowedForUrls",
        "PopupsAllowedForUrls",
        "RestoreOnStartupURLs",
        "HomepageLocation",
        "NewTabPageLocation",
        "DefaultSearchProviderSearchURL",
        "DefaultSearchProviderEnabled",
        "DnsOverHttpsTemplates"
    };

    private readonly EnvironmentPaths _paths;
    private readonly string _backupDirectory;
    private readonly Func<string, bool> _isProcessRunning;

    private sealed record BrowserTarget(
        string BrowserName,
        string ProcessName,
        BrowserEngineKind Engine,
        string RootDirectory,
        bool IsDirectChromiumProfile = false);

    public BrowserPushScanner(
        EnvironmentPaths? paths = null,
        string? backupDirectory = null,
        Func<string, bool>? isProcessRunningOverride = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _backupDirectory = backupDirectory
            ?? Path.Combine(_paths.LocalAppData, "ClearMyWindows", "Backups", "BrowserPush");
        _isProcessRunning = isProcessRunningOverride ?? IsProcessCurrentlyRunning;
    }

    public string BackupDirectory => _backupDirectory;

    public BrowserPushScanReport Scan(CancellationToken cancellationToken = default)
    {
        List<BrowserNotificationGrant> grants = [];

        foreach (BrowserTarget target in BuildBrowserTargets())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(target.RootDirectory))
            {
                continue;
            }

            if (target.Engine == BrowserEngineKind.Chromium)
            {
                ScanChromiumBrowser(target, grants, cancellationToken);
            }
            else
            {
                ScanFirefoxBrowser(target, grants, cancellationToken);
            }
        }

        List<BrowserPolicyFinding> policies = [];
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
        {
            AuditForcedBrowserPoliciesWindows(policies);
        }

        List<BrowserNotificationGrant> sortedGrants = grants
            .OrderByDescending(g => g.RiskScore)
            .ThenBy(g => g.BrowserName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => g.Origin, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new BrowserPushScanReport
        {
            Grants = sortedGrants,
            PolicyFindings = policies
        };
    }

    public static IReadOnlyList<BrowserNotificationGrant> ParseChromiumPreferencesFile(
        string preferencesPath,
        string browserName = "Google Chrome",
        string processName = "chrome",
        string profileName = "Default")
    {
        List<BrowserNotificationGrant> results = [];
        if (!File.Exists(preferencesPath))
        {
            return results;
        }

        try
        {
            string rawJson = File.ReadAllText(preferencesPath);
            JsonNode? root = JsonNode.Parse(rawJson);
            JsonObject? notifications = root?["profile"]?["content_settings"]?["exceptions"]?["notifications"] as JsonObject;
            if (notifications is null)
            {
                return results;
            }

            foreach ((string patternKey, JsonNode? entryNode) in notifications)
            {
                if (entryNode is not JsonObject entryObj)
                {
                    continue;
                }

                int? setting = entryObj["setting"]?.GetValue<int>();
                if (setting != 1) // 1 == Allowed
                {
                    continue;
                }

                string origin = ExtractPrimaryOrigin(patternKey);
                if (string.IsNullOrWhiteSpace(origin) || origin == "*")
                {
                    continue;
                }

                (int score, BrowserPushRiskLevel level, List<string> reasons) = ScoreOriginRisk(origin);

                results.Add(new BrowserNotificationGrant
                {
                    Id = $"chromium:{browserName}:{profileName}:{patternKey}",
                    BrowserName = browserName,
                    ProcessName = processName,
                    Engine = BrowserEngineKind.Chromium,
                    ProfileName = profileName,
                    SourceFilePath = preferencesPath,
                    RawPatternKey = patternKey,
                    Origin = origin,
                    RiskScore = score,
                    RiskLevel = level,
                    RiskReasons = reasons
                });
            }
        }
        catch (Exception)
        {
            // Skip malformed or locked Preferences file
        }

        return results;
    }

    public static IReadOnlyList<BrowserNotificationGrant> ParseFirefoxPermissionsDatabase(
        string sqliteFilePath,
        string browserName = "Mozilla Firefox",
        string processName = "firefox",
        string profileName = "default-release")
    {
        List<BrowserNotificationGrant> results = [];
        if (!File.Exists(sqliteFilePath))
        {
            return results;
        }

        // Copy to a short-lived temp file before querying so we never fail if Firefox holds a WAL lock
        string tempCopy = Path.Combine(Path.GetTempPath(), $"cmw_ff_perms_{Guid.NewGuid():N}.sqlite");
        try
        {
            File.Copy(sqliteFilePath, tempCopy, overwrite: true);
            string connStr = new SqliteConnectionStringBuilder
            {
                DataSource = tempCopy,
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false
            }.ToString();

            using SqliteConnection conn = new(connStr);
            conn.Open();

            using SqliteCommand cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT origin
                FROM moz_perms
                WHERE type = 'desktop-notification' AND permission = 1;
                """;

            using SqliteDataReader reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                string origin = reader.IsDBNull(0) ? string.Empty : reader.GetString(0).Trim();
                if (string.IsNullOrWhiteSpace(origin))
                {
                    continue;
                }

                (int score, BrowserPushRiskLevel level, List<string> reasons) = ScoreOriginRisk(origin);

                results.Add(new BrowserNotificationGrant
                {
                    Id = $"firefox:{browserName}:{profileName}:{origin}",
                    BrowserName = browserName,
                    ProcessName = processName,
                    Engine = BrowserEngineKind.Firefox,
                    ProfileName = profileName,
                    SourceFilePath = sqliteFilePath,
                    RawPatternKey = origin,
                    Origin = origin,
                    RiskScore = score,
                    RiskLevel = level,
                    RiskReasons = reasons
                });
            }
        }
        catch (Exception)
        {
            // Ignore unreadable SQLite permissions DB
        }
        finally
        {
            try
            {
                if (File.Exists(tempCopy))
                {
                    File.Delete(tempCopy);
                }
            }
            catch
            {
            }
        }

        return results;
    }

    public static (int Score, BrowserPushRiskLevel Level, List<string> Reasons) ScoreOriginRisk(string rawOrigin)
    {
        List<string> reasons = [];
        if (string.IsNullOrWhiteSpace(rawOrigin))
        {
            return (0, BrowserPushRiskLevel.Normal, reasons);
        }

        string candidate = rawOrigin.Trim();
        if (!candidate.Contains("://", StringComparison.Ordinal))
        {
            candidate = "https://" + candidate;
        }

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
        {
            return (50, BrowserPushRiskLevel.Suspicious, ["Malformed notification origin"]);
        }

        string host = uri.Host.ToLowerInvariant().TrimEnd('.');
        if (string.IsNullOrEmpty(host))
        {
            return (40, BrowserPushRiskLevel.Suspicious, ["Missing hostname"]);
        }

        // Check trusted productivity domain allowlist first
        if (IsTrustedHost(host))
        {
            return (0, BrowserPushRiskLevel.Trusted, ["Verified productivity / communication origin"]);
        }

        int score = 0;

        // 1. Scareware & fake security alert keywords
        foreach (string kw in ScarewareKeywords)
        {
            if (host.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                score += 65;
                reasons.Add($"Scareware / fake security alert keyword ('{kw}')");
                break;
            }
        }

        // 2. Captcha-trap & push-lure keywords
        foreach (string kw in CaptchaAndLureKeywords)
        {
            if (host.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                score += 48;
                reasons.Add($"Push-trap / deceptive lure domain ('{kw}')");
                break;
            }
        }

        // 3. High-abuse TLD check
        foreach (string tld in HighAbuseTlds)
        {
            if (host.EndsWith(tld, StringComparison.OrdinalIgnoreCase))
            {
                score += 36;
                reasons.Add($"High-abuse notification spam TLD ('{tld}')");
                break;
            }
        }

        // 4. Raw IPv4 or IPv6 address host
        if (IPAddress.TryParse(host, out IPAddress? ip) && !IPAddress.IsLoopback(ip))
        {
            score += 55;
            reasons.Add("Raw IP address notification sender");
        }

        // 5. Non-HTTPS grant (excluding localhost)
        if (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
            !host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
            !host.Equals("127.0.0.1", StringComparison.Ordinal))
        {
            score += 30;
            reasons.Add("Unencrypted HTTP notification grant");
        }

        // 6. Generated push-relay subdomain patterns (e.g. s42-notify-8912.example.top or 3+ hyphens)
        int hyphenCount = host.Count(c => c == '-');
        int digitCount = host.Count(char.IsDigit);
        if (hyphenCount >= 3)
        {
            score += 20;
            reasons.Add("Multi-hyphenated ad-relay hostname");
        }
        if (digitCount >= 4 && !IPAddress.TryParse(host, out _))
        {
            score += 18;
            reasons.Add("Random numeric push-relay subdomain");
        }

        score = Math.Clamp(score, 0, 100);

        BrowserPushRiskLevel level = score switch
        {
            >= 60 => BrowserPushRiskLevel.HighRiskScareware,
            >= 30 => BrowserPushRiskLevel.Suspicious,
            _ => BrowserPushRiskLevel.Normal
        };

        if (reasons.Count == 0)
        {
            reasons.Add("Standard web notification permission");
        }

        return (score, level, reasons);
    }

    public BrowserPushRevokeResult RevokeGrants(
        IEnumerable<BrowserNotificationGrant> selectedGrants,
        bool deleteInsteadOfBlock = false,
        bool allowWhileBrowserRunning = false,
        bool isDemoMode = false)
    {
        List<BrowserNotificationGrant> grantList = selectedGrants.ToList();
        if (grantList.Count == 0)
        {
            return new BrowserPushRevokeResult();
        }

        if (isDemoMode)
        {
            return new BrowserPushRevokeResult
            {
                RevokedCount = grantList.Count,
                WasDemoNoOp = true
            };
        }

        int revokedTotal = 0;
        List<string> backups = [];
        HashSet<string> runningBlocked = new(StringComparer.OrdinalIgnoreCase);
        List<string> errors = [];

        // Group by profile source file so each Preferences / permissions.sqlite is backed up and updated atomically once
        foreach (IGrouping<string, BrowserNotificationGrant> fileGroup in grantList.GroupBy(g => g.SourceFilePath, StringComparer.OrdinalIgnoreCase))
        {
            BrowserNotificationGrant first = fileGroup.First();
            if (!allowWhileBrowserRunning && _isProcessRunning(first.ProcessName))
            {
                runningBlocked.Add(first.BrowserName);
                continue;
            }

            if (!File.Exists(first.SourceFilePath))
            {
                continue;
            }

            try
            {
                string backupPath = CreateTimestampedBackup(first);
                backups.Add(backupPath);

                if (first.Engine == BrowserEngineKind.Chromium)
                {
                    revokedTotal += RevokeChromiumFileGrants(first.SourceFilePath, fileGroup, deleteInsteadOfBlock);
                }
                else
                {
                    revokedTotal += RevokeFirefoxFileGrants(first.SourceFilePath, fileGroup, deleteInsteadOfBlock);
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{first.BrowserName} ({first.ProfileName}): {ex.Message}");
            }
        }

        return new BrowserPushRevokeResult
        {
            RevokedCount = revokedTotal,
            BackupFilePaths = backups,
            BlockedRunningBrowsers = runningBlocked.ToList(),
            Errors = errors
        };
    }

    private string CreateTimestampedBackup(BrowserNotificationGrant sample)
    {
        Directory.CreateDirectory(_backupDirectory);
        string safeBrowser = SanitizeFileNameToken(sample.BrowserName);
        string safeProfile = SanitizeFileNameToken(sample.ProfileName);
        string leaf = Path.GetFileName(sample.SourceFilePath);
        string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture);

        string backupFile = Path.Combine(_backupDirectory, $"{safeBrowser}_{safeProfile}_{stamp}_{leaf}.bak");
        File.Copy(sample.SourceFilePath, backupFile, overwrite: true);
        return backupFile;
    }

    private static int RevokeChromiumFileGrants(
        string preferencesPath,
        IEnumerable<BrowserNotificationGrant> grantsToRevoke,
        bool deleteInsteadOfBlock)
    {
        string rawJson = File.ReadAllText(preferencesPath);
        JsonNode? root = JsonNode.Parse(rawJson);
        if (root?["profile"]?["content_settings"]?["exceptions"]?["notifications"] is not JsonObject notifications)
        {
            return 0;
        }

        int changed = 0;
        foreach (BrowserNotificationGrant grant in grantsToRevoke)
        {
            if (!notifications.TryGetPropertyValue(grant.RawPatternKey, out JsonNode? entryNode) ||
                entryNode is not JsonObject entryObj)
            {
                continue;
            }

            if (deleteInsteadOfBlock)
            {
                notifications.Remove(grant.RawPatternKey);
                changed++;
            }
            else
            {
                // Setting 2 == Blocked (prevents malicious site from immediately prompting again)
                entryObj["setting"] = 2;
                changed++;
            }
        }

        if (changed > 0)
        {
            string updatedJson = root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
            File.WriteAllText(preferencesPath, updatedJson);
        }

        return changed;
    }

    private static int RevokeFirefoxFileGrants(
        string sqlitePath,
        IEnumerable<BrowserNotificationGrant> grantsToRevoke,
        bool deleteInsteadOfBlock)
    {
        string connStr = new SqliteConnectionStringBuilder
        {
            DataSource = sqlitePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = false
        }.ToString();

        using SqliteConnection conn = new(connStr);
        conn.Open();
        using SqliteTransaction tx = conn.BeginTransaction();

        int changed = 0;
        foreach (BrowserNotificationGrant grant in grantsToRevoke)
        {
            using SqliteCommand cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = deleteInsteadOfBlock
                ? "DELETE FROM moz_perms WHERE type = 'desktop-notification' AND origin = $origin;"
                : "UPDATE moz_perms SET permission = 2 WHERE type = 'desktop-notification' AND origin = $origin;";
            cmd.Parameters.AddWithValue("$origin", grant.Origin);
            changed += cmd.ExecuteNonQuery();
        }

        tx.Commit();
        return changed;
    }

    private void ScanChromiumBrowser(
        BrowserTarget target,
        List<BrowserNotificationGrant> output,
        CancellationToken cancellationToken)
    {
        List<(string ProfileName, string PreferencesPath)> profileFiles = [];

        if (target.IsDirectChromiumProfile)
        {
            string directPrefs = Path.Combine(target.RootDirectory, "Preferences");
            if (File.Exists(directPrefs))
            {
                profileFiles.Add(("Default", directPrefs));
            }
        }

        try
        {
            DirectoryInfo userDataDir = new(target.RootDirectory);
            foreach (DirectoryInfo sub in userDataDir.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
            {
                if (sub.Name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                    sub.Name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                {
                    string prefs = Path.Combine(sub.FullName, "Preferences");
                    if (File.Exists(prefs))
                    {
                        profileFiles.Add((sub.Name, prefs));
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        foreach ((string profileName, string prefsPath) in profileFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            output.AddRange(ParseChromiumPreferencesFile(prefsPath, target.BrowserName, target.ProcessName, profileName));
        }
    }

    private static void ScanFirefoxBrowser(
        BrowserTarget target,
        List<BrowserNotificationGrant> output,
        CancellationToken cancellationToken)
    {
        try
        {
            DirectoryInfo profilesRoot = new(target.RootDirectory);
            foreach (DirectoryInfo profDir in profilesRoot.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string sqlite = Path.Combine(profDir.FullName, "permissions.sqlite");
                if (File.Exists(sqlite))
                {
                    output.AddRange(ParseFirefoxPermissionsDatabase(sqlite, target.BrowserName, target.ProcessName, profDir.Name));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private List<BrowserTarget> BuildBrowserTargets()
    {
        string local = _paths.LocalAppData;
        string roaming = _paths.RoamingAppData;

        List<BrowserTarget> targets =
        [
            new("Google Chrome", "chrome", BrowserEngineKind.Chromium, Path.Combine(local, "Google", "Chrome", "User Data")),
            new("Microsoft Edge", "msedge", BrowserEngineKind.Chromium, Path.Combine(local, "Microsoft", "Edge", "User Data")),
            new("Brave", "brave", BrowserEngineKind.Chromium, Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")),
            new("Vivaldi", "vivaldi", BrowserEngineKind.Chromium, Path.Combine(local, "Vivaldi", "User Data")),
            new("Arc", "Arc", BrowserEngineKind.Chromium, Path.Combine(local, "Arc", "User Data")),
            new("Opera", "opera", BrowserEngineKind.Chromium, Path.Combine(roaming, "Opera Software", "Opera Stable"), IsDirectChromiumProfile: true),
            new("Opera GX", "opera", BrowserEngineKind.Chromium, Path.Combine(roaming, "Opera Software", "Opera GX Stable"), IsDirectChromiumProfile: true),
            new("Mozilla Firefox", "firefox", BrowserEngineKind.Firefox, Path.Combine(roaming, "Mozilla", "Firefox", "Profiles")),
            new("Zen Browser", "zen", BrowserEngineKind.Firefox, Path.Combine(roaming, "zen", "Profiles")),
            new("LibreWolf", "librewolf", BrowserEngineKind.Firefox, Path.Combine(roaming, "librewolf", "Profiles"))
        ];

        // Also check MSIX-packaged Arc browser under %LOCALAPPDATA%\Packages\TheBrowserCompany.Arc_*
        string packagesDir = Path.Combine(local, "Packages");
        if (Directory.Exists(packagesDir))
        {
            try
            {
                foreach (DirectoryInfo pkg in new DirectoryInfo(packagesDir).EnumerateDirectories("TheBrowserCompany.Arc*", DirectorySizer.SafeFlatEnumeration))
                {
                    string arcUserData = Path.Combine(pkg.FullName, "LocalCache", "Local", "Arc", "User Data");
                    if (Directory.Exists(arcUserData))
                    {
                        targets.Add(new BrowserTarget("Arc", "Arc", BrowserEngineKind.Chromium, arcUserData));
                    }
                }
            }
            catch
            {
            }
        }

        return targets;
    }

    [SupportedOSPlatform("windows")]
    private static void AuditForcedBrowserPoliciesWindows(List<BrowserPolicyFinding> findings)
    {
        (RegistryHive Hive, string HiveLabel, string BrowserName, string SubKey)[] policyRoots =
        [
            (RegistryHive.CurrentUser, "HKCU", "Google Chrome", @"Software\Policies\Google\Chrome"),
            (RegistryHive.LocalMachine, "HKLM", "Google Chrome", @"Software\Policies\Google\Chrome"),
            (RegistryHive.CurrentUser, "HKCU", "Microsoft Edge", @"Software\Policies\Microsoft\Edge"),
            (RegistryHive.LocalMachine, "HKLM", "Microsoft Edge", @"Software\Policies\Microsoft\Edge"),
            (RegistryHive.CurrentUser, "HKCU", "Brave", @"Software\Policies\BraveSoftware\Brave"),
            (RegistryHive.LocalMachine, "HKLM", "Brave", @"Software\Policies\BraveSoftware\Brave")
        ];

        foreach ((RegistryHive hive, string hiveLabel, string browser, string subKey) in policyRoots)
        {
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using RegistryKey? policyKey = baseKey.OpenSubKey(subKey);
                if (policyKey is null)
                {
                    continue;
                }

                foreach (string valName in policyKey.GetValueNames())
                {
                    if (string.IsNullOrWhiteSpace(valName))
                    {
                        continue;
                    }

                    string valText = policyKey.GetValue(valName)?.ToString() ?? string.Empty;
                    bool suspicious = SuspiciousPolicyNames.Contains(valName);
                    findings.Add(new BrowserPolicyFinding
                    {
                        BrowserName = browser,
                        RegistryKeyPath = $"{hiveLabel}\\{subKey}",
                        PolicyName = valName,
                        PolicyValue = valText,
                        IsSuspiciousHijack = suspicious,
                        Explanation = suspicious
                            ? "Forced browser policy overriding user extensions, search engine, startup pages, or notification permissions."
                            : "Managed enterprise browser policy value."
                    });
                }

                // Check list subkeys like ExtensionInstallForcelist or NotificationsAllowedForUrls
                foreach (string subName in policyKey.GetSubKeyNames())
                {
                    if (!SuspiciousPolicyNames.Contains(subName))
                    {
                        continue;
                    }

                    using RegistryKey? listKey = policyKey.OpenSubKey(subName);
                    if (listKey is null)
                    {
                        continue;
                    }

                    string[] entries = listKey.GetValueNames()
                        .Select(n => listKey.GetValue(n)?.ToString() ?? string.Empty)
                        .Where(v => !string.IsNullOrWhiteSpace(v))
                        .ToArray();

                    if (entries.Length > 0)
                    {
                        findings.Add(new BrowserPolicyFinding
                        {
                            BrowserName = browser,
                            RegistryKeyPath = $"{hiveLabel}\\{subKey}\\{subName}",
                            PolicyName = subName,
                            PolicyValue = string.Join("; ", entries),
                            IsSuspiciousHijack = true,
                            Explanation = $"Forced policy list ({entries.Length} entries) locking notifications, extensions, or startup URLs."
                        });
                    }
                }
            }
            catch
            {
            }
        }
    }

    private static string ExtractPrimaryOrigin(string rawPatternKey)
    {
        int commaIdx = rawPatternKey.IndexOf(',');
        string primary = commaIdx >= 0 ? rawPatternKey[..commaIdx].Trim() : rawPatternKey.Trim();
        return primary;
    }

    private static bool IsTrustedHost(string lowerHost)
    {
        if (TrustedDomains.Contains(lowerHost))
        {
            return true;
        }

        foreach (string trusted in TrustedDomains)
        {
            if (lowerHost.EndsWith("." + trusted, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string SanitizeFileNameToken(string raw)
    {
        char[] invalid = Path.GetInvalidFileNameChars();
        return new string(raw.Select(c => invalid.Contains(c) || c == ' ' ? '_' : c).ToArray());
    }

    private static bool IsProcessCurrentlyRunning(string processName)
    {
        try
        {
            Process[] matches = Process.GetProcessesByName(processName);
            bool any = matches.Length > 0;
            foreach (Process p in matches)
            {
                p.Dispose();
            }
            return any;
        }
        catch
        {
            return false;
        }
    }
}
