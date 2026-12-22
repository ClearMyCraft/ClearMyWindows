using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using ClearMyWindows.Core.Cleaning;
using ClearMyWindows.Core.Models;

namespace ClearMyWindows.Core.Privacy;

/// <summary>
/// 100% local offline metadata scrubber for:
/// - JPEG (.jpg / .jpeg): strips APP1 (EXIF, GPS, XMP), APP12, APP13 (IPTC), and COM segments losslessly without re-encoding pixels
/// - PNG (.png): strips eXIf, tEXt, iTXt, zTXt, and tIME chunks losslessly
/// - WebP (.webp): strips EXIF and XMP RIFF chunks and clears VP8X metadata flags
/// - Office OpenXML (.docx / .xlsx / .pptx): scrubs author, lastModifiedBy, company, manager, comments, and revision in docProps/core.xml & app.xml
/// </summary>
public sealed class PrivacyScrubber
{
    private static readonly ReadOnlyMemory<byte> PngSignature =
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    private static readonly HashSet<string> StripPngChunkTypes = new(StringComparer.Ordinal)
    {
        "eXIf",
        "tEXt",
        "iTXt",
        "zTXt",
        "tIME"
    };

    private static readonly HashSet<string> ScrubCoreXmlElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "creator",
        "lastModifiedBy",
        "description",
        "subject",
        "keywords",
        "category"
    };

    private static readonly HashSet<string> ScrubAppXmlElements = new(StringComparer.OrdinalIgnoreCase)
    {
        "Company",
        "Manager",
        "HyperlinkBase"
    };

    private readonly RecycleBinCleaner? _recycleBinCleaner;

    public PrivacyScrubber(RecycleBinCleaner? recycleBinCleaner = null)
    {
        _recycleBinCleaner = recycleBinCleaner;
    }

    public MetadataScrubFileResult ScrubFile(
        string sourceFilePath,
        string? explicitOutputPath = null,
        bool replaceInPlaceViaRecycleBin = false)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
        {
            return new MetadataScrubFileResult
            {
                SourcePath = sourceFilePath ?? string.Empty,
                OutputPath = string.Empty,
                Format = "Unknown",
                Succeeded = false,
                Summary = "Source file does not exist."
            };
        }

        string ext = Path.GetExtension(sourceFilePath).ToLowerInvariant();
        string targetPath = explicitOutputPath
            ?? (replaceInPlaceViaRecycleBin
                ? sourceFilePath
                : BuildCleanCopyPath(sourceFilePath));

        try
        {
            return ext switch
            {
                ".jpg" or ".jpeg" => ScrubBinaryImage(sourceFilePath, targetPath, "JPEG", ScrubJpegBytes, replaceInPlaceViaRecycleBin),
                ".png" => ScrubBinaryImage(sourceFilePath, targetPath, "PNG", ScrubPngBytes, replaceInPlaceViaRecycleBin),
                ".webp" => ScrubBinaryImage(sourceFilePath, targetPath, "WebP", ScrubWebpBytes, replaceInPlaceViaRecycleBin),
                ".docx" or ".xlsx" or ".pptx" => ScrubOpenXmlDocument(sourceFilePath, targetPath, ext.TrimStart('.').ToUpperInvariant(), replaceInPlaceViaRecycleBin),
                _ => new MetadataScrubFileResult
                {
                    SourcePath = sourceFilePath,
                    OutputPath = string.Empty,
                    Format = ext,
                    Succeeded = false,
                    Summary = $"Unsupported file format '{ext}'. Supported: .jpg, .jpeg, .png, .webp, .docx, .xlsx, .pptx."
                }
            };
        }
        catch (Exception ex)
        {
            return new MetadataScrubFileResult
            {
                SourcePath = sourceFilePath,
                OutputPath = targetPath,
                Format = ext,
                Succeeded = false,
                Summary = $"Scrub failed: {ex.Message}"
            };
        }
    }

    public static (byte[] CleanBytes, int StrippedSegments) ScrubJpegBytes(ReadOnlySpan<byte> input)
    {
        if (input.Length < 4 || input[0] != 0xFF || input[1] != 0xD8)
        {
            throw new InvalidDataException("Not a valid JPEG SOI stream.");
        }

        using MemoryStream output = new(input.Length);
        output.WriteByte(0xFF);
        output.WriteByte(0xD8);

        int pos = 2;
        int stripped = 0;

        while (pos < input.Length)
        {
            if (input[pos] != 0xFF)
            {
                // Reached raw trailing data unexpectedly; preserve remainder verbatim
                output.Write(input[pos..]);
                break;
            }

            // Skip repeated 0xFF fill padding bytes
            while (pos < input.Length && input[pos] == 0xFF)
            {
                pos++;
            }

            if (pos >= input.Length)
            {
                break;
            }

            byte marker = input[pos++];

            // EOI (End of Image)
            if (marker == 0xD9)
            {
                output.WriteByte(0xFF);
                output.WriteByte(0xD9);
                break;
            }

            // Standalone markers without payload length (TEM 0x01, RST0..RST7 0xD0..0xD7, SOI 0xD8)
            if (marker == 0x01 || marker == 0xD8 || (marker >= 0xD0 && marker <= 0xD7))
            {
                output.WriteByte(0xFF);
                output.WriteByte(marker);
                continue;
            }

            if (pos + 2 > input.Length)
            {
                throw new InvalidDataException("Truncated JPEG segment header.");
            }

            ushort segmentLength = BinaryPrimitives.ReadUInt16BigEndian(input.Slice(pos, 2));
            if (segmentLength < 2 || pos + segmentLength > input.Length)
            {
                throw new InvalidDataException("Invalid JPEG segment length.");
            }

            // SOS (Start of Scan, 0xDA): write SOS header + remainder of compressed entropy-coded image stream verbatim
            if (marker == 0xDA)
            {
                output.WriteByte(0xFF);
                output.WriteByte(marker);
                output.Write(input[pos..]);
                break;
            }

            // Strip APP1 (0xE1: EXIF / GPS / XMP), APP12 (0xEC), APP13 (0xED: IPTC), and COM (0xFE: comments)
            bool shouldStrip = marker is 0xE1 or 0xEC or 0xED or 0xFE;
            if (shouldStrip)
            {
                stripped++;
            }
            else
            {
                output.WriteByte(0xFF);
                output.WriteByte(marker);
                output.Write(input.Slice(pos, segmentLength));
            }

            pos += segmentLength;
        }

        return (output.ToArray(), stripped);
    }

    public static (byte[] CleanBytes, int StrippedChunks) ScrubPngBytes(ReadOnlySpan<byte> input)
    {
        ReadOnlySpan<byte> sig = PngSignature.Span;
        if (input.Length < 8 || !input[..8].SequenceEqual(sig))
        {
            throw new InvalidDataException("Not a valid PNG file.");
        }

        using MemoryStream output = new(input.Length);
        output.Write(sig);

        int pos = 8;
        int stripped = 0;

        while (pos + 12 <= input.Length)
        {
            uint dataLen = BinaryPrimitives.ReadUInt32BigEndian(input.Slice(pos, 4));
            int totalChunkBytes = checked((int)dataLen + 12);
            if (pos + totalChunkBytes > input.Length)
            {
                throw new InvalidDataException("Truncated PNG chunk.");
            }

            string chunkType = Encoding.ASCII.GetString(input.Slice(pos + 4, 4));
            if (StripPngChunkTypes.Contains(chunkType))
            {
                stripped++;
            }
            else
            {
                output.Write(input.Slice(pos, totalChunkBytes));
            }

            pos += totalChunkBytes;
            if (chunkType == "IEND")
            {
                break;
            }
        }

        return (output.ToArray(), stripped);
    }

    public static (byte[] CleanBytes, int StrippedChunks) ScrubWebpBytes(ReadOnlySpan<byte> input)
    {
        if (input.Length < 12 ||
            Encoding.ASCII.GetString(input[..4]) != "RIFF" ||
            Encoding.ASCII.GetString(input.Slice(8, 4)) != "WEBP")
        {
            throw new InvalidDataException("Not a valid RIFF WEBP image.");
        }

        using MemoryStream output = new(input.Length);
        output.Write(input[..12]); // RIFF + placeholder size + WEBP

        int pos = 12;
        int stripped = 0;

        while (pos + 8 <= input.Length)
        {
            string fourCc = Encoding.ASCII.GetString(input.Slice(pos, 4));
            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(input.Slice(pos + 4, 4));
            int paddedPayload = checked((int)chunkSize + ((chunkSize & 1) == 1 ? 1 : 0));

            if (pos + 8 + paddedPayload > input.Length)
            {
                break;
            }

            if (fourCc is "EXIF" or "XMP ")
            {
                stripped++;
            }
            else if (fourCc == "VP8X" && chunkSize >= 10)
            {
                byte[] vp8xChunk = input.Slice(pos, 8 + paddedPayload).ToArray();
                // Clear EXIF (0x08) and XMP (0x04) feature flags in VP8X header byte 0 (offset 8)
                vp8xChunk[8] = (byte)(vp8xChunk[8] & ~(0x08 | 0x04));
                output.Write(vp8xChunk);
            }
            else
            {
                output.Write(input.Slice(pos, 8 + paddedPayload));
            }

            pos += 8 + paddedPayload;
        }

        byte[] finalBytes = output.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(finalBytes.AsSpan(4, 4), (uint)(finalBytes.Length - 8));
        return (finalBytes, stripped);
    }

    private MetadataScrubFileResult ScrubBinaryImage(
        string sourcePath,
        string targetPath,
        string formatName,
        ScrubBytesDelegate scrubber,
        bool replaceInPlace)
    {
        byte[] raw = File.ReadAllBytes(sourcePath);
        (byte[] cleanBytes, int strippedCount) = scrubber(raw);

        CommitOutputBytes(sourcePath, targetPath, cleanBytes, replaceInPlace);

        return new MetadataScrubFileResult
        {
            SourcePath = sourcePath,
            OutputPath = targetPath,
            Format = formatName,
            Succeeded = true,
            StrippedFieldsCount = strippedCount,
            Summary = strippedCount > 0
                ? $"Stripped {strippedCount} EXIF/GPS/XMP metadata block(s) from {Path.GetFileName(sourcePath)}."
                : $"Verified {Path.GetFileName(sourcePath)} is clean (0 metadata segments found)."
        };
    }

    private MetadataScrubFileResult ScrubOpenXmlDocument(
        string sourcePath,
        string targetPath,
        string formatName,
        bool replaceInPlace)
    {
        string tempWorkingZip = Path.Combine(Path.GetTempPath(), $"cmw_openxml_{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(sourcePath, tempWorkingZip, overwrite: true);
            int scrubbedFields = 0;

            using (FileStream zipStream = new(tempWorkingZip, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (ZipArchive archive = new(zipStream, ZipArchiveMode.Update))
            {
                scrubbedFields += ScrubXmlEntryInArchive(archive, "docProps/core.xml", isCoreProps: true);
                scrubbedFields += ScrubXmlEntryInArchive(archive, "docProps/app.xml", isCoreProps: false);

                ZipArchiveEntry? customProps = archive.GetEntry("docProps/custom.xml");
                if (customProps is not null)
                {
                    customProps.Delete();
                    scrubbedFields++;
                }
            }

            byte[] cleanZipBytes = File.ReadAllBytes(tempWorkingZip);
            CommitOutputBytes(sourcePath, targetPath, cleanZipBytes, replaceInPlace);

            return new MetadataScrubFileResult
            {
                SourcePath = sourcePath,
                OutputPath = targetPath,
                Format = formatName,
                Succeeded = true,
                StrippedFieldsCount = scrubbedFields,
                Summary = scrubbedFields > 0
                    ? $"Scrubbed {scrubbedFields} author/company/revision metadata field(s) in {Path.GetFileName(sourcePath)}."
                    : $"No personal author/company fields present in {Path.GetFileName(sourcePath)}."
            };
        }
        finally
        {
            try
            {
                if (File.Exists(tempWorkingZip))
                {
                    File.Delete(tempWorkingZip);
                }
            }
            catch
            {
            }
        }
    }

    private static int ScrubXmlEntryInArchive(ZipArchive archive, string entryPath, bool isCoreProps)
    {
        ZipArchiveEntry? entry = archive.GetEntry(entryPath);
        if (entry is null)
        {
            return 0;
        }

        XDocument doc;
        using (Stream readStream = entry.Open())
        {
            doc = XDocument.Load(readStream);
        }

        if (doc.Root is null)
        {
            return 0;
        }

        int modified = 0;
        foreach (XElement elem in doc.Root.Elements())
        {
            string localName = elem.Name.LocalName;
            if (isCoreProps)
            {
                if (ScrubCoreXmlElements.Contains(localName) && !string.IsNullOrEmpty(elem.Value))
                {
                    elem.Value = string.Empty;
                    modified++;
                }
                else if (localName.Equals("revision", StringComparison.OrdinalIgnoreCase) && elem.Value != "1")
                {
                    elem.Value = "1";
                    modified++;
                }
            }
            else
            {
                if (ScrubAppXmlElements.Contains(localName) && !string.IsNullOrEmpty(elem.Value))
                {
                    elem.Value = string.Empty;
                    modified++;
                }
            }
        }

        if (modified > 0)
        {
            entry.Delete();
            ZipArchiveEntry replacement = archive.CreateEntry(entryPath, CompressionLevel.Optimal);
            using Stream writeStream = replacement.Open();
            doc.Save(writeStream);
        }

        return modified;
    }

    private void CommitOutputBytes(string sourcePath, string targetPath, byte[] cleanBytes, bool replaceInPlace)
    {
        string? dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        if (replaceInPlace && string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase))
        {
            if (_recycleBinCleaner is not null)
            {
                ScanItem backupTarget = new()
                {
                    Id = "privacy-orig",
                    Title = Path.GetFileName(sourcePath),
                    Path = sourcePath,
                    SizeBytes = new FileInfo(sourcePath).Length,
                    CategoryKey = "privacy"
                };
                if (_recycleBinCleaner.CleanItems([backupTarget], sendToRecycleBin: true).CleanedItems.Count == 0)
                {
                    throw new IOException("The original could not be moved to the Recycle Bin, so it was left as it is.");
                }
            }
        }

        File.WriteAllBytes(targetPath, cleanBytes);
    }

    public static string BuildCleanCopyPath(string originalPath)
    {
        string dir = Path.GetDirectoryName(originalPath) ?? string.Empty;
        string stem = Path.GetFileNameWithoutExtension(originalPath);
        string ext = Path.GetExtension(originalPath);
        return Path.Combine(dir, $"{stem}.clean{ext}");
    }

    private delegate (byte[] CleanBytes, int StrippedCount) ScrubBytesDelegate(ReadOnlySpan<byte> input);
}
