using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;
using Microsoft.Win32;

namespace ClearMyWindows.Core.Cleaning;

/// <summary>
/// Recycle-Bin-first file and directory cleaner.
/// On Windows, uses Win32 SHFileOperationW (FO_DELETE + FOF_ALLOWUNDO) with properly
/// double-null-terminated paths ("\0\0") so items go safely to the Windows Recycle Bin.
/// Strictly enforces SafetyPolicy, ExclusionStore, read-only insight flags, and Demo no-op guards.
/// </summary>
public sealed class RecycleBinCleaner
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    // Without this, Windows silently deletes anything the Recycle Bin cannot hold.
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    private const uint SHERB_NOCONFIRMATION = 0x00000001;
    private const uint SHERB_NOPROGRESSUI = 0x00000002;
    private const uint SHERB_NOSOUND = 0x00000004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCTW
    {
        public IntPtr hwnd;
        public uint wFunc;
        public IntPtr pFrom;
        public IntPtr pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public IntPtr lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHFileOperationW(ref SHFILEOPSTRUCTW lpFileOp);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHEmptyRecycleBinW(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetVolumeNameForVolumeMountPointW(string lpszVolumeMountPoint, StringBuilder lpszVolumeName, int cchBufferLength);

    private readonly ExclusionStore? _exclusionStore;
    private readonly bool _isDemoMode;

    public RecycleBinCleaner(ExclusionStore? exclusionStore = null, bool isDemoMode = false)
    {
        _exclusionStore = exclusionStore;
        _isDemoMode = isDemoMode;
    }

    public Task<CleanOperationResult> CleanItemsAsync(
        IEnumerable<ScanItem> items,
        bool sendToRecycleBin = true,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => CleanItems(items, sendToRecycleBin, progress, cancellationToken), cancellationToken);
    }

    public CleanOperationResult CleanItems(
        IEnumerable<ScanItem> items,
        bool sendToRecycleBin = true,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        List<ScanItem> itemList = items.ToList();
        if (_isDemoMode)
        {
            long demoBytes = itemList
                .Where(i => !i.IsReadOnly && SafetyPolicy.IsAllowedForDeletion(i.Path) && (_exclusionStore?.IsExcluded(i.Path) != true))
                .Sum(i => i.SizeBytes);
            int demoCount = itemList
                .Count(i => !i.IsReadOnly && SafetyPolicy.IsAllowedForDeletion(i.Path) && (_exclusionStore?.IsExcluded(i.Path) != true));

            return new CleanOperationResult
            {
                DeletedCount = demoCount,
                ReclaimedBytes = demoBytes,
                UsedRecycleBin = sendToRecycleBin,
                WasDemoNoOp = true
            };
        }

        int deletedCount = 0;
        long reclaimedBytes = 0;
        int skippedProtected = 0;
        int skippedExcluded = 0;
        int skippedLocked = 0;
        List<string> errors = [];
        List<ScanItem> cleanedItems = [];
        bool useRecycleBin = sendToRecycleBin && OperatingSystem.IsWindows();

        foreach (ScanItem item in itemList)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (item.IsReadOnly)
            {
                skippedProtected++;
                continue;
            }

            if (SafetyPolicy.IsRemovalBlocked(item.Path, out string reason))
            {
                skippedProtected++;
                errors.Add($"Blocked protected path '{item.Path}': {reason}");
                continue;
            }

            bool holdsExclusion = !item.KeepsFolder && _exclusionStore?.HasExclusionInside(item.Path) == true;
            if (holdsExclusion || _exclusionStore?.IsExcluded(item.Path) == true)
            {
                skippedExcluded++;
                continue;
            }

            progress?.Report(item.Path);

            bool exists = File.Exists(item.Path) || Directory.Exists(item.Path);
            if (!exists)
            {
                continue;
            }

            if (useRecycleBin && OperatingSystem.IsWindows() && IsRecycleBinTurnedOff(item.Path))
            {
                skippedLocked++;
                errors.Add($"The Recycle Bin is turned off for the drive of '{item.Path}'. Nothing was removed.");
                continue;
            }

            if (item.KeepsFolder && Directory.Exists(item.Path))
            {
                long removedBytes = 0;
                int removedEntries = 0;
                foreach (FolderEntry entry in FolderContents
                    .Removable(item.Path, _exclusionStore, item.OnlyOlderThan, cancellationToken: cancellationToken)
                    .ToList())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (TryRemove(entry.Path, useRecycleBin, errors))
                    {
                        removedEntries++;
                        removedBytes += entry.SizeBytes;
                    }
                    else
                    {
                        skippedLocked++;
                    }
                }

                if (removedEntries > 0)
                {
                    deletedCount++;
                    reclaimedBytes += removedBytes;
                    cleanedItems.Add(item with { SizeBytes = removedBytes });
                }
            }
            else if (TryRemove(item.Path, useRecycleBin, errors))
            {
                deletedCount++;
                reclaimedBytes += item.SizeBytes;
                cleanedItems.Add(item);
            }
            else
            {
                skippedLocked++;
            }
        }

        return new CleanOperationResult
        {
            DeletedCount = deletedCount,
            ReclaimedBytes = reclaimedBytes,
            SkippedProtectedCount = skippedProtected,
            SkippedExcludedCount = skippedExcluded,
            SkippedLockedCount = skippedLocked,
            UsedRecycleBin = useRecycleBin,
            WasDemoNoOp = false,
            CleanedItems = cleanedItems,
            Errors = errors
        };
    }

    /// <summary>Files in use are common in caches and are left alone without an error message.</summary>
    private static bool TryRemove(string path, bool useRecycleBin, List<string> errors)
    {
        try
        {
            if (!useRecycleBin)
            {
                DeleteDirectly(path);
                return true;
            }

            if (MoveToWindowsRecycleBin(path, out int errorCode))
            {
                return true;
            }

            errors.Add($"Recycle Bin operation skipped '{path}' (Win32 code 0x{errorCode:X}).");
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception ex)
        {
            errors.Add($"{path}: {ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// "Don't move files to the Recycle Bin" is a per-drive setting. With it on, Windows would delete
    /// every file for good, one warning at a time.
    /// </summary>
    [SupportedOSPlatform("windows")]
    private static bool IsRecycleBinTurnedOff(string path)
    {
        try
        {
            string? root = Path.GetPathRoot(Path.GetFullPath(path));
            StringBuilder volumeName = new(64);
            if (string.IsNullOrEmpty(root) || !GetVolumeNameForVolumeMountPointW(root, volumeName, volumeName.Capacity))
            {
                return false;
            }

            // \\?\Volume{guid}\ is stored under the key {guid}.
            string name = volumeName.ToString();
            int start = name.IndexOf('{', StringComparison.Ordinal);
            int end = name.IndexOf('}', StringComparison.Ordinal);
            if (start < 0 || end < start)
            {
                return false;
            }

            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\" + name[start..(end + 1)]);
            return key?.GetValue("NukeOnDelete") is int value && value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException or ArgumentException)
        {
            return false;
        }
    }

    public static string BuildDoubleNullTerminatedPath(string fullPath)
    {
        string trimmed = Path.GetFullPath(fullPath).TrimEnd('\0');
        return trimmed + "\0\0";
    }

    private static bool MoveToWindowsRecycleBin(string path, out int errorCode)
    {
        string doubleNullPath = BuildDoubleNullTerminatedPath(path);
        IntPtr pFromPtr = Marshal.StringToHGlobalUni(doubleNullPath);
        try
        {
            SHFILEOPSTRUCTW op = new()
            {
                hwnd = IntPtr.Zero,
                wFunc = FO_DELETE,
                pFrom = pFromPtr,
                pTo = IntPtr.Zero,
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING,
                fAnyOperationsAborted = false,
                hNameMappings = IntPtr.Zero,
                lpszProgressTitle = IntPtr.Zero
            };

            errorCode = SHFileOperationW(ref op);
            return errorCode == 0 && !op.fAnyOperationsAborted;
        }
        finally
        {
            Marshal.FreeHGlobal(pFromPtr);
        }
    }

    private static void DeleteDirectly(string path)
    {
        if (File.Exists(path))
        {
            FileAttributes attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attrs & ~FileAttributes.ReadOnly);
            }
            File.Delete(path);
        }
        else if (Directory.Exists(path))
        {
            DirectoryInfo dirInfo = new(path);
            if ((dirInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                dirInfo.Delete(recursive: false);
            }
            else
            {
                dirInfo.Delete(recursive: true);
            }
        }
    }

    public bool EmptySystemRecycleBin()
    {
        if (_isDemoMode)
        {
            return true;
        }

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return false;
        }

        int hr = SHEmptyRecycleBinW(
            IntPtr.Zero,
            null,
            SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);

        // S_OK (0) or E_UNEXPECTED when Recycle Bin is already empty
        return hr == 0 || unchecked((uint)hr) == 0x8000FFFF;
    }
}
