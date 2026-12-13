using System.Windows.Media;
using ClearMyWindows.Core.Localization;
using ClearMyWindows.Core.Models;

namespace ClearMyWindows.App.Themes;

public sealed record HeroFeaturePoint(string IconGlyph, string Title, string Detail);

public sealed record SectionVisualDescriptor(
    ToolSection Section,
    string NavTitle,
    string HeroTitle,
    string HeroSubtitle,
    string IconGlyph,
    Color PrimaryAurora,
    Color SecondaryAurora,
    Color TertiaryAurora,
    string AccentHex,
    string SecondaryAccentHex,
    string ActionVerb,
    IReadOnlyList<HeroFeaturePoint> Features);

public static class SectionThemeCatalog
{
    private static readonly IReadOnlyList<SectionVisualDescriptor> AllSections =
    [
        new(
            ToolSection.SmartCare,
            "Smart Care",
            "Smart Care",
            "Sweep Windows system junk, GPU shader caches, developer package stores, and duplicate PC gaming redistributables in one pass.",
            "\uE945",
            ColorFromHex("#6366F1"),
            ColorFromHex("#8B5CF6"),
            ColorFromHex("#2563EB"),
            "#818CF8",
            "#C084FC",
            "Scan",
            [
                new("\uE74D", "System Junk, Shaders & Update Caches", @"%TEMP%, CrashDumps, WER, SoftwareDistribution, and DirectX / NVIDIA / AMD / Intel shaders"),
                new("\uE943", "Developer Toolchains & WSL2 / Docker VHDX", "NuGet, npm, pnpm, Bun, Cargo, Gradle, pip, uv, Go & guided VirtDisk.dll .vhdx compaction"),
                new("\uE7FC", "PC Gaming Redistributables & Crash Dumps", "Finds duplicate Steam, Epic & GOG _CommonRedist installers (DirectX, VC++, PhysX) and engine crash dumps")
            ]),
        new(
            ToolSection.AITools,
            "AI Tools",
            "AI Tools & Dev Purge",
            "Reclaim space from AI assistants, coding editors, dormant node_modules/target/.venv projects, local LLM stores & git worktrees.",
            "\uE950",
            ColorFromHex("#A855F7"),
            ColorFromHex("#EC4899"),
            ColorFromHex("#6366F1"),
            "#C084FC",
            "#F472B6",
            "Scan",
            [
                new("\uE945", "Claude, ChatGPT, Codex, Gemini & Grok", "Cleans rebuildable Electron caches & VM bundles while preserving logins & CLAUDE.md / AGENTS.md"),
                new("\uE943", "Developer Project Purge (30+ Day Safe Rule)", "Finds dormant node_modules, Cargo target, Python .venv & .NET bin/obj while locking dirty git repos"),
                new("\uE8AD", "Opt-In LLM Weights & Agent Worktrees", "Ollama / LM Studio / HuggingFace models and git worktrees stay unchecked with dirty-tree warnings")
            ]),
        new(
            ToolSection.ShieldPrivacy,
            "Shield & Privacy",
            "Shield, Debloat & Privacy",
            "Block browser push scams, toggle reversible HKCU Copilot/Recall/OS-ad debloat with drift detection, and scrub file metadata.",
            "\uEA18",
            ColorFromHex("#10B981"),
            ColorFromHex("#06B6D4"),
            ColorFromHex("#2563EB"),
            "#34D399",
            "#22D3EE",
            "Audit",
            [
                new("\uEA18", "Browser Push Scam Nuker & Persistence Audit", "Blocks deceptive Chrome, Edge, Brave, Opera, Vivaldi, Arc & Firefox push grants with profile backups"),
                new("\uE713", "Reversible Copilot, Recall & Win11 Debloat", "Transparent HKCU switches with JSON undo snapshots, post-Windows-Update drift detection & context-menu ghost cleanup"),
                new("\uE72E", "Offline Metadata Scrubber & Tracking-URL Cleaner", "Strips JPEG/PNG/WebP EXIF/GPS & Office OpenXML author fields locally and scrubs utm_* / fbclid / gclid links")
            ]),
        new(
            ToolSection.Applications,
            "Applications",
            "Applications & Leftovers",
            "Inspect installed Win32 software across HKLM & HKCU and sweep orphaned AppData folders left behind after uninstalls.",
            "\uE71D",
            ColorFromHex("#0EA5E9"),
            ColorFromHex("#06B6D4"),
            ColorFromHex("#3B82F6"),
            "#38BDF8",
            "#22D3EE",
            "Scan",
            [
                new("\uE71D", "64-Bit & WOW6432Node Win32 Registry", "Audits installed desktop apps with estimated footprints and official vendor uninstallers"),
                new("\uE8B7", "Orphaned %APPDATA% & %LOCALAPPDATA% Finder", "Cross-checks top-level AppData directories against installed apps, active processes & vendor allowlists"),
                new("\uE74D", "Recycle-Bin-First Leftover Removal", "Moves abandoned Roaming & Local AppData remnants safely to the Windows Recycle Bin")
            ]),
        new(
            ToolSection.SpaceLens,
            "Space Lens",
            "Space Lens",
            "Build an interactive proportional map of folders and files occupying your NVMe or SSD drive.",
            "\uE80F",
            ColorFromHex("#2563EB"),
            ColorFromHex("#14B8A6"),
            ColorFromHex("#06B6D4"),
            "#2DD4BF",
            "#60A5FA",
            "Map Drive",
            [
                new("\uEDA2", "Fast Async Directory Tree Engine", "Enumerates drive hierarchies asynchronously with instant drill-down navigation"),
                new("\uE7BA", "NTFS Junction & Reparse-Point Safe", "Skips symbolic links and NTFS mount junctions automatically so scans never loop"),
                new("\uE8B7", "Direct Explorer & Exclusion Actions", "Reveal heavy directories in Windows Explorer or add protected workspaces to exclusions")
            ]),
        new(
            ToolSection.MyClutter,
            "My Clutter",
            "My Clutter & Photos",
            "Uncover verified SHA-256 duplicates, perceptual 64-bit dHash similar photos, 90+ day downloads, and 100 MB+ files.",
            "\uE8C8",
            ColorFromHex("#D946EF"),
            ColorFromHex("#EC4899"),
            ColorFromHex("#8B5CF6"),
            "#E879F9",
            "#F472B6",
            "Scan",
            [
                new("\uE8C8", "3-Stage Exact SHA-256 & Perceptual dHash Photos", "Byte-identical duplicate verification plus 64-bit dHash burst-photo clustering & lossless Media Squeezer"),
                new("\uE896", "Stale Downloads (90+ Days)", "Surfaces old ISOs, zips, and installers sitting untouched in Downloads"),
                new("\uE7C3", "Large Files (100 MB+)", "Lists heavy video captures and archives unchecked by default for deliberate review")
            ]),
        new(
            ToolSection.Performance,
            "Performance",
            "Performance & Startup",
            "Audit Windows boot startup entries across Registry Run keys and inspect live memory & CPU consumers.",
            "\uE9D9",
            ColorFromHex("#F97316"),
            ColorFromHex("#F59E0B"),
            ColorFromHex("#EF4444"),
            "#FB923C",
            "#FBBF24",
            "Analyze",
            [
                new("\uE7E8", "Registry & Startup Folder Audit", @"Inspects HKCU\...\Run, HKLM\...\Run, WOW6432Node, and Start Menu Startup items with impact ratings"),
                new("\uE9D9", "Live Working-Set & CPU Monitor", "Samples active processes sorted by physical RAM footprint and cumulative CPU time"),
                new("\uE946", "Zero Background Bloat", "Runs 100% on-demand with no kernel drivers, resident services, or telemetry hooks")
            ]),
        new(
            ToolSection.Assistant,
            "System & History",
            "System Storage, History & Scheduler",
            "Plain-English Windows 'System & Reserved' breakdown, known storage-bug alerts, cleanup history logs, and scheduled preview scans.",
            "\uE9CE",
            ColorFromHex("#4F46E5"),
            ColorFromHex("#06B6D4"),
            ColorFromHex("#818CF8"),
            "#818CF8",
            "#22D3EE",
            "Refresh",
            [
                new("\uEDA2", "'System & Reserved' Explainer & Bug Detector", "Explains hiberfil.sys, pagefile.sys, Windows.old & VHDX disks and detects CapabilityAccessManager.db-wal leaks"),
                new("\uE81C", "Cleanup History, .txt Audit Export & Trends", "Tracks every Recycle-Bin cleanup batch with restore guidance and 'What Grew Since Last Scan' deltas"),
                new("\uE787", "Scheduled Preview Scans & DriverStore Cleaner", "Configurable Daily/Weekly read-only preview notifications + VirtDisk.dll VHDX compactor & pnputil")
            ])
    ];

    public static IReadOnlyList<SectionVisualDescriptor> PrimarySidebarSections =>
        AllSections.Where(s => s.Section != ToolSection.Assistant).ToList();

    public static IReadOnlyList<SectionVisualDescriptor> GetLocalizedPrimarySidebarSections(AppLocalizer localizer) =>
        AllSections
            .Where(s => s.Section != ToolSection.Assistant)
            .Select(s => LocalizeDescriptor(s, localizer))
            .ToList();

    public static SectionVisualDescriptor Get(ToolSection section) =>
        AllSections.First(s => s.Section == section);

    public static SectionVisualDescriptor GetLocalized(ToolSection section, AppLocalizer localizer) =>
        LocalizeDescriptor(Get(section), localizer);

    private static SectionVisualDescriptor LocalizeDescriptor(SectionVisualDescriptor baseDesc, AppLocalizer loc)
    {
        (string navKey, string titleKey, string subKey, string verbKey, string featPrefix) = baseDesc.Section switch
        {
            ToolSection.SmartCare => ("Nav_SmartCare", "Hero_SmartCare_Title", "Hero_SmartCare_Subtitle", "Verb_Scan", "SmartCare"),
            ToolSection.AITools => ("Nav_AITools", "Hero_AITools_Title", "Hero_AITools_Subtitle", "Verb_Scan", "AITools"),
            ToolSection.ShieldPrivacy => ("Nav_ShieldPrivacy", "Hero_ShieldPrivacy_Title", "Hero_ShieldPrivacy_Subtitle", "Verb_Audit", "ShieldPrivacy"),
            ToolSection.Applications => ("Nav_Applications", "Hero_Applications_Title", "Hero_Applications_Subtitle", "Verb_Scan", "Applications"),
            ToolSection.SpaceLens => ("Nav_SpaceLens", "Hero_SpaceLens_Title", "Hero_SpaceLens_Subtitle", "Verb_MapDrive", "SpaceLens"),
            ToolSection.MyClutter => ("Nav_MyClutter", "Hero_MyClutter_Title", "Hero_MyClutter_Subtitle", "Verb_Scan", "MyClutter"),
            ToolSection.Performance => ("Nav_Performance", "Hero_Performance_Title", "Hero_Performance_Subtitle", "Verb_Analyze", "Performance"),
            _ => ("Nav_SystemHistory", "Hero_Assistant_Title", "Hero_Assistant_Subtitle", "Verb_Refresh", "Assistant")
        };

        List<HeroFeaturePoint> localizedFeatures = [];
        for (int i = 0; i < baseDesc.Features.Count; i++)
        {
            HeroFeaturePoint rawFeat = baseDesc.Features[i];
            int idx = i + 1;
            localizedFeatures.Add(new HeroFeaturePoint(
                rawFeat.IconGlyph,
                loc[$"Feat_{featPrefix}_{idx}_Title"],
                loc[$"Feat_{featPrefix}_{idx}_Detail"]));
        }

        return baseDesc with
        {
            NavTitle = loc[navKey],
            HeroTitle = loc[titleKey],
            HeroSubtitle = loc[subKey],
            ActionVerb = loc[verbKey],
            Features = localizedFeatures
        };
    }

    public static Color ColorFromHex(string hex) =>
        (Color)ColorConverter.ConvertFromString(hex);
}
