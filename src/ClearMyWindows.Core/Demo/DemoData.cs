using ClearMyWindows.Core.Models;

namespace ClearMyWindows.Core.Demo;

/// <summary>
/// Realistic synthetic Windows 11 dataset (C:\Users\Alex\...) for --demo mode.
/// Performs zero disk reads, zero registry mutations, and zero deletions.
/// </summary>
public static class DemoData
{
    private const long MiB = 1024L * 1024L;
    private const long GiB = 1024L * 1024L * 1024L;

    private static long FromGiB(double gib) => (long)Math.Round(gib * GiB);
    private static long FromMiB(double mib) => (long)Math.Round(mib * MiB);

    public static SystemHealthSnapshot GetSystemHealth() => new()
    {
        CpuLoadPercent = 14.0,
        UsedMemoryBytes = FromGiB(18.4),
        TotalMemoryBytes = FromGiB(32.0),
        FreeDiskBytes = FromGiB(143.6),
        TotalDiskBytes = FromGiB(512.0),
        SystemDriveName = "C:"
    };

    public static ScanReport GetSmartCareReport()
    {
        DateTimeOffset now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

        ScanCategoryGroup systemGroup = new()
        {
            Key = "system",
            Title = "System Junk",
            Description = "Temporary files, CrashDumps, Windows Error Reporting & Update downloads.",
            AccentHex = "#6366F1",
            IconGlyph = "\uE74D",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-sys-wu",
                    Title = "Windows Update & Delivery Optimization",
                    Path = @"C:\Windows\SoftwareDistribution\Download",
                    SizeBytes = FromGiB(1.8),
                    CategoryKey = "system",
                    Subtitle = "Staged Windows Update payloads · 312 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-2)
                },
                new ScanItem
                {
                    Id = "demo-sys-temp",
                    Title = "User Temporary Files",
                    Path = @"C:\Users\Alex\AppData\Local\Temp",
                    SizeBytes = FromGiB(1.3),
                    CategoryKey = "system",
                    Subtitle = "Transient app & installer scratch files · 4,819 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddHours(-3)
                },
                new ScanItem
                {
                    Id = "demo-sys-dumps",
                    Title = "Application CrashDumps",
                    Path = @"C:\Users\Alex\AppData\Local\CrashDumps",
                    SizeBytes = FromGiB(0.7),
                    CategoryKey = "system",
                    Subtitle = "User-mode .dmp process crash dumps · 14 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-6)
                },
                new ScanItem
                {
                    Id = "demo-sys-wer",
                    Title = "Windows Error Reporting Archives",
                    Path = @"C:\Users\Alex\AppData\Local\Microsoft\Windows\WER",
                    SizeBytes = FromGiB(0.4),
                    CategoryKey = "system",
                    Subtitle = "Queued & archived crash reports · 128 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-4)
                },
                new ScanItem
                {
                    Id = "demo-sys-thumb",
                    Title = "Explorer Thumbnail Cache (thumbcache_*.db)",
                    Path = @"C:\Users\Alex\AppData\Local\Microsoft\Windows\Explorer",
                    SizeBytes = FromMiB(248),
                    CategoryKey = "system",
                    Subtitle = "Explorer thumbnail database insight · 9 databases",
                    SafetyLevel = CleanupSafetyLevel.ReadOnlyInsight,
                    IsSelectedByDefault = false,
                    WarningBadge = "ThumbCache insight",
                    LastModified = now.AddHours(-1)
                }
            ]
        };

        ScanCategoryGroup shaderGroup = new()
        {
            Key = "shaders",
            Title = "GPU Shader Caches",
            Description = "Compiled DirectX 12, NVIDIA DXCache & Vulkan pipeline caches.",
            AccentHex = "#8B5CF6",
            IconGlyph = "\uE7F4",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-gpu-nv",
                    Title = "NVIDIA DXCache",
                    Path = @"C:\Users\Alex\AppData\Local\NVIDIA\DXCache",
                    SizeBytes = FromGiB(1.6),
                    CategoryKey = "shaders",
                    Subtitle = "NVIDIA DirectX 12 compiled shader cache · 246 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddHours(-5)
                },
                new ScanItem
                {
                    Id = "demo-gpu-d3d",
                    Title = "DirectX D3DSCache",
                    Path = @"C:\Users\Alex\AppData\Local\D3DSCache",
                    SizeBytes = FromGiB(0.9),
                    CategoryKey = "shaders",
                    Subtitle = "Direct3D pipeline state & shader cache · 184 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-1)
                },
                new ScanItem
                {
                    Id = "demo-gpu-gl",
                    Title = "NVIDIA GLCache & Vulkan Pipelines",
                    Path = @"C:\Users\Alex\AppData\Local\NVIDIA\GLCache",
                    SizeBytes = FromGiB(0.6),
                    CategoryKey = "shaders",
                    Subtitle = "OpenGL & Vulkan shader binaries · 97 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-3)
                }
            ]
        };

        ScanCategoryGroup devGroup = new()
        {
            Key = "devtools",
            Title = "Developer Toolchains",
            Description = "pnpm, NuGet, Cargo, Gradle, Astral uv, pip & Visual Studio MEF caches.",
            AccentHex = "#06B6D4",
            IconGlyph = "\uE943",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-dev-pnpm",
                    Title = "pnpm Content Store",
                    Path = @"C:\Users\Alex\AppData\Local\pnpm\store",
                    SizeBytes = FromGiB(1.9),
                    CategoryKey = "devtools",
                    Subtitle = "Content-addressable pnpm package store · 31,420 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-1)
                },
                new ScanItem
                {
                    Id = "demo-dev-nuget",
                    Title = "NuGet HTTP & v3 Cache",
                    Path = @"C:\Users\Alex\.nuget\http-cache",
                    SizeBytes = FromGiB(1.4),
                    CategoryKey = "devtools",
                    Subtitle = "Cached NuGet feed metadata & .nupkg payloads · 2,190 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddHours(-8)
                },
                new ScanItem
                {
                    Id = "demo-dev-cargo",
                    Title = "Rust Cargo Registry Cache",
                    Path = @"C:\Users\Alex\.cargo\registry\cache",
                    SizeBytes = FromGiB(1.1),
                    CategoryKey = "devtools",
                    Subtitle = "Downloaded crates.io .crate archives · 1,408 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-5)
                },
                new ScanItem
                {
                    Id = "demo-dev-gradle",
                    Title = "Gradle Build Caches",
                    Path = @"C:\Users\Alex\.gradle\caches",
                    SizeBytes = FromGiB(0.8),
                    CategoryKey = "devtools",
                    Subtitle = "JVM dependency & artifact transform cache · 6,312 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-9)
                },
                new ScanItem
                {
                    Id = "demo-dev-uv",
                    Title = "Astral uv & pip Wheel Cache",
                    Path = @"C:\Users\Alex\AppData\Local\uv\cache",
                    SizeBytes = FromGiB(0.6),
                    CategoryKey = "devtools",
                    Subtitle = "Python wheel & source distribution cache · 894 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-2)
                },
                new ScanItem
                {
                    Id = "demo-dev-vs",
                    Title = "Visual Studio ComponentModelCache (17.0_a94f12)",
                    Path = @"C:\Users\Alex\AppData\Local\Microsoft\VisualStudio\17.0_a94f12\ComponentModelCache",
                    SizeBytes = FromGiB(0.4),
                    CategoryKey = "devtools",
                    Subtitle = "MEF composition cache · 42 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-3)
                }
            ]
        };

        ScanCategoryGroup gamingGroup = new()
        {
            Key = "gaming",
            Title = "PC Gaming & Crash Dumps",
            Description = "Duplicate Steam/Epic _CommonRedist installers (DirectX, VC++, PhysX) & Unreal/Unity crash dumps.",
            AccentHex = "#10B981",
            IconGlyph = "\uE7FC",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-game-redist",
                    Title = "StarfieldHorizon · _CommonRedist",
                    Path = @"D:\SteamLibrary\steamapps\common\StarfieldHorizon\_CommonRedist",
                    SizeBytes = FromGiB(0.9),
                    CategoryKey = "gaming",
                    Subtitle = "Duplicate DirectX / VC++ 2022 / PhysX setup installers · 38 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-14)
                },
                new ScanItem
                {
                    Id = "demo-game-crashes",
                    Title = "Unreal Engine Crash Report Dumps",
                    Path = @"C:\Users\Alex\AppData\Local\StarfieldHorizon\Saved\Crashes",
                    SizeBytes = FromGiB(0.4),
                    CategoryKey = "gaming",
                    Subtitle = "Game crash minidumps & engine logs · 24 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-3)
                }
            ]
        };

        ScanCategoryGroup wslGroup = new()
        {
            Key = "wsl",
            Title = "WSL2 & Docker Virtual Disks (Guided Compactor)",
            Description = "Sparse .vhdx virtual disks — compact unused blocks via VirtDisk.dll without deleting distros.",
            AccentHex = "#38BDF8",
            IconGlyph = "\uEDA2",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-wsl-ubuntu",
                    Title = "WSL2 Virtual Disk (Ubuntu-24.04)",
                    Path = @"C:\Users\Alex\AppData\Local\Packages\CanonicalGroupLimited.Ubuntu24.04LTS\LocalState\ext4.vhdx",
                    SizeBytes = FromGiB(28.4),
                    CategoryKey = "wsl",
                    Subtitle = "Sparse ext4.vhdx · Compact live unused blocks via Guided VHDX Compactor (VirtDisk.dll)",
                    SafetyLevel = CleanupSafetyLevel.ReadOnlyInsight,
                    IsSelectedByDefault = false,
                    WarningBadge = "Compactor Ready · VHDX",
                    LastModified = now.AddHours(-2)
                },
                new ScanItem
                {
                    Id = "demo-wsl-docker",
                    Title = "Docker Engine Virtual Disk (docker_data.vhdx)",
                    Path = @"C:\Users\Alex\AppData\Local\Docker\wsl\disk\docker_data.vhdx",
                    SizeBytes = FromGiB(16.2),
                    CategoryKey = "wsl",
                    Subtitle = "Docker container layer store · Compact via Guided VHDX Compactor",
                    SafetyLevel = CleanupSafetyLevel.ReadOnlyInsight,
                    IsSelectedByDefault = false,
                    WarningBadge = "Compactor Ready · VHDX",
                    LastModified = now.AddHours(-6)
                }
            ]
        };

        return new ScanReport
        {
            Section = ToolSection.SmartCare,
            Groups = [devGroup, systemGroup, shaderGroup, gamingGroup, wslGroup],
            Duration = TimeSpan.FromSeconds(1.4),
            ScannedLocations = 42,
            IsDemo = true
        };
    }

    public static ScanReport GetAIToolsReport()
    {
        DateTimeOffset now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

        ScanCategoryGroup assistants = new()
        {
            Key = "assistants",
            Title = "AI Desktop & CLI Caches",
            Description = "Safe caches & VM bundles for Claude, ChatGPT, Codex, Gemini, Antigravity & Grok.",
            AccentHex = "#A855F7",
            IconGlyph = "\uE945",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-ai-claude-vm",
                    Title = "Claude Sandbox VM Bundles",
                    Path = @"C:\Users\Alex\AppData\Roaming\Claude\vm_bundles",
                    SizeBytes = FromGiB(3.2),
                    CategoryKey = "assistants",
                    Subtitle = "Cached sandbox VM runtime bundles · 18 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-2)
                },
                new ScanItem
                {
                    Id = "demo-ai-antigravity",
                    Title = "Antigravity Browser & CachedData",
                    Path = @"C:\Users\Alex\AppData\Roaming\Antigravity\CachedData",
                    SizeBytes = FromGiB(1.4),
                    CategoryKey = "assistants",
                    Subtitle = "Old V8 compiled bundle & webview caches · 640 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddHours(-6)
                },
                new ScanItem
                {
                    Id = "demo-ai-claude-cache",
                    Title = "Claude Desktop & CLI Cache",
                    Path = @"C:\Users\Alex\AppData\Roaming\Claude\Cache",
                    SizeBytes = FromGiB(0.9),
                    CategoryKey = "assistants",
                    Subtitle = "Electron HTTP, GPUCache & shell-snapshots (CLAUDE.md preserved) · 1,290 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddHours(-2)
                },
                new ScanItem
                {
                    Id = "demo-ai-chatgpt-codex",
                    Title = "ChatGPT Desktop & OpenAI Codex Cache",
                    Path = @"C:\Users\Alex\.codex\cache",
                    SizeBytes = FromGiB(0.8),
                    CategoryKey = "assistants",
                    Subtitle = "Codex sandbox & log cache (auth.json & AGENTS.md preserved) · 512 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-1)
                },
                new ScanItem
                {
                    Id = "demo-ai-gemini-grok",
                    Title = "Gemini CLI & xAI Grok Cache",
                    Path = @"C:\Users\Alex\.gemini\cache",
                    SizeBytes = FromGiB(0.5),
                    CategoryKey = "assistants",
                    Subtitle = "Transient tool buffers & webview assets · 384 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-3)
                }
            ]
        };

        ScanCategoryGroup ides = new()
        {
            Key = "ai-ides",
            Title = "AI Code Editors (Cursor · Windsurf · Copilot)",
            Description = "Rebuildable Electron Cache, CachedData & GPU pipeline caches.",
            AccentHex = "#EC4899",
            IconGlyph = "\uE943",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-ai-cursor",
                    Title = "Cursor Cache & CachedData",
                    Path = @"C:\Users\Alex\AppData\Roaming\Cursor\CachedData",
                    SizeBytes = FromGiB(1.7),
                    CategoryKey = "ai-ides",
                    Subtitle = "Previous Cursor release V8 bytecode snapshots · 1,920 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-1)
                },
                new ScanItem
                {
                    Id = "demo-ai-windsurf",
                    Title = "Windsurf & GitHub Copilot Cache",
                    Path = @"C:\Users\Alex\AppData\Roaming\Windsurf\Cache",
                    SizeBytes = FromGiB(0.9),
                    CategoryKey = "ai-ides",
                    Subtitle = "Editor HTTP & completion index cache · 815 files",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-4)
                }
            ]
        };

        ScanCategoryGroup worktrees = new()
        {
            Key = "worktrees",
            Title = "Parallel Agent Git Worktrees (Opt-In)",
            Description = "Isolated agent git checkouts — unchecked by default with dirty-tree warnings.",
            AccentHex = "#F59E0B",
            IconGlyph = "\uE8AD",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-wt-claude",
                    Title = "Claude Code Worktree · feat-billing-v2",
                    Path = @"C:\Users\Alex\.claude\worktrees\feat-billing-v2",
                    SizeBytes = FromGiB(1.6),
                    CategoryKey = "worktrees",
                    Subtitle = "Clean agent git worktree · 14,210 files",
                    SafetyLevel = CleanupSafetyLevel.OptIn,
                    IsSelectedByDefault = false,
                    WarningBadge = "Opt-in · Git worktree",
                    LastModified = now.AddDays(-7)
                },
                new ScanItem
                {
                    Id = "demo-wt-codex",
                    Title = "OpenAI Codex Worktree · hotfix-oauth-refresh",
                    Path = @"C:\Users\Alex\.codex\worktrees\hotfix-oauth-refresh",
                    SizeBytes = FromGiB(1.2),
                    CategoryKey = "worktrees",
                    Subtitle = "Uncommitted changes detected · 9,840 files",
                    SafetyLevel = CleanupSafetyLevel.WarningDirtyWorktree,
                    IsSelectedByDefault = false,
                    WarningBadge = "Uncommitted changes",
                    LastModified = now.AddHours(-4)
                }
            ]
        };

        ScanCategoryGroup models = new()
        {
            Key = "llm-models",
            Title = "Local LLM Weights (Opt-In)",
            Description = "Ollama, LM Studio & HuggingFace tensor blobs — strictly unchecked by default.",
            AccentHex = "#6366F1",
            IconGlyph = "\uE950",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-llm-ollama",
                    Title = "Ollama Models (qwen2.5-coder:32b, llama3.2:8b)",
                    Path = @"C:\Users\Alex\.ollama\models",
                    SizeBytes = FromGiB(24.0),
                    CategoryKey = "llm-models",
                    Subtitle = "GGUF model manifests & tensor blobs · 19 files",
                    SafetyLevel = CleanupSafetyLevel.OptIn,
                    IsSelectedByDefault = false,
                    WarningBadge = "Opt-in · Local model weights",
                    LastModified = now.AddDays(-11)
                },
                new ScanItem
                {
                    Id = "demo-llm-hf",
                    Title = "HuggingFace Hub Safetensors Cache",
                    Path = @"C:\Users\Alex\.cache\huggingface\hub",
                    SizeBytes = FromGiB(8.4),
                    CategoryKey = "llm-models",
                    Subtitle = "Cached safetensors & tokenizer repos · 142 files",
                    SafetyLevel = CleanupSafetyLevel.OptIn,
                    IsSelectedByDefault = false,
                    WarningBadge = "Opt-in · Local model weights",
                    LastModified = now.AddDays(-15)
                }
            ]
        };

        return new ScanReport
        {
            Section = ToolSection.AITools,
            Groups = [assistants, ides, worktrees, models],
            Duration = TimeSpan.FromSeconds(1.1),
            ScannedLocations = 29,
            IsDemo = true
        };
    }

    public static ApplicationsReport GetApplicationsReport()
    {
        DateTimeOffset now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

        return new ApplicationsReport
        {
            IsDemo = true,
            Duration = TimeSpan.FromSeconds(0.9),
            InstalledApps =
            [
                new InstalledAppInfo
                {
                    Id = "HKLM:Unity6000",
                    DisplayName = "Unity Editor 6000.0.28f1",
                    Publisher = "Unity Technologies ApS",
                    DisplayVersion = "6000.0.28f1",
                    EstimatedSizeBytes = FromGiB(9.8),
                    InstallLocation = @"C:\Program Files\Unity\Hub\Editor\6000.0.28f1",
                    UninstallString = @"""C:\Program Files\Unity\Hub\Editor\6000.0.28f1\Editor\Uninstall.exe""",
                    RegistryHiveName = "HKLM"
                },
                new InstalledAppInfo
                {
                    Id = "HKLM:DockerDesktop",
                    DisplayName = "Docker Desktop",
                    Publisher = "Docker Inc.",
                    DisplayVersion = "4.36.0",
                    EstimatedSizeBytes = FromGiB(3.4),
                    InstallLocation = @"C:\Program Files\Docker\Docker",
                    UninstallString = @"""C:\Program Files\Docker\Docker\Docker Desktop Installer.exe"" uninstall",
                    RegistryHiveName = "HKLM"
                },
                new InstalledAppInfo
                {
                    Id = "HKLM:Blender43",
                    DisplayName = "Blender 4.3",
                    Publisher = "Blender Foundation",
                    DisplayVersion = "4.3.1",
                    EstimatedSizeBytes = FromGiB(1.6),
                    InstallLocation = @"C:\Program Files\Blender Foundation\Blender 4.3",
                    UninstallString = @"MsiExec.exe /I{7F8E24B1-4301-4A8D-B912-1042FA98C011}",
                    RegistryHiveName = "HKLM"
                },
                new InstalledAppInfo
                {
                    Id = "HKCU:VSCode",
                    DisplayName = "Microsoft Visual Studio Code",
                    Publisher = "Microsoft Corporation",
                    DisplayVersion = "1.96.2",
                    EstimatedSizeBytes = FromMiB(540),
                    InstallLocation = @"C:\Users\Alex\AppData\Local\Programs\Microsoft VS Code",
                    UninstallString = @"""C:\Users\Alex\AppData\Local\Programs\Microsoft VS Code\unins000.exe""",
                    RegistryHiveName = "HKCU"
                },
                new InstalledAppInfo
                {
                    Id = "HKLM:OBSStudio",
                    DisplayName = "OBS Studio",
                    Publisher = "OBS Project",
                    DisplayVersion = "31.0.0",
                    EstimatedSizeBytes = FromMiB(485),
                    InstallLocation = @"C:\Program Files\obs-studio",
                    UninstallString = @"""C:\Program Files\obs-studio\uninstall.exe""",
                    RegistryHiveName = "HKLM"
                },
                new InstalledAppInfo
                {
                    Id = "HKCU:Postman",
                    DisplayName = "Postman x64",
                    Publisher = "Postman",
                    DisplayVersion = "11.22.0",
                    EstimatedSizeBytes = FromMiB(430),
                    InstallLocation = @"C:\Users\Alex\AppData\Local\Postman",
                    UninstallString = @"""C:\Users\Alex\AppData\Local\Postman\Update.exe"" --uninstall",
                    RegistryHiveName = "HKCU"
                }
            ],
            OrphanedLeftovers =
            [
                new OrphanedAppDataItem
                {
                    FolderName = "JetBrains",
                    FullPath = @"C:\Users\Alex\AppData\Local\JetBrains",
                    Scope = "Local",
                    SizeBytes = FromGiB(2.1),
                    LastModified = now.AddDays(-64)
                },
                new OrphanedAppDataItem
                {
                    FolderName = "Slack",
                    FullPath = @"C:\Users\Alex\AppData\Roaming\Slack",
                    Scope = "Roaming",
                    SizeBytes = FromGiB(1.2),
                    LastModified = now.AddDays(-48)
                },
                new OrphanedAppDataItem
                {
                    FolderName = "DiscordCanary",
                    FullPath = @"C:\Users\Alex\AppData\Local\DiscordCanary",
                    Scope = "Local",
                    SizeBytes = FromMiB(790),
                    LastModified = now.AddDays(-92)
                },
                new OrphanedAppDataItem
                {
                    FolderName = "Zoom",
                    FullPath = @"C:\Users\Alex\AppData\Roaming\Zoom",
                    Scope = "Roaming",
                    SizeBytes = FromMiB(540),
                    LastModified = now.AddDays(-115)
                }
            ]
        };
    }

    public static SpaceLensNode GetSpaceLensRoot()
    {
        SpaceLensNode usersAlex = new()
        {
            Name = @"Users\Alex",
            FullPath = @"C:\Users\Alex",
            SizeBytes = FromGiB(176.4),
            FileCount = 248_910,
            DirectoryCount = 31_204,
            Children =
            [
                new SpaceLensNode
                {
                    Name = "AppData",
                    FullPath = @"C:\Users\Alex\AppData",
                    SizeBytes = FromGiB(68.2),
                    FileCount = 112_400,
                    DirectoryCount = 14_120,
                    ProportionOfParent = 68.2 / 176.4
                },
                new SpaceLensNode
                {
                    Name = "Projects",
                    FullPath = @"C:\Users\Alex\Projects",
                    SizeBytes = FromGiB(46.8),
                    FileCount = 98_200,
                    DirectoryCount = 12_450,
                    ProportionOfParent = 46.8 / 176.4
                },
                new SpaceLensNode
                {
                    Name = ".ollama",
                    FullPath = @"C:\Users\Alex\.ollama",
                    SizeBytes = FromGiB(24.0),
                    FileCount = 19,
                    DirectoryCount = 6,
                    ProportionOfParent = 24.0 / 176.4
                },
                new SpaceLensNode
                {
                    Name = "Downloads",
                    FullPath = @"C:\Users\Alex\Downloads",
                    SizeBytes = FromGiB(21.6),
                    FileCount = 342,
                    DirectoryCount = 28,
                    ProportionOfParent = 21.6 / 176.4
                },
                new SpaceLensNode
                {
                    Name = "Videos",
                    FullPath = @"C:\Users\Alex\Videos",
                    SizeBytes = FromGiB(15.8),
                    FileCount = 64,
                    DirectoryCount = 9,
                    ProportionOfParent = 15.8 / 176.4
                }
            ]
        };

        double totalUsed = 368.4;
        SpaceLensNode root = new()
        {
            Name = @"Local Disk (C:)",
            FullPath = @"C:\",
            SizeBytes = FromGiB(totalUsed),
            FileCount = 612_480,
            DirectoryCount = 89_310,
            ProportionOfParent = 1.0,
            Children =
            [
                usersAlex,
                new SpaceLensNode
                {
                    Name = "Program Files",
                    FullPath = @"C:\Program Files",
                    SizeBytes = FromGiB(84.6),
                    FileCount = 164_120,
                    DirectoryCount = 21_900,
                    ProportionOfParent = 84.6 / totalUsed
                },
                new SpaceLensNode
                {
                    Name = "Games",
                    FullPath = @"C:\Games",
                    SizeBytes = FromGiB(58.2),
                    FileCount = 41_890,
                    DirectoryCount = 2_180,
                    ProportionOfParent = 58.2 / totalUsed
                },
                new SpaceLensNode
                {
                    Name = "Windows",
                    FullPath = @"C:\Windows",
                    SizeBytes = FromGiB(34.8),
                    FileCount = 132_100,
                    DirectoryCount = 28_400,
                    ProportionOfParent = 34.8 / totalUsed
                },
                new SpaceLensNode
                {
                    Name = "ProgramData",
                    FullPath = @"C:\ProgramData",
                    SizeBytes = FromGiB(14.4),
                    FileCount = 25_460,
                    DirectoryCount = 5_626,
                    ProportionOfParent = 14.4 / totalUsed
                }
            ]
        };

        usersAlex.ProportionOfParent = 176.4 / totalUsed;
        return root;
    }

    public static ScanReport GetMyClutterReport()
    {
        DateTimeOffset now = new(2026, 12, 12, 12, 0, 0, TimeSpan.Zero);

        ScanCategoryGroup duplicates = new()
        {
            Key = "duplicates",
            Title = "Exact Duplicates (SHA-256)",
            Description = "3-stage verified byte-identical duplicates — oldest original kept unselected.",
            AccentHex = "#D946EF",
            IconGlyph = "\uE8C8",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-dup-orig-1",
                    Title = "brand-reel-master-4k.mp4 (Original kept)",
                    Path = @"C:\Users\Alex\Videos\Masters\brand-reel-master-4k.mp4",
                    SizeBytes = FromGiB(1.9),
                    CategoryKey = "duplicates",
                    Subtitle = "Oldest original preserved · SHA-256 9F4A2C81…",
                    SafetyLevel = CleanupSafetyLevel.OptIn,
                    IsSelectedByDefault = false,
                    WarningBadge = "Original · Keep",
                    LastModified = now.AddDays(-40)
                },
                new ScanItem
                {
                    Id = "demo-dup-copy-1",
                    Title = "brand-reel-master-4k (1).mp4",
                    Path = @"C:\Users\Alex\Downloads\brand-reel-master-4k (1).mp4",
                    SizeBytes = FromGiB(1.9),
                    CategoryKey = "duplicates",
                    Subtitle = "Exact byte-identical duplicate · SHA-256 9F4A2C81…",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-12)
                },
                new ScanItem
                {
                    Id = "demo-dup-copy-2",
                    Title = "cuda_12.6.2_560.94_windows - Copy.exe",
                    Path = @"C:\Users\Alex\Desktop\cuda_12.6.2_560.94_windows - Copy.exe",
                    SizeBytes = FromGiB(3.1),
                    CategoryKey = "duplicates",
                    Subtitle = "Exact byte-identical duplicate · SHA-256 4B18E70D…",
                    SafetyLevel = CleanupSafetyLevel.Safe,
                    IsSelectedByDefault = true,
                    LastModified = now.AddDays(-19)
                }
            ]
        };

        ScanCategoryGroup staleDownloads = new()
        {
            Key = "stale-downloads",
            Title = "Stale Downloads (90+ Days)",
            Description = "Forgotten installers & archives untouched in Downloads for over 90 days.",
            AccentHex = "#EC4899",
            IconGlyph = "\uE896",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-stale-1",
                    Title = "Win11_24H2_English_x64.iso",
                    Path = @"C:\Users\Alex\Downloads\Win11_24H2_English_x64.iso",
                    SizeBytes = FromGiB(5.4),
                    CategoryKey = "stale-downloads",
                    Subtitle = "Untouched for 142 days in Downloads",
                    SafetyLevel = CleanupSafetyLevel.OptIn,
                    IsSelectedByDefault = false,
                    WarningBadge = "142d old",
                    LastModified = now.AddDays(-142)
                },
                new ScanItem
                {
                    Id = "demo-stale-2",
                    Title = "UnrealEngine-5.4-StarterBundle.zip",
                    Path = @"C:\Users\Alex\Downloads\UnrealEngine-5.4-StarterBundle.zip",
                    SizeBytes = FromGiB(2.8),
                    CategoryKey = "stale-downloads",
                    Subtitle = "Untouched for 108 days in Downloads",
                    SafetyLevel = CleanupSafetyLevel.OptIn,
                    IsSelectedByDefault = false,
                    WarningBadge = "108d old",
                    LastModified = now.AddDays(-108)
                }
            ]
        };

        ScanCategoryGroup largeFiles = new()
        {
            Key = "large-files",
            Title = "Large Files (100 MB+)",
            Description = "Disk-heavy raw recordings & archives — unchecked by default for safe review.",
            AccentHex = "#8B5CF6",
            IconGlyph = "\uE7C3",
            Items =
            [
                new ScanItem
                {
                    Id = "demo-large-1",
                    Title = "obs-gameplay-capture-2026-10-04.mkv",
                    Path = @"C:\Users\Alex\Videos\Captures\obs-gameplay-capture-2026-10-04.mkv",
                    SizeBytes = FromGiB(6.4),
                    CategoryKey = "large-files",
                    Subtitle = "Large file · Last modified 2026-10-04",
                    SafetyLevel = CleanupSafetyLevel.OptIn,
                    IsSelectedByDefault = false,
                    WarningBadge = "Review before deleting",
                    LastModified = now.AddDays(-69)
                }
            ]
        };

        return new ScanReport
        {
            Section = ToolSection.MyClutter,
            Groups = [duplicates, staleDownloads, largeFiles],
            Duration = TimeSpan.FromSeconds(1.3),
            ScannedLocations = 1_482,
            IsDemo = true
        };
    }

    public static PerformanceReport GetPerformanceReport() => new()
    {
        IsDemo = true,
        Duration = TimeSpan.FromSeconds(0.5),
        SystemHealth = GetSystemHealth(),
        StartupEntries =
        [
            new StartupEntry
            {
                Name = "Docker Desktop",
                Command = @"""C:\Program Files\Docker\Docker\Docker Desktop.exe"" -Autostart",
                Source = "HKCU Run",
                ImpactLabel = "High",
                IsEnabled = true
            },
            new StartupEntry
            {
                Name = "Steam Client Bootstrapper",
                Command = @"""C:\Program Files (x86)\Steam\steam.exe"" -silent",
                Source = "HKCU Run",
                ImpactLabel = "High",
                IsEnabled = true
            },
            new StartupEntry
            {
                Name = "Microsoft Teams",
                Command = @"C:\Users\Alex\AppData\Local\Microsoft\WindowsApps\ms-teams.exe --system-initiated",
                Source = "HKCU Run",
                ImpactLabel = "High",
                IsEnabled = true
            },
            new StartupEntry
            {
                Name = "Spotify Launcher",
                Command = @"""C:\Users\Alex\AppData\Roaming\Spotify\Spotify.exe"" --minimized",
                Source = "HKCU Run",
                ImpactLabel = "Medium",
                IsEnabled = true
            },
            new StartupEntry
            {
                Name = "Microsoft OneDrive",
                Command = @"""C:\Program Files\Microsoft OneDrive\OneDrive.exe"" /background",
                Source = "HKCU Run",
                ImpactLabel = "Medium",
                IsEnabled = true
            },
            new StartupEntry
            {
                Name = "PowerToys (Preview)",
                Command = @"""C:\Program Files\PowerToys\PowerToys.exe"" --start-minimized",
                Source = "HKLM Run",
                ImpactLabel = "Low",
                IsEnabled = true
            }
        ],
        TopProcesses =
        [
            new ProcessResourceInfo
            {
                ProcessId = 8412,
                ProcessName = "vmmemWSL",
                WorkingSetBytes = FromGiB(4.8),
                TotalCpuTime = TimeSpan.FromMinutes(42.4),
                Description = "WSL2 Lightweight Utility VM"
            },
            new ProcessResourceInfo
            {
                ProcessId = 14920,
                ProcessName = "Code",
                WorkingSetBytes = FromGiB(2.1),
                TotalCpuTime = TimeSpan.FromMinutes(27.8),
                Description = "Visual Studio Code — ClearMyWindows"
            },
            new ProcessResourceInfo
            {
                ProcessId = 11204,
                ProcessName = "chrome",
                WorkingSetBytes = FromGiB(1.9),
                TotalCpuTime = TimeSpan.FromMinutes(35.1),
                Description = "Google Chrome (14 renderer tabs)"
            },
            new ProcessResourceInfo
            {
                ProcessId = 6390,
                ProcessName = "devenv",
                WorkingSetBytes = FromGiB(1.6),
                TotalCpuTime = TimeSpan.FromMinutes(19.6),
                Description = "Microsoft Visual Studio 2022"
            },
            new ProcessResourceInfo
            {
                ProcessId = 3180,
                ProcessName = "MsMpEng",
                WorkingSetBytes = FromMiB(412),
                TotalCpuTime = TimeSpan.FromMinutes(14.2),
                Description = "Antimalware Service Executable"
            },
            new ProcessResourceInfo
            {
                ProcessId = 1540,
                ProcessName = "dwm",
                WorkingSetBytes = FromMiB(268),
                TotalCpuTime = TimeSpan.FromMinutes(11.5),
                Description = "Desktop Window Manager (DirectX)"
            }
        ]
    };

    public static ShieldPrivacyReport GetShieldPrivacyReport() => new()
    {
        IsDemo = true,
        Duration = TimeSpan.FromSeconds(0.7),
        BrowserPush = new BrowserPushScanReport
        {
            Grants =
            [
                new BrowserNotificationGrant
                {
                    Id = "demo-push-1",
                    BrowserName = "Google Chrome",
                    ProcessName = "chrome",
                    Engine = BrowserEngineKind.Chromium,
                    ProfileName = "Default",
                    SourceFilePath = @"C:\Users\Alex\AppData\Local\Google\Chrome\User Data\Default\Preferences",
                    RawPatternKey = "https://virus-detected-security-warning.xyz:443,*",
                    Origin = "https://virus-detected-security-warning.xyz:443",
                    RiskScore = 98,
                    RiskLevel = BrowserPushRiskLevel.HighRiskScareware,
                    RiskReasons = ["Scareware / fake security alert keyword ('virus-detected')", "High-abuse notification spam TLD ('.xyz')"]
                },
                new BrowserNotificationGrant
                {
                    Id = "demo-push-2",
                    BrowserName = "Microsoft Edge",
                    ProcessName = "msedge",
                    Engine = BrowserEngineKind.Chromium,
                    ProfileName = "Default",
                    SourceFilePath = @"C:\Users\Alex\AppData\Local\Microsoft\Edge\User Data\Default\Preferences",
                    RawPatternKey = "https://verify-human-captcha-alert.top:443,*",
                    Origin = "https://verify-human-captcha-alert.top:443",
                    RiskScore = 84,
                    RiskLevel = BrowserPushRiskLevel.HighRiskScareware,
                    RiskReasons = ["Push-trap / deceptive lure domain ('captcha')", "High-abuse notification spam TLD ('.top')"]
                },
                new BrowserNotificationGrant
                {
                    Id = "demo-push-3",
                    BrowserName = "Mozilla Firefox",
                    ProcessName = "firefox",
                    Engine = BrowserEngineKind.Firefox,
                    ProfileName = "8f21a9c0.default-release",
                    SourceFilePath = @"C:\Users\Alex\AppData\Roaming\Mozilla\Firefox\Profiles\8f21a9c0.default-release\permissions.sqlite",
                    RawPatternKey = "https://breaking-push-prize-claim.click",
                    Origin = "https://breaking-push-prize-claim.click",
                    RiskScore = 84,
                    RiskLevel = BrowserPushRiskLevel.HighRiskScareware,
                    RiskReasons = ["Push-trap / deceptive lure domain ('breaking-push')", "High-abuse notification spam TLD ('.click')"]
                },
                new BrowserNotificationGrant
                {
                    Id = "demo-push-4",
                    BrowserName = "Brave",
                    ProcessName = "brave",
                    Engine = BrowserEngineKind.Chromium,
                    ProfileName = "Profile 1",
                    SourceFilePath = @"C:\Users\Alex\AppData\Local\BraveSoftware\Brave-Browser\User Data\Profile 1\Preferences",
                    RawPatternKey = "http://198.51.100.74:80,*",
                    Origin = "http://198.51.100.74:80",
                    RiskScore = 85,
                    RiskLevel = BrowserPushRiskLevel.HighRiskScareware,
                    RiskReasons = ["Raw IP address notification sender", "Unencrypted HTTP notification grant"]
                },
                new BrowserNotificationGrant
                {
                    Id = "demo-push-5",
                    BrowserName = "Google Chrome",
                    ProcessName = "chrome",
                    Engine = BrowserEngineKind.Chromium,
                    ProfileName = "Default",
                    SourceFilePath = @"C:\Users\Alex\AppData\Local\Google\Chrome\User Data\Default\Preferences",
                    RawPatternKey = "https://calendar.google.com:443,*",
                    Origin = "https://calendar.google.com:443",
                    RiskScore = 0,
                    RiskLevel = BrowserPushRiskLevel.Trusted,
                    RiskReasons = ["Verified productivity / communication origin"]
                },
                new BrowserNotificationGrant
                {
                    Id = "demo-push-6",
                    BrowserName = "Microsoft Edge",
                    ProcessName = "msedge",
                    Engine = BrowserEngineKind.Chromium,
                    ProfileName = "Default",
                    SourceFilePath = @"C:\Users\Alex\AppData\Local\Microsoft\Edge\User Data\Default\Preferences",
                    RawPatternKey = "https://github.com:443,*",
                    Origin = "https://github.com:443",
                    RiskScore = 0,
                    RiskLevel = BrowserPushRiskLevel.Trusted,
                    RiskReasons = ["Verified productivity / communication origin"]
                }
            ],
            PolicyFindings =
            [
                new BrowserPolicyFinding
                {
                    BrowserName = "Google Chrome",
                    RegistryKeyPath = @"HKCU\Software\Policies\Google\Chrome\NotificationsAllowedForUrls",
                    PolicyName = "NotificationsAllowedForUrls",
                    PolicyValue = "https://push-relay-notify-9021.buzz",
                    IsSuspiciousHijack = true,
                    Explanation = "Forced policy locking notification permission for an external ad-relay domain."
                }
            ]
        },
        HygieneToggles =
        [
            new HygieneToggleState
            {
                Id = "start-recommendations",
                Title = "Hide Start Menu Promotions & App Ads",
                Description = @"Disables promoted app suggestions in Start (HKCU\...\Explorer\Advanced\Start_IrisRecommendations = 0).",
                IsDeNagEnabled = true,
                Targets = []
            },
            new HygieneToggleState
            {
                Id = "lockscreen-tips",
                Title = "Silence Lock Screen Tips & Overlay Ads",
                Description = @"Turns off promotional tips and overlays on the Windows lock screen.",
                IsDeNagEnabled = true,
                Targets = []
            },
            new HygieneToggleState
            {
                Id = "explorer-sync-ads",
                Title = "Disable File Explorer Sync Banner Ads",
                Description = @"Hides cloud subscription banners inside File Explorer (ShowSyncProviderNotifications = 0).",
                IsDeNagEnabled = true,
                Targets = []
            },
            new HygieneToggleState
            {
                Id = "finish-setup-nag",
                Title = "Stop 'Finish Setting Up Your PC' Full-Screen Nag",
                Description = @"Suppresses post-update full-screen service upsell reminders (ScoobeSystemSettingEnabled = 0).",
                IsDeNagEnabled = false,
                Targets = []
            },
            new HygieneToggleState
            {
                Id = "taskbar-widgets",
                Title = "Hide Taskbar News & Widgets Feed",
                Description = @"Removes the ad-supported news & Widgets feed from the taskbar (TaskbarDa = 0).",
                IsDeNagEnabled = false,
                Targets = []
            }
        ],
        ContextMenuGhosts =
        [
            new ContextMenuGhostEntry
            {
                Id = "demo-ghost-1",
                MenuLabel = "Extract with OldArchiveTool",
                RegistrySubKeyPath = @"Software\Classes\*\shell\OldArchiveTool",
                MissingBinaryPath = @"C:\Users\Alex\AppData\Local\OldArchiveTool\archiver64.exe",
                HandlerKind = "Shell Command"
            },
            new ContextMenuGhostEntry
            {
                Id = "demo-ghost-2",
                MenuLabel = "RemovedVideoConverterExt",
                RegistrySubKeyPath = @"Software\Classes\*\shellex\ContextMenuHandlers\RemovedVideoConverterExt",
                MissingBinaryPath = @"C:\Program Files\RemovedVideoConverter\ShellMenu64.dll",
                HandlerKind = "COM ContextMenuHandler"
            }
        ],
        SpaceGiants =
        [
            new SystemSpaceGiantEntry
            {
                Id = "demo-giant-old",
                Title = "Previous Windows Installation (Windows.old)",
                Path = @"C:\Windows.old",
                SizeBytes = FromGiB(21.4),
                Explanation = "Rollback backup from Windows 11 feature update (auto-expires after 10 days).",
                SafeActionHint = "Remove via Windows Settings → System → Storage → Temporary files."
            },
            new SystemSpaceGiantEntry
            {
                Id = "demo-giant-hiber",
                Title = "Windows Hibernation File (hiberfil.sys)",
                Path = @"C:\hiberfil.sys",
                SizeBytes = FromGiB(12.8),
                Explanation = "Reserves 40% of 32 GB RAM for Hibernate & Fast Startup.",
                SafeActionHint = "Toggle safely with 'powercfg /hibernate off' if unused.",
                CanToggleHibernation = true
            }
        ]
    };

    public static DriverStoreReport GetDriverStoreDemoReport() => new()
    {
        IsProcessElevated = true,
        Packages =
        [
            new DriverPackageEntry
            {
                PublishedInfName = "oem28.inf",
                OriginalInfName = "nv_dispi.inf",
                ProviderName = "NVIDIA",
                ClassName = "Display adapters",
                DriverDate = new DateTimeOffset(2026, 05, 14, 0, 0, 0, TimeSpan.Zero),
                DriverVersion = "32.0.15.5585",
                RepositoryFolderPath = @"C:\Windows\System32\DriverStore\FileRepository\nv_dispi.inf_amd64_31b8e901",
                SizeBytes = FromGiB(1.15),
                IsProtectedLatest = false,
                ProtectionReason = "Superseded older driver package"
            },
            new DriverPackageEntry
            {
                PublishedInfName = "oem34.inf",
                OriginalInfName = "nv_dispi.inf",
                ProviderName = "NVIDIA",
                ClassName = "Display adapters",
                DriverDate = new DateTimeOffset(2026, 08, 22, 0, 0, 0, TimeSpan.Zero),
                DriverVersion = "32.0.15.6094",
                RepositoryFolderPath = @"C:\Windows\System32\DriverStore\FileRepository\nv_dispi.inf_amd64_74c19a20",
                SizeBytes = FromGiB(1.18),
                IsProtectedLatest = false,
                ProtectionReason = "Superseded older driver package"
            },
            new DriverPackageEntry
            {
                PublishedInfName = "oem49.inf",
                OriginalInfName = "nv_dispi.inf",
                ProviderName = "NVIDIA",
                ClassName = "Display adapters",
                DriverDate = new DateTimeOffset(2026, 11, 19, 0, 0, 0, TimeSpan.Zero),
                DriverVersion = "32.0.15.6614",
                RepositoryFolderPath = @"C:\Windows\System32\DriverStore\FileRepository\nv_dispi.inf_amd64_f09e24c8",
                SizeBytes = FromGiB(1.22),
                IsProtectedLatest = true,
                ProtectionReason = "Latest NVIDIA Display adapters driver — locked"
            }
        ]
    };
}
