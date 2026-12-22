using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using System.Text.RegularExpressions;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// Parses 'pnputil /enum-drivers' and measures C:\Windows\System32\DriverStore\FileRepository
/// packages to locate superseded third-party GPU and peripheral driver packages.
/// Strictly protects active/inbox drivers and the newest package per provider + class + INF,
/// and removes selected obsolete packages exclusively through 'pnputil /delete-driver oemXX.inf'.
/// </summary>
public sealed partial class DriverStoreScanner
{
    [GeneratedRegex(@"^oem\d+\.inf$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ValidOemInfRegex();

    private readonly EnvironmentPaths _paths;

    private sealed class MutableDriverRecord
    {
        public string PublishedInfName { get; set; } = string.Empty;
        public string OriginalInfName { get; set; } = string.Empty;
        public string ProviderName { get; set; } = "Unknown";
        public string ClassName { get; set; } = "Device";
        public DateTimeOffset? DriverDate { get; set; }
        public string DriverVersionText { get; set; } = string.Empty;
        public Version ParsedVersion { get; set; } = new(0, 0);
        public string? RepositoryFolderPath { get; set; }
        public long SizeBytes { get; set; }
    }

    public DriverStoreScanner(EnvironmentPaths? paths = null)
    {
        _paths = paths ?? new EnvironmentPaths();
    }

    public async Task<DriverStoreReport> ScanAsync(CancellationToken cancellationToken = default)
    {
        bool elevated = CheckIsAdministrator();
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return new DriverStoreReport
            {
                Packages = [],
                IsProcessElevated = elevated
            };
        }

        string pnpOutput = await RunPnpUtilEnumDriversAsync(cancellationToken);
        string repoRoot = Path.Combine(_paths.WindowsDir, "System32", "DriverStore", "FileRepository");
        IReadOnlyList<DriverPackageEntry> parsed = ParsePnpUtilOutput(pnpOutput, repoRoot, cancellationToken);

        return new DriverStoreReport
        {
            Packages = parsed,
            IsProcessElevated = elevated
        };
    }

    public static IReadOnlyList<DriverPackageEntry> ParsePnpUtilOutput(
        string pnpUtilStdout,
        string? fileRepositoryRoot = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(pnpUtilStdout))
        {
            return [];
        }

        List<MutableDriverRecord> rawRecords = [];
        MutableDriverRecord? current = null;

        string[] lines = pnpUtilStdout.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        foreach (string rawLine in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int colonIdx = rawLine.IndexOf(':');
            if (colonIdx <= 0)
            {
                continue;
            }

            string key = rawLine[..colonIdx].Trim();
            string value = rawLine[(colonIdx + 1)..].Trim();
            if (string.IsNullOrEmpty(value))
            {
                continue;
            }

            if (ValidOemInfRegex().IsMatch(value) &&
                (key.Contains("Published", StringComparison.OrdinalIgnoreCase) || current is null))
            {
                if (current is not null && !string.IsNullOrEmpty(current.PublishedInfName))
                {
                    rawRecords.Add(current);
                }

                current = new MutableDriverRecord
                {
                    PublishedInfName = value.ToLowerInvariant()
                };
                continue;
            }

            if (current is null)
            {
                continue;
            }

            if (key.Contains("Original", StringComparison.OrdinalIgnoreCase))
            {
                current.OriginalInfName = value;
            }
            else if (key.Contains("Provider", StringComparison.OrdinalIgnoreCase))
            {
                current.ProviderName = value;
            }
            else if (key.Contains("Class Name", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("Class", StringComparison.OrdinalIgnoreCase))
            {
                current.ClassName = value;
            }
            else if (key.Contains("Driver Version", StringComparison.OrdinalIgnoreCase) ||
                     key.Equals("Version", StringComparison.OrdinalIgnoreCase))
            {
                ParseDriverDateAndVersion(value, out DateTimeOffset? dt, out string verStr, out Version parsedVer);
                current.DriverDate = dt;
                current.DriverVersionText = verStr;
                current.ParsedVersion = parsedVer;
            }
        }

        if (current is not null && !string.IsNullOrEmpty(current.PublishedInfName))
        {
            rawRecords.Add(current);
        }

        // Resolve FileRepository folder sizes if FileRepository path exists
        AttachRepositorySizes(rawRecords, fileRepositoryRoot, cancellationToken);

        // Determine protected latest packages:
        // 1. All Microsoft inbox/WHQL core packages are protected.
        // 2. The highest (ParsedVersion, DriverDate) package in each (Provider, Class, OriginalInf) group is protected.
        // 3. The highest (ParsedVersion, DriverDate) package in each (Provider, Class) group is ALSO protected.
        HashSet<string> protectedPublishedInfs = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string> protectionReasons = new(StringComparer.OrdinalIgnoreCase);

        foreach (MutableDriverRecord rec in rawRecords)
        {
            if (rec.ProviderName.Equals("Microsoft", StringComparison.OrdinalIgnoreCase) ||
                rec.ProviderName.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase))
            {
                protectedPublishedInfs.Add(rec.PublishedInfName);
                protectionReasons[rec.PublishedInfName] = "Protected Microsoft system driver";
            }
        }

        foreach (IGrouping<string, MutableDriverRecord> infGroup in rawRecords.GroupBy(
                     r => $"{r.ProviderName}|{r.ClassName}|{r.OriginalInfName}",
                     StringComparer.OrdinalIgnoreCase))
        {
            MutableDriverRecord newest = OrderNewestFirst(infGroup).First();
            protectedPublishedInfs.Add(newest.PublishedInfName);
            protectionReasons.TryAdd(newest.PublishedInfName, "Latest installed version for this driver INF");
        }

        foreach (IGrouping<string, MutableDriverRecord> classGroup in rawRecords.GroupBy(
                     r => $"{r.ProviderName}|{r.ClassName}",
                     StringComparer.OrdinalIgnoreCase))
        {
            MutableDriverRecord newest = OrderNewestFirst(classGroup).First();
            protectedPublishedInfs.Add(newest.PublishedInfName);
            protectionReasons.TryAdd(newest.PublishedInfName, $"Latest {newest.ProviderName} {newest.ClassName} driver");
        }

        return rawRecords
            .Select(r =>
            {
                bool isProtected = protectedPublishedInfs.Contains(r.PublishedInfName);
                protectionReasons.TryGetValue(r.PublishedInfName, out string? reason);
                return new DriverPackageEntry
                {
                    PublishedInfName = r.PublishedInfName,
                    OriginalInfName = string.IsNullOrEmpty(r.OriginalInfName) ? r.PublishedInfName : r.OriginalInfName,
                    ProviderName = r.ProviderName,
                    ClassName = r.ClassName,
                    DriverDate = r.DriverDate,
                    DriverVersion = r.DriverVersionText,
                    RepositoryFolderPath = r.RepositoryFolderPath,
                    SizeBytes = r.SizeBytes,
                    IsProtectedLatest = isProtected,
                    ProtectionReason = isProtected ? (reason ?? "Protected active/latest driver") : "Superseded older driver package"
                };
            })
            .OrderBy(p => p.IsProtectedLatest)
            .ThenByDescending(p => p.SizeBytes)
            .ThenByDescending(p => p.DriverDate)
            .ToList();
    }

    public async Task<(bool Succeeded, bool RequiresElevation, string Message)> DeleteSupersededDriverAsync(
        DriverPackageEntry package,
        bool isDemoMode = false,
        CancellationToken cancellationToken = default)
    {
        if (package.IsProtectedLatest)
        {
            return (false, false, $"Refused to delete protected driver '{package.PublishedInfName}' ({package.ProtectionReason}).");
        }

        if (!ValidOemInfRegex().IsMatch(package.PublishedInfName))
        {
            return (false, false, $"Invalid OEM INF identifier '{package.PublishedInfName}'.");
        }

        if (isDemoMode)
        {
            return (true, false, $"Demo Mode: Simulated 'pnputil /delete-driver {package.PublishedInfName}'.");
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return (false, false, "DriverStore cleanup requires Windows.");
        }

        if (!CheckIsAdministrator())
        {
            return (false, true, "Removing superseded DriverStore packages requires running ClearMyWindows as Administrator.");
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.InSystem32("pnputil.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            // Note: Never pass '/force' so Windows PnP refuses deletion if any hardware still uses this package!
            psi.ArgumentList.Add("/delete-driver");
            psi.ArgumentList.Add(package.PublishedInfName);

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return (false, false, "Failed to start pnputil.exe.");
            }

            string stdout = await proc.StandardOutput.ReadToEndAsync(cancellationToken);
            string stderr = await proc.StandardError.ReadToEndAsync(cancellationToken);
            await proc.WaitForExitAsync(cancellationToken);

            if (proc.ExitCode == 0)
            {
                return (true, false, $"Removed superseded driver package {package.PublishedInfName}.");
            }

            string detail = string.IsNullOrWhiteSpace(stderr) ? stdout.Trim() : stderr.Trim();
            return (false, false, $"pnputil skipped {package.PublishedInfName} (may still be bound to a device): {detail}");
        }
        catch (Exception ex)
        {
            return (false, false, $"pnputil error: {ex.Message}");
        }
    }

    public static bool CheckIsAdministrator()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return false;
        }

        return CheckIsAdministratorWindows();
    }

    [SupportedOSPlatform("windows")]
    private static bool CheckIsAdministratorWindows()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            WindowsPrincipal principal = new(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private static async Task<string> RunPnpUtilEnumDriversAsync(CancellationToken cancellationToken)
    {
        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.InSystem32("pnputil.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("/enum-drivers");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return string.Empty;
            }

            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(15));

            string stdout = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);
            return stdout;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static void AttachRepositorySizes(
        List<MutableDriverRecord> records,
        string? fileRepositoryRoot,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(fileRepositoryRoot) || !Directory.Exists(fileRepositoryRoot))
        {
            return;
        }

        Dictionary<string, List<(DirectoryInfo Dir, long Bytes, DateTime LatestWriteUtc)>> byInfPrefix = new(StringComparer.OrdinalIgnoreCase);

        try
        {
            DirectoryInfo repoDir = new(fileRepositoryRoot);
            foreach (DirectoryInfo sub in repoDir.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                int infIdx = sub.Name.IndexOf(".inf_", StringComparison.OrdinalIgnoreCase);
                if (infIdx <= 0)
                {
                    continue;
                }

                string originalInf = sub.Name[..(infIdx + 4)];
                if (!records.Any(r => r.OriginalInfName.Equals(originalInf, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                (long bytes, DateTime latestWriteUtc) = MeasureUnfilteredDirectoryBytes(sub, cancellationToken);
                if (!byInfPrefix.TryGetValue(originalInf, out List<(DirectoryInfo, long, DateTime)>? list))
                {
                    list = [];
                    byInfPrefix[originalInf] = list;
                }
                list.Add((sub, bytes, latestWriteUtc));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (IGrouping<string, MutableDriverRecord> recGroup in records
                     .Where(r => !string.IsNullOrEmpty(r.OriginalInfName))
                     .GroupBy(r => r.OriginalInfName, StringComparer.OrdinalIgnoreCase))
        {
            if (!byInfPrefix.TryGetValue(recGroup.Key, out List<(DirectoryInfo Dir, long Bytes, DateTime LatestWriteUtc)>? candidateFolders) ||
                candidateFolders.Count == 0)
            {
                continue;
            }

            // Pair newest driver records with most recently modified repository folders
            List<MutableDriverRecord> orderedRecs = OrderNewestFirst(recGroup).ToList();
            List<(DirectoryInfo Dir, long Bytes, DateTime LatestWriteUtc)> orderedDirs = candidateFolders
                .OrderByDescending(d => d.LatestWriteUtc)
                .ThenByDescending(d => d.Dir.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            for (int i = 0; i < orderedRecs.Count && i < orderedDirs.Count; i++)
            {
                orderedRecs[i].RepositoryFolderPath = orderedDirs[i].Dir.FullName;
                orderedRecs[i].SizeBytes = orderedDirs[i].Bytes;
            }
        }
    }

    private static (long TotalBytes, DateTime LatestWriteUtc) MeasureUnfilteredDirectoryBytes(DirectoryInfo root, CancellationToken cancellationToken)
    {
        long total = 0;
        DateTime latest = DateTime.MinValue;
        Stack<DirectoryInfo> stack = new();
        stack.Push(root);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DirectoryInfo cur = stack.Pop();
            try
            {
                foreach (FileInfo f in cur.EnumerateFiles("*", DirectorySizer.SafeFlatEnumeration))
                {
                    try
                    {
                        total += f.Length;
                        if (f.LastWriteTimeUtc > latest)
                        {
                            latest = f.LastWriteTimeUtc;
                        }
                    }
                    catch { }
                }

                foreach (DirectoryInfo sub in cur.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) == 0)
                    {
                        stack.Push(sub);
                    }
                }
            }
            catch
            {
            }
        }

        if (latest == DateTime.MinValue)
        {
            try { latest = root.LastWriteTimeUtc; } catch { }
        }

        return (total, latest);
    }

    private static IOrderedEnumerable<MutableDriverRecord> OrderNewestFirst(IEnumerable<MutableDriverRecord> items) =>
        items
            .OrderByDescending(r => r.ParsedVersion)
            .ThenByDescending(r => r.DriverDate ?? DateTimeOffset.MinValue)
            .ThenByDescending(r => ExtractOemNumber(r.PublishedInfName));

    private static int ExtractOemNumber(string oemInf)
    {
        ReadOnlySpan<char> digits = oemInf.AsSpan().Trim();
        int val = 0;
        foreach (char c in digits)
        {
            if (char.IsDigit(c))
            {
                val = val * 10 + (c - '0');
            }
        }
        return val;
    }

    private static void ParseDriverDateAndVersion(
        string rawValue,
        out DateTimeOffset? driverDate,
        out string versionString,
        out Version parsedVersion)
    {
        driverDate = null;
        versionString = rawValue;
        parsedVersion = new Version(0, 0);

        string[] parts = rawValue.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length >= 2)
        {
            if (DateTime.TryParse(
                    parts[0],
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out DateTime dt))
            {
                driverDate = new DateTimeOffset(dt, TimeSpan.Zero);
            }

            versionString = parts[^1];
        }

        if (Version.TryParse(versionString, out Version? v))
        {
            parsedVersion = v;
        }
    }
}
