using ClearMyWindows.Core.Safety;

namespace ClearMyWindows.Core.Utilities;

public sealed record FolderEntry(string Path, long SizeBytes, int FileCount, DateTimeOffset? LastModified);

/// <summary>
/// Lists what can go from a folder that itself has to stay, such as %TEMP%. The scanner uses it to
/// measure and the cleaner uses it to remove, so both always mean the same files.
/// </summary>
public static class FolderContents
{
    public static IEnumerable<FolderEntry> Removable(
        string folder,
        ExclusionStore? exclusions,
        TimeSpan? onlyOlderThan = null,
        DateTimeOffset? now = null,
        CancellationToken cancellationToken = default)
    {
        DateTimeOffset cutoff = (now ?? DateTimeOffset.UtcNow) - (onlyOlderThan ?? TimeSpan.Zero);

        foreach (FileSystemInfo entry in List(folder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (SafetyPolicy.IsProtectedPath(entry.FullName, out _) ||
                exclusions?.IsExcluded(entry.FullName) == true ||
                exclusions?.HasExclusionInside(entry.FullName) == true)
            {
                continue;
            }

            FolderEntry? measured = Measure(entry, exclusions, cancellationToken);
            if (measured is null || (onlyOlderThan is not null && LastTouched(entry, measured) > cutoff))
            {
                continue;
            }

            yield return measured;
        }
    }

    private static List<FileSystemInfo> List(string folder)
    {
        try
        {
            DirectoryInfo info = new(folder);
            bool isLink = (info.Attributes & FileAttributes.ReparsePoint) != 0;
            return !info.Exists || isLink
                ? []
                : info.EnumerateFileSystemInfos("*", DirectorySizer.SafeFlatEnumeration).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static FolderEntry? Measure(FileSystemInfo entry, ExclusionStore? exclusions, CancellationToken cancellationToken)
    {
        try
        {
            if (entry is FileInfo file)
            {
                return new FolderEntry(file.FullName, file.Length, 1, new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero));
            }

            (long bytes, int files, DateTimeOffset? latest) =
                DirectorySizer.MeasureDirectory(entry.FullName, exclusions, cancellationToken);
            return new FolderEntry(entry.FullName, bytes, files, latest);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Unpacked installers keep the old dates of their files, so on Windows the day an entry was
    /// created counts too. Linux and macOS report that date too unevenly to use it in tests.
    /// </summary>
    private static DateTimeOffset LastTouched(FileSystemInfo entry, FolderEntry measured)
    {
        DateTimeOffset latest = measured.LastModified ?? new DateTimeOffset(entry.LastWriteTimeUtc, TimeSpan.Zero);
        if (OperatingSystem.IsWindows())
        {
            DateTimeOffset created = new(entry.CreationTimeUtc, TimeSpan.Zero);
            return created > latest ? created : latest;
        }

        return latest;
    }
}
