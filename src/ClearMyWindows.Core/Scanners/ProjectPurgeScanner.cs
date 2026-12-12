using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// Scans developer workspace directories for rebuildable project build & dependency artifacts
/// (node_modules, target, .venv/venv, .next/.nuxt/.turbo/dist/build, .gradle, Pods, and .NET bin/obj)
/// strictly verified by sibling project manifests.
/// Pre-selects ONLY clean projects untouched for 30+ days; flags and leaves unchecked any project
/// whose git repository contains uncommitted changes.
/// </summary>
public sealed class ProjectPurgeScanner
{
    public const int DefaultDormantDaysThreshold = 30;

    private static readonly HashSet<string> CandidateArtifactNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules",
        "target",
        ".venv",
        "venv",
        ".next",
        ".nuxt",
        ".turbo",
        "dist",
        "build",
        ".gradle",
        "Pods",
        "bin",
        "obj"
    };

    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore? _exclusions;
    private readonly IReadOnlyList<string> _workspaceRoots;
    private readonly int _dormantDaysThreshold;
    private readonly DateTimeOffset _referenceNow;
    private readonly Func<string, CancellationToken, Task<bool>> _gitDirtyChecker;

    public ProjectPurgeScanner(
        EnvironmentPaths? paths = null,
        ExclusionStore? exclusions = null,
        IEnumerable<string>? workspaceRoots = null,
        int dormantDaysThreshold = DefaultDormantDaysThreshold,
        DateTimeOffset? referenceNow = null,
        Func<string, CancellationToken, Task<bool>>? gitDirtyChecker = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions;
        _dormantDaysThreshold = Math.Max(1, dormantDaysThreshold);
        _referenceNow = referenceNow ?? DateTimeOffset.UtcNow;
        _gitDirtyChecker = gitDirtyChecker ?? AIToolsScanner.CheckGitWorktreeDirtyAsync;

        List<string>? explicitRoots = workspaceRoots?.Where(r => !string.IsNullOrWhiteSpace(r)).ToList();
        _workspaceRoots = explicitRoots is { Count: > 0 }
            ? explicitRoots
            : BuildDefaultWorkspaceRoots(_paths.UserProfile);
    }

    public async Task<IReadOnlyList<ScanItem>> ScanAsync(
        IProgress<string>? progress = null,
        int maxSearchDepth = 6,
        CancellationToken cancellationToken = default)
    {
        List<string> dedupedRoots = DirectorySizer.DeduplicateNonOverlappingRoots(_workspaceRoots);
        List<(DirectoryInfo ProjectDir, DirectoryInfo ArtifactDir, string EcosystemLabel, string RebuildCommand)> matches = [];

        await Task.Run(() =>
        {
            foreach (string root in dedupedRoots)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!Directory.Exists(root) || _exclusions?.IsExcluded(root) == true)
                {
                    continue;
                }

                DirectoryInfo rootInfo = new(root);
                if ((rootInfo.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    continue;
                }

                WalkWorkspaceTree(rootInfo, currentDepth: 0, Math.Max(1, maxSearchDepth), matches, progress, cancellationToken);
            }
        }, cancellationToken);

        if (matches.Count == 0)
        {
            return [];
        }

        // Cache git dirty status per enclosing git root / project directory
        Dictionary<string, bool> gitDirtyCache = new(StringComparer.OrdinalIgnoreCase);
        List<ScanItem> items = [];
        int index = 0;

        foreach ((DirectoryInfo projectDir, DirectoryInfo artifactDir, string ecosystem, string rebuildHint) in matches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_exclusions?.IsExcluded(artifactDir.FullName) == true ||
                SafetyPolicy.IsProtectedPath(artifactDir.FullName, out _))
            {
                continue;
            }

            (long sizeBytes, int fileCount, DateTimeOffset? artifactLatest) = await Task.Run(
                () => DirectorySizer.MeasureDirectory(artifactDir.FullName, _exclusions, cancellationToken),
                cancellationToken);

            if (sizeBytes <= 0)
            {
                continue;
            }

            DateTimeOffset projectLastActive = DetermineProjectLastActivity(projectDir, artifactLatest);
            int ageDays = Math.Max(0, (int)(_referenceNow - projectLastActive).TotalDays);

            string gitKey = ResolveEnclosingGitRoot(projectDir.FullName) ?? projectDir.FullName;
            if (!gitDirtyCache.TryGetValue(gitKey, out bool isDirty))
            {
                isDirty = await _gitDirtyChecker(gitKey, cancellationToken);
                gitDirtyCache[gitKey] = isDirty;
            }

            bool isDormant = ageDays >= _dormantDaysThreshold;
            bool selectByDefault = isDormant && !isDirty;

            CleanupSafetyLevel safetyLevel = isDirty
                ? CleanupSafetyLevel.WarningDirtyWorktree
                : selectByDefault
                    ? CleanupSafetyLevel.Safe
                    : CleanupSafetyLevel.OptIn;

            string badge = isDirty
                ? "Uncommitted git changes"
                : selectByDefault
                    ? $"Dormant · {ageDays}d old"
                    : $"Active · {ageDays}d ago";

            string whySafe = isDirty
                ? $"Rebuildable {ecosystem} output ({rebuildHint}), left unchecked because parent git repository has uncommitted changes."
                : $"Rebuildable {ecosystem} folder verified by sibling manifest — restore anytime via '{rebuildHint}'.";

            index++;
            items.Add(new ScanItem
            {
                Id = $"proj-purge-{index}",
                Title = $"{projectDir.Name} · {artifactDir.Name}",
                Path = artifactDir.FullName,
                SizeBytes = sizeBytes,
                CategoryKey = "project-purge",
                Subtitle = $"{ecosystem} · Last touched {ageDays:N0}d ago · {fileCount:N0} files",
                SafetyLevel = safetyLevel,
                IsSelectedByDefault = selectByDefault,
                WarningBadge = badge,
                SafetyReason = whySafe,
                LastModified = projectLastActive
            });
        }

        return items
            .OrderByDescending(i => i.IsSelectedByDefault)
            .ThenByDescending(i => i.SizeBytes)
            .ToList();
    }

    private void WalkWorkspaceTree(
        DirectoryInfo currentDir,
        int currentDepth,
        int maxDepth,
        List<(DirectoryInfo ProjectDir, DirectoryInfo ArtifactDir, string EcosystemLabel, string RebuildCommand)> collector,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_exclusions?.IsExcluded(currentDir.FullName) == true ||
            SafetyPolicy.IsProtectedPath(currentDir.FullName, out _))
        {
            return;
        }

        List<DirectoryInfo> subDirs;
        try
        {
            subDirs = currentDir.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return;
        }

        foreach (DirectoryInfo sub in subDirs)
        {
            if ((sub.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            if (sub.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) ||
                sub.Name.Equals(".vs", StringComparison.OrdinalIgnoreCase) ||
                sub.Name.Equals(".idea", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (CandidateArtifactNames.Contains(sub.Name))
            {
                if (TryVerifySiblingManifest(currentDir, sub, out string ecosystem, out string rebuildCmd))
                {
                    progress?.Report(sub.FullName);
                    collector.Add((currentDir, sub, ecosystem, rebuildCmd));
                    // Never descend inside a matched dependency/build output directory!
                    continue;
                }
            }

            if (currentDepth < maxDepth)
            {
                WalkWorkspaceTree(sub, currentDepth + 1, maxDepth, collector, progress, cancellationToken);
            }
        }
    }

    private static bool TryVerifySiblingManifest(
        DirectoryInfo projectDir,
        DirectoryInfo artifactDir,
        out string ecosystemLabel,
        out string rebuildCommand)
    {
        string name = artifactDir.Name;

        if (name.Equals("node_modules", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(projectDir.FullName, "package.json")))
            {
                ecosystemLabel = "Node.js Dependencies";
                rebuildCommand = "npm / pnpm / bun install";
                return true;
            }
        }
        else if (name.Equals("target", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(projectDir.FullName, "Cargo.toml")))
            {
                ecosystemLabel = "Rust Cargo Target";
                rebuildCommand = "cargo build";
                return true;
            }
            if (File.Exists(Path.Combine(projectDir.FullName, "pom.xml")))
            {
                ecosystemLabel = "Maven Build Target";
                rebuildCommand = "mvn package";
                return true;
            }
        }
        else if (name.Equals(".venv", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("venv", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(artifactDir.FullName, "pyvenv.cfg")))
            {
                ecosystemLabel = "Python Virtualenv";
                rebuildCommand = "uv venv / python -m venv";
                return true;
            }
        }
        else if (name.Equals(".next", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals(".nuxt", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals(".turbo", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("dist", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("build", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(projectDir.FullName, "package.json")))
            {
                ecosystemLabel = "Web Bundle Output";
                rebuildCommand = "npm run build";
                return true;
            }
            if (name.Equals("build", StringComparison.OrdinalIgnoreCase) &&
                (File.Exists(Path.Combine(projectDir.FullName, "build.gradle")) ||
                 File.Exists(Path.Combine(projectDir.FullName, "build.gradle.kts"))))
            {
                ecosystemLabel = "Gradle Build Output";
                rebuildCommand = "./gradlew build";
                return true;
            }
        }
        else if (name.Equals(".gradle", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(projectDir.FullName, "build.gradle")) ||
                File.Exists(Path.Combine(projectDir.FullName, "build.gradle.kts")) ||
                File.Exists(Path.Combine(projectDir.FullName, "settings.gradle")) ||
                File.Exists(Path.Combine(projectDir.FullName, "settings.gradle.kts")))
            {
                ecosystemLabel = "Gradle Project Cache";
                rebuildCommand = "./gradlew assemble";
                return true;
            }
        }
        else if (name.Equals("Pods", StringComparison.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(projectDir.FullName, "Podfile")))
            {
                ecosystemLabel = "CocoaPods Dependencies";
                rebuildCommand = "pod install";
                return true;
            }
        }
        else if (name.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
                 name.Equals("obj", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                bool hasDotNetProj = projectDir
                    .EnumerateFiles("*.*proj", DirectorySizer.SafeFlatEnumeration)
                    .Any(f => f.Extension.Equals(".csproj", StringComparison.OrdinalIgnoreCase) ||
                              f.Extension.Equals(".fsproj", StringComparison.OrdinalIgnoreCase) ||
                              f.Extension.Equals(".vbproj", StringComparison.OrdinalIgnoreCase));

                if (hasDotNetProj)
                {
                    ecosystemLabel = ".NET Build Output";
                    rebuildCommand = "dotnet build";
                    return true;
                }
            }
            catch
            {
            }
        }

        ecosystemLabel = string.Empty;
        rebuildCommand = string.Empty;
        return false;
    }

    private static DateTimeOffset DetermineProjectLastActivity(
        DirectoryInfo projectDir,
        DateTimeOffset? fallbackArtifactTimestamp)
    {
        DateTime latestUtc = DateTime.MinValue;

        try
        {
            // Check manifest & immediate source files in project root + 1 level of source subdirs (e.g. src/)
            foreach (FileInfo f in projectDir.EnumerateFiles("*", DirectorySizer.SafeFlatEnumeration))
            {
                if (f.LastWriteTimeUtc > latestUtc)
                {
                    latestUtc = f.LastWriteTimeUtc;
                }
            }

            foreach (DirectoryInfo sub in projectDir.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration))
            {
                if (CandidateArtifactNames.Contains(sub.Name) ||
                    sub.Name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (FileInfo f in sub.EnumerateFiles("*", DirectorySizer.SafeFlatEnumeration))
                {
                    if (f.LastWriteTimeUtc > latestUtc)
                    {
                        latestUtc = f.LastWriteTimeUtc;
                    }
                }
            }
        }
        catch
        {
        }

        if (latestUtc > DateTime.MinValue)
        {
            return new DateTimeOffset(latestUtc, TimeSpan.Zero);
        }

        return fallbackArtifactTimestamp ?? DateTimeOffset.UtcNow;
    }

    private static string? ResolveEnclosingGitRoot(string startDir)
    {
        DirectoryInfo? cur = new(startDir);
        int steps = 0;
        while (cur is not null && steps < 8)
        {
            string dotGit = Path.Combine(cur.FullName, ".git");
            if (Directory.Exists(dotGit) || File.Exists(dotGit))
            {
                return cur.FullName;
            }
            cur = cur.Parent;
            steps++;
        }
        return null;
    }

    private static List<string> BuildDefaultWorkspaceRoots(string userProfile) =>
    [
        Path.Combine(userProfile, "source", "repos"),
        Path.Combine(userProfile, "Projects"),
        Path.Combine(userProfile, "dev"),
        Path.Combine(userProfile, "code"),
        Path.Combine(userProfile, "Workspaces")
    ];
}
