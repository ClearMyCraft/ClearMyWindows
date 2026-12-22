using System.Text.RegularExpressions;

namespace ClearMyWindows.Core.Safety;

/// <summary>
/// Hard safety boundary preventing selection or deletion of critical Windows directories,
/// registry hives, SSH/GPG keys, developer secrets, AI auth tokens, and agent rule files.
/// </summary>
public static partial class SafetyPolicy
{
    private static readonly HashSet<string> ProtectedExactFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "auth.json",
        "oauth-keys.env",
        ".credentials.json",
        "credentials.json",
        ".env",
        ".env.local",
        ".env.development",
        ".env.production",
        ".npmrc",
        ".pypirc",
        ".netrc",
        "id_rsa",
        "id_rsa.pub",
        "id_ed25519",
        "id_ed25519.pub",
        "id_ecdsa",
        "id_dsa",
        "known_hosts",
        "authorized_keys",
        "CLAUDE.md",
        "AGENTS.md",
        "GEMINI.md",
        ".cursorrules",
        ".windsurfrules",
        "NTUSER.DAT",
        "NTUSER.DAT.LOG",
        "NTUSER.DAT.LOG1",
        "NTUSER.DAT.LOG2",
        "UsrClass.dat",
        "pagefile.sys",
        "hiberfil.sys",
        "swapfile.sys",
        "bootmgr",
        "Login Data",
        "Login Data For Account",
        "key4.db",
        "logins.json"
    };

    // Windows is not always on C:, and a second disk can hold an older installation.
    [GeneratedRegex(@"^[a-z]:/(windows/(system32|syswow64|winsxs|boot|systemapps|servicing)|program files( \(x86\))?|recovery|system volume information)(/|$)|^[a-z]:/(windows|users|programdata)$")]
    private static partial Regex SystemTreeRegex();

    /// <summary>Folders many apps and people share. What is inside them can go, the folder cannot.</summary>
    [GeneratedRegex(@"^[a-z]:/(users/[^/]+|users/[^/]+/(desktop|documents|downloads|pictures|music|videos|contacts|favorites|links|saved games|searches|onedrive[^/]*|source|source/repos|appdata|appdata/(local|locallow|roaming)))$")]
    private static partial Regex SharedFolderRegex();

    /// <summary>The same folders where this person moved them, for example Documents on D:.</summary>
    private static readonly HashSet<string> KnownFolders = new[]
        {
            Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.Windows,
        }
        .Select(folder => NormalizeForComparison(Environment.GetFolderPath(folder)))
        .Where(path => path.Length > 0)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] ProtectedUnixTrees = ["/system", "/usr", "/bin", "/sbin", "/etc"];

    private static readonly string[] ProtectedDirectorySegments =
    [
        "/.ssh/",
        "/.gnupg/",
        "/.aws/",
        "/.kube/",
        "/.azure/",
        "/windows/system32/",
        "/windows/syswow64/",
        "/windows/winsxs/",
        "/program files/",
        "/program files (x86)/"
    ];

    private static readonly HashSet<string> ProtectedRegistryHiveNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "SAM",
        "SECURITY",
        "SOFTWARE",
        "SYSTEM",
        "DEFAULT",
        "COMPONENTS",
        "BCD-Template"
    };

    public static string NormalizeForComparison(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        string normalized = path.Trim().Replace('\\', '/');
        while (normalized.Contains("//", StringComparison.Ordinal))
        {
            normalized = normalized.Replace("//", "/", StringComparison.Ordinal);
        }

        // "\\?\C:\..." is the long-path spelling of the same place.
        if (normalized.StartsWith("/?/", StringComparison.Ordinal))
        {
            normalized = normalized[3..];
        }

        if (normalized.Contains("/.", StringComparison.Ordinal))
        {
            normalized = ResolveDotSegments(normalized);
        }

        if (normalized.Length > 3 && normalized.EndsWith('/'))
        {
            normalized = normalized.TrimEnd('/');
        }

        return normalized;
    }

    private static string ResolveDotSegments(string path)
    {
        List<string> parts = [];
        foreach (string part in path.Split('/'))
        {
            if (part == ".." && parts.Count > 1)
            {
                parts.RemoveAt(parts.Count - 1);
            }
            else if (part is not ("." or ".."))
            {
                parts.Add(part);
            }
        }

        return string.Join('/', parts);
    }

    public static bool IsProtectedPath(string? path, out string reason)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            reason = "Empty or null path is blocked.";
            return true;
        }

        string normalized = NormalizeForComparison(path);
        string lower = normalized.ToLowerInvariant();

        // Block drive roots ("C:", "C:/", "/")
        if (lower == "/" || (lower.Length <= 3 && lower.EndsWith(':')) || (lower.Length == 3 && lower[1] == ':' && lower[2] == '/'))
        {
            reason = "Filesystem root directory is protected.";
            return true;
        }

        if (SystemTreeRegex().IsMatch(lower) ||
            ProtectedUnixTrees.Any(tree => lower == tree || lower.StartsWith(tree + "/", StringComparison.Ordinal)))
        {
            reason = "Protected system folder.";
            return true;
        }

        // Protected directory segments anywhere in path (supports relative/sandboxed paths too)
        string padded = "/" + lower.Trim('/') + "/";
        foreach (string segment in ProtectedDirectorySegments)
        {
            if (padded.Contains(segment, StringComparison.Ordinal))
            {
                reason = $"Protected security or system directory '{segment.Trim('/')}' is blocked.";
                return true;
            }
        }

        // Exact protected filenames (credentials, .env, SSH keys, CLAUDE.md, AGENTS.md, registry hives)
        string fileName = GetLeafName(normalized);
        if (ProtectedExactFileNames.Contains(fileName))
        {
            reason = $"Protected file '{fileName}' (credentials, rule file, or system hive) is strictly preserved.";
            return true;
        }

        if (fileName.StartsWith(".env.", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".pem", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".p12", StringComparison.OrdinalIgnoreCase) ||
            fileName.EndsWith(".kdbx", StringComparison.OrdinalIgnoreCase))
        {
            reason = $"Sensitive credential or key file '{fileName}' is protected.";
            return true;
        }

        // Registry hive files inside config directories
        if (ProtectedRegistryHiveNames.Contains(fileName) &&
            (padded.Contains("/config/", StringComparison.Ordinal) || padded.Contains("/system32/", StringComparison.Ordinal)))
        {
            reason = $"Windows registry hive '{fileName}' is protected.";
            return true;
        }

        // AI tool config & session files that store user logins or rules
        if ((padded.Contains("/.claude/") || padded.Contains("/.codex/") || padded.Contains("/.gemini/")) &&
            (fileName.Equals("config.json", StringComparison.OrdinalIgnoreCase) ||
             fileName.Equals("settings.json", StringComparison.OrdinalIgnoreCase) ||
             fileName.Equals("oauth_creds.json", StringComparison.OrdinalIgnoreCase) ||
             fileName.Equals("google_accounts.json", StringComparison.OrdinalIgnoreCase)))
        {
            reason = $"AI tool login/configuration file '{fileName}' is protected.";
            return true;
        }

        reason = string.Empty;
        return false;
    }

    /// <summary>
    /// The check before anything is removed. It is stricter than <see cref="IsProtectedPath"/>,
    /// which scanners also use to decide where they may look: a scan may enter Documents, but
    /// Documents itself must never be removed.
    /// </summary>
    public static bool IsRemovalBlocked(string? path, out string reason)
    {
        if (IsProtectedPath(path, out reason))
        {
            return true;
        }

        string normalized = NormalizeForComparison(path!);
        if (SharedFolderRegex().IsMatch(normalized.ToLowerInvariant()) || KnownFolders.Contains(normalized))
        {
            reason = "Your files and apps share this folder. Pick something inside it instead.";
            return true;
        }

        return false;
    }

    public static bool IsAllowedForDeletion(string? path) =>
        !IsRemovalBlocked(path, out _);

    private static string GetLeafName(string normalizedPath)
    {
        int slashIdx = normalizedPath.LastIndexOf('/');
        return slashIdx >= 0 ? normalizedPath[(slashIdx + 1)..] : normalizedPath;
    }
}
