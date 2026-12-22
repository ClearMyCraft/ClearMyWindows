using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Localization;

public sealed record LanguageOption(string Code, string NativeName, string EnglishName)
{
    public string DisplayLabel => Code.Equals("en", StringComparison.OrdinalIgnoreCase)
        ? NativeName
        : $"{NativeName} ({Code})";
}

public sealed record LocalizationSettingsDocument
{
    public string? LanguageCode { get; init; }
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}

/// <summary>
/// Live, restart-free UI localization engine supporting 6 languages:
/// English (en), Spanish (es), German (de), French (fr), Japanese (ja), and Simplified Chinese (zh-Hans).
/// Auto-detects <see cref="CultureInfo.CurrentUICulture"/> on first run, persists explicit user overrides
/// to JSON, and raises <see cref="INotifyPropertyChanged"/> indexer notifications ("Item[]") so WPF
/// XAML bindings and active ViewModels refresh live in place.
/// </summary>
public sealed partial class AppLocalizer : INotifyPropertyChanged
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [GeneratedRegex(@"^(\d+)%\s+similar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SimilarPctBadgeRegex();

    [GeneratedRegex(@"^Blurry\s*·\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BlurryScoreBadgeRegex();

    [GeneratedRegex(@"^Dormant\s*·\s*(\d+)d\s+old$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DormantDaysBadgeRegex();

    [GeneratedRegex(@"^Active\s*·\s*(\d+)d\s+ago$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ActiveDaysBadgeRegex();

    [GeneratedRegex(@"^(\d+)d\s+old$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DaysOldBadgeRegex();

    [GeneratedRegex(@"^Recently Uninstalled\s*·\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RecentlyUninstalledBadgeRegex();

    [GeneratedRegex(@"^Orphaned\s*·\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OrphanedScopeBadgeRegex();

    public static IReadOnlyList<LanguageOption> SupportedLanguages { get; } =
    [
        new("en", "English", "English"),
        new("es", "Español", "Spanish"),
        new("de", "Deutsch", "German"),
        new("fr", "Français", "French"),
        new("ja", "日本語", "Japanese"),
        new("zh-Hans", "简体中文", "Simplified Chinese")
    ];

    private static readonly Lazy<AppLocalizer> LazyInstance = new(() => new AppLocalizer());
    public static AppLocalizer Instance => LazyInstance.Value;

    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Catalog =
        BuildTranslationCatalog();

    private static readonly Dictionary<string, string> CategoryKeyToCatalogSuffix = new(StringComparer.OrdinalIgnoreCase)
    {
        ["system"] = "system",
        ["shaders"] = "shaders",
        ["devtools"] = "devtools",
        ["gaming"] = "gaming",
        ["wsl"] = "wsl",
        ["assistants"] = "assistants",
        ["ai-ides"] = "ai_ides",
        ["worktrees"] = "worktrees",
        ["project-purge"] = "project_purge",
        ["llm-models"] = "llm_models",
        ["coding-agents"] = "coding_agents",
        ["duplicates"] = "duplicates",
        ["similar-photos"] = "similar_photos",
        ["blurry-photos"] = "blurry_photos",
        ["stale-downloads"] = "stale_downloads",
        ["large-files"] = "large_files"
    };

    private static readonly Dictionary<string, string> EnglishCategoryTitleToKey = new(StringComparer.OrdinalIgnoreCase)
    {
        ["System Junk"] = "system",
        ["GPU Shader Caches"] = "shaders",
        ["Developer Toolchains"] = "devtools",
        ["PC Gaming & Crash Dumps"] = "gaming",
        ["WSL2 Virtual Disks (Inspect Only)"] = "wsl",
        ["WSL2 & Docker Virtual Disks (Guided Compactor)"] = "wsl",
        ["AI Desktop & CLI Caches"] = "assistants",
        ["AI Code Editors (Cursor · Windsurf · Copilot)"] = "ai-ides",
        ["Parallel Agent Git Worktrees (Opt-In)"] = "worktrees",
        ["Developer Project Purge"] = "project-purge",
        ["Local LLM Weights (Opt-In)"] = "llm-models",
        ["Coding Agents (Aider · Cline · Roo · Continue · goose · OpenCode)"] = "coding-agents",
        ["Exact Duplicates (SHA-256)"] = "duplicates",
        ["Similar & Burst Photos (dHash)"] = "similar-photos",
        ["Blurry & Out-of-Focus Photos (Opt-In)"] = "blurry-photos",
        ["Stale Downloads (90+ Days)"] = "stale-downloads",
        ["Large Files (100 MB+)"] = "large-files"
    };

    private readonly string _settingsFilePath;
    private string _currentLanguage;
    private bool _hasExplicitUserOverride;

    public AppLocalizer(
        EnvironmentPaths? paths = null,
        string? settingsFilePath = null,
        CultureInfo? detectedCultureOverride = null)
    {
        EnvironmentPaths resolvedPaths = paths ?? new EnvironmentPaths();
        _settingsFilePath = settingsFilePath
            ?? Path.Combine(resolvedPaths.LocalAppData, "ClearMyWindows", "localization.json");

        string? persisted = TryLoadPersistedLanguage();
        if (!string.IsNullOrWhiteSpace(persisted) && IsSupportedLanguage(persisted))
        {
            _currentLanguage = NormalizeSupportedCode(persisted);
            _hasExplicitUserOverride = true;
        }
        else
        {
            CultureInfo culture = detectedCultureOverride ?? CultureInfo.CurrentUICulture;
            _currentLanguage = ResolveSupportedLanguageCode(culture);
            _hasExplicitUserOverride = false;
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<string>? LanguageChanged;

    public string SettingsFilePath => _settingsFilePath;
    public bool HasExplicitUserOverride => _hasExplicitUserOverride;
    public IReadOnlyList<LanguageOption> Languages => SupportedLanguages;
    public IReadOnlyCollection<string> AllKeys => Catalog["en"].Keys.ToList();

    public string CurrentLanguage
    {
        get => _currentLanguage;
        set => SetLanguage(value, persistOverride: true);
    }

    public LanguageOption SelectedLanguageOption
    {
        get => SupportedLanguages.FirstOrDefault(l => l.Code.Equals(_currentLanguage, StringComparison.OrdinalIgnoreCase))
               ?? SupportedLanguages[0];
        set
        {
            if (value is not null)
            {
                SetLanguage(value.Code, persistOverride: true);
            }
        }
    }

    public string this[string key] => Translate(key, _currentLanguage);

    public string GetString(string key) => Translate(key, _currentLanguage);

    public string Format(string key, params object[] args) =>
        Format(key, _currentLanguage, args);

    public static string Format(string key, string languageCode, params object[] args)
    {
        string template = Translate(key, languageCode);
        if (args.Length == 0)
        {
            return template;
        }

        CultureInfo culture = GetCultureForLanguageCode(languageCode);
        return string.Format(culture, template, args);
    }

    public static CultureInfo GetCultureForLanguageCode(string languageCode)
    {
        string normalized = NormalizeSupportedCode(languageCode);
        try
        {
            return CultureInfo.GetCultureInfo(normalized);
        }
        catch
        {
            return CultureInfo.InvariantCulture;
        }
    }

    public static IReadOnlyCollection<string> GetKeysForLocale(string languageCode)
    {
        string normalized = NormalizeSupportedCode(languageCode);
        return Catalog.TryGetValue(normalized, out IReadOnlyDictionary<string, string>? map)
            ? map.Keys.ToList()
            : [];
    }

    public static bool HasKeyInLocale(string key, string languageCode)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        string normalized = NormalizeSupportedCode(languageCode);
        return Catalog.TryGetValue(normalized, out IReadOnlyDictionary<string, string>? localeMap) &&
               localeMap.TryGetValue(key, out string? val) &&
               !string.IsNullOrWhiteSpace(val);
    }

    public static string Translate(string key, string languageCode)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        string normalized = NormalizeSupportedCode(languageCode);
        if (Catalog.TryGetValue(normalized, out IReadOnlyDictionary<string, string>? localeMap) &&
            localeMap.TryGetValue(key, out string? localized) &&
            !string.IsNullOrWhiteSpace(localized))
        {
            return localized;
        }

        if (Catalog["en"].TryGetValue(key, out string? fallback))
        {
            return fallback;
        }

        return key;
    }

    public string LocalizeCategoryTitle(string? categoryKeyOrTitle, string? fallbackTitle = null)
    {
        if (!string.IsNullOrWhiteSpace(categoryKeyOrTitle))
        {
            if (CategoryKeyToCatalogSuffix.TryGetValue(categoryKeyOrTitle, out string? suffix))
            {
                return this[$"Cat_{suffix}_Title"];
            }

            if (EnglishCategoryTitleToKey.TryGetValue(categoryKeyOrTitle, out string? mappedKey) &&
                CategoryKeyToCatalogSuffix.TryGetValue(mappedKey, out string? mappedSuffix))
            {
                return this[$"Cat_{mappedSuffix}_Title"];
            }
        }

        if (!string.IsNullOrWhiteSpace(fallbackTitle) &&
            EnglishCategoryTitleToKey.TryGetValue(fallbackTitle, out string? fbMapped) &&
            CategoryKeyToCatalogSuffix.TryGetValue(fbMapped, out string? fbSuffix))
        {
            return this[$"Cat_{fbSuffix}_Title"];
        }

        return fallbackTitle ?? categoryKeyOrTitle ?? string.Empty;
    }

    public string LocalizeCategoryDescription(string? categoryKey, string? fallbackDescription = null)
    {
        if (!string.IsNullOrWhiteSpace(categoryKey) &&
            CategoryKeyToCatalogSuffix.TryGetValue(categoryKey, out string? suffix))
        {
            return this[$"Cat_{suffix}_Desc"];
        }

        return fallbackDescription ?? string.Empty;
    }

    public string LocalizeSectionName(string? rawSectionName)
    {
        if (string.IsNullOrWhiteSpace(rawSectionName))
        {
            return string.Empty;
        }

        string trimmed = rawSectionName.Trim();
        return trimmed switch
        {
            "Smart Care" => this["Nav_SmartCare"],
            "AI Tools" => this["Nav_AITools"],
            "Shield & Privacy" => this["Nav_ShieldPrivacy"],
            "Applications" => this["Nav_Applications"],
            "Space Lens" => this["Nav_SpaceLens"],
            "My Clutter" => this["Nav_MyClutter"],
            "Performance" => this["Nav_Performance"],
            "System & History" => this["Nav_SystemHistory"],
            _ => trimmed
        };
    }

    public string? LocalizeWarningBadge(string? rawBadge)
    {
        if (string.IsNullOrWhiteSpace(rawBadge))
        {
            return rawBadge;
        }

        string badge = rawBadge.Trim();
        switch (badge)
        {
            case "Read-only insight":
                return this["ItemBadge_ReadOnlyInsight"];
            case "ThumbCache insight":
                return this["ItemBadge_ThumbCache"];
            case "Compactor Ready · VHDX":
                return this["ItemBadge_CompactorReady"];
            case "Read-only · WSL2 VHDX":
                return this["ItemBadge_ReadOnlyWsl"];
            case "Opt-in · Git worktree":
                return this["ItemBadge_OptInWorktree"];
            case "Uncommitted changes":
                return this["ItemBadge_Uncommitted"];
            case "Uncommitted git changes":
                return this["ItemBadge_UncommittedGit"];
            case "Opt-in · Local model weights":
                return this["ItemBadge_OptInModels"];
            case "Opt-in · Agent history":
                return this["ItemBadge_OptInAgentHistory"];
            case "Original · Keep":
                return this["ItemBadge_OriginalKeep"];
            case "Review before deleting":
                return this["ItemBadge_ReviewBeforeDeleting"];
            case "Best Shot · Keep":
                return this["ItemBadge_BestShotKeep"];
        }

        Match simMatch = SimilarPctBadgeRegex().Match(badge);
        if (simMatch.Success)
        {
            return Format("ItemBadge_SimilarPctFormat", simMatch.Groups[1].Value);
        }

        Match blurMatch = BlurryScoreBadgeRegex().Match(badge);
        if (blurMatch.Success)
        {
            return Format("ItemBadge_BlurryScoreFormat", blurMatch.Groups[1].Value);
        }

        Match dormantMatch = DormantDaysBadgeRegex().Match(badge);
        if (dormantMatch.Success)
        {
            return Format("ItemBadge_DormantDaysFormat", dormantMatch.Groups[1].Value);
        }

        Match activeMatch = ActiveDaysBadgeRegex().Match(badge);
        if (activeMatch.Success)
        {
            return Format("ItemBadge_ActiveDaysFormat", activeMatch.Groups[1].Value);
        }

        Match daysOldMatch = DaysOldBadgeRegex().Match(badge);
        if (daysOldMatch.Success)
        {
            return Format("ItemBadge_DaysOldFormat", daysOldMatch.Groups[1].Value);
        }

        Match recUninstMatch = RecentlyUninstalledBadgeRegex().Match(badge);
        if (recUninstMatch.Success)
        {
            return Format("Apps_BadgeRecentlyUninstalledFormat", recUninstMatch.Groups[1].Value);
        }

        Match orphanMatch = OrphanedScopeBadgeRegex().Match(badge);
        if (orphanMatch.Success)
        {
            return Format("Apps_BadgeOrphanedFormat", orphanMatch.Groups[1].Value);
        }

        return rawBadge;
    }

    public string LocalizeSafetyReason(string? rawReason)
    {
        if (string.IsNullOrWhiteSpace(rawReason))
        {
            return this["ItemReason_DefaultSafe"];
        }

        string trimmed = rawReason.Trim();
        return trimmed switch
        {
            "Rebuildable cache or temporary file — regenerates automatically when needed." =>
                this["ItemReason_DefaultSafe"],
            "Left unchecked because parent git repository has uncommitted changes." =>
                this["ItemReason_DirtyGitRepo"],
            "Sharpest highest-resolution photo in burst group is preserved unselected as Best Shot." =>
                this["ItemReason_BestShotKeep"],
            "Perceptually similar burst photo — unchecked by default for visual review." or
            "Perceptually similar burst/duplicate photo — unchecked by default for visual review; moves to Recycle Bin if cleaned." =>
                this["ItemReason_SimilarPhoto"],
            "Low 2D Laplacian focus variance — strictly unchecked by default so intentional bokeh or motion shots are never removed without your review." =>
                this["ItemReason_BlurryPhoto"],
            "No installed program has a name like this folder. It may still hold game saves or data of a portable app, so look before you select it." =>
                this["Apps_OrphanSafetyReason"],
            "Official vendor installer via Windows Package Manager (winget) — upgrades in place while preserving user settings." =>
                this["Updater_SafetyReasonVendor"],
            "Verified Microsoft Store package upgrade via Windows Package Manager — preserves app data & settings." =>
                this["Updater_SafetyReasonStore"],
            "Windows Package Manager catalog match (installed version reported loosely) — review version before upgrading." =>
                this["Updater_SafetyReasonLoose"],
            _ => trimmed
        };
    }

    public string LocalizeItemTitle(string rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            return string.Empty;
        }

        const string origSuffix = " (Original kept)";
        if (rawTitle.EndsWith(origSuffix, StringComparison.OrdinalIgnoreCase))
        {
            string baseName = rawTitle[..^origSuffix.Length];
            return $"{baseName} {this["ItemTitle_OriginalKeptSuffix"]}";
        }

        const string bestSuffix = " (Best Shot Kept)";
        if (rawTitle.EndsWith(bestSuffix, StringComparison.OrdinalIgnoreCase))
        {
            string baseName = rawTitle[..^bestSuffix.Length];
            return $"{baseName} {this["ItemTitle_BestShotKeptSuffix"]}";
        }

        return rawTitle;
    }

    public bool SetLanguage(string? languageCode, bool persistOverride = true)
    {
        if (string.IsNullOrWhiteSpace(languageCode) || !IsSupportedLanguage(languageCode))
        {
            return false;
        }

        string normalized = NormalizeSupportedCode(languageCode);
        bool changed = !string.Equals(_currentLanguage, normalized, StringComparison.OrdinalIgnoreCase);
        _currentLanguage = normalized;

        if (persistOverride)
        {
            _hasExplicitUserOverride = true;
            PersistLanguageOverride(normalized);
        }

        if (changed)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CurrentLanguage)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SelectedLanguageOption)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            LanguageChanged?.Invoke(_currentLanguage);
        }

        return true;
    }

    public static bool IsSupportedLanguage(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        string trimmed = code.Trim();
        if (trimmed.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return SupportedLanguages.Any(l =>
            l.Code.Equals(trimmed, StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith(l.Code + "-", StringComparison.OrdinalIgnoreCase));
    }

    public static string ResolveSupportedLanguageCode(CultureInfo? culture)
    {
        if (culture is null || string.IsNullOrWhiteSpace(culture.Name))
        {
            return "en";
        }

        return NormalizeSupportedCode(culture.Name);
    }

    public static string NormalizeSupportedCode(string rawCode)
    {
        string code = rawCode.Trim();
        if (code.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            return "zh-Hans";
        }

        if (code.StartsWith("es", StringComparison.OrdinalIgnoreCase))
        {
            return "es";
        }

        if (code.StartsWith("de", StringComparison.OrdinalIgnoreCase))
        {
            return "de";
        }

        if (code.StartsWith("fr", StringComparison.OrdinalIgnoreCase))
        {
            return "fr";
        }

        if (code.StartsWith("ja", StringComparison.OrdinalIgnoreCase))
        {
            return "ja";
        }

        return "en";
    }

    private string? TryLoadPersistedLanguage()
    {
        try
        {
            if (!File.Exists(_settingsFilePath))
            {
                return null;
            }

            string json = File.ReadAllText(_settingsFilePath);
            LocalizationSettingsDocument? doc = JsonSerializer.Deserialize<LocalizationSettingsDocument>(json, JsonOptions);
            return doc?.LanguageCode;
        }
        catch
        {
            return null;
        }
    }

    private void PersistLanguageOverride(string normalizedCode)
    {
        try
        {
            string? dir = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            LocalizationSettingsDocument doc = new()
            {
                LanguageCode = normalizedCode,
                UpdatedAtUtc = DateTimeOffset.UtcNow
            };

            File.WriteAllText(_settingsFilePath, JsonSerializer.Serialize(doc, JsonOptions));
        }
        catch
        {
        }
    }
}
