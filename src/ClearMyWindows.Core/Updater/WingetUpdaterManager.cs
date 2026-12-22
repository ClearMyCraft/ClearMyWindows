using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Updater;

public sealed record WingetUpdaterSettings
{
    public bool IsOptInEnabled { get; init; }
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}

public sealed record WingetUpdateCandidate
{
    public required string Name { get; init; }
    public required string PackageId { get; init; }
    public required string CurrentVersion { get; init; }
    public required string AvailableVersion { get; init; }
    public required string Source { get; init; }
    public required string SafetyReason { get; init; }

    public string UpgradeCommand => WingetUpdaterManager.BuildUpgradeCommand(PackageId);
}

public sealed record WingetCheckResult
{
    public bool Succeeded { get; init; }
    public bool RefusedBecauseOptOut { get; init; }
    public IReadOnlyList<WingetUpdateCandidate> Candidates { get; init; } = [];
    public string Message { get; init; } = string.Empty;
    public bool IsDemo { get; init; }
}

public sealed record WingetUpgradeResult
{
    public bool Succeeded { get; init; }
    public bool RefusedBecauseOptOut { get; init; }
    public int UpgradedCount { get; init; }
    public int FailedCount { get; init; }
    public IReadOnlyList<string> UpgradedPackageIds { get; init; } = [];
    public IReadOnlyList<string> Errors { get; init; } = [];
    public string Message { get; init; } = string.Empty;
    public bool IsDemo { get; init; }
}

/// <summary>
/// Strictly opt-in Windows Package Manager (winget) application update checker and upgrader.
/// Disabled by default (OFFLINE BY DEFAULT · OPT-IN NETWORK): never contacts the network on
/// startup, background schedule, or Smart Care scan, and refuses execution unless the user
/// has explicitly enabled the opt-in consent switch.
/// </summary>
public sealed class WingetUpdaterManager
{
    public const string NetworkBoundaryBadge = "OFFLINE BY DEFAULT · OPT-IN NETWORK";
    public const string OptInSwitchLabel = "Opt-In App Updater (uses network via winget only when you click Check)";
    public const string CheckPreviewCommandText = "winget upgrade --include-unknown --accept-source-agreements --disable-interactivity";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly Regex AnsiEscapeRegex = new(
        @"\x1B\[[0-9;?]*[A-Za-z]",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly string _settingsFilePath;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? _processExecutorOverride;
    private bool _isOptInEnabled;

    public WingetUpdaterManager(
        EnvironmentPaths? paths = null,
        string? settingsFilePath = null,
        Func<IReadOnlyList<string>, CancellationToken, Task<(int ExitCode, string StdOut, string StdErr)>>? processExecutorOverride = null)
    {
        EnvironmentPaths resolvedPaths = paths ?? new EnvironmentPaths();
        _settingsFilePath = settingsFilePath
            ?? Path.Combine(resolvedPaths.LocalAppData, "ClearMyWindows", "winget-updater.json");
        _processExecutorOverride = processExecutorOverride;
        _isOptInEnabled = LoadPersistedOptInState();
    }

    public string SettingsFilePath => _settingsFilePath;

    /// <summary>
    /// Strictly false by default until explicitly enabled by the user.
    /// </summary>
    public bool IsOptInEnabled => _isOptInEnabled;

    public void SetOptInEnabled(bool enabled)
    {
        _isOptInEnabled = enabled;
        PersistOptInState(enabled);
    }

    public static string BuildUpgradeCommand(string packageId)
    {
        string sanitized = SanitizePackageId(packageId);
        if (string.IsNullOrEmpty(sanitized))
        {
            return string.Empty;
        }

        string idToken = sanitized.Any(char.IsWhiteSpace) ? $"\"{sanitized}\"" : sanitized;
        return $"winget upgrade --id {idToken} --exact --silent --accept-package-agreements --accept-source-agreements";
    }

    public static string BuildBatchUpgradeCommands(IEnumerable<string> packageIds)
    {
        List<string> commands = packageIds
            .Select(BuildUpgradeCommand)
            .Where(cmd => !string.IsNullOrWhiteSpace(cmd))
            .ToList();

        return string.Join(Environment.NewLine, commands);
    }

    public async Task<WingetCheckResult> CheckWithoutInstallingAsync(
        bool isDemoMode = false,
        Func<IReadOnlyList<WingetUpdateCandidate>>? demoCandidatesProvider = null,
        CancellationToken cancellationToken = default)
    {
        if (!_isOptInEnabled)
        {
            return new WingetCheckResult
            {
                Succeeded = false,
                RefusedBecauseOptOut = true,
                Candidates = [],
                Message = "App Updater is offline by default. Enable the opt-in switch above before checking via winget.",
                IsDemo = isDemoMode
            };
        }

        if (isDemoMode)
        {
            IReadOnlyList<WingetUpdateCandidate> demoItems = demoCandidatesProvider?.Invoke() ?? [];
            return new WingetCheckResult
            {
                Succeeded = true,
                RefusedBecauseOptOut = false,
                Candidates = demoItems,
                Message = $"Demo Mode: Previewed {demoItems.Count} available package update(s) without network access.",
                IsDemo = true
            };
        }

        IReadOnlyList<string> checkArgs =
        [
            "upgrade",
            "--include-unknown",
            "--accept-source-agreements",
            "--disable-interactivity"
        ];

        (int exitCode, string stdOut, string stdErr) = await ExecuteWingetAsync(checkArgs, cancellationToken);
        IReadOnlyList<WingetUpdateCandidate> parsed = ParseWingetUpgradeOutput(stdOut);

        if (parsed.Count > 0)
        {
            return new WingetCheckResult
            {
                Succeeded = true,
                Candidates = parsed,
                Message = $"Found {parsed.Count} available update(s) via winget preview (nothing installed)."
            };
        }

        if (exitCode != 0 && string.IsNullOrWhiteSpace(stdOut))
        {
            string errDetail = string.IsNullOrWhiteSpace(stdErr)
                ? $"winget exited with code {exitCode}."
                : stdErr.Trim();
            return new WingetCheckResult
            {
                Succeeded = false,
                Candidates = [],
                Message = $"Unable to query winget: {errDetail}"
            };
        }

        return new WingetCheckResult
        {
            Succeeded = true,
            Candidates = [],
            Message = "All winget-tracked applications appear up to date."
        };
    }

    public async Task<WingetUpgradeResult> UpgradeSelectedAsync(
        IEnumerable<WingetUpdateCandidate> selectedCandidates,
        bool isDemoMode = false,
        CancellationToken cancellationToken = default)
    {
        if (!_isOptInEnabled)
        {
            return new WingetUpgradeResult
            {
                Succeeded = false,
                RefusedBecauseOptOut = true,
                Message = "App Updater is offline by default. Enable the opt-in switch before running winget upgrades.",
                IsDemo = isDemoMode
            };
        }

        List<WingetUpdateCandidate> targets = selectedCandidates
            .Where(c => !string.IsNullOrWhiteSpace(SanitizePackageId(c.PackageId)))
            .ToList();

        if (targets.Count == 0)
        {
            return new WingetUpgradeResult
            {
                Succeeded = false,
                Message = "Select at least one package update to upgrade.",
                IsDemo = isDemoMode
            };
        }

        if (isDemoMode)
        {
            return new WingetUpgradeResult
            {
                Succeeded = true,
                UpgradedCount = targets.Count,
                UpgradedPackageIds = targets.Select(t => t.PackageId).ToList(),
                Message = $"Demo Mode: Simulated silent winget upgrade for {targets.Count} selected package(s).",
                IsDemo = true
            };
        }

        List<string> upgradedIds = [];
        List<string> errors = [];

        foreach (WingetUpdateCandidate candidate in targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string cleanId = SanitizePackageId(candidate.PackageId);
            if (string.IsNullOrEmpty(cleanId))
            {
                continue;
            }

            IReadOnlyList<string> upgradeArgs =
            [
                "upgrade",
                "--id",
                cleanId,
                "--exact",
                "--silent",
                "--accept-package-agreements",
                "--accept-source-agreements"
            ];

            (int exitCode, _, string stdErr) = await ExecuteWingetAsync(upgradeArgs, cancellationToken);
            if (exitCode == 0)
            {
                upgradedIds.Add(candidate.PackageId);
            }
            else
            {
                string detail = string.IsNullOrWhiteSpace(stdErr)
                    ? $"exit code {exitCode}"
                    : stdErr.Trim();
                errors.Add($"{candidate.Name} ({candidate.PackageId}): {detail}");
            }
        }

        bool allOk = upgradedIds.Count > 0 && errors.Count == 0;
        string summary = errors.Count == 0
            ? $"Upgraded {upgradedIds.Count} selected package(s) silently via winget."
            : $"Upgraded {upgradedIds.Count} package(s); {errors.Count} reported an issue.";

        return new WingetUpgradeResult
        {
            Succeeded = allOk || upgradedIds.Count > 0,
            UpgradedCount = upgradedIds.Count,
            FailedCount = errors.Count,
            UpgradedPackageIds = upgradedIds,
            Errors = errors,
            Message = summary
        };
    }

    /// <summary>
    /// Parses fixed-width <c>winget upgrade</c> console tables across English and localized UTF-8 headers,
    /// stripping ANSI sequences and carriage-return spinner/progress control lines, handling multi-word names,
    /// <c>&lt; 1.0</c> version comparisons, <c>Unknown</c> installed versions, and multi-table explicit-targeting sections.
    /// </summary>
    public static IReadOnlyList<WingetUpdateCandidate> ParseWingetUpgradeOutput(string? rawOutput)
    {
        if (string.IsNullOrWhiteSpace(rawOutput))
        {
            return [];
        }

        string cleaned = AnsiEscapeRegex.Replace(rawOutput, string.Empty).TrimStart('\uFEFF');
        string[] rawSegments = cleaned.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        List<string> lines = [];
        foreach (string seg in rawSegments)
        {
            string trimmed = seg.Trim();
            if (string.IsNullOrEmpty(trimmed) || IsSpinnerOrProgressLine(trimmed))
            {
                continue;
            }
            lines.Add(trimmed);
        }

        if (lines.Count < 2)
        {
            return [];
        }

        List<WingetUpdateCandidate> results = [];
        HashSet<string> seenPackageIds = new(StringComparer.OrdinalIgnoreCase);

        bool inTable = false;

        for (int i = 0; i < lines.Count; i++)
        {
            string line = lines[i];

            // Detect header + separator pair (supports single or multi-table winget output, including UTF-8 headers)
            if (i + 1 < lines.Count && IsSeparatorLine(lines[i + 1]))
            {
                inTable = true;
                i++; // Skip the separator line itself
                continue;
            }

            if (IsSeparatorLine(line))
            {
                inTable = true;
                continue;
            }

            if (!inTable)
            {
                continue;
            }

            if ((TryParseTableDataRow(line, hasSourceColumn: true, out WingetUpdateCandidate? candidate) ||
                 TryParseTableDataRow(line, hasSourceColumn: false, out candidate)) &&
                candidate is not null &&
                seenPackageIds.Add(candidate.PackageId))
            {
                results.Add(candidate);
            }
        }

        return results;
    }

    private static bool TryParseTableDataRow(
        string trimmedLine,
        bool hasSourceColumn,
        out WingetUpdateCandidate? candidate)
    {
        candidate = null;

        // Tokenize whitespace runs while tracking exact character spans so Name preserves original spacing
        MatchCollection tokenMatches = Regex.Matches(trimmedLine, @"\S+");
        int minTokens = hasSourceColumn ? 5 : 4;
        if (tokenMatches.Count < minTokens)
        {
            return false;
        }

        int cursor = tokenMatches.Count - 1;

        string source = "winget";
        if (hasSourceColumn)
        {
            string rawSource = tokenMatches[cursor].Value;
            // Summary footer lines end with punctuation like '.' or ':'
            if (rawSource.EndsWith('.') || rawSource.EndsWith(':'))
            {
                return false;
            }
            source = rawSource;
            cursor--;
        }

        if (cursor < 3)
        {
            return false;
        }

        string availableVersion = tokenMatches[cursor].Value;
        if (!LooksLikeAvailableVersion(availableVersion))
        {
            return false;
        }
        cursor--;

        // Current version may be a single token ("1.95.3", "Unknown") or a comparison pair ("< 1.0", "<= 2.4")
        string currentVersion = tokenMatches[cursor].Value;
        cursor--;

        if (cursor >= 2 && IsVersionComparisonOperator(tokenMatches[cursor].Value))
        {
            currentVersion = $"{tokenMatches[cursor].Value} {currentVersion}";
            cursor--;
        }

        if (!LooksLikeCurrentVersion(currentVersion))
        {
            return false;
        }

        if (cursor < 1)
        {
            return false;
        }

        Match idMatch = tokenMatches[cursor];
        string packageId = idMatch.Value;
        if (!LooksLikePackageId(packageId))
        {
            return false;
        }

        string name = trimmedLine[..idMatch.Index].Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        candidate = new WingetUpdateCandidate
        {
            Name = name,
            PackageId = packageId,
            CurrentVersion = currentVersion,
            AvailableVersion = availableVersion,
            Source = source,
            SafetyReason = BuildSafetyReason(currentVersion, source)
        };
        return true;
    }

    private static bool IsSpinnerOrProgressLine(string trimmed)
    {
        if (trimmed is "-" or @"\" or "|" or "/")
        {
            return true;
        }

        // Progress bar blocks emitted by winget source update (█, ▒, ░, ■)
        if (trimmed.Any(ch => ch is '\u2588' or '\u2591' or '\u2592' or '\u2593' or '\u25A0'))
        {
            return true;
        }

        return false;
    }

    private static bool IsSeparatorLine(string trimmed)
    {
        if (trimmed.Length < 10)
        {
            return false;
        }

        int dashCount = 0;
        foreach (char ch in trimmed)
        {
            if (ch is '-' or '\u2500' or '\u2501' or '\u2014')
            {
                dashCount++;
            }
            else if (!char.IsWhiteSpace(ch))
            {
                return false;
            }
        }

        return dashCount >= 10;
    }

    private static bool IsVersionComparisonOperator(string token) =>
        token is "<" or "<=" or ">" or ">=" or "\u2264" or "\u2265";

    private static bool LooksLikeAvailableVersion(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.EndsWith('.') || token.EndsWith(':'))
        {
            return false;
        }

        return token.Any(char.IsAsciiDigit);
    }

    private static bool LooksLikeCurrentVersion(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        if (token.Any(char.IsAsciiDigit))
        {
            return true;
        }

        // winget "--include-unknown" marks undetermined ARP versions as "Unknown" (or localized single-word label)
        return !token.EndsWith('.') && !token.EndsWith(':') && token.Length <= 24;
    }

    private static bool LooksLikePackageId(string token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length < 3)
        {
            return false;
        }

        if (token.StartsWith('.') || token.EndsWith('.') || token.EndsWith(':'))
        {
            return false;
        }

        // Standard winget community/vendor IDs ("Publisher.Package") or ARP/MSIX prefixed IDs
        if (token.Contains('.') || token.Contains('\\') || token.Contains('_'))
        {
            return token.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' or '+' or '\\');
        }

        // Microsoft Store alphanumeric product IDs (e.g. 9N0DX20HK701, XP89DCGQ3K6VLD)
        if (token.Length is >= 10 and <= 18 &&
            token.Any(char.IsAsciiDigit) &&
            token.All(char.IsAsciiLetterOrDigit))
        {
            return true;
        }

        return false;
    }

    private static string BuildSafetyReason(string currentVersion, string source)
    {
        if (currentVersion.StartsWith('<') ||
            currentVersion.Equals("Unknown", StringComparison.OrdinalIgnoreCase))
        {
            return "Windows Package Manager catalog match (installed version reported loosely) — review version before upgrading.";
        }

        if (source.Equals("msstore", StringComparison.OrdinalIgnoreCase))
        {
            return "Verified Microsoft Store package upgrade via Windows Package Manager — preserves app data & settings.";
        }

        return "Official vendor installer via Windows Package Manager (winget) — upgrades in place while preserving user settings.";
    }

    private static string SanitizePackageId(string? rawId)
    {
        if (string.IsNullOrWhiteSpace(rawId))
        {
            return string.Empty;
        }

        string trimmed = rawId.Trim();
        foreach (char ch in trimmed)
        {
            if (!(char.IsLetterOrDigit(ch) || ch is '.' or '-' or '_' or '+' or '\\'))
            {
                return string.Empty;
            }
        }

        return trimmed;
    }

    private async Task<(int ExitCode, string StdOut, string StdErr)> ExecuteWingetAsync(
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        if (_processExecutorOverride is not null)
        {
            return await _processExecutorOverride(args, cancellationToken);
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return (-1, string.Empty, "winget.exe is only available on Windows 10/11.");
        }

        if (SystemTools.Winget is not string wingetPath)
        {
            return (-1, string.Empty, "winget was not found. Install \"App Installer\" from the Microsoft Store.");
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = wingetPath,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (string arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return (-1, string.Empty, "Could not start winget.exe.");
            }

            Task<string> outTask = proc.StandardOutput.ReadToEndAsync(cancellationToken);
            Task<string> errTask = proc.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(outTask, errTask);
            await proc.WaitForExitAsync(cancellationToken);

            return (proc.ExitCode, await outTask, await errTask);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, ex.Message);
        }
    }

    private bool LoadPersistedOptInState()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return false;
            }

            string json = File.ReadAllText(_settingsFilePath);
            WingetUpdaterSettings? doc = JsonSerializer.Deserialize<WingetUpdaterSettings>(json, JsonOptions);
            return doc?.IsOptInEnabled == true;
        }
        catch
        {
            return false;
        }
    }

    private void PersistOptInState(bool enabled)
    {
        try
        {
            string? parentDir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            WingetUpdaterSettings doc = new()
            {
                IsOptInEnabled = enabled,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };

            File.WriteAllText(_settingsFilePath, JsonSerializer.Serialize(doc, JsonOptions));
        }
        catch
        {
            // Ignore write errors in restricted environments while keeping in-memory state consistent
        }
    }
}
