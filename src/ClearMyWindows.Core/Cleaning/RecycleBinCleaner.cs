using System.Runtime.InteropServices;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;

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

        foreach (ScanItem item in itemList)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (item.IsReadOnly)
            {
                skippedProtected++;
                continue;
            }

            if (SafetyPolicy.IsProtectedPath(item.Path, out string reason))
            {
                skippedProtected++;
                errors.Add($"Blocked protected path '{item.Path}': {reason}");
                continue;
            }

            if (_exclusionStore is not null && _exclusionStore.IsExcluded(item.Path))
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

            try
            {
                if (sendToRecycleBin && RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
                {
                    if (MoveToWindowsRecycleBin(item.Path, out int winResult))
                    {
                        deletedCount++;
                        reclaimedBytes += item.SizeBytes;
                    }
                    else
                    {
                        skippedLocked++;
                        errors.Add($"Recycle Bin operation skipped '{item.Path}' (Win32 code 0x{winResult:X}).");
                    }
                }
                else
                {
                    DeleteDirectly(item.Path);
                    deletedCount++;
                    reclaimedBytes += item.SizeBytes;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                skippedLocked++;
            }
            catch (Exception ex)
            {
                skippedLocked++;
                errors.Add($"{item.Path}: {ex.Message}");
            }
        }

        return new CleanOperationResult
        {
            DeletedCount = deletedCount,
            ReclaimedBytes = reclaimedBytes,
            SkippedProtectedCount = skippedProtected,
            SkippedExcludedCount = skippedExcluded,
            SkippedLockedCount = skippedLocked,
            UsedRecycleBin = sendToRecycleBin && RuntimeInformation.IsOSPlatform(OSPlatform.Windows),
            WasDemoNoOp = false,
            Errors = errors
        };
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
                fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT,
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
