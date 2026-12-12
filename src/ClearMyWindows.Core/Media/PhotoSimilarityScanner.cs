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
    DateTimeOffset LastModified);

public sealed record SimilarPhotoCluster(
    PhotoHashEntry BestKeepPhoto,
    IReadOnlyList<(PhotoHashEntry Photo, int HammingDistance)> SimilarPhotos);

/// <summary>
/// Perceptual 64-bit difference-hash (dHash) similar & burst photo cluster finder.
/// Samples a 9x8 luma grid across PNG, BMP, and JPEG (via Windows GDI+ when on Windows
/// plus a cross-platform managed PNG/BMP decoder) and clusters visually near-identical shots
/// within a configurable Hamming distance while keeping the highest-resolution original unselected.
/// </summary>
public sealed class PhotoSimilarityScanner
{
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
        List<PhotoHashEntry> hashed = [];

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

            while (stack.Count > 0 && hashed.Count < maxPhotos)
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

                        if (TryComputeDHash(file.FullName, out ulong dhash, out int w, out int h))
                        {
                            hashed.Add(new PhotoHashEntry(
                                FilePath: file.FullName,
                                SizeBytes: file.Length,
                                Width: w,
                                Height: h,
                                DHash: dhash,
                                LastModified: new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero)));

                            if (hashed.Count >= maxPhotos)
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

        return ClusterByHammingDistance(hashed, _maxHammingDistance);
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
                Subtitle = $"Highest-quality original ({keep.Width}×{keep.Height}) · dHash {keep.DHash:X16}",
                SafetyLevel = CleanupSafetyLevel.OptIn,
                IsSelectedByDefault = false,
                WarningBadge = "Best Shot · Keep",
                SafetyReason = "Highest-resolution photo in burst group is preserved unselected.",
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
                    Subtitle = $"{similarityPct}% perceptual match ({sim.Width}×{sim.Height}, Hamming Δ={dist}) to {Path.GetFileName(keep.FilePath)}",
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
        dHash = 0;
        width = 0;
        height = 0;

        if (!File.Exists(filePath))
        {
            return false;
        }

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        try
        {
            if (ext == ".png" && TrySampleManagedPng9x8(filePath, out byte[] pngLuma, out width, out height))
            {
                dHash = ComputeDHashFrom9x8Luma(pngLuma);
                return true;
            }

            if (ext == ".bmp" && TrySampleManagedBmp9x8(filePath, out byte[] bmpLuma, out width, out height))
            {
                dHash = ComputeDHashFrom9x8Luma(bmpLuma);
                return true;
            }

            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows())
            {
                if (TrySampleGdiPlus9x8Windows(filePath, out byte[] gdipLuma, out width, out height))
                {
                    dHash = ComputeDHashFrom9x8Luma(gdipLuma);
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

            // Best shot to keep: highest pixel count, then largest byte size, then earliest modification date
            List<PhotoHashEntry> ranked = members
                .OrderByDescending(m => (long)m.Width * m.Height)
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

    private static bool TrySampleManagedPng9x8(string path, out byte[] luma72, out int width, out int height)
    {
        luma72 = [];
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
        using ZLibStream zlib = new(idatCompressed, CompressionMode.Decompress);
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

        luma72 = new byte[72];
        for (int gy = 0; gy < 8; gy++)
        {
            int sy = Math.Clamp((int)((gy + 0.5) * height / 8.0), 0, height - 1);
            for (int gx = 0; gx < 9; gx++)
            {
                int sx = Math.Clamp((int)((gx + 0.5) * width / 9.0), 0, width - 1);
                int idx = sy * stride + sx * bpp;
                byte luma = bpp >= 3
                    ? RgbToLuma(unfiltered[idx], unfiltered[idx + 1], unfiltered[idx + 2])
                    : unfiltered[idx];
                luma72[gy * 9 + gx] = luma;
            }
        }

        return true;
    }

    private static bool TrySampleManagedBmp9x8(string path, out byte[] luma72, out int width, out int height)
    {
        luma72 = [];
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

        return true;
    }

    private static bool TrySampleGdiPlus9x8Windows(string path, out byte[] luma72, out int width, out int height)
    {
        luma72 = [];
        width = 0;
        height = 0;

        EnsureGdiPlusInitialized();

        if (GdipCreateBitmapFromFile(path, out IntPtr bmp) != 0 || bmp == IntPtr.Zero)
        {
            return false;
        }

        IntPtr thumb = IntPtr.Zero;
        try
        {
            if (GdipGetImageWidth(bmp, out uint w) != 0 || GdipGetImageHeight(bmp, out uint h) != 0 || w == 0 || h == 0)
            {
                return false;
            }

            width = (int)w;
            height = (int)h;

            if (GdipGetImageThumbnail(bmp, 9, 8, out thumb, IntPtr.Zero, IntPtr.Zero) != 0 || thumb == IntPtr.Zero)
            {
                return false;
            }

            luma72 = new byte[72];
            for (int y = 0; y < 8; y++)
            {
                for (int x = 0; x < 9; x++)
                {
                    if (GdipBitmapGetPixel(thumb, x, y, out int argb) != 0)
                    {
                        return false;
                    }

                    byte r = (byte)((argb >> 16) & 0xFF);
                    byte g = (byte)((argb >> 8) & 0xFF);
                    byte b = (byte)(argb & 0xFF);
                    luma72[y * 9 + x] = RgbToLuma(r, g, b);
                }
            }

            return true;
        }
        finally
        {
            if (thumb != IntPtr.Zero)
            {
                GdipDisposeImage(thumb);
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
