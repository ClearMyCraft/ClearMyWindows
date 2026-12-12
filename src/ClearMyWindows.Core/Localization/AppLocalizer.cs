using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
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
/// XAML bindings refresh live in place.
/// </summary>
public sealed class AppLocalizer : INotifyPropertyChanged
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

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

    private static string NormalizeSupportedCode(string rawCode)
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

    private static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> BuildTranslationCatalog()
    {
        Dictionary<string, string> en = new(StringComparer.Ordinal)
        {
            ["Badge_Demo"] = "DEMO",
            ["Badge_OfflineOptIn"] = "OFFLINE BY DEFAULT · OPT-IN NETWORK",
            ["Header_LanguageTooltip"] = "Switch interface language live",
            ["Header_FreeSuffix"] = "free",
            ["Tooltip_Minimize"] = "Minimize",
            ["Tooltip_Maximize"] = "Maximize / Restore",
            ["Tooltip_Close"] = "Close",

            ["Nav_SmartCare"] = "Smart Care",
            ["Nav_AITools"] = "AI Tools",
            ["Nav_ShieldPrivacy"] = "Shield & Privacy",
            ["Nav_Applications"] = "Applications",
            ["Nav_SpaceLens"] = "Space Lens",
            ["Nav_MyClutter"] = "My Clutter",
            ["Nav_Performance"] = "Performance",
            ["Nav_SystemHistory"] = "System & History",
            ["Nav_Exclusions"] = "Exclusions",

            ["Hero_SmartCare_Title"] = "Smart Care",
            ["Hero_SmartCare_Subtitle"] = "Sweep Windows system junk, GPU shader caches, developer package stores, and duplicate PC gaming redistributables in one pass.",
            ["Hero_AITools_Title"] = "AI Tools & Dev Purge",
            ["Hero_AITools_Subtitle"] = "Reclaim space from AI assistants, coding editors, dormant node_modules/target/.venv projects, local LLM stores & git worktrees.",
            ["Hero_ShieldPrivacy_Title"] = "Shield, Debloat & Privacy",
            ["Hero_ShieldPrivacy_Subtitle"] = "Block browser push scams, toggle reversible HKCU Copilot/Recall/OS-ad debloat with drift detection, and scrub file metadata.",
            ["Hero_Applications_Title"] = "Applications & Leftovers",
            ["Hero_Applications_Subtitle"] = "Inspect installed Win32 software across HKLM & HKCU, sweep orphaned AppData folders, and preview opt-in winget app updates.",
            ["Hero_SpaceLens_Title"] = "Space Lens",
            ["Hero_SpaceLens_Subtitle"] = "Build an interactive proportional map of folders and files occupying your NVMe or SSD drive.",
            ["Hero_MyClutter_Title"] = "My Clutter & Photos",
            ["Hero_MyClutter_Subtitle"] = "Uncover verified SHA-256 duplicates, 64-bit dHash burst photos, 2D Laplacian blurry shots, 90+ day downloads, and 100 MB+ files.",
            ["Hero_Performance_Title"] = "Performance & Startup",
            ["Hero_Performance_Subtitle"] = "Audit Windows boot startup entries across Registry Run keys and inspect live memory & CPU consumers.",
            ["Hero_Assistant_Title"] = "System Storage, History & Scheduler",
            ["Hero_Assistant_Subtitle"] = "Plain-English Windows 'System & Reserved' breakdown, known storage-bug alerts, cleanup history logs, and scheduled preview scans.",

            ["Verb_Scan"] = "Scan",
            ["Verb_Audit"] = "Audit",
            ["Verb_MapDrive"] = "Map Drive",
            ["Verb_Analyze"] = "Analyze",
            ["Verb_Refresh"] = "Refresh",

            ["Scanning_Title"] = "Scanning local Windows paths…",
            ["Btn_Stop"] = "Stop",
            ["Search_Placeholder"] = "Filter paths or items…",
            ["Btn_SqueezePhotos"] = "Squeeze Photos…",
            ["Chk_RecycleBin"] = "Recycle Bin (safer)",
            ["Btn_Rescan"] = "Rescan",
            ["Btn_Clean"] = "Clean",
            ["Btn_Dismiss"] = "Dismiss",
            ["Summary_ZeroSelected"] = "0 B selected · Check items above to clean",

            ["Menu_ShowInExplorer"] = "Show in Explorer",
            ["Menu_CopyPath"] = "Copy Path",
            ["Menu_AddToExclusions"] = "Add to Exclusions",

            ["Apps_OrphanedHeader"] = "Orphaned AppData Leftovers",
            ["Apps_InstalledHeader"] = "Installed Win32 Applications (HKLM & HKCU)",
            ["Apps_TabInstalled"] = "Installed Apps",
            ["Apps_TabUpdates"] = "App Updates (Opt-In)",
            ["Btn_Uninstall"] = "Uninstall",

            ["Updater_Title"] = "App Updates via Windows Package Manager (winget)",
            ["Updater_OptInSwitch"] = "Opt-In App Updater (uses network via winget only when you click Check)",
            ["Updater_CheckWithoutInstalling"] = "Check Without Installing",
            ["Updater_UpgradeSelected"] = "Upgrade Selected",
            ["Updater_CopyCommand"] = "Copy winget Command",
            ["Updater_OfflineHint"] = "Strictly offline by default. Enable the opt-in switch above to preview available updates via winget without installing.",

            ["Excl_Title"] = "Path & Folder Exclusions",
            ["Excl_Subtitle"] = "Excluded files and folder trees are skipped across every scanner and cleaner.",
            ["Excl_Browse"] = "Browse…",
            ["Excl_Add"] = "Add Exclusion",
            ["Excl_Remove"] = "Remove",
            ["Excl_Done"] = "Done",
            ["Excl_EmptyHint"] = "No custom exclusions yet. Right-click any scan item or add a folder above."
        };

        Dictionary<string, string> es = new(StringComparer.Ordinal)
        {
            ["Badge_Demo"] = "DEMO",
            ["Badge_OfflineOptIn"] = "SIN CONEXIÓN POR DEFECTO · RED OPCIONAL",
            ["Header_LanguageTooltip"] = "Cambiar idioma de la interfaz en vivo",
            ["Header_FreeSuffix"] = "libres",
            ["Tooltip_Minimize"] = "Minimizar",
            ["Tooltip_Maximize"] = "Maximizar / Restaurar",
            ["Tooltip_Close"] = "Cerrar",

            ["Nav_SmartCare"] = "Cuidado Inteligente",
            ["Nav_AITools"] = "Herramientas IA",
            ["Nav_ShieldPrivacy"] = "Escudo y Privacidad",
            ["Nav_Applications"] = "Aplicaciones",
            ["Nav_SpaceLens"] = "Mapa de Disco",
            ["Nav_MyClutter"] = "Mis Archivos",
            ["Nav_Performance"] = "Rendimiento",
            ["Nav_SystemHistory"] = "Sistema e Historial",
            ["Nav_Exclusions"] = "Exclusiones",

            ["Hero_SmartCare_Title"] = "Cuidado Inteligente",
            ["Hero_SmartCare_Subtitle"] = "Limpie archivos temporales de Windows, cachés de sombreadores GPU, almacenes de paquetes de desarrollo y redistribuibles de juegos duplicados.",
            ["Hero_AITools_Title"] = "Herramientas IA y Proyectos",
            ["Hero_AITools_Subtitle"] = "Recupere espacio de asistentes IA, editores de código, carpetas inactivas node_modules/target/.venv, modelos LLM locales y árboles git.",
            ["Hero_ShieldPrivacy_Title"] = "Escudo, Privacidad y Ajustes",
            ["Hero_ShieldPrivacy_Subtitle"] = "Bloquee notificaciones engañosas del navegador, aplique ajustes HKCU reversibles para Copilot/Recall y elimine metadatos EXIF/Office.",
            ["Hero_Applications_Title"] = "Aplicaciones y Restos",
            ["Hero_Applications_Subtitle"] = "Inspeccione software Win32 instalado en HKLM y HKCU, limpie carpetas AppData huérfanas y revise actualizaciones opcionales con winget.",
            ["Hero_SpaceLens_Title"] = "Mapa de Disco",
            ["Hero_SpaceLens_Subtitle"] = "Construya un mapa proporcional e interactivo de las carpetas y archivos que ocupan su unidad NVMe o SSD.",
            ["Hero_MyClutter_Title"] = "Duplicados y Fotos",
            ["Hero_MyClutter_Subtitle"] = "Detecte duplicados exactos SHA-256, ráfagas similares dHash, fotos borrosas por varianza Laplaciana, descargas antiguas y archivos grandes.",
            ["Hero_Performance_Title"] = "Rendimiento e Inicio",
            ["Hero_Performance_Subtitle"] = "Audite programas de inicio de Windows en el Registro y supervise el consumo activo de memoria RAM y CPU.",
            ["Hero_Assistant_Title"] = "Almacenamiento, Historial y Tareas",
            ["Hero_Assistant_Subtitle"] = "Desglose claro de almacenamiento del sistema, detector de errores de espacio en Windows, historial de limpieza y vistas previas programadas.",

            ["Verb_Scan"] = "Analizar",
            ["Verb_Audit"] = "Auditar",
            ["Verb_MapDrive"] = "Mapear",
            ["Verb_Analyze"] = "Analizar",
            ["Verb_Refresh"] = "Actualizar",

            ["Scanning_Title"] = "Analizando rutas locales de Windows…",
            ["Btn_Stop"] = "Detener",
            ["Search_Placeholder"] = "Filtrar rutas o elementos…",
            ["Btn_SqueezePhotos"] = "Comprimir fotos…",
            ["Chk_RecycleBin"] = "Papelera (más seguro)",
            ["Btn_Rescan"] = "Reanalizar",
            ["Btn_Clean"] = "Limpiar",
            ["Btn_Dismiss"] = "Cerrar",
            ["Summary_ZeroSelected"] = "0 B seleccionados · Marque elementos arriba para limpiar",

            ["Menu_ShowInExplorer"] = "Mostrar en el Explorador",
            ["Menu_CopyPath"] = "Copiar ruta",
            ["Menu_AddToExclusions"] = "Añadir a exclusiones",

            ["Apps_OrphanedHeader"] = "Restos huérfanos de AppData",
            ["Apps_InstalledHeader"] = "Aplicaciones Win32 instaladas (HKLM y HKCU)",
            ["Apps_TabInstalled"] = "Instaladas",
            ["Apps_TabUpdates"] = "Actualizaciones (Opt-In)",
            ["Btn_Uninstall"] = "Desinstalar",

            ["Updater_Title"] = "Actualizaciones mediante Windows Package Manager (winget)",
            ["Updater_OptInSwitch"] = "Actualizador opcional de apps (usa red vía winget solo al pulsar Comprobar)",
            ["Updater_CheckWithoutInstalling"] = "Comprobar sin instalar",
            ["Updater_UpgradeSelected"] = "Actualizar seleccionadas",
            ["Updater_CopyCommand"] = "Copiar comando winget",
            ["Updater_OfflineHint"] = "Desactivado sin conexión por defecto. Active la casilla superior para consultar actualizaciones disponibles en winget sin instalar nada.",

            ["Excl_Title"] = "Exclusiones de rutas y carpetas",
            ["Excl_Subtitle"] = "Los archivos y carpetas excluidos se omiten en todos los análisis y limpiezas.",
            ["Excl_Browse"] = "Examinar…",
            ["Excl_Add"] = "Añadir exclusión",
            ["Excl_Remove"] = "Quitar",
            ["Excl_Done"] = "Listo",
            ["Excl_EmptyHint"] = "Aún no hay exclusiones personalizadas. Haga clic derecho en un elemento o añada una carpeta arriba."
        };

        Dictionary<string, string> de = new(StringComparer.Ordinal)
        {
            ["Badge_Demo"] = "DEMO",
            ["Badge_OfflineOptIn"] = "STANDARDMÄSSIG OFFLINE · NETZWERK OPT-IN",
            ["Header_LanguageTooltip"] = "Anzeigesprache sofort wechseln",
            ["Header_FreeSuffix"] = "frei",
            ["Tooltip_Minimize"] = "Minimieren",
            ["Tooltip_Maximize"] = "Maximieren / Wiederherstellen",
            ["Tooltip_Close"] = "Schließen",

            ["Nav_SmartCare"] = "Smart-Pflege",
            ["Nav_AITools"] = "KI-Werkzeuge",
            ["Nav_ShieldPrivacy"] = "Schutz & Datenschutz",
            ["Nav_Applications"] = "Anwendungen",
            ["Nav_SpaceLens"] = "Speicher-Linse",
            ["Nav_MyClutter"] = "Meine Dateien",
            ["Nav_Performance"] = "Leistung",
            ["Nav_SystemHistory"] = "System & Verlauf",
            ["Nav_Exclusions"] = "Ausschlüsse",

            ["Hero_SmartCare_Title"] = "Smart-Pflege",
            ["Hero_SmartCare_Subtitle"] = "Bereinigen Sie Windows-Systemmüll, GPU-Shader-Caches, Entwickler-Paketarchive und doppelte Spiele-Redistributables in einem Durchgang.",
            ["Hero_AITools_Title"] = "KI-Werkzeuge & Projektbereinigung",
            ["Hero_AITools_Subtitle"] = "Gewinnen Sie Speicherplatz von KI-Assistenten, Code-Editoren, inaktiven node_modules/target/.venv-Ordnern, lokalen LLM-Modellen und Git-Worktrees zurück.",
            ["Hero_ShieldPrivacy_Title"] = "Schutz, Entschlackung & Datenschutz",
            ["Hero_ShieldPrivacy_Subtitle"] = "Blockieren Sie Browser-Push-Fallen, schalten Sie reversible HKCU-Regeln für Copilot/Recall mit Drift-Erkennung um und entfernen Sie Datei-Metadaten.",
            ["Hero_Applications_Title"] = "Anwendungen & Überreste",
            ["Hero_Applications_Subtitle"] = "Prüfen Sie installierte Win32-Programme in HKLM & HKCU, entfernen Sie verwaiste AppData-Ordner und prüfen Sie optionale winget-Updates.",
            ["Hero_SpaceLens_Title"] = "Speicher-Linse",
            ["Hero_SpaceLens_Subtitle"] = "Erstellen Sie eine interaktive, proportionale Übersicht aller Ordner und Dateien auf Ihrer NVMe- oder SSD-Festplatte.",
            ["Hero_MyClutter_Title"] = "Duplikate & Fotos",
            ["Hero_MyClutter_Subtitle"] = "Finden Sie exakte SHA-256-Duplikate, ähnliche dHash-Serienfotos, unscharfe Aufnahmen per Laplace-Varianz, alte Downloads und große Dateien.",
            ["Hero_Performance_Title"] = "Leistung & Autostart",
            ["Hero_Performance_Subtitle"] = "Prüfen Sie Windows-Autostart-Einträge in der Registrierung und überwachen Sie aktive RAM- und CPU-Verbraucher.",
            ["Hero_Assistant_Title"] = "Systemspeicher, Verlauf & Zeitplan",
            ["Hero_Assistant_Subtitle"] = "Verständliche Aufschlüsselung von 'System & Reserviert', Speicherfehler-Diagnose, Bereinigungsverlauf und geplante Vorschau-Scans.",

            ["Verb_Scan"] = "Scannen",
            ["Verb_Audit"] = "Prüfen",
            ["Verb_MapDrive"] = "Analysieren",
            ["Verb_Analyze"] = "Analysieren",
            ["Verb_Refresh"] = "Aktualisieren",

            ["Scanning_Title"] = "Lokale Windows-Pfade werden gescannt…",
            ["Btn_Stop"] = "Stopp",
            ["Search_Placeholder"] = "Pfade oder Elemente filtern…",
            ["Btn_SqueezePhotos"] = "Fotos komprimieren…",
            ["Chk_RecycleBin"] = "Papierkorb (sicherer)",
            ["Btn_Rescan"] = "Neu scannen",
            ["Btn_Clean"] = "Bereinigen",
            ["Btn_Dismiss"] = "Schließen",
            ["Summary_ZeroSelected"] = "0 B ausgewählt · Wählen Sie oben Elemente zum Bereinigen aus",

            ["Menu_ShowInExplorer"] = "Im Explorer anzeigen",
            ["Menu_CopyPath"] = "Pfad kopieren",
            ["Menu_AddToExclusions"] = "Zu Ausschlüssen hinzufügen",

            ["Apps_OrphanedHeader"] = "Verwaiste AppData-Überreste",
            ["Apps_InstalledHeader"] = "Installierte Win32-Anwendungen (HKLM & HKCU)",
            ["Apps_TabInstalled"] = "Installierte Apps",
            ["Apps_TabUpdates"] = "App-Updates (Opt-In)",
            ["Btn_Uninstall"] = "Deinstallieren",

            ["Updater_Title"] = "App-Updates über Windows Package Manager (winget)",
            ["Updater_OptInSwitch"] = "Opt-In-App-Updater (nutzt Netzwerk über winget nur beim Klick auf Prüfen)",
            ["Updater_CheckWithoutInstalling"] = "Prüfen ohne Installation",
            ["Updater_UpgradeSelected"] = "Ausgewählte aktualisieren",
            ["Updater_CopyCommand"] = "winget-Befehl kopieren",
            ["Updater_OfflineHint"] = "Standardmäßig strikt offline. Aktivieren Sie die Option oben, um verfügbare winget-Updates unverbindlich anzuzeigen.",

            ["Excl_Title"] = "Pfad- & Ordnerausschlüsse",
            ["Excl_Subtitle"] = "Ausgeschlossene Dateien und Ordner werden bei jedem Scan und jeder Bereinigung übersprungen.",
            ["Excl_Browse"] = "Durchsuchen…",
            ["Excl_Add"] = "Ausschluss hinzufügen",
            ["Excl_Remove"] = "Entfernen",
            ["Excl_Done"] = "Fertig",
            ["Excl_EmptyHint"] = "Noch keine benutzerdefinierten Ausschlüsse vorhanden. Rechtsklicken Sie auf ein Element oder fügen Sie oben einen Ordner hinzu."
        };

        Dictionary<string, string> fr = new(StringComparer.Ordinal)
        {
            ["Badge_Demo"] = "DÉMO",
            ["Badge_OfflineOptIn"] = "HORS LIGNE PAR DÉFAUT · RÉSEAU SUR ACTIVATION",
            ["Header_LanguageTooltip"] = "Changer la langue de l’interface en direct",
            ["Header_FreeSuffix"] = "libres",
            ["Tooltip_Minimize"] = "Réduire",
            ["Tooltip_Maximize"] = "Agrandir / Restaurer",
            ["Tooltip_Close"] = "Fermer",

            ["Nav_SmartCare"] = "Soin Intelligent",
            ["Nav_AITools"] = "Outils IA",
            ["Nav_ShieldPrivacy"] = "Bouclier & Vie privée",
            ["Nav_Applications"] = "Applications",
            ["Nav_SpaceLens"] = "Carte Disque",
            ["Nav_MyClutter"] = "Mes Fichiers",
            ["Nav_Performance"] = "Performances",
            ["Nav_SystemHistory"] = "Système & Historique",
            ["Nav_Exclusions"] = "Exclusions",

            ["Hero_SmartCare_Title"] = "Soin Intelligent",
            ["Hero_SmartCare_Subtitle"] = "Nettoyez les fichiers temporaires Windows, caches de shaders GPU, dépôts de paquets développeur et redistribuables de jeux en double.",
            ["Hero_AITools_Title"] = "Outils IA & Purge Projets",
            ["Hero_AITools_Subtitle"] = "Libérez l’espace des assistants IA, éditeurs de code, dossiers inactifs node_modules/target/.venv, poids LLM locaux et worktrees git.",
            ["Hero_ShieldPrivacy_Title"] = "Bouclier, Allègement & Vie privée",
            ["Hero_ShieldPrivacy_Subtitle"] = "Bloquez les spams push navigateur, basculez les réglages HKCU réversibles Copilot/Recall avec détection de dérive et nettoyez les métadonnées.",
            ["Hero_Applications_Title"] = "Applications & Résidus",
            ["Hero_Applications_Subtitle"] = "Inspectez les logiciels Win32 installés dans HKLM & HKCU, supprimez les dossiers AppData orphelins et prévisualisez les mises à jour winget.",
            ["Hero_SpaceLens_Title"] = "Carte Disque",
            ["Hero_SpaceLens_Subtitle"] = "Générez une carte proportionnelle interactive des dossiers et fichiers occupant votre SSD ou disque NVMe.",
            ["Hero_MyClutter_Title"] = "Doublons & Photos",
            ["Hero_MyClutter_Subtitle"] = "Détectez les doublons SHA-256 exacts, rafales similaires dHash, photos floues par variance laplacienne, anciens téléchargements et fichiers lourds.",
            ["Hero_Performance_Title"] = "Performances & Démarrage",
            ["Hero_Performance_Subtitle"] = "Auditez les éléments de démarrage Windows dans le Registre et inspectez la consommation mémoire et processeur en direct.",
            ["Hero_Assistant_Title"] = "Stockage Système, Historique & Planification",
            ["Hero_Assistant_Subtitle"] = "Explication claire de l’espace « Système et réservé », détection de bogues disque Windows, historique d’audit et aperçus planifiés.",

            ["Verb_Scan"] = "Analyser",
            ["Verb_Audit"] = "Auditer",
            ["Verb_MapDrive"] = "Cartographier",
            ["Verb_Analyze"] = "Analyser",
            ["Verb_Refresh"] = "Actualiser",

            ["Scanning_Title"] = "Analyse des chemins locaux Windows…",
            ["Btn_Stop"] = "Arrêter",
            ["Search_Placeholder"] = "Filtrer les chemins ou éléments…",
            ["Btn_SqueezePhotos"] = "Compresser photos…",
            ["Chk_RecycleBin"] = "Corbeille (plus sûr)",
            ["Btn_Rescan"] = "Réanalyser",
            ["Btn_Clean"] = "Nettoyer",
            ["Btn_Dismiss"] = "Fermer",
            ["Summary_ZeroSelected"] = "0 o sélectionné · Cochez des éléments ci-dessus pour nettoyer",

            ["Menu_ShowInExplorer"] = "Afficher dans l’Explorateur",
            ["Menu_CopyPath"] = "Copier le chemin",
            ["Menu_AddToExclusions"] = "Ajouter aux exclusions",

            ["Apps_OrphanedHeader"] = "Résidus AppData orphelins",
            ["Apps_InstalledHeader"] = "Applications Win32 installées (HKLM & HKCU)",
            ["Apps_TabInstalled"] = "Apps installées",
            ["Apps_TabUpdates"] = "Mises à jour (Opt-In)",
            ["Btn_Uninstall"] = "Désinstaller",

            ["Updater_Title"] = "Mises à jour via le Gestionnaire de paquets Windows (winget)",
            ["Updater_OptInSwitch"] = "Mises à jour sur activation (utilise le réseau via winget uniquement au clic sur Vérifier)",
            ["Updater_CheckWithoutInstalling"] = "Vérifier sans installer",
            ["Updater_UpgradeSelected"] = "Mettre à jour la sélection",
            ["Updater_CopyCommand"] = "Copier la commande winget",
            ["Updater_OfflineHint"] = "Strictement hors ligne par défaut. Activez l’option ci-dessus pour prévisualiser les mises à jour winget disponibles sans rien installer.",

            ["Excl_Title"] = "Exclusions de chemins et dossiers",
            ["Excl_Subtitle"] = "Les fichiers et arborescences exclus sont ignorés par tous les analyseurs et outils de nettoyage.",
            ["Excl_Browse"] = "Parcourir…",
            ["Excl_Add"] = "Ajouter une exclusion",
            ["Excl_Remove"] = "Supprimer",
            ["Excl_Done"] = "Terminé",
            ["Excl_EmptyHint"] = "Aucune exclusion personnalisée. Faites un clic droit sur un élément ou ajoutez un dossier ci-dessus."
        };

        Dictionary<string, string> ja = new(StringComparer.Ordinal)
        {
            ["Badge_Demo"] = "デモ",
            ["Badge_OfflineOptIn"] = "既定でオフライン · オプトイン通信",
            ["Header_LanguageTooltip"] = "表示言語をリアルタイムで切り替え",
            ["Header_FreeSuffix"] = "空き",
            ["Tooltip_Minimize"] = "最小化",
            ["Tooltip_Maximize"] = "最大化 / 元に戻す",
            ["Tooltip_Close"] = "閉じる",

            ["Nav_SmartCare"] = "スマートケア",
            ["Nav_AITools"] = "AI ツール",
            ["Nav_ShieldPrivacy"] = "保護とプライバシー",
            ["Nav_Applications"] = "アプリケーション",
            ["Nav_SpaceLens"] = "スペースレンズ",
            ["Nav_MyClutter"] = "重複・写真整理",
            ["Nav_Performance"] = "パフォーマンス",
            ["Nav_SystemHistory"] = "システムと履歴",
            ["Nav_Exclusions"] = "除外設定",

            ["Hero_SmartCare_Title"] = "スマートケア",
            ["Hero_SmartCare_Subtitle"] = "Windows の一時ファイル、GPU シェーダーキャッシュ、開発パッケージキャッシュ、重複したゲーム用再頒布パッケージを一括スキャンします。",
            ["Hero_AITools_Title"] = "AI ツール & 開発キャッシュ整理",
            ["Hero_AITools_Subtitle"] = "AI アシスタント、コードエディター、休眠中の node_modules / target / .venv、ローカル LLM 重み、Git ワークツリーの容量を安全に回収します。",
            ["Hero_ShieldPrivacy_Title"] = "保護・軽量化とプライバシー",
            ["Hero_ShieldPrivacy_Subtitle"] = "悪質なブラウザ通知のブロック、復元可能な Copilot / Recall / OS 広告の HKCU 設定切り替え、EXIF・Office メタデータ削除を行います。",
            ["Hero_Applications_Title"] = "アプリケーションと残存データ",
            ["Hero_Applications_Subtitle"] = "HKLM・HKCU のインストール済みアプリを監査し、アンインストール後の孤立 AppData フォルダーやオプトイン winget 更新を確認します。",
            ["Hero_SpaceLens_Title"] = "スペースレンズ",
            ["Hero_SpaceLens_Subtitle"] = "NVMe / SSD ドライブを占有しているフォルダーとファイルを視覚的な比率マップで探索します。",
            ["Hero_MyClutter_Title"] = "重複ファイル & 写真分析",
            ["Hero_MyClutter_Subtitle"] = "SHA-256 完全一致の重複、64 ビット dHash 連写写真、2D ラプラシアン分散によるピンぼけ写真、古いダウンロード、大容量ファイルを検出します。",
            ["Hero_Performance_Title"] = "パフォーマンスとスタートアップ",
            ["Hero_Performance_Subtitle"] = "レジストリ Run キーおよびスタートアップ項目を監査し、メモリと CPU の使用状況をリアルタイムに確認します。",
            ["Hero_Assistant_Title"] = "システム領域・履歴・スケジュール",
            ["Hero_Assistant_Subtitle"] = "Windows「システムと予約済み」領域のわかりやすい内訳、既知のストレージ不具合診断、クリーンアップ履歴、定期プレビュー通知を管理します。",

            ["Verb_Scan"] = "スキャン",
            ["Verb_Audit"] = "監査",
            ["Verb_MapDrive"] = "マップ作成",
            ["Verb_Analyze"] = "分析",
            ["Verb_Refresh"] = "更新",

            ["Scanning_Title"] = "ローカル Windows パスをスキャン中…",
            ["Btn_Stop"] = "停止",
            ["Search_Placeholder"] = "パスまたは項目を絞り込む…",
            ["Btn_SqueezePhotos"] = "写真を軽量化…",
            ["Chk_RecycleBin"] = "ごみ箱へ移動（安全）",
            ["Btn_Rescan"] = "再スキャン",
            ["Btn_Clean"] = "クリーンアップ",
            ["Btn_Dismiss"] = "閉じる",
            ["Summary_ZeroSelected"] = "0 B 選択中 · 上のリストから整理する項目を選択してください",

            ["Menu_ShowInExplorer"] = "エクスプローラーで表示",
            ["Menu_CopyPath"] = "パスをコピー",
            ["Menu_AddToExclusions"] = "除外リストに追加",

            ["Apps_OrphanedHeader"] = "孤立した AppData 残存フォルダー",
            ["Apps_InstalledHeader"] = "インストール済み Win32 アプリ (HKLM & HKCU)",
            ["Apps_TabInstalled"] = "インストール済み",
            ["Apps_TabUpdates"] = "アプリ更新 (オプトイン)",
            ["Btn_Uninstall"] = "アンインストール",

            ["Updater_Title"] = "Windows パッケージ マネージャー (winget) アプリ更新",
            ["Updater_OptInSwitch"] = "オプトイン アプリ更新（「確認」をクリックした時のみ winget 経由で通信します）",
            ["Updater_CheckWithoutInstalling"] = "インストールせずに確認",
            ["Updater_UpgradeSelected"] = "選択項目を更新",
            ["Updater_CopyCommand"] = "winget コマンドをコピー",
            ["Updater_OfflineHint"] = "既定では完全にオフラインです。上のオプトインを有効にすると、インストールせずに winget の利用可能な更新を確認できます。",

            ["Excl_Title"] = "パスとフォルダーの除外設定",
            ["Excl_Subtitle"] = "除外されたファイルとフォルダーは、すべてのスキャンおよびクリーンアップ対象から保護されます。",
            ["Excl_Browse"] = "参照…",
            ["Excl_Add"] = "除外を追加",
            ["Excl_Remove"] = "削除",
            ["Excl_Done"] = "完了",
            ["Excl_EmptyHint"] = "カスタム除外はまだありません。項目を右クリックするか、上からフォルダーを追加してください。"
        };

        Dictionary<string, string> zhHans = new(StringComparer.Ordinal)
        {
            ["Badge_Demo"] = "演示",
            ["Badge_OfflineOptIn"] = "默认离线 · 手动开启联网",
            ["Header_LanguageTooltip"] = "实时切换界面语言",
            ["Header_FreeSuffix"] = "可用",
            ["Tooltip_Minimize"] = "最小化",
            ["Tooltip_Maximize"] = "最大化 / 还原",
            ["Tooltip_Close"] = "关闭",

            ["Nav_SmartCare"] = "智能清理",
            ["Nav_AITools"] = "AI 工具",
            ["Nav_ShieldPrivacy"] = "防护与隐私",
            ["Nav_Applications"] = "应用程序",
            ["Nav_SpaceLens"] = "空间透视",
            ["Nav_MyClutter"] = "重复与照片",
            ["Nav_Performance"] = "性能与启动",
            ["Nav_SystemHistory"] = "系统与历史",
            ["Nav_Exclusions"] = "排除列表",

            ["Hero_SmartCare_Title"] = "智能清理",
            ["Hero_SmartCare_Subtitle"] = "一键扫描 Windows 系统临时文件、GPU 着色器缓存、开发者包管理器缓存以及重复的游戏运行库安装包。",
            ["Hero_AITools_Title"] = "AI 工具与项目缓存清理",
            ["Hero_AITools_Subtitle"] = "安全释放 AI 助手、代码编辑器、闲置 30 天以上的 node_modules/target/.venv 目录、本地大模型权重及 Git 工作树空间。",
            ["Hero_ShieldPrivacy_Title"] = "隐私防护与系统精简",
            ["Hero_ShieldPrivacy_Subtitle"] = "拦截浏览器恶意推送通知，切换带快照还原与漂移检测的 Copilot/Recall/系统广告 HKCU 开关，并本地擦除文件元数据。",
            ["Hero_Applications_Title"] = "应用程序与卸载残留",
            ["Hero_Applications_Subtitle"] = "审计 HKLM 与 HKCU 已安装桌面软件，清扫卸载遗留的孤立 AppData 文件夹，并按需预览可选的 winget 应用更新。",
            ["Hero_SpaceLens_Title"] = "磁盘空间透视",
            ["Hero_SpaceLens_Subtitle"] = "以交互式比例视图直观呈现占用 NVMe 或 SSD 磁盘空间的目录与大型文件。",
            ["Hero_MyClutter_Title"] = "重复文件与模糊照片",
            ["Hero_MyClutter_Subtitle"] = "定位 SHA-256 精确重复文件、64 位 dHash 连拍相似照片、二维拉普拉斯方差模糊失焦照片、陈旧下载与大文件。",
            ["Hero_Performance_Title"] = "性能与开机启动项",
            ["Hero_Performance_Subtitle"] = "检查 Windows 注册表与启动文件夹中的自启动项目，并实时查看内存与 CPU 占用进程。",
            ["Hero_Assistant_Title"] = "系统存储解析、历史与计划",
            ["Hero_Assistant_Subtitle"] = "通俗解析 Windows“系统与保留空间”、检测已知系统存储膨胀漏洞、导出清理审计日志并配置只读预览提醒。",

            ["Verb_Scan"] = "扫描",
            ["Verb_Audit"] = "审计",
            ["Verb_MapDrive"] = "分析磁盘",
            ["Verb_Analyze"] = "分析",
            ["Verb_Refresh"] = "刷新",

            ["Scanning_Title"] = "正在扫描本地 Windows 路径…",
            ["Btn_Stop"] = "停止",
            ["Search_Placeholder"] = "筛选路径或项目…",
            ["Btn_SqueezePhotos"] = "无损压缩照片…",
            ["Chk_RecycleBin"] = "移至回收站（更安全）",
            ["Btn_Rescan"] = "重新扫描",
            ["Btn_Clean"] = "清理",
            ["Btn_Dismiss"] = "关闭",
            ["Summary_ZeroSelected"] = "已选 0 B · 请在上方勾选要清理的项目",

            ["Menu_ShowInExplorer"] = "在资源管理器中显示",
            ["Menu_CopyPath"] = "复制路径",
            ["Menu_AddToExclusions"] = "添加到排除列表",

            ["Apps_OrphanedHeader"] = "孤立的 AppData 卸载残留",
            ["Apps_InstalledHeader"] = "已安装的 Win32 应用程序 (HKLM & HKCU)",
            ["Apps_TabInstalled"] = "已安装应用",
            ["Apps_TabUpdates"] = "应用更新 (手动开启)",
            ["Btn_Uninstall"] = "卸载",

            ["Updater_Title"] = "通过 Windows 程序包管理器 (winget) 检查更新",
            ["Updater_OptInSwitch"] = "手动开启应用更新器（仅在您点击“检查”时通过 winget 联网）",
            ["Updater_CheckWithoutInstalling"] = "仅检查不安装",
            ["Updater_UpgradeSelected"] = "升级所选应用",
            ["Updater_CopyCommand"] = "复制 winget 命令",
            ["Updater_OfflineHint"] = "默认严格保持离线。开启上方选项后，可调用 winget 安全预览可用更新而不会自动安装。",

            ["Excl_Title"] = "路径与文件夹排除列表",
            ["Excl_Subtitle"] = "被排除的文件和目录树将在所有扫描器与清理操作中自动跳过。",
            ["Excl_Browse"] = "浏览…",
            ["Excl_Add"] = "添加排除项",
            ["Excl_Remove"] = "移除",
            ["Excl_Done"] = "完成",
            ["Excl_EmptyHint"] = "暂无自定义排除路径。可右键点击任意扫描结果或在上方添加文件夹。"
        };

        return new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
        {
            ["en"] = en,
            ["es"] = es,
            ["de"] = de,
            ["fr"] = fr,
            ["ja"] = ja,
            ["zh-Hans"] = zhHans
        };
    }
}
