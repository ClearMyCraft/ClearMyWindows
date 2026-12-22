namespace ClearMyWindows.Core.Utilities;

public sealed class EnvironmentPaths
{
    public string UserProfile { get; init; }
    public string LocalAppData { get; init; }
    public string RoamingAppData { get; init; }
    public string TempPath { get; init; }
    public string WindowsDir { get; init; }
    public string ProgramData { get; init; }
    public string Downloads { get; init; }

    public EnvironmentPaths(
        string? userProfile = null,
        string? localAppData = null,
        string? roamingAppData = null,
        string? tempPath = null,
        string? windowsDir = null,
        string? programData = null,
        string? downloads = null)
    {
        string resolvedHome = userProfile
            ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(resolvedHome))
        {
            resolvedHome = Environment.GetEnvironmentVariable("USERPROFILE")
                ?? Environment.GetEnvironmentVariable("HOME")
                ?? Path.GetTempPath();
        }

        UserProfile = resolvedHome;
        LocalAppData = localAppData
            ?? NullIfEmpty(Environment.GetEnvironmentVariable("LOCALAPPDATA"))
            ?? NullIfEmpty(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))
            ?? Path.Combine(UserProfile, "AppData", "Local");
        RoamingAppData = roamingAppData
            ?? NullIfEmpty(Environment.GetEnvironmentVariable("APPDATA"))
            ?? NullIfEmpty(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData))
            ?? Path.Combine(UserProfile, "AppData", "Roaming");
        TempPath = tempPath
            // %TEMP% is often written with short names such as C:\Users\ALEXAN~1. Expand them.
            ?? Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        WindowsDir = windowsDir
            ?? NullIfEmpty(Environment.GetEnvironmentVariable("WINDIR"))
            ?? @"C:\Windows";
        ProgramData = programData
            ?? NullIfEmpty(Environment.GetEnvironmentVariable("ProgramData"))
            ?? @"C:\ProgramData";
        Downloads = downloads
            ?? Path.Combine(UserProfile, "Downloads");
    }

    public static EnvironmentPaths CreateForRoot(string rootDirectory)
    {
        string userProfile = Path.Combine(rootDirectory, "Users", "TestUser");
        string localAppData = Path.Combine(userProfile, "AppData", "Local");
        string roamingAppData = Path.Combine(userProfile, "AppData", "Roaming");
        string tempPath = Path.Combine(localAppData, "Temp");
        string windowsDir = Path.Combine(rootDirectory, "Windows");
        string programData = Path.Combine(rootDirectory, "ProgramData");
        string downloads = Path.Combine(userProfile, "Downloads");

        return new EnvironmentPaths(
            userProfile: userProfile,
            localAppData: localAppData,
            roamingAppData: roamingAppData,
            tempPath: tempPath,
            windowsDir: windowsDir,
            programData: programData,
            downloads: downloads);
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
