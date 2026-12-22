using System.Diagnostics;
using System.Net;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using ClearMyWindows.Core.Hygiene;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

public sealed record PersistenceFinding
{
    public required string Id { get; init; }
    public required string SourceKind { get; init; } // "Scheduled Task", "RunOnce", "Browser Policy", "Proxy / PAC", "IFEO Debugger"
    public required string Name { get; init; }
    public required string TargetCommand { get; init; }
    public required string LocationPath { get; init; }
    public required string FlagReason { get; init; }
}

/// <summary>
/// Read-only, transparent offline persistence auditor.
/// Inspects RunOnce registry keys, WinINet Proxy / PAC (AutoConfigURL) hijacks under
/// HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings, Image File Execution Options (IFEO)
/// Debugger hijack keys, non-Microsoft Scheduled Tasks launching from user-writable temp/AppData folders
/// or script hosts, and forced Browser Policies — surfacing calm, explicit technical reasons for each
/// flagged entry without auto-deleting or alarmist claims.
/// </summary>
public sealed class PersistenceAuditor
{
    public const string InternetSettingsSubKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    public const string IfeoSubKeyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";
    public const string IfeoWow64SubKeyPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

    private static readonly string[] ScriptEngineTokens =
    [
        "powershell",
        "pwsh",
        "cmd.exe /c",
        "cmd /c",
        "wscript",
        "cscript",
        "mshta",
        "rundll32",
        "regsvr32"
    ];

    private static readonly string[] UserWritablePathTokens =
    [
        @"\AppData\Local\Temp\",
        @"\AppData\Roaming\",
        @"\Users\Public\",
        @"\Windows\Temp\"
    ];

    private readonly IUserRegistryBackend? _hkcuOverride;
    private readonly IUserRegistryBackend? _hklmOverride;

    public PersistenceAuditor(
        IUserRegistryBackend? hkcuBackendOverride = null,
        IUserRegistryBackend? hklmBackendOverride = null)
    {
        _hkcuOverride = hkcuBackendOverride;
        _hklmOverride = hklmBackendOverride;
    }

    public async Task<IReadOnlyList<PersistenceFinding>> AuditAsync(
        IReadOnlyList<BrowserPolicyFinding>? browserPolicies = null,
        CancellationToken cancellationToken = default)
    {
        List<PersistenceFinding> findings = [];

        if (_hkcuOverride is not null || _hklmOverride is not null)
        {
            if (_hkcuOverride is not null)
            {
                findings.AddRange(AuditInternetSettings(_hkcuOverride));
                findings.AddRange(AuditImageFileExecutionOptions(_hkcuOverride, "HKCU"));
            }

            if (_hklmOverride is not null)
            {
                findings.AddRange(AuditImageFileExecutionOptions(_hklmOverride, "HKLM"));
            }
        }
        else if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
        {
            AuditRunOnceWindows(findings);
            findings.AddRange(AuditInternetSettings(new WindowsHkcuRegistryBackend()));
            AuditIfeoWindows(findings);
            string csv = await QueryScheduledTasksCsvWindowsAsync(cancellationToken);
            findings.AddRange(ParseScheduledTasksCsv(csv));
        }

        if (browserPolicies is not null)
        {
            int idx = 0;
            foreach (BrowserPolicyFinding pol in browserPolicies.Where(p => p.IsSuspiciousHijack))
            {
                idx++;
                findings.Add(new PersistenceFinding
                {
                    Id = $"persist-pol-{idx}",
                    SourceKind = "Browser Policy",
                    Name = $"{pol.BrowserName} · {pol.PolicyName}",
                    TargetCommand = pol.PolicyValue,
                    LocationPath = pol.RegistryKeyPath,
                    FlagReason = pol.Explanation
                });
            }
        }

        return findings;
    }

    /// <summary>
    /// Audits HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings for active
    /// ProxyServer overrides (when ProxyEnable != 0) and AutoConfigURL (PAC script) redirections.
    /// </summary>
    public static IReadOnlyList<PersistenceFinding> AuditInternetSettings(IUserRegistryBackend hkcu)
    {
        List<PersistenceFinding> findings = [];

        string? autoConfigUrl = hkcu.GetString(InternetSettingsSubKeyPath, "AutoConfigURL")?.Trim();
        if (!string.IsNullOrWhiteSpace(autoConfigUrl))
        {
            findings.Add(new PersistenceFinding
            {
                Id = "persist-proxy:autoconfigurl",
                SourceKind = "Proxy / PAC",
                Name = "WinINet AutoConfigURL (PAC)",
                TargetCommand = autoConfigUrl,
                LocationPath = $@"HKCU\{InternetSettingsSubKeyPath}\AutoConfigURL",
                FlagReason = EvaluateAutoConfigUrlReason(autoConfigUrl)
            });
        }

        int proxyEnable = hkcu.GetDword(InternetSettingsSubKeyPath, "ProxyEnable") ?? 0;
        string? proxyServer = hkcu.GetString(InternetSettingsSubKeyPath, "ProxyServer")?.Trim();
        if (proxyEnable != 0 && !string.IsNullOrWhiteSpace(proxyServer))
        {
            findings.Add(new PersistenceFinding
            {
                Id = "persist-proxy:proxyserver",
                SourceKind = "Proxy / PAC",
                Name = "WinINet Manual ProxyServer",
                TargetCommand = proxyServer,
                LocationPath = $@"HKCU\{InternetSettingsSubKeyPath}\ProxyServer",
                FlagReason = EvaluateProxyServerReason(proxyServer)
            });
        }

        return findings;
    }

    /// <summary>
    /// Audits Image File Execution Options (IFEO) subkeys for active <c>Debugger</c> execution redirections.
    /// </summary>
    public static IReadOnlyList<PersistenceFinding> AuditImageFileExecutionOptions(
        IUserRegistryBackend registry,
        string hiveLabel = "HKLM")
    {
        List<PersistenceFinding> findings = [];
        string[] roots = [IfeoSubKeyPath, IfeoWow64SubKeyPath];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (string root in roots)
        {
            foreach (string exeName in registry.GetSubKeyNames(root))
            {
                if (string.IsNullOrWhiteSpace(exeName))
                {
                    continue;
                }

                string targetSubKey = $@"{root}\{exeName}";
                string? debuggerCmd = registry.GetString(targetSubKey, "Debugger")?.Trim();
                if (string.IsNullOrWhiteSpace(debuggerCmd))
                {
                    continue;
                }

                string dedupeKey = $"{hiveLabel}:{root}:{exeName}";
                if (!seen.Add(dedupeKey))
                {
                    continue;
                }

                findings.Add(new PersistenceFinding
                {
                    Id = $"persist-ifeo:{hiveLabel}:{exeName}",
                    SourceKind = "IFEO Debugger",
                    Name = $"IFEO · {exeName}",
                    TargetCommand = debuggerCmd,
                    LocationPath = $@"{hiveLabel}\{targetSubKey}\Debugger",
                    FlagReason = EvaluateIfeoDebuggerReason(exeName, debuggerCmd)
                });
            }
        }

        return findings;
    }

    public static string EvaluateAutoConfigUrlReason(string autoConfigUrl)
    {
        string trimmed = autoConfigUrl.Trim();
        if (trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            return "Active Proxy Auto-Config (AutoConfigURL) points to a local file or inline script URI — high-risk browser traffic hijack indicator unless intentionally configured.";
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri))
        {
            bool isRawIp = IPAddress.TryParse(uri.Host, out _);
            bool isInsecureHttp = uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase);
            if (isRawIp || isInsecureHttp)
            {
                return "Active Proxy Auto-Config (AutoConfigURL) routes system & browser traffic via an unencrypted HTTP or raw-IP PAC script — verify this matches your network settings.";
            }
        }

        return "Active Proxy Auto-Config (AutoConfigURL) script redirects Windows & browser network routing — confirm this was configured by you or your organization.";
    }

    public static string EvaluateProxyServerReason(string proxyServer)
    {
        if (proxyServer.Contains("127.0.0.1", StringComparison.OrdinalIgnoreCase) ||
            proxyServer.Contains("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return "System manual proxy (ProxyEnable = 1) routes HTTP/HTTPS traffic through a local loopback port (127.0.0.1 / localhost) — verify whether a local VPN or debugging proxy is expected.";
        }

        return "System manual proxy (ProxyEnable = 1) actively routes Windows & browser traffic through an explicit proxy server — confirm this proxy endpoint is intentional.";
    }

    public static string EvaluateIfeoDebuggerReason(string targetExecutableName, string debuggerCommand)
    {
        string? cmdRisk = EvaluatePersistenceCommandReason(debuggerCommand);
        if (cmdRisk is not null)
        {
            return $"IFEO Debugger hijack intercepts launches of '{targetExecutableName}' and redirects execution: {cmdRisk}";
        }

        if (debuggerCommand.Contains("systray.exe", StringComparison.OrdinalIgnoreCase) ||
            debuggerCommand.Contains("rundll32", StringComparison.OrdinalIgnoreCase) ||
            debuggerCommand.Contains("cmd.exe", StringComparison.OrdinalIgnoreCase))
        {
            return $"IFEO Debugger hijack blocks or redirects '{targetExecutableName}' to a stub/shell command instead of the real application.";
        }

        return $"IFEO Debugger override intercepts every launch of '{targetExecutableName}' and executes the configured replacement binary instead.";
    }

    public static IReadOnlyList<PersistenceFinding> ParseScheduledTasksCsv(string? csvText)
    {
        if (string.IsNullOrWhiteSpace(csvText))
        {
            return [];
        }

        List<PersistenceFinding> results = [];
        string[] lines = csvText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2)
        {
            return results;
        }

        List<string> headers = ParseCsvRow(lines[0]);
        int taskNameIdx = FindColumnIndex(headers, "TaskName");
        int taskToRunIdx = FindColumnIndex(headers, "Task To Run");
        int authorIdx = FindColumnIndex(headers, "Author");
        int statusIdx = FindColumnIndex(headers, "Status");

        if (taskNameIdx < 0 || taskToRunIdx < 0)
        {
            return results;
        }

        HashSet<string> seenTasks = new(StringComparer.OrdinalIgnoreCase);

        for (int i = 1; i < lines.Length; i++)
        {
            List<string> cols = ParseCsvRow(lines[i]);
            if (cols.Count <= Math.Max(taskNameIdx, taskToRunIdx))
            {
                continue;
            }

            string taskName = cols[taskNameIdx].Trim();
            string taskToRun = cols[taskToRunIdx].Trim();
            string author = authorIdx >= 0 && authorIdx < cols.Count ? cols[authorIdx].Trim() : string.Empty;
            string status = statusIdx >= 0 && statusIdx < cols.Count ? cols[statusIdx].Trim() : string.Empty;

            if (string.IsNullOrEmpty(taskName) ||
                taskName.Equals("TaskName", StringComparison.OrdinalIgnoreCase) ||
                taskName.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase) ||
                taskName.Contains("ClearMyWindows", StringComparison.OrdinalIgnoreCase) ||
                status.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (author.Contains("Microsoft Corporation", StringComparison.OrdinalIgnoreCase) &&
                !ContainsAny(taskToRun, UserWritablePathTokens))
            {
                continue;
            }

            string? reason = EvaluatePersistenceCommandReason(taskToRun);
            if (reason is null || !seenTasks.Add(taskName))
            {
                continue;
            }

            results.Add(new PersistenceFinding
            {
                Id = $"persist-task:{taskName}",
                SourceKind = "Scheduled Task",
                Name = taskName.TrimStart('\\'),
                TargetCommand = taskToRun,
                LocationPath = $@"Task Scheduler\{taskName.TrimStart('\\')}",
                FlagReason = reason
            });
        }

        return results;
    }

    public static string? EvaluatePersistenceCommandReason(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        bool usesScriptHost = ContainsAny(command, ScriptEngineTokens);
        bool inUserTempOrAppData = ContainsAny(command, UserWritablePathTokens);

        if (usesScriptHost && inUserTempOrAppData)
        {
            return "Invokes a system script engine pointing into a user-writable AppData or Temp folder.";
        }

        if (usesScriptHost && (command.Contains("-enc", StringComparison.OrdinalIgnoreCase) ||
                               command.Contains("FromBase64String", StringComparison.OrdinalIgnoreCase) ||
                               command.Contains("WindowStyle Hidden", StringComparison.OrdinalIgnoreCase)))
        {
            return "Runs a hidden or Base64-encoded command via script host.";
        }

        if (inUserTempOrAppData)
        {
            return "Executes binary located inside user-writable Temp or AppData directory.";
        }

        return null;
    }

    [SupportedOSPlatform("windows")]
    private static void AuditRunOnceWindows(List<PersistenceFinding> output)
    {
        (RegistryHive Hive, string Label)[] roots =
        [
            (RegistryHive.CurrentUser, "HKCU"),
            (RegistryHive.LocalMachine, "HKLM")
        ];

        foreach ((RegistryHive hive, string label) in roots)
        {
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
                using RegistryKey? key = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce");
                if (key is null)
                {
                    continue;
                }

                foreach (string name in key.GetValueNames())
                {
                    string? cmd = key.GetValue(name)?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(cmd))
                    {
                        continue;
                    }

                    string reason = EvaluatePersistenceCommandReason(cmd)
                        ?? "Queued one-time boot execution entry in RunOnce registry key.";

                    output.Add(new PersistenceFinding
                    {
                        Id = $"persist-runonce:{label}:{name}",
                        SourceKind = "RunOnce",
                        Name = string.IsNullOrWhiteSpace(name) ? "(Default)" : name,
                        TargetCommand = cmd,
                        LocationPath = $@"{label}\Software\Microsoft\Windows\CurrentVersion\RunOnce",
                        FlagReason = reason
                    });
                }
            }
            catch
            {
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static void AuditIfeoWindows(List<PersistenceFinding> output)
    {
        (RegistryHive Hive, RegistryView View, string Label)[] targets =
        [
            (RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM"),
            (RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM (WOW64)"),
            (RegistryHive.CurrentUser, RegistryView.Registry64, "HKCU")
        ];

        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach ((RegistryHive hive, RegistryView view, string label) in targets)
        {
            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey? ifeoRoot = baseKey.OpenSubKey(IfeoSubKeyPath, writable: false);
                if (ifeoRoot is null)
                {
                    continue;
                }

                foreach (string exeName in ifeoRoot.GetSubKeyNames())
                {
                    if (string.IsNullOrWhiteSpace(exeName))
                    {
                        continue;
                    }

                    using RegistryKey? exeKey = ifeoRoot.OpenSubKey(exeName, writable: false);
                    string? debuggerCmd = exeKey?.GetValue("Debugger")?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(debuggerCmd))
                    {
                        continue;
                    }

                    string dedupeKey = $"{exeName}|{debuggerCmd}";
                    if (!seen.Add(dedupeKey))
                    {
                        continue;
                    }

                    output.Add(new PersistenceFinding
                    {
                        Id = $"persist-ifeo:{label}:{exeName}",
                        SourceKind = "IFEO Debugger",
                        Name = $"IFEO · {exeName}",
                        TargetCommand = debuggerCmd,
                        LocationPath = $@"{label}\{IfeoSubKeyPath}\{exeName}\Debugger",
                        FlagReason = EvaluateIfeoDebuggerReason(exeName, debuggerCmd)
                    });
                }
            }
            catch
            {
            }
        }
    }

    private static async Task<string> QueryScheduledTasksCsvWindowsAsync(CancellationToken cancellationToken)
    {
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.InSystem32("schtasks.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/Query");
            psi.ArgumentList.Add("/FO");
            psi.ArgumentList.Add("CSV");
            psi.ArgumentList.Add("/V");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return string.Empty;
            }

            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(12));

            string csv = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);
            return csv;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static List<string> ParseCsvRow(string line)
    {
        List<string> fields = [];
        bool inQuotes = false;
        System.Text.StringBuilder cur = new();

        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    cur.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }
            }
            else if (c == ',' && !inQuotes)
            {
                fields.Add(cur.ToString());
                cur.Clear();
            }
            else
            {
                cur.Append(c);
            }
        }

        fields.Add(cur.ToString());
        return fields;
    }

    private static int FindColumnIndex(List<string> headers, string expected) =>
        headers.FindIndex(h => h.Trim().Equals(expected, StringComparison.OrdinalIgnoreCase));

    private static bool ContainsAny(string text, IEnumerable<string> needles) =>
        needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
}
