namespace ClearMyWindows.Core.Utilities;

/// <summary>
/// Full paths of the programs this app starts. Windows looks for a bare name such as
/// "powershell.exe" next to our own executable first. This app is portable and often runs from
/// Downloads, sometimes as administrator, so a planted file there must never be picked up.
/// </summary>
public static class SystemTools
{
    public static string InSystem32(string fileName) =>
        Path.Combine(Environment.SystemDirectory, fileName);

    public static string PowerShell =>
        InSystem32(Path.Combine("WindowsPowerShell", "v1.0", "powershell.exe"));

    public static string Explorer =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <summary>The per-user alias that the Store creates, or a machine-wide winget on PATH.</summary>
    public static string? Winget
    {
        get
        {
            string aliases = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps");
            string alias = Path.Combine(aliases, "winget.exe");
            return File.Exists(alias) ? alias : FindOnPath("winget.exe");
        }
    }

    public static string? Git => FindOnPath(OperatingSystem.IsWindows() ? "git.exe" : "git");

    /// <summary>Searches only the absolute folders in PATH, never the current or application folder.</summary>
    public static string? FindOnPath(string fileName, string? pathVariable = null)
    {
        string path = pathVariable ?? Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (string entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string folder = entry.Trim('"');
            if (!Path.IsPathFullyQualified(folder))
            {
                continue;
            }

            string candidate = Path.Combine(folder, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}
