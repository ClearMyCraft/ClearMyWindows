using ClearMyWindows.Core.Hygiene;

namespace ClearMyWindows.Core.Integration;

/// <summary>
/// Strictly opt-in HKCU-only Windows Explorer folder context-menu integration
/// ("Scan Folder with ClearMyWindows"). Requires zero administrator privileges
/// and deletes its subkey cleanly when turned off so no ghost entries ever remain.
/// </summary>
public sealed class ExplorerIntegrationManager
{
    public const string MenuSubKeyPath = @"Software\Classes\Directory\shell\ClearMyWindows";
    public const string CommandSubKeyPath = @"Software\Classes\Directory\shell\ClearMyWindows\command";

    private readonly IUserRegistryBackend _registry;

    public ExplorerIntegrationManager(IUserRegistryBackend? registryBackend = null)
    {
        _registry = registryBackend ?? new WindowsHkcuRegistryBackend();
    }

    public bool IsEnabled()
    {
        string? cmd = _registry.GetDefaultString(CommandSubKeyPath);
        return !string.IsNullOrWhiteSpace(cmd);
    }

    public bool SetEnabled(bool enable, string executablePath, bool isDemoMode = false)
    {
        if (isDemoMode)
        {
            return true;
        }

        if (enable)
        {
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                return false;
            }

            string fullExe = Path.GetFullPath(executablePath);
            _registry.SetString(MenuSubKeyPath, "MUIVerb", "Scan Folder with ClearMyWindows");
            _registry.SetString(MenuSubKeyPath, "Icon", $"\"{fullExe}\",0");
            _registry.SetString(CommandSubKeyPath, string.Empty, $"\"{fullExe}\" --space-lens \"%V\"");
            return true;
        }

        _registry.DeleteSubKeyTree(MenuSubKeyPath);
        return true;
    }
}
