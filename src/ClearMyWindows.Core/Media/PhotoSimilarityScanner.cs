using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Media;

public sealed record PhotoHashEntry(
    string FilePath,
    long SizeBytes,
    int Width,
    int Height,
    ulong DHash,
    DateTimeOffset LastModified,
    double LaplacianSharpness = 0.0);

public sealed record SimilarPhotoCluster(
    PhotoHashEntry BestKeepPhoto,
    IReadOnlyList<(PhotoHashEntry Photo, int HammingDistance)> SimilarPhotos);

public sealed record BlurryPhotoEntry(
    string FilePath,
    long SizeBytes,
    int Width,
    int Height,
    double LaplacianSharpness,
    double BlurThreshold,
    DateTimeOffset LastModified);

/// <summary>
/// Perceptual 64-bit difference-hash (dHash) similar & burst photo cluster finder
/// combined with a 2D Laplacian variance focus/sharpness analyzer.
/// Samples PNG, BMP, and JPEG (via Windows GDI+ when on Windows plus a cross-platform
/// managed PNG/BMP decoder), flags blurry/out-of-focus photos unchecked by default for
/// visual review, and keeps the sharpest shot in each dHash burst cluster unselected as "Best Shot".
/// </summary>
public sealed class PhotoSimilarityScanner
{
    public const double DefaultBlurVarianceThreshold = 85.0;
    private const int MaxFocusSampleDimension = 256;

    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".bmp",
        ".jpg",
        ".jpeg"
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public IntPtr DebugEventCallback;
        [MarshalAs(UnmanagedType.Bool)]
        public bool SuppressBackgroundThread;
        [MarshalAs(UnmanagedType.Bool)]
        public bool SuppressExternalCodecs;
    }

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdiplusStartup(out IntPtr token, ref GdiplusStartupInput input, IntPtr output);

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GdipCreateBitmapFromFile(string filename, out IntPtr bitmap);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageWidth(IntPtr image, out uint width);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageHeight(IntPtr image, out uint height);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipGetImageThumbnail(
        IntPtr image,
        uint thumbWidth,
        uint thumbHeight,
        out IntPtr thumbImage,
        IntPtr callback,
        IntPtr callbackData);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipBitmapGetPixel(IntPtr bitmap, int x, int y, out int argb);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDisposeImage(IntPtr image);

    private static readonly object GdipInitLock = new();
    private static bool _gdipInitialized;

    private readonly ExclusionStore? _exclusions;
    private readonly int _maxHammingDistance;

    public PhotoSimilarityScanner(ExclusionStore? exclusions = null, int maxHammingDistance = 8)
    {
        _exclusions = exclusions;
        _maxHammingDistance = Math.Clamp(maxHammingDistance, 0, 20);
    }

    public IReadOnlyList<SimilarPhotoCluster> ScanDirectories(
        IEnumerable<string> photoRoots,
        int maxPhotos = 1500,
        CancellationToken cancellationToken = default)
    {
        List<PhotoHashEntry> hashed = CollectAnalyzedPhotos(photoRoots, maxPhotos, cancellationToken);
        return ClusterByHammingDistance(hashed, _maxHammingDistance);
    }

    public Task<IReadOnlyList<BlurryPhotoEntry>> ScanBlurryPhotosAsync(
        IEnumerable<string> photoRoots,
        double blurVarianceThreshold = DefaultBlurVarianceThreshold,
        int maxPhotos = 1500,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(
            () => ScanBlurryPhotos(photoRoots, blurVarianceThreshold, maxPhotos, cancellationToken),
            cancellationToken);
    }

    public IReadOnlyList<BlurryPhotoEntry> ScanBlurryPhotos(
        IEnumerable<string> photoRoots,
        double blurVarianceThreshold = DefaultBlurVarianceThreshold,
        int maxPhotos = 1500,
        CancellationToken cancellationToken = default)
    {
        double effectiveThreshold = Math.Max(0.1, blurVarianceThreshold);
        List<PhotoHashEntry> analyzed = CollectAnalyzedPhotos(photoRoots, maxPhotos, cancellationToken);

        return analyzed
            .Where(p => p.Width >= 8 && p.Height >= 8 && p.LaplacianSharpness < effectiveThreshold)
            .OrderBy(p => p.LaplacianSharpness)
            .ThenByDescending(p => p.SizeBytes)
            .Select(p => new BlurryPhotoEntry(
                FilePath: p.FilePath,
                SizeBytes: p.SizeBytes,
                Width: p.Width,
                Height: p.Height,
                LaplacianSharpness: p.LaplacianSharpness,
                BlurThreshold: effectiveThreshold,
                LastModified: p.LastModified))
            .ToList();
    }

    public IReadOnlyList<ScanItem> BuildScanItems(IEnumerable<SimilarPhotoCluster> clusters)
    {
        List<ScanItem> items = [];
        int clusterIdx = 0;

        foreach (SimilarPhotoCluster cluster in clusters)
        {
            clusterIdx++;
            PhotoHashEntry keep = cluster.BestKeepPhoto;

            items.Add(new ScanItem
            {
                Id = $"sim-photo-keep-{clusterIdx}",
                Title = $"{Path.GetFileName(keep.FilePath)} (Best Shot Kept)",
                Path = keep.FilePath,
                SizeBytes = keep.SizeBytes,
                CategoryKey = "similar-photos",
                Subtitle = $"Sharpest original ({keep.Width}×{keep.Height}, focus {keep.LaplacianSharpness:0.0}) · dHash {keep.DHash:X16}",
                SafetyLevel = CleanupSafetyLevel.OptIn,
                IsSelectedByDefault = false,
                WarningBadge = "Best Shot · Keep",
                SafetyReason = "Sharpest highest-resolution photo in burst group is preserved unselected as Best Shot.",
                LastModified = keep.LastModified
            });

            int simIdx = 0;
            foreach ((PhotoHashEntry sim, int dist) in cluster.SimilarPhotos)
            {
                simIdx++;
                int similarityPct = (int)Math.Round((64.0 - dist) / 64.0 * 100.0);
                items.Add(new ScanItem
                {
                    Id = $"sim-photo-alt-{clusterIdx}-{simIdx}",
                    Title = Path.GetFileName(sim.FilePath),
                    Path = sim.FilePath,
                    SizeBytes = sim.SizeBytes,
                    CategoryKey = "similar-photos",
                    Subtitle = $"{similarityPct}% perceptual match ({sim.Width}×{sim.Height}, focus {sim.LaplacianSharpness:0.0}, Hamming Δ={dist}) to {Path.GetFileName(keep.FilePath)}",
                    SafetyLevel = CleanupSafetyLevel.OptIn,
                    IsSelectedByDefault = false,
                    WarningBadge = $"{similarityPct}% similar",
                    SafetyReason = "Perceptually similar burst/duplicate photo — unchecked by default for visual review; moves to Recycle Bin if cleaned.",
                    LastModified = sim.LastModified
                });
            }
        }

        return items;
    }

    public IReadOnlyList<ScanItem> BuildBlurryScanItems(IEnumerable<BlurryPhotoEntry> blurryPhotos)
    {
        List<ScanItem> items = [];
        int idx = 0;

        foreach (BlurryPhotoEntry entry in blurryPhotos)
        {
            idx++;
            items.Add(new ScanItem
            {
                Id = $"blurry-photo-{idx}",
                Title = Path.GetFileName(entry.FilePath),
                Path = entry.FilePath,
                SizeBytes = entry.SizeBytes,
                CategoryKey = "blurry-photos",
                Subtitle = $"Low focus sharpness ({entry.LaplacianSharpness:0.1} Laplacian variance < {entry.BlurThreshold:0} threshold · {entry.Width}×{entry.Height})",
                SafetyLevel = CleanupSafetyLevel.OptIn,
                IsSelectedByDefault = false,
                WarningBadge = $"Blurry · {entry.LaplacianSharpness:0.0}",
                SafetyReason = "Low 2D Laplacian focus variance — strictly unchecked by default so intentional bokeh or motion shots are never removed without your review.",
                LastModified = entry.LastModified
            });
        }

        return items;
    }

    /// <summary>
    /// Computes the variance of the discrete 2D Laplacian operator [0, 1, 0; 1, -4, 1; 0, 1, 0]
    /// over interior pixels of an 8-bit luminance plane. Higher variance indicates crisper high-frequency
    /// edges; near-zero variance indicates uniform or out-of-focus / motion-blurred imagery.
    /// </summary>
    public static double ComputeLaplacianSharpness(ReadOnlySpan<byte> lumaGrid, int width, int height)
    {
        if (width < 3 || height < 3 || lumaGrid.Length < width * height)
        {
            return 0.0;
        }

        long count = 0;
        double sum = 0.0;
        double sumSquares = 0.0;

        for (int y = 1; y < height - 1; y++)
        {
            int row = y * width;
            int prevRow = (y - 1) * width;
            int nextRow = (y + 1) * width;

            for (int x = 1; x < width - 1; x++)
            {
                double lap =
                    lumaGrid[prevRow + x] +
                    lumaGrid[nextRow + x] +
                    lumaGrid[row + x - 1] +
                    lumaGrid[row + x + 1] -
                    (4.0 * lumaGrid[row + x]);

                sum += lap;
                sumSquares += lap * lap;
                count++;
            }
        }

        if (count == 0)
        {
            return 0.0;
        }

        double mean = sum / count;
        double variance = (sumSquares / count) - (mean * mean);
        return Math.Max(0.0, variance);
    }

    public static double ComputeLaplacianSharpness(string filePath)
    {
        return TryComputeLaplacianSharpness(filePath, out double sharpness, out _, out _)
            ? sharpness
            : 0.0;
    }

    public static bool TryComputeLaplacianSharpness(
        string filePath,
        out double sharpness,
        out int width,
        out int height)
    {
        sharpness = 0.0;
        width = 0;
        height = 0;

        if (TryAnalyzePhotoMetrics(filePath, out _, out sharpness, out width, out height))
        {
            return true;
        }

        return false;
    }

    public static int ComputeHammingDistance(ulong hashA, ulong hashB) =>
        BitOperations.PopCount(hashA ^ hashB);

    public static ulong ComputeDHashFrom9x8Luma(ReadOnlySpan<byte> luma9x8)
    {
        if (luma9x8.Length < 72)
        {
            throw new ArgumentException("Expected 72 luma samples (9 columns × 8 rows).", nameof(luma9x8));
        }

        ulong hash = 0;
        int bit = 0;
        for (int y = 0; y < 8; y++)
        {
            int rowOffset = y * 9;
            for (int x = 0; x < 8; x++)
            {
                if (luma9x8[rowOffset + x] > luma9x8[rowOffset + x + 1])
                {
                    hash |= 1UL << bit;
                }
                bit++;
            }
        }

        return hash;
    }

    public static bool TryComputeDHash(string filePath, out ulong dHash, out int width, out int height)
    {
        return TryAnalyzePhotoMetrics(filePath, out dHash, out _, out width, out height);
    }

    private List<PhotoHashEntry> CollectAnalyzedPhotos(
        IEnumerable<string> photoRoots,
        int maxPhotos,
        CancellationToken cancellationToken)
    {
        List<PhotoHashEntry> analyzed = [];

        foreach (string root in DirectorySizer.DeduplicateNonOverlappingRoots(photoRoots))
        {
            if (!Directory.Exists(root) || _exclusions?.IsExcluded(root) == true)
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

            while (stack.Count > 0 && analyzed.Count < maxPhotos)
            {
                cancellationToken.ThrowIfCancellationRequested();
                DirectoryInfo cur = stack.Pop();
                if (_exclusions?.IsExcluded(cur.FullName) == true ||
                    SafetyPolicy.IsProtectedPath(cur.FullName, out _))
                {
                    continue;
                }

                try
                {
                    foreach (FileInfo file in cur.EnumerateFiles("*", DirectorySizer.SafeFlatEnumeration))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!SupportedExtensions.Contains(file.Extension))
                        {
                            continue;
                        }

                        if (_exclusions?.IsExcluded(file.FullName) == true ||
                            SafetyPolicy.IsProtectedPath(file.FullName, out _))
                        {
                            continue;
                        }

                        if (TryAnalyzePhotoMetrics(
                                file.FullName,
                                out ulong dhash,
                                out double sharpness,
                                out int w,
                                out int h))
                        {
                            analyzed.Add(new PhotoHashEntry(
                                FilePath: file.FullName,
                                SizeBytes: file.Length,
                                Width: w,
                                Height: h,
                                DHash: dhash,
                                LastModified: new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero),
                                LaplacianSharpness: sharpness));

                            if (analyzed.Count >= maxPhotos)
                            {
                                break;
                            }
                        }
                    }

                    foreach (DirectoryInfo sub in cur.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                    {
                        if ((sub.Attributes & FileAttributes.ReparsePoint) == 0)
                        {
                            stack.Push(sub);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }

        return analyzed;
    }

    private static bool TryAnalyzePhotoMetrics(
        string filePath,
        out ulong dHash,
        out double laplacianSharpness,
        out int width,
        out int height)
    {
        dHash = 0;
        laplacianSharpness = 0.0;
        width = 0;
        height = 0;

        if (!File.Exists(filePath))
        {
            return false;
        }

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        try
        {
            if (ext == ".png" &&
                TrySampleManagedPng(
                    filePath,
                    out byte[] pngLuma72,
                    out byte[] pngFocusLuma,
                    out int pngFocusW,
                    out int pngFocusH,
                    out width,
                    out height))
            {
                dHash = ComputeDHashFrom9x8Luma(pngLuma72);
                laplacianSharpness = ComputeLaplacianSharpness(pngFocusLuma, pngFocusW, pngFocusH);
                return true;
            }

            if (ext == ".bmp" &&
                TrySampleManagedBmp(
                    filePath,
                    out byte[] bmpLuma72,
                    out byte[] bmpFocusLuma,
                    out int bmpFocusW,
                    out int bmpFocusH,
                    out width,
                    out height))
            {
                dHash = ComputeDHashFrom9x8Luma(bmpLuma72);
                laplacianSharpness = ComputeLaplacianSharpness(bmpFocusLuma, bmpFocusW, bmpFocusH);
                return true;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
            {
                if (TrySampleGdiPlusWindows(
                        filePath,
                        out byte[] gdipLuma72,
                        out byte[] gdipFocusLuma,
                        out int gdipFocusW,
                        out int gdipFocusH,
                        out width,
                        out height))
                {
                    dHash = ComputeDHashFrom9x8Luma(gdipLuma72);
                    laplacianSharpness = ComputeLaplacianSharpness(gdipFocusLuma, gdipFocusW, gdipFocusH);
                    return true;
                }
            }
        }
        catch
        {
        }

        return false;
    }

    private static IReadOnlyList<SimilarPhotoCluster> ClusterByHammingDistance(
        IReadOnlyList<PhotoHashEntry> photos,
        int maxDistance)
    {
        List<SimilarPhotoCluster> clusters = [];
        bool[] assigned = new bool[photos.Count];

        for (int i = 0; i < photos.Count; i++)
        {
            if (assigned[i])
            {
                continue;
            }

            List<PhotoHashEntry> members = [photos[i]];
            assigned[i] = true;

            for (int j = i + 1; j < photos.Count; j++)
            {
                if (assigned[j])
                {
                    continue;
                }

                if (ComputeHammingDistance(photos[i].DHash, photos[j].DHash) <= maxDistance)
                {
                    members.Add(photos[j]);
                    assigned[j] = true;
                }
            }

            if (members.Count < 2)
            {
                continue;
            }

            // Best shot to keep: sharpest 2D Laplacian focus score first, then highest pixel count,
            // largest byte size, and earliest modification date.
            List<PhotoHashEntry> ranked = members
                .OrderByDescending(m => Math.Round(m.LaplacianSharpness, 2))
                .ThenByDescending(m => (long)m.Width * m.Height)
                .ThenByDescending(m => m.SizeBytes)
                .ThenBy(m => m.LastModified)
                .ToList();

            PhotoHashEntry keep = ranked[0];
            List<(PhotoHashEntry, int)> others = ranked
                .Skip(1)
                .Select(m => (m, ComputeHammingDistance(keep.DHash, m.DHash)))
                .ToList();

            clusters.Add(new SimilarPhotoCluster(keep, others));
        }

        return clusters;
    }

    private static (int SampleWidth, int SampleHeight) ComputeFocusGridSize(int width, int height)
    {
        if (width <= MaxFocusSampleDimension && height <= MaxFocusSampleDimension)
        {
            return (width, height);
        }

        double scale = Math.Min(
            (double)MaxFocusSampleDimension / width,
            (double)MaxFocusSampleDimension / height);

        int sw = Math.Max(3, (int)Math.Round(width * scale));
        int sh = Math.Max(3, (int)Math.Round(height * scale));
        return (sw, sh);
    }

    private static bool TrySampleManagedPng(
        string path,
        out byte[] luma72,
        out byte[] focusLuma,
        out int focusW,
        out int focusH,
        out int width,
        out int height)
    {
        luma72 = [];
        focusLuma = [];
        focusW = 0;
        focusH = 0;
        width = 0;
        height = 0;

        byte[] raw = File.ReadAllBytes(path);
        ReadOnlySpan<byte> span = raw;
        ReadOnlySpan<byte> sig = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        if (span.Length < 33 || !span[..8].SequenceEqual(sig))
        {
            return false;
        }

        int pos = 8;
        byte bitDepth = 0;
        byte colorType = 0;
        byte interlace = 0;
        using MemoryStream idatCompressed = new();

        while (pos + 12 <= span.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(span.Slice(pos, 4));
            int total = checked((int)len + 12);
            if (pos + total > span.Length)
            {
                return false;
            }

            string type = Encoding.ASCII.GetString(span.Slice(pos + 4, 4));
            ReadOnlySpan<byte> data = span.Slice(pos + 8, (int)len);

            if (type == "IHDR" && data.Length >= 13)
            {
                width = (int)BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(4, 4));
                bitDepth = data[8];
                colorType = data[9];
                interlace = data[12];
            }
            else if (type == "IDAT")
            {
                idatCompressed.Write(data);
            }
            else if (type == "IEND")
            {
                break;
            }

            pos += total;
        }

        // Support standard non-interlaced 8-bit Grayscale (0), RGB (2), Grayscale+Alpha (4), RGBA (6)
        if (width <= 0 || height <= 0 || bitDepth != 8 || interlace != 0 ||
            colorType is not (0 or 2 or 4 or 6) || idatCompressed.Length == 0)
        {
            return false;
        }

        int bpp = colorType switch
        {
            0 => 1,
            4 => 2,
            2 => 3,
            6 => 4,
            _ => 0
        };

        int stride = width * bpp;
        byte[] unfiltered = new byte[height * stride];

        idatCompressed.Position = 0;
        using (ZLibStream zlib = new(idatCompressed, CompressionMode.Decompress, leaveOpen: true))
        {
            byte[] scanline = new byte[1 + stride];

            for (int y = 0; y < height; y++)
            {
                if (!ReadExact(zlib, scanline))
                {
                    return false;
                }

                byte filter = scanline[0];
                int dstRow = y * stride;
                int prevRow = (y - 1) * stride;

                for (int x = 0; x < stride; x++)
                {
                    byte rawByte = scanline[1 + x];
                    int a = x >= bpp ? unfiltered[dstRow + x - bpp] : 0;
                    int b = y > 0 ? unfiltered[prevRow + x] : 0;
                    int c = (x >= bpp && y > 0) ? unfiltered[prevRow + x - bpp] : 0;

                    int recon = filter switch
                    {
                        0 => rawByte,
                        1 => (rawByte + a) & 0xFF,
                        2 => (rawByte + b) & 0xFF,
                        3 => (rawByte + ((a + b) >> 1)) & 0xFF,
                        4 => (rawByte + PaethPredictor(a, b, c)) & 0xFF,
                        _ => rawByte
                    };

                    unfiltered[dstRow + x] = (byte)recon;
                }
            }
        }

        luma72 = new byte[72];
        for (int gy = 0; gy < 8; gy++)
        {
            int sy = Math.Clamp((int)((gy + 0.5) * height / 8.0), 0, height - 1);
            for (int gx = 0; gx < 9; gx++)
            {
                int sx = Math.Clamp((int)((gx + 0.5) * width / 9.0), 0, width - 1);
                int idx = sy * stride + sx * bpp;
                luma72[gy * 9 + gx] = bpp >= 3
                    ? RgbToLuma(unfiltered[idx], unfiltered[idx + 1], unfiltered[idx + 2])
                    : unfiltered[idx];
            }
        }

        (focusW, focusH) = ComputeFocusGridSize(width, height);
        focusLuma = new byte[focusW * focusH];
        for (int fy = 0; fy < focusH; fy++)
        {
            int sy = focusH == height
                ? fy
                : Math.Clamp((int)((fy + 0.5) * height / focusH), 0, height - 1);
            for (int fx = 0; fx < focusW; fx++)
            {
                int sx = focusW == width
                    ? fx
                    : Math.Clamp((int)((fx + 0.5) * width / focusW), 0, width - 1);
                int idx = sy * stride + sx * bpp;
                focusLuma[fy * focusW + fx] = bpp >= 3
                    ? RgbToLuma(unfiltered[idx], unfiltered[idx + 1], unfiltered[idx + 2])
                    : unfiltered[idx];
            }
        }

        return true;
    }

    private static bool TrySampleManagedBmp(
        string path,
        out byte[] luma72,
        out byte[] focusLuma,
        out int focusW,
        out int focusH,
        out int width,
        out int height)
    {
        luma72 = [];
        focusLuma = [];
        focusW = 0;
        focusH = 0;
        width = 0;
        height = 0;

        byte[] raw = File.ReadAllBytes(path);
        if (raw.Length < 54 || raw[0] != 'B' || raw[1] != 'M')
        {
            return false;
        }

        int pixelOffset = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(10, 4));
        width = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(18, 4));
        int rawHeight = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(22, 4));
        ushort bppBits = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(28, 2));
        uint compression = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(30, 4));

        bool bottomUp = rawHeight > 0;
        height = Math.Abs(rawHeight);
        if (width <= 0 || height <= 0 || compression != 0 || (bppBits != 24 && bppBits != 32))
        {
            return false;
        }

        int bytesPerPixel = bppBits / 8;
        int rowStride = ((width * bytesPerPixel + 3) / 4) * 4;
        if (pixelOffset + rowStride * height > raw.Length)
        {
            return false;
        }

        luma72 = new byte[72];
        for (int gy = 0; gy < 8; gy++)
        {
            int sy = Math.Clamp((int)((gy + 0.5) * height / 8.0), 0, height - 1);
            int fileRow = bottomUp ? (height - 1 - sy) : sy;
            for (int gx = 0; gx < 9; gx++)
            {
                int sx = Math.Clamp((int)((gx + 0.5) * width / 9.0), 0, width - 1);
                int p = pixelOffset + fileRow * rowStride + sx * bytesPerPixel;
                luma72[gy * 9 + gx] = RgbToLuma(raw[p + 2], raw[p + 1], raw[p]);
            }
        }

        (focusW, focusH) = ComputeFocusGridSize(width, height);
        focusLuma = new byte[focusW * focusH];
        for (int fy = 0; fy < focusH; fy++)
        {
            int sy = focusH == height
                ? fy
                : Math.Clamp((int)((fy + 0.5) * height / focusH), 0, height - 1);
            int fileRow = bottomUp ? (height - 1 - sy) : sy;
            for (int fx = 0; fx < focusW; fx++)
            {
                int sx = focusW == width
                    ? fx
                    : Math.Clamp((int)((fx + 0.5) * width / focusW), 0, width - 1);
                int p = pixelOffset + fileRow * rowStride + sx * bytesPerPixel;
                focusLuma[fy * focusW + fx] = RgbToLuma(raw[p + 2], raw[p + 1], raw[p]);
            }
        }

        return true;
    }

    private static bool TrySampleGdiPlusWindows(
        string path,
        out byte[] luma72,
        out byte[] focusLuma,
        out int focusW,
        out int focusH,
        out int width,
        out int height)
    {
        luma72 = [];
        focusLuma = [];
        focusW = 0;
        focusH = 0;
        width = 0;
        height = 0;

        EnsureGdiPlusInitialized();

        if (GdipCreateBitmapFromFile(path, out IntPtr bmp) != 0 || bmp == IntPtr.Zero)
        {
            return false;
        }

        IntPtr thumb9x8 = IntPtr.Zero;
        IntPtr thumbFocus = IntPtr.Zero;
        try
        {
            if (GdipGetImageWidth(bmp, out uint w) != 0 || GdipGetImageHeight(bmp, out uint h) != 0 || w == 0 || h == 0)
            {
                return false;
            }

            width = (int)w;
            height = (int)h;

            if (GdipGetImageThumbnail(bmp, 9, 8, out thumb9x8, IntPtr.Zero, IntPtr.Zero) != 0 || thumb9x8 == IntPtr.Zero)
            {
                return false;
            }

            luma72 = new byte[72];
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 9; x++)
                {
                    if (GdipBitmapGetPixel(thumb9x8, x, y, out int argb) != 0)
                    {
                        return false;
                    }

                    byte r = (byte)((argb >> 16) & 0xFF);
                    byte g = (byte)((argb >> 8) & 0xFF);
                    byte b = (byte)(argb & 0xFF);
                    luma72[y * 9 + x] = RgbToLuma(r, g, b);
                }
            }

            (focusW, focusH) = ComputeFocusGridSize(width, height);
            IntPtr focusSource = (focusW == width && focusH == height) ? bmp : IntPtr.Zero;
            if (focusSource == IntPtr.Zero)
            {
                if (GdipGetImageThumbnail(bmp, (uint)focusW, (uint)focusH, out thumbFocus, IntPtr.Zero, IntPtr.Zero) == 0 &&
                    thumbFocus != IntPtr.Zero)
                {
                    focusSource = thumbFocus;
                }
                else
                {
                    focusW = 9;
                    focusH = 8;
                    focusLuma = (byte[])luma72.Clone();
                    return true;
                }
            }

            focusLuma = new byte[focusW * focusH];
            for (int y = 0; y < focusH; y++)
            {
                for (int x = 0; x < focusW; x++)
                {
                    if (GdipBitmapGetPixel(focusSource, x, y, out int argb) != 0)
                    {
                        return false;
                    }

                    byte r = (byte)((argb >> 16) & 0xFF);
                    byte g = (byte)((argb >> 8) & 0xFF);
                    byte b = (byte)(argb & 0xFF);
                    focusLuma[y * focusW + x] = RgbToLuma(r, g, b);
                }
            }

            return true;
        }
        finally
        {
            if (thumbFocus != IntPtr.Zero)
            {
                GdipDisposeImage(thumbFocus);
            }
            if (thumb9x8 != IntPtr.Zero)
            {
                GdipDisposeImage(thumb9x8);
            }
            GdipDisposeImage(bmp);
        }
    }

    private static void EnsureGdiPlusInitialized()
    {
        if (_gdipInitialized)
        {
            return;
        }

        lock (GdipInitLock)
        {
            if (_gdipInitialized)
            {
                return;
            }

            GdiplusStartupInput input = new() { GdiplusVersion = 1 };
            if (GdiplusStartup(out _, ref input, IntPtr.Zero) == 0)
            {
                _gdipInitialized = true;
            }
        }
    }

    private static bool ReadExact(Stream stream, Span<byte> buffer)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int n = stream.Read(buffer[offset..]);
            if (n <= 0)
            {
                return false;
            }
            offset += n;
        }
        return true;
    }

    private static int PaethPredictor(int a, int b, int c)
    {
        int p = a + b - c;
        int pa = Math.Abs(p - a);
        int pb = Math.Abs(p - b);
        int pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        if (pb <= pc) return b;
        return c;
    }

    private static byte RgbToLuma(byte r, byte g, byte b) =>
        (byte)Math.Clamp((r * 77 + g * 150 + b * 29) >> 8, 0, 255);
}
