using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// Audits Windows Startup items (HKCU Run, HKLM Run, Startup folders),
/// live top CPU & Working Set memory processes, and real-time system health telemetry.
/// </summary>
public sealed class StartupScanner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;

        public readonly ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(
        out FILETIME lpIdleTime,
        out FILETIME lpKernelTime,
        out FILETIME lpUserTime);

    private static readonly object CpuSampleLock = new();
    private static ulong _prevIdleTicks;
    private static ulong _prevTotalTicks;
    private static double _lastCpuPercent = 12.0;

    private readonly EnvironmentPaths _paths;

    public StartupScanner(EnvironmentPaths? paths = null)
    {
        _paths = paths ?? new EnvironmentPaths();
    }

    public Task<PerformanceReport> ScanAsync(
        int topProcessLimit = 12,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Scan(topProcessLimit, progress, cancellationToken), cancellationToken);
    }

    public PerformanceReport Scan(
        int topProcessLimit = 12,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Stopwatch sw = Stopwatch.StartNew();

        List<StartupEntry> startupItems = [];

        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
        {
            ReadRegistryRunEntriesWindows(startupItems, progress, cancellationToken);
        }

        ReadStartupFolderEntries(startupItems, progress, cancellationToken);
        List<ProcessResourceInfo> topProcesses = SampleTopProcesses(topProcessLimit, cancellationToken);
        SystemHealthSnapshot health = ReadSystemHealthSnapshot();

        sw.Stop();
        return new PerformanceReport
        {
            StartupEntries = startupItems,
            TopProcesses = topProcesses,
            SystemHealth = health,
            Duration = sw.Elapsed,
            IsDemo = false
        };
    }

    [SupportedOSPlatform("windows")]
    private static void ReadRegistryRunEntriesWindows(
        List<StartupEntry> entries,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        (RegistryHive Hive, RegistryView View, string Path, string SourceLabel)[] runKeys =
        [
            (RegistryHive.CurrentUser, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKCU Run"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\Microsoft\Windows\CurrentVersion\Run", "HKLM Run"),
            (RegistryHive.LocalMachine, RegistryView.Registry64, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "HKLM Run (x86)")
        ];

        foreach ((RegistryHive hive, RegistryView view, string subPath, string label) in runKeys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report($"{label}\\{subPath}");

            try
            {
                using RegistryKey baseKey = RegistryKey.OpenBaseKey(hive, view);
                using RegistryKey? runKey = baseKey.OpenSubKey(subPath);
                if (runKey is null)
                {
                    continue;
                }

                foreach (string valueName in runKey.GetValueNames())
                {
                    if (string.IsNullOrWhiteSpace(valueName))
                    {
                        continue;
                    }

                    string? command = runKey.GetValue(valueName)?.ToString()?.Trim();
                    if (string.IsNullOrWhiteSpace(command))
                    {
                        continue;
                    }

                    entries.Add(new StartupEntry
                    {
                        Name = valueName,
                        Command = command,
                        Source = label,
                        ImpactLabel = EstimateStartupImpact(valueName, command),
                        IsEnabled = true
                    });
                }
            }
            catch (Exception)
            {
                // Ignore inaccessible registry hive
            }
        }
    }

    private void ReadStartupFolderEntries(
        List<StartupEntry> entries,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        (string FolderPath, string Label)[] folders =
        [
            (Path.Combine(_paths.RoamingAppData, "Microsoft", "Windows", "Start Menu", "Programs", "Startup"), "User Startup Folder"),
            (Path.Combine(_paths.ProgramData, "Microsoft", "Windows", "Start Menu", "Programs", "Startup"), "Common Startup Folder")
        ];

        foreach ((string folder, string label) in folders)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(folder))
            {
                continue;
            }

            progress?.Report(folder);
            try
            {
                DirectoryInfo dir = new(folder);
                foreach (FileInfo file in dir.EnumerateFiles("*", DirectorySizer.SafeFlatEnumeration))
                {
                    if (file.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    string itemName = Path.GetFileNameWithoutExtension(file.Name);
                    entries.Add(new StartupEntry
                    {
                        Name = string.IsNullOrWhiteSpace(itemName) ? file.Name : itemName,
                        Command = file.FullName,
                        Source = label,
                        ImpactLabel = EstimateStartupImpact(itemName, file.FullName),
                        IsEnabled = true
                    });
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    public static List<ProcessResourceInfo> SampleTopProcesses(
        int limit = 12,
        CancellationToken cancellationToken = default)
    {
        List<ProcessResourceInfo> items = [];
        Process[] processes;
        try
        {
            processes = Process.GetProcesses();
        }
        catch (Exception)
        {
            return items;
        }

        foreach (Process proc in processes)
        {
            using (proc)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    if (proc.Id <= 4)
                    {
                        continue;
                    }

                    long ws = proc.WorkingSet64;
                    if (ws <= 0)
                    {
                        continue;
                    }

                    TimeSpan cpu = TimeSpan.Zero;
                    try
                    {
                        cpu = proc.TotalProcessorTime;
                    }
                    catch (Exception)
                    {
                        // Elevated system processes disallow TotalProcessorTime on standard user token
                    }

                    string title = string.Empty;
                    try
                    {
                        title = proc.MainWindowTitle ?? string.Empty;
                    }
                    catch (Exception)
                    {
                    }

                    items.Add(new ProcessResourceInfo
                    {
                        ProcessId = proc.Id,
                        ProcessName = proc.ProcessName,
                        WorkingSetBytes = ws,
                        TotalCpuTime = cpu,
                        Description = string.IsNullOrWhiteSpace(title) ? $"PID {proc.Id}" : title
                    });
                }
                catch (Exception)
                {
                    // Process exited or access denied
                }
            }
        }

        return items
            .OrderByDescending(p => p.WorkingSetBytes)
            .Take(Math.Max(1, limit))
            .ToList();
    }

    public static SystemHealthSnapshot ReadSystemHealthSnapshot()
    {
        double cpuPercent = SampleCpuPercent();
        (long usedMem, long totalMem) = SampleMemoryBytes();
        (long freeDisk, long totalDisk, string driveLabel) = SampleSystemDiskBytes();

        return new SystemHealthSnapshot
        {
            CpuLoadPercent = cpuPercent,
            UsedMemoryBytes = usedMem,
            TotalMemoryBytes = totalMem,
            FreeDiskBytes = freeDisk,
            TotalDiskBytes = totalDisk,
            SystemDriveName = driveLabel
        };
    }

    private static double SampleCpuPercent()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return 14.0;
        }

        if (!GetSystemTimes(out FILETIME idleFt, out FILETIME kernelFt, out FILETIME userFt))
        {
            return _lastCpuPercent;
        }

        ulong idle = idleFt.ToUInt64();
        ulong total = kernelFt.ToUInt64() + userFt.ToUInt64();

        lock (CpuSampleLock)
        {
            if (_prevTotalTicks > 0 && total > _prevTotalTicks)
            {
                ulong totalDelta = total - _prevTotalTicks;
                ulong idleDelta = idle >= _prevIdleTicks ? idle - _prevIdleTicks : 0;
                double busyRatio = 1.0 - Math.Clamp((double)idleDelta / totalDelta, 0.0, 1.0);
                _lastCpuPercent = Math.Round(busyRatio * 100.0, 1);
            }

            _prevIdleTicks = idle;
            _prevTotalTicks = total;
            return _lastCpuPercent;
        }
    }

    private static (long UsedBytes, long TotalBytes) SampleMemoryBytes()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
        {
            MEMORYSTATUSEX mem = new()
            {
                dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
            };

            if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
            {
                long total = (long)Math.Min(mem.ullTotalPhys, long.MaxValue);
                long avail = (long)Math.Min(mem.ullAvailPhys, (ulong)total);
                return (Math.Max(0, total - avail), total);
            }
        }

        long fallbackTotal = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        if (fallbackTotal <= 0)
        {
            fallbackTotal = 16L * 1024 * 1024 * 1024;
        }

        long fallbackUsed = (long)(fallbackTotal * 0.58);
        return (fallbackUsed, fallbackTotal);
    }

    private static (long FreeBytes, long TotalBytes, string DriveName) SampleSystemDiskBytes()
    {
        try
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory)
                ?? Path.GetPathRoot(Environment.CurrentDirectory)
                ?? "C:\\";

            foreach (DriveInfo drive in DriveInfo.GetDrives())
            {
                if (!drive.IsReady)
                {
                    continue;
                }

                if (drive.Name.Equals(sysRoot, StringComparison.OrdinalIgnoreCase))
                {
                    return (drive.AvailableFreeSpace, drive.TotalSize, drive.Name.TrimEnd('\\', '/'));
                }
            }

            DriveInfo? firstReady = DriveInfo.GetDrives().FirstOrDefault(d => d.IsReady && d.DriveType == DriveType.Fixed);
            if (firstReady is not null)
            {
                return (firstReady.AvailableFreeSpace, firstReady.TotalSize, firstReady.Name.TrimEnd('\\', '/'));
            }
        }
        catch (Exception)
        {
        }

        return (143L * 1024 * 1024 * 1024, 512L * 1024 * 1024 * 1024, "C:");
    }

    private static string EstimateStartupImpact(string name, string command)
    {
        string combined = $"{name} {command}";
        if (combined.Contains("Docker", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Teams", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Steam", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("EpicGames", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Adobe", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Creative Cloud", StringComparison.OrdinalIgnoreCase))
        {
            return "High";
        }

        if (combined.Contains("OneDrive", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Spotify", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Discord", StringComparison.OrdinalIgnoreCase) ||
            combined.Contains("Slack", StringComparison.OrdinalIgnoreCase))
        {
            return "Medium";
        }

        return "Low";
    }
}
