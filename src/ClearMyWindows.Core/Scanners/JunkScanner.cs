using System.Diagnostics;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// Smart Care engine: scans System Junk, DirectX/NVIDIA/AMD/Intel GPU Shader Caches,
/// non-overlapping Developer Toolchain Caches, and read-only WSL2 ext4.vhdx virtual disks.
/// </summary>
public sealed class JunkScanner
{
    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore? _exclusions;

    private sealed record JunkRule(
        string Id,
        string Title,
        string CategoryKey,
        string Path,
        string Subtitle,
        CleanupSafetyLevel SafetyLevel = CleanupSafetyLevel.Safe,
        TimeSpan? OnlyOlderThan = null);

    /// <summary>Running installers keep files here that they have not opened yet.</summary>
    private static readonly TimeSpan TempFileGracePeriod = TimeSpan.FromDays(1);

    public JunkScanner(EnvironmentPaths? paths = null, ExclusionStore? exclusions = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions;
    }

    public Task<ScanReport> ScanAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() => Scan(progress, cancellationToken), cancellationToken);
    }

    public ScanReport Scan(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Stopwatch sw = Stopwatch.StartNew();
        List<JunkRule> rawRules = BuildRules();

        // Deduplicate overlapping target paths across rules so no folder is double-counted
        List<string> acceptedRoots = DirectorySizer.DeduplicateNonOverlappingRoots(rawRules.Select(r => r.Path));
        HashSet<string> acceptedNormalized = new(
            acceptedRoots.Select(SafetyPolicy.NormalizeForComparison),
            StringComparer.OrdinalIgnoreCase);

        List<ScanItem> systemItems = [];
        List<ScanItem> shaderItems = [];
        List<ScanItem> devItems = [];
        List<ScanItem> wslInsights = [];
        int scannedLocations = 0;

        foreach (JunkRule rule in rawRules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string norm = SafetyPolicy.NormalizeForComparison(rule.Path);
            if (!acceptedNormalized.Remove(norm))
            {
                continue;
            }

            if (_exclusions?.IsExcluded(rule.Path) == true)
            {
                continue;
            }

            if (rule.SafetyLevel != CleanupSafetyLevel.ReadOnlyInsight &&
                SafetyPolicy.IsProtectedPath(rule.Path, out _))
            {
                continue;
            }

            scannedLocations++;
            progress?.Report(rule.Path);

            List<FolderEntry> entries = FolderContents
                .Removable(rule.Path, _exclusions, rule.OnlyOlderThan, cancellationToken: cancellationToken)
                .ToList();
            long sizeBytes = entries.Sum(e => e.SizeBytes);
            int fileCount = entries.Sum(e => e.FileCount);
            DateTimeOffset? lastMod = entries.Max(e => e.LastModified);

            if (sizeBytes <= 0)
            {
                continue;
            }

            ScanItem item = new()
            {
                Id = rule.Id,
                Title = rule.Title,
                Path = rule.Path,
                SizeBytes = sizeBytes,
                CategoryKey = rule.CategoryKey,
                Subtitle = $"{rule.Subtitle} · {fileCount:N0} files",
                SafetyLevel = rule.SafetyLevel,
                IsSelectedByDefault = rule.SafetyLevel == CleanupSafetyLevel.Safe,
                WarningBadge = rule.SafetyLevel == CleanupSafetyLevel.ReadOnlyInsight ? "Read-only insight" : null,
                LastModified = lastMod,
                KeepsFolder = true,
                OnlyOlderThan = rule.OnlyOlderThan
            };

            switch (rule.CategoryKey)
            {
                case "system":
                    systemItems.Add(item);
                    break;
                case "shaders":
                    shaderItems.Add(item);
                    break;
                case "devtools":
                    devItems.Add(item);
                    break;
            }
        }

        // Explorer ThumbCache insight scan (thumbcache_*.db)
        ScanExplorerThumbCaches(systemItems, progress, cancellationToken, ref scannedLocations);

        // Visual Studio ComponentModelCache scan across VS versions
        ScanVisualStudioCaches(devItems, progress, cancellationToken, ref scannedLocations);

        // PC Gaming Redistributables (_CommonRedist, DirectX, VC++) & Unreal/Unity Crash Dumps
        GamingJunkScanner gamingScanner = new(_paths, _exclusions);
        IReadOnlyList<ScanItem> gamingItems = gamingScanner.ScanGamingJunk(progress, cancellationToken);
        scannedLocations += gamingItems.Count;

        // Read-only WSL2 & Docker .vhdx virtual disk size inspection (compacted via VhdxCompactor, never auto-deleted!)
        ScanWslVirtualDisks(wslInsights, progress, cancellationToken, ref scannedLocations);

        List<ScanCategoryGroup> groups = [];

        if (systemItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "system",
                Title = "System Junk",
                Description = "Temporary files, CrashDumps, Windows Error Reporting, ThumbCache & Update downloads.",
                AccentHex = "#6366F1",
                IconGlyph = "\uE74D",
                Items = systemItems.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        if (shaderItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "shaders",
                Title = "GPU Shader Caches",
                Description = "Compiled DirectX, NVIDIA, AMD, and Intel shader caches (locked active shaders skipped).",
                AccentHex = "#8B5CF6",
                IconGlyph = "\uE7F4",
                Items = shaderItems.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        if (devItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "devtools",
                Title = "Developer Toolchains",
                Description = "NuGet, npm, pnpm, Bun, Yarn, Cargo, Gradle, pip, uv, Go build & VS ComponentModelCache.",
                AccentHex = "#06B6D4",
                IconGlyph = "\uE943",
                Items = devItems.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        if (gamingItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "gaming",
                Title = "PC Gaming & Crash Dumps",
                Description = "Duplicate Steam/Epic/GOG _CommonRedist installers (DirectX, VC++, PhysX) & Unreal/Unity crash dumps.",
                AccentHex = "#10B981",
                IconGlyph = "\uE7FC",
                Items = gamingItems
            });
        }

        if (wslInsights.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "wsl",
                Title = "WSL2 Virtual Disks (Inspect Only)",
                Description = "Read-only ext4.vhdx virtual disk footprint inspection — never automatically deleted.",
                AccentHex = "#38BDF8",
                IconGlyph = "\uEDA2",
                Items = wslInsights.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        sw.Stop();
        return new ScanReport
        {
            Section = ToolSection.SmartCare,
            Groups = groups,
            Duration = sw.Elapsed,
            ScannedLocations = scannedLocations,
            IsDemo = false
        };
    }

    private List<JunkRule> BuildRules()
    {
        string home = _paths.UserProfile;
        string local = _paths.LocalAppData;
        string roaming = _paths.RoamingAppData;
        string win = _paths.WindowsDir;
        string progData = _paths.ProgramData;

        return
        [
            // System Junk
            new("sys-user-temp", "User Temporary Files", "system", Path.Combine(local, "Temp"), "App & installer scratch files older than a day", OnlyOlderThan: TempFileGracePeriod),
            new("sys-env-temp", "Active %TEMP% Scratch", "system", _paths.TempPath, "Session files older than a day", OnlyOlderThan: TempFileGracePeriod),
            new("sys-win-temp", "Windows System Temp", "system", Path.Combine(win, "Temp"), "OS service files older than a day", OnlyOlderThan: TempFileGracePeriod),
            new("sys-crashdumps", "Application CrashDumps", "system", Path.Combine(local, "CrashDumps"), "User-mode .dmp process crash dumps"),
            new("sys-wer-local", "Windows Error Reporting (User)", "system", Path.Combine(local, "Microsoft", "Windows", "WER"), "Queued & archived crash reports"),
            new("sys-wer-system", "Windows Error Reporting (System)", "system", Path.Combine(progData, "Microsoft", "Windows", "WER"), "System-wide WER report archives"),
            new("sys-wu-download", "Windows Update Download Cache", "system", Path.Combine(win, "SoftwareDistribution", "Download"), "Staged Windows Update packages"),
            new("sys-delivery-opt", "Delivery Optimization Cache", "system", Path.Combine(win, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache"), "Peer-cached Windows Update payloads"),

            // GPU Shader Caches
            new("gpu-d3d", "DirectX D3DSCache", "shaders", Path.Combine(local, "D3DSCache"), "Direct3D 12 pipeline state & shader cache"),
            new("gpu-nvidia-dx", "NVIDIA DXCache", "shaders", Path.Combine(local, "NVIDIA", "DXCache"), "NVIDIA DirectX compiled shader cache"),
            new("gpu-nvidia-gl", "NVIDIA GLCache", "shaders", Path.Combine(local, "NVIDIA", "GLCache"), "NVIDIA OpenGL/Vulkan shader binaries"),
            new("gpu-nvidia-nv", "NVIDIA NV_Cache", "shaders", Path.Combine(progData, "NVIDIA Corporation", "NV_Cache"), "Legacy NVIDIA driver shader cache"),
            new("gpu-amd-dx", "AMD DxCache", "shaders", Path.Combine(local, "AMD", "DxCache"), "Radeon DirectX shader cache"),
            new("gpu-amd-vk", "AMD VkCache", "shaders", Path.Combine(local, "AMD", "VkCache"), "Radeon Vulkan pipeline cache"),
            new("gpu-intel", "Intel ShaderCache", "shaders", Path.Combine(local, "Intel", "ShaderCache"), "Intel Arc & Iris graphics shader cache"),

            // Developer Toolchain Caches (non-overlapping)
            new("dev-nuget-http", "NuGet HTTP Cache", "devtools", Path.Combine(home, ".nuget", "http-cache"), "Cached NuGet feed metadata & nupkg downloads"),
            new("dev-nuget-v3", "NuGet v3 Cache", "devtools", Path.Combine(local, "NuGet", "v3-cache"), "NuGet v3 API response cache"),
            new("dev-npm-local", "npm Package Cache", "devtools", Path.Combine(local, "npm-cache"), "Node.js npm tarball & _cacache store"),
            new("dev-npm-roaming", "npm Legacy Cache", "devtools", Path.Combine(roaming, "npm-cache"), "Roaming npm download cache"),
            new("dev-pnpm-store", "pnpm Content Store", "devtools", Path.Combine(local, "pnpm", "store"), "Content-addressable pnpm package store"),
            new("dev-bun-cache", "Bun Install Cache", "devtools", Path.Combine(home, ".bun", "install", "cache"), "Bun package manager global cache"),
            new("dev-yarn-cache", "Yarn Package Cache", "devtools", Path.Combine(local, "Yarn", "Cache"), "Yarn tarball & Berry global cache"),
            new("dev-cargo-cache", "Rust Cargo Registry Cache", "devtools", Path.Combine(home, ".cargo", "registry", "cache"), "Downloaded crates.io .crate archives"),
            new("dev-gradle-cache", "Gradle Build Caches", "devtools", Path.Combine(home, ".gradle", "caches"), "JVM dependency & transform caches"),
            new("dev-pip-cache", "Python pip Cache", "devtools", Path.Combine(local, "pip", "Cache"), "Cached Python wheels & HTTP archives"),
            new("dev-uv-cache", "Astral uv Cache", "devtools", Path.Combine(local, "uv", "cache"), "Python uv wheel & source distribution cache"),
            new("dev-go-build", "Go Build Cache", "devtools", Path.Combine(local, "go-build"), "Compiled Go package action & object cache")
        ];
    }

    private void ScanExplorerThumbCaches(
        List<ScanItem> systemItems,
        IProgress<string>? progress,
        CancellationToken cancellationToken,
        ref int scannedLocations)
    {
        string explorerDir = Path.Combine(_paths.LocalAppData, "Microsoft", "Windows", "Explorer");
        if (!Directory.Exists(explorerDir) || _exclusions?.IsExcluded(explorerDir) == true)
        {
            return;
        }

        scannedLocations++;
        progress?.Report(explorerDir);

        long totalBytes = 0;
        int count = 0;
        DateTimeOffset? latest = null;

        try
        {
            DirectoryInfo dir = new(explorerDir);
            foreach (FileInfo file in dir.EnumerateFiles("thumbcache_*.db", DirectorySizer.SafeFlatEnumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_exclusions?.IsExcluded(file.FullName) == true)
                {
                    continue;
                }

                try
                {
                    totalBytes += file.Length;
                    count++;
                    DateTimeOffset mod = new(file.LastWriteTimeUtc, TimeSpan.Zero);
                    if (latest is null || mod > latest.Value)
                    {
                        latest = mod;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Skip locked DBs
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (totalBytes > 0)
        {
            systemItems.Add(new ScanItem
            {
                Id = "sys-thumbcache",
                Title = "Explorer Thumbnail Cache (thumbcache_*.db)",
                Path = explorerDir,
                SizeBytes = totalBytes,
                CategoryKey = "system",
                Subtitle = $"Explorer thumbnail database insight · {count} databases (active DBs locked by Explorer)",
                SafetyLevel = CleanupSafetyLevel.ReadOnlyInsight,
                IsSelectedByDefault = false,
                WarningBadge = "ThumbCache insight",
                LastModified = latest
            });
        }
    }

    private void ScanVisualStudioCaches(
        List<ScanItem> devItems,
        IProgress<string>? progress,
        CancellationToken cancellationToken,
        ref int scannedLocations)
    {
        string vsRoot = Path.Combine(_paths.LocalAppData, "Microsoft", "VisualStudio");
        if (!Directory.Exists(vsRoot) || _exclusions?.IsExcluded(vsRoot) == true)
        {
            return;
        }

        try
        {
            DirectoryInfo rootDir = new(vsRoot);
            foreach (DirectoryInfo instanceDir in rootDir.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
            {
                cancellationToken.ThrowIfCancellationRequested();
                string mefCache = Path.Combine(instanceDir.FullName, "ComponentModelCache");
                if (!Directory.Exists(mefCache) || _exclusions?.IsExcluded(mefCache) == true)
                {
                    continue;
                }

                scannedLocations++;
                progress?.Report(mefCache);
                (long bytes, int count, DateTimeOffset? mod) = DirectorySizer.MeasureDirectory(mefCache, _exclusions, cancellationToken);
                if (bytes > 0)
                {
                    devItems.Add(new ScanItem
                    {
                        Id = $"dev-vs-mef-{instanceDir.Name}",
                        Title = $"Visual Studio ComponentModelCache ({instanceDir.Name})",
                        Path = mefCache,
                        SizeBytes = bytes,
                        CategoryKey = "devtools",
                        Subtitle = $"MEF composition cache · {count:N0} files",
                        SafetyLevel = CleanupSafetyLevel.Safe,
                        IsSelectedByDefault = true,
                        LastModified = mod
                    });
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Ignore inaccessible Visual Studio dirs
        }
    }

    private void ScanWslVirtualDisks(
        List<ScanItem> wslInsights,
        IProgress<string>? progress,
        CancellationToken cancellationToken,
        ref int scannedLocations)
    {
        string[] candidateContainers =
        [
            Path.Combine(_paths.LocalAppData, "Packages"),
            Path.Combine(_paths.LocalAppData, "Docker", "wsl"),
            Path.Combine(_paths.LocalAppData, "wsl")
        ];

        foreach (string container in candidateContainers)
        {
            if (!Directory.Exists(container) || _exclusions?.IsExcluded(container) == true)
            {
                continue;
            }

            try
            {
                DirectoryInfo root = new(container);
                foreach (DirectoryInfo sub in root.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string[] vhdxCandidates =
                    [
                        Path.Combine(sub.FullName, "LocalState", "ext4.vhdx"),
                        Path.Combine(sub.FullName, "ext4.vhdx"),
                        Path.Combine(sub.FullName, "data", "ext4.vhdx")
                    ];

                    foreach (string vhdxPath in vhdxCandidates)
                    {
                        if (!File.Exists(vhdxPath) || _exclusions?.IsExcluded(vhdxPath) == true)
                        {
                            continue;
                        }

                        scannedLocations++;
                        progress?.Report(vhdxPath);
                        try
                        {
                            FileInfo fi = new(vhdxPath);
                            if (fi.Length > 0)
                            {
                                wslInsights.Add(new ScanItem
                                {
                                    Id = $"wsl-vhdx-{sub.Name}",
                                    Title = $"WSL2 Virtual Disk ({sub.Name})",
                                    Path = vhdxPath,
                                    SizeBytes = fi.Length,
                                    CategoryKey = "wsl",
                                    Subtitle = "Read-only ext4.vhdx inspection · Compact offline via 'wsl --shutdown' & Optimize-VHD",
                                    SafetyLevel = CleanupSafetyLevel.ReadOnlyInsight,
                                    IsSelectedByDefault = false,
                                    WarningBadge = "Read-only · WSL2 VHDX",
                                    LastModified = new DateTimeOffset(fi.LastWriteTimeUtc, TimeSpan.Zero)
                                });
                            }
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            // Skip inaccessible vhdx
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Ignore inaccessible package folders
            }
        }
    }
}
