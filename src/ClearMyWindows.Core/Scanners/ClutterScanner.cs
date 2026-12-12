using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using ClearMyWindows.Core.Media;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

public sealed record DuplicateCluster(
    string Sha256Hex,
    long FileSizeBytes,
    FileInfo OriginalKeepFile,
    IReadOnlyList<FileInfo> DuplicateCopies);

/// <summary>
/// My Clutter scanner:
/// 1. Large files (>= 100 MB by default)
/// 2. Stale downloads (>= 90 days old by default)
/// 3. 3-stage exact SHA-256 duplicate finder:
///    Stage 1: Exact file size grouping
///    Stage 2: 16 KB head + 16 KB tail partial SHA-256 pre-filter
///    Stage 3: Full streaming SHA-256 verification (keeping oldest original unselected)
/// </summary>
public sealed class ClutterScanner
{
    public const long DefaultLargeFileThresholdBytes = 100L * 1024 * 1024; // 100 MB
    public const int DefaultStaleDownloadDays = 90;
    private const int PartialChunkSize = 16 * 1024; // 16 KB

    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore? _exclusions;
    private readonly long _largeFileThresholdBytes;
    private readonly TimeSpan _staleDownloadAge;
    private readonly DateTimeOffset _referenceNow;

    public ClutterScanner(
        EnvironmentPaths? paths = null,
        ExclusionStore? exclusions = null,
        long largeFileThresholdBytes = DefaultLargeFileThresholdBytes,
        int staleDownloadDays = DefaultStaleDownloadDays,
        DateTimeOffset? referenceNow = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions;
        _largeFileThresholdBytes = Math.Max(1, largeFileThresholdBytes);
        _staleDownloadAge = TimeSpan.FromDays(Math.Max(1, staleDownloadDays));
        _referenceNow = referenceNow ?? DateTimeOffset.UtcNow;
    }

    public async Task<ScanReport> ScanAsync(
        IEnumerable<string>? customScanRoots = null,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Stopwatch sw = Stopwatch.StartNew();

        List<string> roots = customScanRoots?.ToList() ??
        [
            _paths.Downloads,
            Path.Combine(_paths.UserProfile, "Documents"),
            Path.Combine(_paths.UserProfile, "Videos"),
            Path.Combine(_paths.UserProfile, "Desktop")
        ];

        List<string> dedupedRoots = DirectorySizer.DeduplicateNonOverlappingRoots(roots);

        List<FileInfo> allCandidateFiles = await Task.Run(
            () => CollectCandidateFiles(dedupedRoots, progress, cancellationToken),
            cancellationToken);

        // 1. Large files (>= threshold, opt-in so user chooses which large ISOs/archives to remove)
        List<ScanItem> largeFileItems = allCandidateFiles
            .Where(f => f.Length >= _largeFileThresholdBytes)
            .OrderByDescending(f => f.Length)
            .Take(200)
            .Select((f, idx) => new ScanItem
            {
                Id = $"large-{idx}-{f.Name}",
                Title = f.Name,
                Path = f.FullName,
                SizeBytes = f.Length,
                CategoryKey = "large-files",
                Subtitle = $"Large file · Last modified {f.LastWriteTimeUtc:yyyy-MM-dd}",
                SafetyLevel = CleanupSafetyLevel.OptIn,
                IsSelectedByDefault = false,
                WarningBadge = "Review before deleting",
                LastModified = new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)
            })
            .ToList();

        // 2. Stale Downloads (>= 90 days old inside Downloads)
        List<ScanItem> staleDownloads = await Task.Run(
            () => FindStaleDownloads(cancellationToken),
            cancellationToken);

        // 3. 3-Stage Exact SHA-256 Duplicates (keeping oldest original unselected)
        IReadOnlyList<DuplicateCluster> duplicateClusters = await FindExactDuplicatesAsync(
            allCandidateFiles,
            progress,
            cancellationToken);

        List<ScanItem> duplicateItems = [];
        int clusterIndex = 0;
        foreach (DuplicateCluster cluster in duplicateClusters)
        {
            clusterIndex++;
            string shortHash = cluster.Sha256Hex[..8];

            // Emit oldest original as unselected reference item so user sees what is preserved
            duplicateItems.Add(new ScanItem
            {
                Id = $"dup-orig-{clusterIndex}",
                Title = $"{cluster.OriginalKeepFile.Name} (Original kept)",
                Path = cluster.OriginalKeepFile.FullName,
                SizeBytes = cluster.FileSizeBytes,
                CategoryKey = "duplicates",
                Subtitle = $"Oldest original preserved · SHA-256 {shortHash}…",
                SafetyLevel = CleanupSafetyLevel.OptIn,
                IsSelectedByDefault = false,
                WarningBadge = "Original · Keep",
                LastModified = new DateTimeOffset(cluster.OriginalKeepFile.LastWriteTimeUtc, TimeSpan.Zero)
            });

            int copyIndex = 0;
            foreach (FileInfo copy in cluster.DuplicateCopies)
            {
                copyIndex++;
                duplicateItems.Add(new ScanItem
                {
                    Id = $"dup-copy-{clusterIndex}-{copyIndex}",
                    Title = copy.Name,
                    Path = copy.FullName,
                    SizeBytes = cluster.FileSizeBytes,
                    CategoryKey = "duplicates",
                    Subtitle = $"Exact byte-identical duplicate of {cluster.OriginalKeepFile.Name} · SHA-256 {shortHash}…",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = new DateTimeOffset(copy.LastWriteTimeUtc, TimeSpan.Zero)
                });
            }
        }

        // 4. Perceptual Similar Photos (64-bit dHash + 2D Laplacian sharpness across Pictures)
        PhotoSimilarityScanner photoScanner = new(_exclusions);
        string picturesDir = Path.Combine(_paths.UserProfile, "Pictures");
        List<string> photoRoots = customScanRoots?.ToList() ?? [picturesDir];
        IReadOnlyList<SimilarPhotoCluster> similarPhotoClusters = await Task.Run(
            () => photoScanner.ScanDirectories(photoRoots, maxPhotos: 600, cancellationToken),
            cancellationToken);
        IReadOnlyList<ScanItem> similarPhotoItems = photoScanner.BuildScanItems(similarPhotoClusters);

        IReadOnlyList<BlurryPhotoEntry> blurryEntries = await photoScanner.ScanBlurryPhotosAsync(
            photoRoots,
            maxPhotos: 600,
            cancellationToken: cancellationToken);
        IReadOnlyList<ScanItem> blurryPhotoItems = photoScanner.BuildBlurryScanItems(blurryEntries);

        List<ScanCategoryGroup> groups = [];

        if (duplicateItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "duplicates",
                Title = "Exact Duplicates (SHA-256)",
                Description = "Verified byte-identical duplicates — oldest original is kept unselected automatically.",
                AccentHex = "#D946EF",
                IconGlyph = "\uE8C8",
                Items = duplicateItems
            });
        }

        if (similarPhotoItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "similar-photos",
                Title = "Similar & Burst Photos (dHash)",
                Description = "Perceptually near-identical photos (64-bit dHash) — sharpest shot kept unselected as Best Shot.",
                AccentHex = "#38BDF8",
                IconGlyph = "\uEB9F",
                Items = similarPhotoItems
            });
        }

        if (blurryPhotoItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "blurry-photos",
                Title = "Blurry & Out-of-Focus Photos (Opt-In)",
                Description = "Low 2D Laplacian focus variance photos — unchecked by default for visual review.",
                AccentHex = "#F59E0B",
                IconGlyph = "\uE722",
                Items = blurryPhotoItems
            });
        }

        if (staleDownloads.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "stale-downloads",
                Title = "Stale Downloads (90+ Days)",
                Description = "Forgotten installers and archives sitting untouched in Downloads for over 90 days.",
                AccentHex = "#EC4899",
                IconGlyph = "\uE896",
                Items = staleDownloads
            });
        }

        if (largeFileItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "large-files",
                Title = "Large Files (100 MB+)",
                Description = "Disk-heavy ISOs, raw video captures, and archives — unchecked by default for safe review.",
                AccentHex = "#8B5CF6",
                IconGlyph = "\uE7C3",
                Items = largeFileItems
            });
        }

        sw.Stop();
        return new ScanReport
        {
            Section = ToolSection.MyClutter,
            Groups = groups,
            Duration = sw.Elapsed,
            ScannedLocations = allCandidateFiles.Count,
            IsDemo = false
        };
    }

    public async Task<IReadOnlyList<DuplicateCluster>> FindExactDuplicatesAsync(
        IEnumerable<FileInfo> candidateFiles,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        // Stage 1: Group by exact non-zero byte length
        List<IGrouping<long, FileInfo>> sizeGroups = candidateFiles
            .Where(f =>
            {
                try
                {
                    return f.Exists &&
                           f.Length > 0 &&
                           _exclusions?.IsExcluded(f.FullName) != true &&
                           SafetyPolicy.IsAllowedForDeletion(f.FullName);
                }
                catch (Exception)
                {
                    return false;
                }
            })
            .GroupBy(f => f.Length)
            .Where(g => g.Count() >= 2)
            .ToList();

        List<DuplicateCluster> verifiedClusters = [];

        foreach (IGrouping<long, FileInfo> sizeGroup in sizeGroups)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Stage 2: 16 KB head + 16 KB tail partial SHA-256 fingerprint
            Dictionary<string, List<FileInfo>> partialBuckets = new(StringComparer.Ordinal);
            foreach (FileInfo file in sizeGroup)
            {
                cancellationToken.ThrowIfCancellationRequested();
                string? partialHash = await ComputeHeadTailHashHexAsync(file.FullName, sizeGroup.Key, cancellationToken);
                if (partialHash is null)
                {
                    continue;
                }

                if (!partialBuckets.TryGetValue(partialHash, out List<FileInfo>? list))
                {
                    list = [];
                    partialBuckets[partialHash] = list;
                }
                list.Add(file);
            }

            // Stage 3: Full SHA-256 hash only for Stage 2 collisions
            foreach (List<FileInfo> partialMatches in partialBuckets.Values)
            {
                if (partialMatches.Count < 2)
                {
                    continue;
                }

                Dictionary<string, List<FileInfo>> fullHashBuckets = new(StringComparer.Ordinal);
                foreach (FileInfo file in partialMatches)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    progress?.Report(file.FullName);

                    string? fullHash = await ComputeFullSha256HexAsync(file.FullName, cancellationToken);
                    if (fullHash is null)
                    {
                        continue;
                    }

                    if (!fullHashBuckets.TryGetValue(fullHash, out List<FileInfo>? exactList))
                    {
                        exactList = [];
                        fullHashBuckets[fullHash] = exactList;
                    }
                    exactList.Add(file);
                }

                foreach ((string sha256Hex, List<FileInfo> exactMatches) in fullHashBuckets)
                {
                    if (exactMatches.Count < 2)
                    {
                        continue;
                    }

                    // Order oldest first so OriginalKeepFile is deterministic and preserved unselected
                    List<FileInfo> ordered = exactMatches
                        .OrderBy(GetEarliestTimestampUtc)
                        .ThenBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    verifiedClusters.Add(new DuplicateCluster(
                        Sha256Hex: sha256Hex,
                        FileSizeBytes: sizeGroup.Key,
                        OriginalKeepFile: ordered[0],
                        DuplicateCopies: ordered.Skip(1).ToList()));
                }
            }
        }

        return verifiedClusters
            .OrderByDescending(c => c.FileSizeBytes * c.DuplicateCopies.Count)
            .ToList();
    }

    private List<FileInfo> CollectCandidateFiles(
        IReadOnlyList<string> roots,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        List<FileInfo> collected = [];
        HashSet<string> visitedFiles = new(StringComparer.OrdinalIgnoreCase);

        foreach (string root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                continue;
            }

            if (_exclusions?.IsExcluded(root) == true || SafetyPolicy.IsProtectedPath(root, out _))
            {
                continue;
            }

            Stack<DirectoryInfo> stack = new();
            DirectoryInfo rootInfo = new(root);
            if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            stack.Push(rootInfo);

            while (stack.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DirectoryInfo current = stack.Pop();

                if (_exclusions?.IsExcluded(current.FullName) == true ||
                    SafetyPolicy.IsProtectedPath(current.FullName, out _))
                {
                    continue;
                }

                progress?.Report(current.FullName);

                try
                {
                    foreach (FileInfo file in current.EnumerateFiles("*", DirectorySizer.SafeFlatEnumeration))
                    {
                        if (_exclusions?.IsExcluded(file.FullName) == true ||
                            SafetyPolicy.IsProtectedPath(file.FullName, out _))
                        {
                            continue;
                        }

                        if (file.Length > 0 && visitedFiles.Add(SafetyPolicy.NormalizeForComparison(file.FullName)))
                        {
                            collected.Add(file);
                        }
                    }

                    foreach (DirectoryInfo sub in current.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                    {
                        if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
                        {
                            continue;
                        }

                        if (sub.Name.Equals("node_modules", StringComparison.OrdinalIgnoreCase) ||
                            sub.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        stack.Push(sub);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        return collected;
    }

    private List<ScanItem> FindStaleDownloads(CancellationToken cancellationToken)
    {
        List<ScanItem> stale = [];
        if (string.IsNullOrWhiteSpace(_paths.Downloads) || !Directory.Exists(_paths.Downloads))
        {
            return stale;
        }

        if (_exclusions?.IsExcluded(_paths.Downloads) == true)
        {
            return stale;
        }

        DateTime cutoffUtc = (_referenceNow - _staleDownloadAge).UtcDateTime;

        try
        {
            DirectoryInfo dlDir = new(_paths.Downloads);
            int idx = 0;
            foreach (FileInfo file in dlDir.EnumerateFiles("*", DirectorySizer.SafeFlatEnumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_exclusions?.IsExcluded(file.FullName) == true ||
                    SafetyPolicy.IsProtectedPath(file.FullName, out _))
                {
                    continue;
                }

                try
                {
                    if (file.Length > 0 && file.LastWriteTimeUtc <= cutoffUtc)
                    {
                        idx++;
                        int ageDays = Math.Max(1, (int)(_referenceNow.UtcDateTime - file.LastWriteTimeUtc).TotalDays);
                        stale.Add(new ScanItem
                        {
                            Id = $"stale-dl-{idx}",
                            Title = file.Name,
                            Path = file.FullName,
                            SizeBytes = file.Length,
                            CategoryKey = "stale-downloads",
                            Subtitle = $"Untouched for {ageDays:N0} days in Downloads",
                            SafetyLevel = CleanupSafetyLevel.OptIn,
                            IsSelectedByDefault = false,
                            WarningBadge = $"{ageDays}d old",
                            LastModified = new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)
                        });
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }

        return stale.OrderByDescending(i => i.SizeBytes).ToList();
    }

    private static async Task<string?> ComputeHeadTailHashHexAsync(
        string filePath,
        long fileLength,
        CancellationToken cancellationToken)
    {
        try
        {
            await using FileStream fs = new(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: PartialChunkSize,
                useAsync: true);

            using IncrementalHash hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> lenBytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(lenBytes, fileLength);
            hasher.AppendData(lenBytes);

            byte[] buffer = new byte[PartialChunkSize];
            int headRead = await fs.ReadAsync(buffer.AsMemory(0, PartialChunkSize), cancellationToken);
            if (headRead > 0)
            {
                hasher.AppendData(buffer.AsSpan(0, headRead));
            }

            if (fileLength > PartialChunkSize)
            {
                long tailOffset = Math.Max(headRead, fileLength - PartialChunkSize);
                if (tailOffset < fileLength)
                {
                    fs.Seek(tailOffset, SeekOrigin.Begin);
                    int toRead = (int)Math.Min(PartialChunkSize, fileLength - tailOffset);
                    int tailRead = await fs.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
                    if (tailRead > 0)
                    {
                        hasher.AppendData(buffer.AsSpan(0, tailRead));
                    }
                }
            }

            return Convert.ToHexString(hasher.GetHashAndReset());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static async Task<string?> ComputeFullSha256HexAsync(
        string filePath,
        CancellationToken cancellationToken)
    {
        try
        {
            await using FileStream fs = new(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 64 * 1024,
                useAsync: true);

            byte[] hash = await SHA256.HashDataAsync(fs, cancellationToken);
            return Convert.ToHexString(hash);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static DateTime GetEarliestTimestampUtc(FileInfo file)
    {
        DateTime created = file.CreationTimeUtc;
        DateTime modified = file.LastWriteTimeUtc;
        if (created.Year < 1980)
        {
            return modified;
        }

        return created <= modified ? created : modified;
    }
}
