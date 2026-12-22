namespace ClearMyWindows.Tests;

internal sealed class TempTestSandbox : IDisposable
{
    public string RootPath { get; }

    public TempTestSandbox()
    {
        RootPath = Path.Combine(
            Path.GetTempPath(),
            "ClearMyWindowsTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(RootPath);
    }

    public string CreateFile(string relativePath, byte[] content, DateTime? timestampUtc = null)
    {
        // Tests spell paths the Windows way; this keeps them runnable on macOS and Linux too.
        string fullPath = Path.Combine(RootPath, relativePath.Replace('\\', Path.DirectorySeparatorChar));
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllBytes(fullPath, content);
        if (timestampUtc.HasValue)
        {
            File.SetCreationTimeUtc(fullPath, timestampUtc.Value);
            File.SetLastWriteTimeUtc(fullPath, timestampUtc.Value);
        }

        return fullPath;
    }

    public string CreateSizedFile(string relativePath, int sizeBytes, byte fillByte = 0x5A, DateTime? timestampUtc = null)
    {
        byte[] buffer = new byte[sizeBytes];
        Array.Fill(buffer, fillByte);
        return CreateFile(relativePath, buffer, timestampUtc);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(RootPath))
            {
                Directory.Delete(RootPath, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup errors on CI runners
        }
    }
}
