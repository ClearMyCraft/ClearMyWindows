using System.Diagnostics;
using System.Runtime.InteropServices;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.VirtualDisks;

/// <summary>
/// Locates WSL2 and Docker Desktop .vhdx virtual disks, checks running WSL distributions,
/// offers clean 'wsl --shutdown' upon user confirmation, and compacts sparse virtual disk blocks
/// via native Win32 VirtDisk.dll (OpenVirtualDisk + CompactVirtualDisk) — working on both
/// Windows 10/11 Home and Pro without requiring Hyper-V PowerShell modules.
/// </summary>
public sealed class VhdxCompactor
{
    private const uint VIRTUAL_STORAGE_TYPE_DEVICE_VHDX = 3;
    private const int VIRTUAL_DISK_ACCESS_NONE = 0;
    private const int OPEN_VIRTUAL_DISK_FLAG_NONE = 0;
    private const int OPEN_VIRTUAL_DISK_VERSION_2 = 2;
    private const int COMPACT_VIRTUAL_DISK_FLAG_NONE = 0;
    private const int COMPACT_VIRTUAL_DISK_VERSION_1 = 1;

    private const uint ERROR_SUCCESS = 0;
    private const uint ERROR_ACCESS_DENIED = 5;
    private const uint ERROR_SHARING_VIOLATION = 32;
    private const uint ERROR_PRIVILEGE_NOT_HELD = 1314;

    private static readonly Guid VIRTUAL_STORAGE_TYPE_VENDOR_MICROSOFT =
        new("EC984AEC-A0F9-47E9-901F-71415A66345B");

    [StructLayout(LayoutKind.Sequential)]
    private struct VIRTUAL_STORAGE_TYPE
    {
        public uint DeviceId;
        public Guid VendorId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OPEN_VIRTUAL_DISK_PARAMETERS_V2
    {
        public int Version;
        [MarshalAs(UnmanagedType.Bool)]
        public bool GetInfoOnly;
        [MarshalAs(UnmanagedType.Bool)]
        public bool ReadOnly;
        public Guid ResiliencyGuid;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COMPACT_VIRTUAL_DISK_PARAMETERS
    {
        public int Version;
        public uint Reserved;
    }

    [DllImport("VirtDisk.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint OpenVirtualDisk(
        ref VIRTUAL_STORAGE_TYPE virtualStorageType,
        string path,
        int virtualDiskAccessMask,
        int flags,
        ref OPEN_VIRTUAL_DISK_PARAMETERS_V2 parameters,
        out IntPtr handle);

    [DllImport("VirtDisk.dll", ExactSpelling = true)]
    private static extern uint CompactVirtualDisk(
        IntPtr virtualDiskHandle,
        int flags,
        ref COMPACT_VIRTUAL_DISK_PARAMETERS parameters,
        IntPtr overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore? _exclusions;

    public VhdxCompactor(EnvironmentPaths? paths = null, ExclusionStore? exclusions = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions;
    }

    public IReadOnlyList<VhdxDiskEntry> DiscoverVirtualDisks(CancellationToken cancellationToken = default)
    {
        List<VhdxDiskEntry> disks = [];
        HashSet<string> seenPaths = new(StringComparer.OrdinalIgnoreCase);

        (string RootDir, string SourceKind)[] containers =
        [
            (Path.Combine(_paths.LocalAppData, "Packages"), "WSL2"),
            (Path.Combine(_paths.LocalAppData, "wsl"), "WSL2"),
            (Path.Combine(_paths.LocalAppData, "Docker", "wsl"), "Docker")
        ];

        foreach ((string container, string sourceKind) in containers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(container) || _exclusions?.IsExcluded(container) == true)
            {
                continue;
            }

            try
            {
                DirectoryInfo root = new(container);
                foreach (DirectoryInfo sub in root.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string[] candidates =
                    [
                        Path.Combine(sub.FullName, "LocalState", "ext4.vhdx"),
                        Path.Combine(sub.FullName, "ext4.vhdx"),
                        Path.Combine(sub.FullName, "docker_data.vhdx"),
                        Path.Combine(sub.FullName, "data", "ext4.vhdx")
                    ];

                    foreach (string vhdx in candidates)
                    {
                        if (!File.Exists(vhdx) || _exclusions?.IsExcluded(vhdx) == true)
                        {
                            continue;
                        }

                        string norm = SafetyPolicy.NormalizeForComparison(vhdx);
                        if (!seenPaths.Add(norm))
                        {
                            continue;
                        }

                        try
                        {
                            FileInfo fi = new(vhdx);
                            if (fi.Length <= 0)
                            {
                                continue;
                            }

                            string label = sourceKind == "Docker"
                                ? $"Docker Engine ({sub.Name})"
                                : $"WSL2 ({FormatDistroName(sub.Name)})";

                            disks.Add(new VhdxDiskEntry
                            {
                                Id = $"vhdx:{sourceKind}:{sub.Name}",
                                DisplayName = label,
                                SourceKind = sourceKind,
                                FilePath = fi.FullName,
                                SizeOnDiskBytes = fi.Length,
                                LastModified = new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero)
                            });
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return disks.OrderByDescending(d => d.SizeOnDiskBytes).ToList();
    }

    public async Task<IReadOnlyList<string>> GetRunningWslDistributionsAsync(CancellationToken cancellationToken = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return [];
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.InSystem32("wsl.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.Environment["WSL_UTF8"] = "1";
            psi.ArgumentList.Add("--list");
            psi.ArgumentList.Add("--running");
            psi.ArgumentList.Add("--quiet");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return [];
            }

            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(5));

            string raw = await proc.StandardOutput.ReadToEndAsync(cts.Token);
            await proc.WaitForExitAsync(cts.Token);

            if (proc.ExitCode != 0 || string.IsNullOrWhiteSpace(raw))
            {
                return [];
            }

            string cleaned = raw.Replace("\0", string.Empty, StringComparison.Ordinal);
            return cleaned
                .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(line => !string.IsNullOrWhiteSpace(line))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public async Task<bool> ShutdownWslAsync(bool isDemoMode = false, CancellationToken cancellationToken = default)
    {
        if (isDemoMode)
        {
            return true;
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = SystemTools.InSystem32("wsl.exe"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.Environment["WSL_UTF8"] = "1";
            psi.ArgumentList.Add("--shutdown");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            await proc.WaitForExitAsync(cts.Token);
            return proc.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    public async Task<VhdxCompactResult> CompactVirtualDiskAsync(
        string vhdxFilePath,
        bool shutdownWslFirst = false,
        bool isDemoMode = false,
        CancellationToken cancellationToken = default)
    {
        if (isDemoMode)
        {
            const long beforeDemo = 28L * 1024 * 1024 * 1024;
            const long afterDemo = 19L * 1024 * 1024 * 1024;
            return new VhdxCompactResult
            {
                Succeeded = true,
                SizeBeforeBytes = beforeDemo,
                SizeAfterBytes = afterDemo,
                WasDemoNoOp = true,
                Message = "Demo Mode: Simulated VirtDisk.dll CompactVirtualDisk reclaiming 9.0 GB from sparse ext4.vhdx blocks."
            };
        }

        if (string.IsNullOrWhiteSpace(vhdxFilePath) || !File.Exists(vhdxFilePath))
        {
            return new VhdxCompactResult
            {
                Succeeded = false,
                Message = "Virtual disk file was not found."
            };
        }

        if (!vhdxFilePath.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase))
        {
            return new VhdxCompactResult
            {
                Succeeded = false,
                Message = "Only .vhdx virtual disk files can be compacted."
            };
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return new VhdxCompactResult
            {
                Succeeded = false,
                Message = "Native VirtDisk.dll compaction requires Windows 10 or Windows 11."
            };
        }

        IReadOnlyList<string> runningDistros = await GetRunningWslDistributionsAsync(cancellationToken);
        if (runningDistros.Count > 0)
        {
            if (!shutdownWslFirst)
            {
                return new VhdxCompactResult
                {
                    Succeeded = false,
                    WslWasRunning = true,
                    Message = $"WSL2 is currently running ({string.Join(", ", runningDistros)}). Confirm 'wsl --shutdown' before compacting."
                };
            }

            await ShutdownWslAsync(isDemoMode: false, cancellationToken);
            await Task.Delay(600, cancellationToken);
        }

        return await Task.Run(() => CompactViaWin32VirtDisk(vhdxFilePath), cancellationToken);
    }

    private static VhdxCompactResult CompactViaWin32VirtDisk(string vhdxPath)
    {
        long sizeBefore = new FileInfo(vhdxPath).Length;

        VIRTUAL_STORAGE_TYPE storageType = new()
        {
            DeviceId = VIRTUAL_STORAGE_TYPE_DEVICE_VHDX,
            VendorId = VIRTUAL_STORAGE_TYPE_VENDOR_MICROSOFT
        };

        OPEN_VIRTUAL_DISK_PARAMETERS_V2 openParams = new()
        {
            Version = OPEN_VIRTUAL_DISK_VERSION_2,
            GetInfoOnly = false,
            ReadOnly = false,
            ResiliencyGuid = Guid.Empty
        };

        uint openStatus = OpenVirtualDisk(
            ref storageType,
            Path.GetFullPath(vhdxPath),
            VIRTUAL_DISK_ACCESS_NONE,
            OPEN_VIRTUAL_DISK_FLAG_NONE,
            ref openParams,
            out IntPtr vhdHandle);

        if (openStatus != ERROR_SUCCESS)
        {
            bool needsAdmin = openStatus is ERROR_ACCESS_DENIED or ERROR_PRIVILEGE_NOT_HELD;
            string msg = openStatus switch
            {
                ERROR_ACCESS_DENIED or ERROR_PRIVILEGE_NOT_HELD =>
                    "Administrator privileges are required by Windows VirtDisk.dll to compact .vhdx files. Relaunch ClearMyWindows as Administrator.",
                ERROR_SHARING_VIOLATION =>
                    "The .vhdx virtual disk is still mounted by WSL2 or Docker Desktop. Quit Docker Desktop and run 'wsl --shutdown' first.",
                _ => $"OpenVirtualDisk failed with Win32 error code {openStatus}."
            };

            return new VhdxCompactResult
            {
                Succeeded = false,
                RequiresElevation = needsAdmin,
                SizeBeforeBytes = sizeBefore,
                SizeAfterBytes = sizeBefore,
                Message = msg
            };
        }

        try
        {
            COMPACT_VIRTUAL_DISK_PARAMETERS compactParams = new()
            {
                Version = COMPACT_VIRTUAL_DISK_VERSION_1,
                Reserved = 0
            };

            uint compactStatus = CompactVirtualDisk(
                vhdHandle,
                COMPACT_VIRTUAL_DISK_FLAG_NONE,
                ref compactParams,
                IntPtr.Zero);

            if (compactStatus != ERROR_SUCCESS)
            {
                bool needsAdmin = compactStatus is ERROR_ACCESS_DENIED or ERROR_PRIVILEGE_NOT_HELD;
                return new VhdxCompactResult
                {
                    Succeeded = false,
                    RequiresElevation = needsAdmin,
                    SizeBeforeBytes = sizeBefore,
                    SizeAfterBytes = sizeBefore,
                    Message = needsAdmin
                        ? "Administrator privileges are required to compact virtual disk blocks."
                        : $"CompactVirtualDisk returned Win32 status {compactStatus}."
                };
            }
        }
        finally
        {
            if (vhdHandle != IntPtr.Zero)
            {
                CloseHandle(vhdHandle);
            }
        }

        FileInfo afterInfo = new(vhdxPath);
        afterInfo.Refresh();
        long sizeAfter = afterInfo.Length;
        long reclaimed = Math.Max(0, sizeBefore - sizeAfter);

        return new VhdxCompactResult
        {
            Succeeded = true,
            SizeBeforeBytes = sizeBefore,
            SizeAfterBytes = sizeAfter,
            Message = reclaimed > 0
                ? $"Compacted {Path.GetFileName(vhdxPath)} and reclaimed {ByteFormatter.Format(reclaimed)}."
                : $"{Path.GetFileName(vhdxPath)} is already optimally compacted (0 B unused sparse blocks)."
        };
    }

    private static string FormatDistroName(string packageFolder)
    {
        if (packageFolder.Contains("Ubuntu", StringComparison.OrdinalIgnoreCase))
        {
            return "Ubuntu";
        }
        if (packageFolder.Contains("Debian", StringComparison.OrdinalIgnoreCase))
        {
            return "Debian";
        }
        if (packageFolder.Contains("kali", StringComparison.OrdinalIgnoreCase))
        {
            return "Kali Linux";
        }

        int underscoreIdx = packageFolder.IndexOf('_');
        return underscoreIdx > 0 ? packageFolder[..underscoreIdx] : packageFolder;
    }
}
