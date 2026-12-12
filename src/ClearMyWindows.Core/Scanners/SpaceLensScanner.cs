using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// Fast asynchronous directory tree scanner for Space Lens.
/// Uses EnumerationOptions with IgnoreInaccessible = true and AttributesToSkip = FileAttributes.ReparsePoint
/// so NTFS junctions, volume mount points, and symbolic links never cause recursive loops.
/// </summary>
public sealed class SpaceLensScanner
{
    private static readonly EnumerationOptions SafeLensOptions = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        RecurseSubdirectories = false,
        ReturnSpecialDirectories = false
    };

    private readonly ExclusionStore? _exclusions;
    private readonly int _maxTreeDepth;
    private readonly int _maxChildrenPerNode;

    public SpaceLensScanner(
        ExclusionStore? exclusions = null,
        int maxTreeDepth = 5,
        int maxChildrenPerNode = 24)
    {
        _exclusions = exclusions;
        _maxTreeDepth = Math.Max(1, maxTreeDepth);
        _maxChildrenPerNode = Math.Max(4, maxChildrenPerNode);
    }

    public Task<SpaceLensNode> ScanAsync(
        string rootPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Scan(rootPath, progress, cancellationToken), cancellationToken);
    }

    public SpaceLensNode Scan(
        string rootPath,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            throw new ArgumentException("Root path cannot be empty.", nameof(rootPath));
        }

        DirectoryInfo rootDir = new(rootPath);
        string displayName = string.IsNullOrWhiteSpace(rootDir.Name) ? rootDir.FullName : rootDir.Name;

        if (!rootDir.Exists)
        {
            return new SpaceLensNode
            {
                Name = displayName,
                FullPath = rootPath,
                SizeBytes = 0,
                ProportionOfParent = 1.0
            };
        }

        // Never traverse a root directory that is itself a reparse point / NTFS junction
        try
        {
            if ((rootDir.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                return new SpaceLensNode
                {
                    Name = displayName,
                    FullPath = rootDir.FullName,
                    SizeBytes = 0,
                    ProportionOfParent = 1.0
                };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new SpaceLensNode
            {
                Name = displayName,
                FullPath = rootPath,
                SizeBytes = 0,
                ProportionOfParent = 1.0
            };
        }

        int visitedDirs = 0;
        SpaceLensNode rootNode = BuildNodeRecursive(rootDir, depth: 0, progress, ref visitedDirs, cancellationToken);
        rootNode.ProportionOfParent = 1.0;
        AssignProportions(rootNode);
        return rootNode;
    }

    private SpaceLensNode BuildNodeRecursive(
        DirectoryInfo directory,
        int depth,
        IProgress<string>? progress,
        ref int visitedDirs,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        string name = string.IsNullOrEmpty(directory.Name) ? directory.FullName : directory.Name;
        SpaceLensNode node = new()
        {
            Name = name,
            FullPath = directory.FullName,
            IsDirectory = true
        };

        if (_exclusions?.IsExcluded(directory.FullName) == true)
        {
            return node;
        }

        visitedDirs++;
        if (visitedDirs == 1 || visitedDirs % 32 == 0)
        {
            progress?.Report(directory.FullName);
        }

        long ownFilesBytes = 0;
        int ownFileCount = 0;
        List<SpaceLensNode> fileNodes = [];

        try
        {
            foreach (FileInfo file in directory.EnumerateFiles("*", SafeLensOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_exclusions?.IsExcluded(file.FullName) == true)
                {
                    continue;
                }

                try
                {
                    long len = file.Length;
                    ownFilesBytes += len;
                    ownFileCount++;

                    if (depth < _maxTreeDepth && len > 0)
                    {
                        fileNodes.Add(new SpaceLensNode
                        {
                            Name = file.Name,
                            FullPath = file.FullName,
                            SizeBytes = len,
                            OwnFilesBytes = len,
                            FileCount = 1,
                            DirectoryCount = 0,
                            IsDirectory = false
                        });
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip inaccessible file
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Skip inaccessible directory files
        }

        long totalBytes = ownFilesBytes;
        int totalFiles = ownFileCount;
        int totalSubDirs = 0;
        List<SpaceLensNode> childNodes = [];

        try
        {
            foreach (DirectoryInfo subDir in directory.EnumerateDirectories("*", SafeLensOptions))
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Double-guard NTFS junctions & symlinks
                if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                if (_exclusions?.IsExcluded(subDir.FullName) == true)
                {
                    continue;
                }

                totalSubDirs++;
                if (depth < _maxTreeDepth)
                {
                    SpaceLensNode child = BuildNodeRecursive(subDir, depth + 1, progress, ref visitedDirs, cancellationToken);
                    totalBytes += child.SizeBytes;
                    totalFiles += child.FileCount;
                    totalSubDirs += child.DirectoryCount;
                    if (child.SizeBytes > 0)
                    {
                        childNodes.Add(child);
                    }
                }
                else
                {
                    (long leafBytes, int leafFiles, int leafDirs) = RollupFast(subDir, cancellationToken);
                    totalBytes += leafBytes;
                    totalFiles += leafFiles;
                    totalSubDirs += leafDirs;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Skip inaccessible child directories
        }

        node.OwnFilesBytes = ownFilesBytes;
        node.SizeBytes = totalBytes;
        node.FileCount = totalFiles;
        node.DirectoryCount = totalSubDirs;

        if (depth < _maxTreeDepth)
        {
            List<SpaceLensNode> combined = [.. childNodes, .. fileNodes];
            combined.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));

            if (combined.Count > _maxChildrenPerNode)
            {
                List<SpaceLensNode> top = combined.Take(_maxChildrenPerNode - 1).ToList();
                List<SpaceLensNode> rest = combined.Skip(_maxChildrenPerNode - 1).ToList();
                long otherBytes = rest.Sum(r => r.SizeBytes);
                if (otherBytes > 0)
                {
                    top.Add(new SpaceLensNode
                    {
                        Name = $"{rest.Count:N0} smaller items",
                        FullPath = directory.FullName,
                        SizeBytes = otherBytes,
                        OwnFilesBytes = otherBytes,
                        FileCount = rest.Sum(r => r.FileCount),
                        DirectoryCount = rest.Count(r => r.IsDirectory),
                        IsDirectory = false
                    });
                }

                node.Children.AddRange(top);
            }
            else
            {
                node.Children.AddRange(combined);
            }
        }

        return node;
    }

    private (long Bytes, int Files, int Dirs) RollupFast(DirectoryInfo root, CancellationToken cancellationToken)
    {
        long bytes = 0;
        int files = 0;
        int dirs = 0;
        Stack<DirectoryInfo> stack = new();
        stack.Push(root);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DirectoryInfo cur = stack.Pop();
            if (_exclusions?.IsExcluded(cur.FullName) == true)
            {
                continue;
            }

            try
            {
                foreach (FileInfo f in cur.EnumerateFiles("*", SafeLensOptions))
                {
                    if (_exclusions?.IsExcluded(f.FullName) == true)
                    {
                        continue;
                    }

                    try
                    {
                        bytes += f.Length;
                        files++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                    }
                }

                foreach (DirectoryInfo sub in cur.EnumerateDirectories("*", SafeLensOptions))
                {
                    if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    dirs++;
                    stack.Push(sub);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        return (bytes, files, dirs);
    }

    private static void AssignProportions(SpaceLensNode parent)
    {
        foreach (SpaceLensNode child in parent.Children)
        {
            child.ProportionOfParent = parent.SizeBytes > 0
                ? Math.Clamp((double)child.SizeBytes / parent.SizeBytes, 0.0, 1.0)
                : 0.0;

            if (child.Children.Count > 0)
            {
                AssignProportions(child);
            }
        }
    }
}
