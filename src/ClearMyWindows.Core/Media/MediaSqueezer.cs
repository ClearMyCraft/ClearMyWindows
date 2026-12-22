using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using ClearMyWindows.Core.Cleaning;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Privacy;

namespace ClearMyWindows.Core.Media;

public sealed record MediaSqueezeResult(
    string FilePath,
    bool Succeeded,
    long OriginalBytes,
    long SqueezedBytes,
    long SavedBytes,
    string Message);

/// <summary>
/// Local offline JPEG & PNG media squeezer:
/// - PNG: strips metadata chunks and recompresses IDAT deflate stream at SmallestSize with valid IEEE 802.3 CRC-32.
/// - JPEG: strips bloated EXIF/XMP/IPTC metadata and re-encodes via Windows GDI+ JPEG quality encoder (when on Windows).
/// Never overwrites a file unless the squeezed output is strictly smaller, and moves the original safely
/// to the Windows Recycle Bin first via RecycleBinCleaner.
/// </summary>
public sealed class MediaSqueezer
{
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    private static readonly Guid JpegEncoderClsid = new("557CF401-1A04-11D3-9A73-0000F81EF32E");
    private static readonly Guid EncoderQualityGuid = new("1D5BE4B5-FA4A-452D-9CDD-5DB35105E7EB");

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

    [StructLayout(LayoutKind.Sequential)]
    private struct EncoderParameter
    {
        public Guid Guid;
        public uint NumberOfValues;
        public uint Type; // EncoderParameterValueTypeLong = 4
        public IntPtr Value;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EncoderParameters
    {
        public uint Count;
        public EncoderParameter Parameter;
    }

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdiplusStartup(out IntPtr token, ref GdiplusStartupInput input, IntPtr output);

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GdipCreateBitmapFromFile(string filename, out IntPtr bitmap);

    [DllImport("gdiplus.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GdipSaveImageToFile(IntPtr image, string filename, ref Guid clsidEncoder, ref EncoderParameters encoderParams);

    [DllImport("gdiplus.dll", ExactSpelling = true)]
    private static extern int GdipDisposeImage(IntPtr image);

    private readonly RecycleBinCleaner _recycleBinCleaner;

    public MediaSqueezer(RecycleBinCleaner? recycleBinCleaner = null)
    {
        _recycleBinCleaner = recycleBinCleaner ?? new RecycleBinCleaner();
    }

    public MediaSqueezeResult SqueezeImageFile(
        string filePath,
        int jpegQuality = 82,
        bool sendOriginalToRecycleBin = true)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new MediaSqueezeResult(filePath ?? string.Empty, false, 0, 0, 0, "File does not exist.");
        }

        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        byte[] original = File.ReadAllBytes(filePath);
        long origLen = original.LongLength;

        try
        {
            byte[]? candidate = ext switch
            {
                ".png" => RecompressPngLossless(original),
                ".jpg" or ".jpeg" => SqueezeJpeg(filePath, original, Math.Clamp(jpegQuality, 50, 95)),
                _ => null
            };

            if (candidate is null)
            {
                return new MediaSqueezeResult(filePath, false, origLen, origLen, 0, $"Unsupported media extension '{ext}'.");
            }

            if (candidate.LongLength >= origLen)
            {
                return new MediaSqueezeResult(filePath, true, origLen, origLen, 0, "Image is already optimally compressed.");
            }

            // The smaller copy is complete on disk before the original moves anywhere.
            string temporaryPath = filePath + ".squeezing";
            File.WriteAllBytes(temporaryPath, candidate);
            File.SetLastWriteTimeUtc(temporaryPath, File.GetLastWriteTimeUtc(filePath));
            if (OperatingSystem.IsWindows())
            {
                File.SetCreationTimeUtc(temporaryPath, File.GetCreationTimeUtc(filePath));
            }

            if (sendOriginalToRecycleBin)
            {
                ScanItem backupItem = new()
                {
                    Id = "squeeze-orig",
                    Title = Path.GetFileName(filePath),
                    Path = filePath,
                    SizeBytes = origLen,
                    CategoryKey = "media-squeeze",
                    SafetyReason = "Original uncompressed photo backed up to Recycle Bin before writing squeezed file."
                };
                if (_recycleBinCleaner.CleanItems([backupItem], sendToRecycleBin: true).CleanedItems.Count == 0)
                {
                    File.Delete(temporaryPath);
                    return new MediaSqueezeResult(filePath, false, origLen, origLen, 0, "The original could not be moved to the Recycle Bin, so it was left as it is.");
                }
            }

            File.Move(temporaryPath, filePath, overwrite: true);
            long saved = origLen - candidate.LongLength;
            return new MediaSqueezeResult(
                filePath,
                true,
                origLen,
                candidate.LongLength,
                saved,
                $"Saved {Utilities.ByteFormatter.Format(saved)} on {Path.GetFileName(filePath)}.");
        }
        catch (Exception ex)
        {
            return new MediaSqueezeResult(filePath, false, origLen, origLen, 0, $"Media squeeze error: {ex.Message}");
        }
    }

    public static byte[] RecompressPngLossless(ReadOnlySpan<byte> rawPng)
    {
        (byte[] metadataStripped, _) = PrivacyScrubber.ScrubPngBytes(rawPng);
        ReadOnlySpan<byte> span = metadataStripped;

        using MemoryStream idatConcat = new();
        List<(string Type, byte[] Data)> beforeIdat = [];
        List<(string Type, byte[] Data)> afterIdat = [];
        bool seenIdat = false;

        int pos = 8;
        while (pos + 12 <= span.Length)
        {
            uint len = BinaryPrimitives.ReadUInt32BigEndian(span.Slice(pos, 4));
            int total = checked((int)len + 12);
            if (pos + total > span.Length)
            {
                return metadataStripped;
            }

            string type = Encoding.ASCII.GetString(span.Slice(pos + 4, 4));
            byte[] data = span.Slice(pos + 8, (int)len).ToArray();

            if (type == "IDAT")
            {
                seenIdat = true;
                idatConcat.Write(data);
            }
            else if (!seenIdat)
            {
                beforeIdat.Add((type, data));
            }
            else
            {
                afterIdat.Add((type, data));
            }

            pos += total;
            if (type == "IEND")
            {
                break;
            }
        }

        long originalIdatLength = idatConcat.Length;
        if (originalIdatLength == 0)
        {
            return metadataStripped;
        }

        // Decompress raw PNG scanlines and recompress at SmallestSize
        byte[] rawScanlines;
        idatConcat.Position = 0;
        using (ZLibStream decomp = new(idatConcat, CompressionMode.Decompress, leaveOpen: true))
        using (MemoryStream decompOut = new())
        {
            decomp.CopyTo(decompOut);
            rawScanlines = decompOut.ToArray();
        }

        byte[] recompressedIdat;
        using (MemoryStream compOut = new())
        {
            using (ZLibStream comp = new(compOut, CompressionLevel.SmallestSize, leaveOpen: true))
            {
                comp.Write(rawScanlines);
            }
            recompressedIdat = compOut.ToArray();
        }

        if (recompressedIdat.Length >= originalIdatLength)
        {
            return metadataStripped;
        }

        using MemoryStream finalPng = new();
        finalPng.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        foreach ((string type, byte[] data) in beforeIdat)
        {
            WriteValidPngChunk(finalPng, type, data);
        }
        WriteValidPngChunk(finalPng, "IDAT", recompressedIdat);
        foreach ((string type, byte[] data) in afterIdat)
        {
            WriteValidPngChunk(finalPng, type, data);
        }

        return finalPng.ToArray();
    }

    private static byte[] SqueezeJpeg(string sourcePath, byte[] originalBytes, int quality)
    {
        (byte[] stripped, _) = PrivacyScrubber.ScrubJpegBytes(originalBytes);

        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) || !OperatingSystem.IsWindows())
        {
            return stripped;
        }

        string tempOut = Path.Combine(Path.GetTempPath(), $"cmw_squeeze_{Guid.NewGuid():N}.jpg");
        IntPtr bmp = IntPtr.Zero;
        IntPtr qualityPtr = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            GdiplusStartupInput input = new() { GdiplusVersion = 1 };
            GdiplusStartup(out _, ref input, IntPtr.Zero);

            if (GdipCreateBitmapFromFile(sourcePath, out bmp) != 0 || bmp == IntPtr.Zero)
            {
                return stripped;
            }

            Marshal.WriteInt32(qualityPtr, quality);
            EncoderParameters encParams = new()
            {
                Count = 1,
                Parameter = new EncoderParameter
                {
                    Guid = EncoderQualityGuid,
                    NumberOfValues = 1,
                    Type = 4, // EncoderParameterValueTypeLong
                    Value = qualityPtr
                }
            };

            Guid clsid = JpegEncoderClsid;
            if (GdipSaveImageToFile(bmp, tempOut, ref clsid, ref encParams) == 0 && File.Exists(tempOut))
            {
                byte[] reencoded = File.ReadAllBytes(tempOut);
                return reencoded.Length < stripped.Length ? reencoded : stripped;
            }

            return stripped;
        }
        finally
        {
            Marshal.FreeHGlobal(qualityPtr);
            if (bmp != IntPtr.Zero)
            {
                GdipDisposeImage(bmp);
            }
            try
            {
                if (File.Exists(tempOut))
                {
                    File.Delete(tempOut);
                }
            }
            catch
            {
            }
        }
    }

    private static void WriteValidPngChunk(Stream output, string typeAscii, ReadOnlySpan<byte> payload)
    {
        Span<byte> lenBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBuf, (uint)payload.Length);
        output.Write(lenBuf);

        byte[] typeBytes = Encoding.ASCII.GetBytes(typeAscii);
        output.Write(typeBytes);
        output.Write(payload);

        uint crc = ComputePngCrc32(typeBytes, payload);
        Span<byte> crcBuf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBuf, crc);
        output.Write(crcBuf);
    }

    private static uint ComputePngCrc32(ReadOnlySpan<byte> typeBytes, ReadOnlySpan<byte> payload)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in typeBytes)
        {
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        foreach (byte b in payload)
        {
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrc32Table()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? (0xEDB88320u ^ (c >> 1)) : (c >> 1);
            }
            table[n] = c;
        }
        return table;
    }
}
