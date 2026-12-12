using System.Windows.Media;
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
            "Sweep Windows system junk, DirectX & NVIDIA/AMD shader caches, and developer package caches in one safe pass.",
            "\uE945",
            ColorFromHex("#6366F1"),
            ColorFromHex("#8B5CF6"),
            ColorFromHex("#2563EB"),
            "#818CF8",
            "#C084FC",
            "Scan",
            [
                new("\uE74D", "System Junk & Update Caches", @"%TEMP%, CrashDumps, Windows Error Reporting, ThumbCache & SoftwareDistribution"),
                new("\uE7F4", "DirectX, NVIDIA, AMD & Intel Shaders", "Reclaims stale compiled GPU pipeline caches while skipping locked active shaders"),
                new("\uE943", "Developer Toolchains & WSL2 Insights", "NuGet, npm, pnpm, Bun, Cargo, Gradle, pip, uv, Go & read-only WSL2 ext4.vhdx inspection")
            ]),
        new(
            ToolSection.AITools,
            "AI Tools",
            "AI Tools & Worktrees",
            "Reclaim gigabytes from AI desktop apps, coding editors, local LLM stores, and parallel agent git worktrees.",
            "\uE950",
            ColorFromHex("#A855F7"),
            ColorFromHex("#EC4899"),
            ColorFromHex("#6366F1"),
            "#C084FC",
            "#F472B6",
            "Scan",
            [
                new("\uE945", "Claude, ChatGPT, Codex, Gemini & Grok", "Cleans rebuildable Electron caches & VM bundles while preserving logins & CLAUDE.md / AGENTS.md"),
                new("\uE943", "Cursor, Windsurf & GitHub Copilot", "Purges stale V8 CachedData, GPUCache, and editor webview artifacts"),
                new("\uE8AD", "Opt-In LLM Weights & Agent Worktrees", "Ollama / LM Studio / HuggingFace models and git worktrees stay unchecked with dirty-tree warnings")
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
            "My Clutter",
            "Uncover verified byte-identical duplicate files, forgotten 90+ day downloads, and 100 MB+ disk hogs.",
            "\uE8C8",
            ColorFromHex("#D946EF"),
            ColorFromHex("#EC4899"),
            ColorFromHex("#8B5CF6"),
            "#E879F9",
            "#F472B6",
            "Scan",
            [
                new("\uE8C8", "3-Stage Exact SHA-256 Duplicate Engine", "Size grouping → 16 KB head+tail pre-hash → full SHA-256, keeping oldest original unselected"),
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
            "Assistant",
            "Hygiene Assistant",
            "Actionable local storage insights, WSL2 virtual disk compaction tips, and active SafetyPolicy protections.",
            "\uE9CE",
            ColorFromHex("#4F46E5"),
            ColorFromHex("#06B6D4"),
            ColorFromHex("#818CF8"),
            "#818CF8",
            "#22D3EE",
            "Refresh",
            [
                new("\uE72E", "Hard SafetyPolicy Guard Active", @"Protects C:\Windows\System32, Program Files, SSH keys, .env, auth.json, CLAUDE.md & AGENTS.md"),
                new("\uEDA2", "WSL2 VHDX Offline Compaction Guide", "Step-by-step commands to shrink sparse Ubuntu & Docker ext4.vhdx virtual disks safely"),
                new("\uE74D", "Recycle-Bin-First Architecture", "Uses native Win32 SHFileOperationW (FOF_ALLOWUNDO) so cleaned files remain restorable")
            ])
    ];

    public static IReadOnlyList<SectionVisualDescriptor> PrimarySidebarSections =>
        AllSections.Where(s => s.Section != ToolSection.Assistant).ToList();

    public static SectionVisualDescriptor Get(ToolSection section) =>
        AllSections.First(s => s.Section == section);

    public static Color ColorFromHex(string hex) =>
        (Color)ColorConverter.ConvertFromString(hex);
}
