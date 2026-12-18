namespace ClearMyWindows.Core.Safety;

/// <summary>
/// Hard safety boundary preventing selection or deletion of critical Windows directories,
/// registry hives, SSH/GPG keys, developer secrets, AI auth tokens, and agent rule files.
/// </summary>
public static class SafetyPolicy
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
        "bootmgr"
    };

    private static readonly string[] ProtectedWindowsPrefixes =
    [
        "c:/windows/system32",
        "c:/windows/syswow64",
        "c:/windows/winsxs",
        "c:/windows/boot",
        "c:/windows/systemapps",
        "c:/windows/servicing",
        "c:/windows/system32/config",
        "c:/program files",
        "c:/program files (x86)",
        "c:/recovery",
        "c:/system volume information",
        "/system",
        "/usr",
        "/bin",
        "/sbin",
        "/etc"
    ];

    private static readonly string[] ProtectedDirectorySegments =
    [
        "/.ssh/",
        "/.gnupg/",
        "/.aws/",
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

        if (normalized.Length > 3 && normalized.EndsWith('/'))
        {
            normalized = normalized.TrimEnd('/');
        }

        return normalized;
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

        // Exact Windows root folders themselves (e.g., C:\Windows, C:\Users)
        if (lower is "c:/windows" or "c:/users" or "c:/programdata")
        {
            reason = "Top-level Windows system directory is protected.";
            return true;
        }

        // Protected Windows system directory trees
        foreach (string prefix in ProtectedWindowsPrefixes)
        {
            if (lower == prefix || lower.StartsWith(prefix + "/", StringComparison.Ordinal))
            {
                reason = $"Protected system tree '{prefix}' cannot be modified.";
                return true;
            }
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

    public static bool IsAllowedForDeletion(string? path) =>
        !IsProtectedPath(path, out _);

    private static string GetLeafName(string normalizedPath)
    {
        int slashIdx = normalizedPath.LastIndexOf('/');
        return slashIdx >= 0 ? normalizedPath[(slashIdx + 1)..] : normalizedPath;
    }
}
