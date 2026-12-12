using ClearMyWindows.Core.Safety;

namespace ClearMyWindows.Core.Utilities;

public static class DirectorySizer
{
    public static readonly EnumerationOptions SafeFlatEnumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    public static (long TotalBytes, int FileCount, DateTimeOffset? LatestModified) MeasureDirectory(
        string directoryPath,
        ExclusionStore? exclusions = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return (0, 0, null);
        }

        if (exclusions?.IsExcluded(directoryPath) == true)
        {
            return (0, 0, null);
        }

        try
        {
            DirectoryInfo rootInfo = new(directoryPath);
            if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return (0, 0, null);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (0, 0, null);
        }

        long totalBytes = 0;
        int fileCount = 0;
        DateTimeOffset? latest = null;

        Stack<string> pending = new();
        pending.Push(directoryPath);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string current = pending.Pop();

            if (exclusions?.IsExcluded(current) == true)
            {
                continue;
            }

            try
            {
                DirectoryInfo currentDir = new(current);
                foreach (FileInfo file in currentDir.EnumerateFiles("*", SafeFlatEnumeration))
                {
                    if (exclusions?.IsExcluded(file.FullName) == true ||
                        SafetyPolicy.IsProtectedPath(file.FullName, out _))
                    {
                        continue;
                    }

                    try
                    {
                        totalBytes += file.Length;
                        fileCount++;
                        DateTimeOffset modified = new(file.LastWriteTimeUtc, TimeSpan.Zero);
                        if (latest is null || modified > latest.Value)
                        {
                            latest = modified;
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Skip locked or inaccessible files
                    }
                }

                foreach (DirectoryInfo subDir in currentDir.EnumerateDirectories("*", SafeFlatEnumeration))
                {
                    if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    if (exclusions?.IsExcluded(subDir.FullName) == true ||
                        SafetyPolicy.IsProtectedPath(subDir.FullName, out _))
                    {
                        continue;
                    }

                    pending.Push(subDir.FullName);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Gracefully skip locked/inaccessible folders
            }
        }

        return (totalBytes, fileCount, latest);
    }

    public static List<string> DeduplicateNonOverlappingRoots(IEnumerable<string> candidatePaths)
    {
        List<(string Original, string Normalized)> valid = [];
        foreach (string path in candidatePaths)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                continue;
            }

            string norm = SafetyPolicy.NormalizeForComparison(path);
            if (!string.IsNullOrEmpty(norm))
            {
                valid.Add((path, norm));
            }
        }

        // Sort shortest normalized paths first so parent directories precede nested children
        valid.Sort((a, b) => a.Normalized.Length.CompareTo(b.Normalized.Length));

        List<(string Original, string Normalized)> kept = [];
        foreach ((string original, string norm) in valid)
        {
            bool overlapsExisting = kept.Any(existing =>
                norm.Equals(existing.Normalized, StringComparison.OrdinalIgnoreCase) ||
                norm.StartsWith(existing.Normalized + "/", StringComparison.OrdinalIgnoreCase));

            if (!overlapsExisting)
            {
                kept.Add((original, norm));
            }
        }

        return kept.Select(k => k.Original).ToList();
    }
}
