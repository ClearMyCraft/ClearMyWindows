using System.Diagnostics;
using ClearMyWindows.Core.Models;
using ClearMyWindows.Core.Safety;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Scanners;

/// <summary>
/// AI Tools & Agent Worktrees scanner:
/// Reclaims safe desktop & CLI caches across Claude, ChatGPT/Codex, Gemini/Antigravity, Grok,
/// and Cursor/Windsurf/Copilot, while surfacing Local LLM model weights and Parallel Agent
/// Git Worktrees strictly as opt-in (unchecked by default), with uncommitted worktree detection
/// and SafetyPolicy protection for auth tokens and CLAUDE.md / AGENTS.md rules.
/// </summary>
public sealed class AIToolsScanner
{
    private readonly EnvironmentPaths _paths;
    private readonly ExclusionStore? _exclusions;
    private readonly IReadOnlyList<string> _extraWorkspaceRoots;
    private readonly Func<string, CancellationToken, Task<bool>> _gitDirtyChecker;

    private sealed record AIRule(
        string Id,
        string Title,
        string CategoryKey,
        string Path,
        string Subtitle,
        CleanupSafetyLevel SafetyLevel,
        string? WarningBadge = null);

    public AIToolsScanner(
        EnvironmentPaths? paths = null,
        ExclusionStore? exclusions = null,
        IEnumerable<string>? extraWorkspaceRoots = null,
        Func<string, CancellationToken, Task<bool>>? gitDirtyChecker = null)
    {
        _paths = paths ?? new EnvironmentPaths();
        _exclusions = exclusions;
        _extraWorkspaceRoots = extraWorkspaceRoots?.ToList() ?? [];
        _gitDirtyChecker = gitDirtyChecker ?? CheckGitWorktreeDirtyAsync;
    }

    public async Task<ScanReport> ScanAsync(
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        Stopwatch sw = Stopwatch.StartNew();
        List<AIRule> rules = BuildRules();
        List<string> dedupedPaths = DirectorySizer.DeduplicateNonOverlappingRoots(rules.Select(r => r.Path));
        HashSet<string> allowedNorm = new(
            dedupedPaths.Select(SafetyPolicy.NormalizeForComparison),
            StringComparer.OrdinalIgnoreCase);

        List<ScanItem> assistantCaches = [];
        List<ScanItem> ideCaches = [];
        List<ScanItem> localModels = [];
        List<ScanItem> codingAgents = [];
        List<ScanItem> worktreeItems = [];
        int scannedLocations = 0;

        foreach (AIRule rule in rules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string norm = SafetyPolicy.NormalizeForComparison(rule.Path);
            if (!allowedNorm.Remove(norm))
            {
                continue;
            }

            if (_exclusions?.IsExcluded(rule.Path) == true ||
                SafetyPolicy.IsProtectedPath(rule.Path, out _))
            {
                continue;
            }

            scannedLocations++;
            progress?.Report(rule.Path);

            (long bytes, int fileCount, DateTimeOffset? lastMod) = await Task.Run(
                () => DirectorySizer.MeasureDirectory(rule.Path, _exclusions, cancellationToken),
                cancellationToken);

            if (bytes <= 0)
            {
                continue;
            }

            bool selectedByDefault = rule.SafetyLevel == CleanupSafetyLevel.Safe;

            ScanItem item = new()
            {
                Id = rule.Id,
                Title = rule.Title,
                Path = rule.Path,
                SizeBytes = bytes,
                CategoryKey = rule.CategoryKey,
                Subtitle = $"{rule.Subtitle} · {fileCount:N0} files",
                SafetyLevel = rule.SafetyLevel,
                IsSelectedByDefault = selectedByDefault,
                WarningBadge = rule.WarningBadge,
                LastModified = lastMod
            };

            switch (rule.CategoryKey)
            {
                case "assistants":
                    assistantCaches.Add(item);
                    break;
                case "ai-ides":
                    ideCaches.Add(item);
                    break;
                case "llm-models":
                    localModels.Add(item);
                    break;
                case "coding-agents":
                    codingAgents.Add(item);
                    break;
            }
        }

        // Parallel Agent Git Worktrees (.claude/worktrees, .codex/worktrees, .cursor/worktrees)
        scannedLocations += await ScanAgentWorktreesAsync(worktreeItems, progress, cancellationToken);

        // Developer Project Purge (node_modules, target, .venv, bin/obj — 30+ day dormant default, dirty git locked)
        ProjectPurgeScanner projectPurge = new(
            _paths,
            _exclusions,
            workspaceRoots: _extraWorkspaceRoots.Count > 0 ? _extraWorkspaceRoots : null,
            gitDirtyChecker: _gitDirtyChecker);
        IReadOnlyList<ScanItem> purgeItems = await projectPurge.ScanAsync(progress, maxSearchDepth: 4, cancellationToken);
        scannedLocations += purgeItems.Count;

        List<ScanCategoryGroup> groups = [];

        if (assistantCaches.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "assistants",
                Title = "AI Desktop & CLI Caches",
                Description = "Safe caches & VM bundles for Claude, ChatGPT, Codex, Gemini, Antigravity & Grok (logins & rules preserved).",
                AccentHex = "#A855F7",
                IconGlyph = "\uE945",
                Items = assistantCaches.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        if (ideCaches.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "ai-ides",
                Title = "AI Code Editors (Cursor · Windsurf · Copilot)",
                Description = "Rebuildable Electron Cache, CachedData, Code Cache & GPU shader caches.",
                AccentHex = "#EC4899",
                IconGlyph = "\uE943",
                Items = ideCaches.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        if (codingAgents.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "coding-agents",
                Title = "Coding Agents (Aider · Cline · Roo · Continue · goose · OpenCode)",
                Description = "Rebuildable caches & logs selected; task history, checkpoints & sessions stay opt-in (API keys & configs preserved).",
                AccentHex = "#14B8A6",
                IconGlyph = "\uE756",
                Items = codingAgents.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        if (worktreeItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "worktrees",
                Title = "Parallel Agent Git Worktrees (Opt-In)",
                Description = "Isolated agent git checkouts — unchecked by default and checked for uncommitted git changes.",
                AccentHex = "#F59E0B",
                IconGlyph = "\uE8AD",
                Items = worktreeItems.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        if (purgeItems.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "project-purge",
                Title = "Developer Project Purge",
                Description = "Rebuildable node_modules, Cargo target, Python .venv & .NET bin/obj (30+ day dormant projects pre-selected; dirty git repos unchecked).",
                AccentHex = "#10B981",
                IconGlyph = "\uE943",
                Items = purgeItems
            });
        }

        if (localModels.Count > 0)
        {
            groups.Add(new ScanCategoryGroup
            {
                Key = "llm-models",
                Title = "Local LLM Weights (Opt-In)",
                Description = "Downloaded Ollama, LM Studio, and HuggingFace model blobs — strictly opt-in and unchecked by default.",
                AccentHex = "#6366F1",
                IconGlyph = "\uE950",
                Items = localModels.OrderByDescending(i => i.SizeBytes).ToList()
            });
        }

        sw.Stop();
        return new ScanReport
        {
            Section = ToolSection.AITools,
            Groups = groups,
            Duration = sw.Elapsed,
            ScannedLocations = scannedLocations,
            IsDemo = false
        };
    }

    private List<AIRule> BuildRules()
    {
        string home = _paths.UserProfile;
        string roaming = _paths.RoamingAppData;
        string local = _paths.LocalAppData;

        return
        [
            // Claude Desktop & Claude Code
            new("ai-claude-cache", "Claude Desktop Cache", "assistants", Path.Combine(roaming, "Claude", "Cache"), "Claude Electron HTTP & asset cache", CleanupSafetyLevel.Safe),
            new("ai-claude-codecache", "Claude Code Cache", "assistants", Path.Combine(roaming, "Claude", "Code Cache"), "V8 bytecode cache", CleanupSafetyLevel.Safe),
            new("ai-claude-gpucache", "Claude GPUCache", "assistants", Path.Combine(roaming, "Claude", "GPUCache"), "Chromium Dawn/GPU shader cache", CleanupSafetyLevel.Safe),
            new("ai-claude-vmbundles", "Claude Sandbox VM Bundles", "assistants", Path.Combine(roaming, "Claude", "vm_bundles"), "Cached sandbox VM runtime bundles", CleanupSafetyLevel.Safe),
            new("ai-claudecode-cache", "Claude Code CLI Cache", "assistants", Path.Combine(home, ".claude", "cache"), "Claude Code CLI transient cache (CLAUDE.md & auth untouched)", CleanupSafetyLevel.Safe),
            new("ai-claudecode-snapshots", "Claude Code Shell Snapshots", "assistants", Path.Combine(home, ".claude", "shell-snapshots"), "Transient shell environment snapshots", CleanupSafetyLevel.Safe),

            // ChatGPT & OpenAI Codex
            new("ai-chatgpt-cache", "ChatGPT Desktop Cache", "assistants", Path.Combine(roaming, "ChatGPT", "Cache"), "ChatGPT desktop webview cache", CleanupSafetyLevel.Safe),
            new("ai-chatgpt-gpucache", "ChatGPT GPUCache", "assistants", Path.Combine(roaming, "ChatGPT", "GPUCache"), "ChatGPT GPU shader cache", CleanupSafetyLevel.Safe),
            new("ai-codex-cache", "OpenAI Codex CLI Cache", "assistants", Path.Combine(home, ".codex", "cache"), "Codex sandbox & package cache (auth.json & AGENTS.md untouched)", CleanupSafetyLevel.Safe),
            new("ai-codex-logs", "OpenAI Codex Logs", "assistants", Path.Combine(home, ".codex", "log"), "Codex session diagnostic logs", CleanupSafetyLevel.Safe),

            // Google Gemini & Antigravity
            new("ai-gemini-cache", "Gemini CLI Cache", "assistants", Path.Combine(home, ".gemini", "cache"), "Gemini CLI tool & response cache", CleanupSafetyLevel.Safe),
            new("ai-gemini-tmp", "Gemini Temporary Artifacts", "assistants", Path.Combine(home, ".gemini", "tmp"), "Gemini scratch workspace buffers", CleanupSafetyLevel.Safe),
            new("ai-antigravity-cache", "Antigravity Browser & Cache", "assistants", Path.Combine(roaming, "Antigravity", "Cache"), "Antigravity IDE HTTP & webview cache", CleanupSafetyLevel.Safe),
            new("ai-antigravity-cacheddata", "Antigravity CachedData", "assistants", Path.Combine(roaming, "Antigravity", "CachedData"), "Old V8 compiled bundle caches", CleanupSafetyLevel.Safe),

            // xAI Grok
            new("ai-grok-cache", "xAI Grok Desktop Cache", "assistants", Path.Combine(roaming, "Grok", "Cache"), "Grok desktop asset cache", CleanupSafetyLevel.Safe),
            new("ai-grok-local", "xAI Grok Local Cache", "assistants", Path.Combine(local, "xAI", "Grok", "Cache"), "Grok local runtime cache", CleanupSafetyLevel.Safe),

            // Cursor / Windsurf / GitHub Copilot
            new("ai-cursor-cache", "Cursor Cache", "ai-ides", Path.Combine(roaming, "Cursor", "Cache"), "Cursor editor Chromium cache", CleanupSafetyLevel.Safe),
            new("ai-cursor-cacheddata", "Cursor CachedData", "ai-ides", Path.Combine(roaming, "Cursor", "CachedData"), "Cursor release V8 bytecode snapshots", CleanupSafetyLevel.Safe),
            new("ai-cursor-gpucache", "Cursor GPUCache", "ai-ides", Path.Combine(roaming, "Cursor", "GPUCache"), "Cursor GPU pipeline cache", CleanupSafetyLevel.Safe),
            new("ai-windsurf-cache", "Windsurf Cache", "ai-ides", Path.Combine(roaming, "Windsurf", "Cache"), "Windsurf editor HTTP cache", CleanupSafetyLevel.Safe),
            new("ai-windsurf-cacheddata", "Windsurf CachedData", "ai-ides", Path.Combine(roaming, "Windsurf", "CachedData"), "Windsurf V8 compiled code cache", CleanupSafetyLevel.Safe),
            new("ai-copilot-cache", "GitHub Copilot Cache", "ai-ides", Path.Combine(local, "GitHubCopilot", "cache"), "Copilot completion & index cache", CleanupSafetyLevel.Safe),

            // CLI & IDE Coding Agents — caches/logs safe, history & checkpoints opt-in
            new("agent-aider-caches", "Aider Model & Help Cache", "coding-agents", Path.Combine(home, ".aider", "caches"), "Model lists & help index (oauth-keys.env untouched)", CleanupSafetyLevel.Safe),
            new("agent-continue-index", "Continue Codebase Index", "coding-agents", Path.Combine(home, ".continue", "index"), "Local embeddings rebuilt on next index (config.yaml untouched)", CleanupSafetyLevel.Safe),
            new("agent-continue-logs", "Continue Logs", "coding-agents", Path.Combine(home, ".continue", "logs"), "Continue diagnostic logs", CleanupSafetyLevel.Safe),
            new("agent-continue-devdata", "Continue Development Data", "coding-agents", Path.Combine(home, ".continue", "dev_data"), "Local JSONL usage events", CleanupSafetyLevel.Safe),
            new("agent-continue-sessions", "Continue Chat Sessions", "coding-agents", Path.Combine(home, ".continue", "sessions"), "Saved chat sessions", CleanupSafetyLevel.OptIn, "Opt-in · Agent history"),
            new("agent-goose-logs", "goose CLI & Server Logs", "coding-agents", Path.Combine(roaming, "Block", "goose", "data", "logs"), "Date-stamped CLI, server & LLM request logs", CleanupSafetyLevel.Safe),
            new("agent-goose-desktop-logs", "goose Desktop Logs", "coding-agents", Path.Combine(roaming, "Block", "goose", "logs"), "goose desktop app log files", CleanupSafetyLevel.Safe),
            new("agent-goose-sessions", "goose Session History", "coding-agents", Path.Combine(roaming, "Block", "goose", "data", "sessions"), "Saved sessions database (quit goose first)", CleanupSafetyLevel.OptIn, "Opt-in · Agent history"),
            new("agent-opencode-logs", "OpenCode Logs", "coding-agents", Path.Combine(home, ".local", "share", "opencode", "log"), "Server logs & profiles", CleanupSafetyLevel.Safe),
            new("agent-opencode-cache", "OpenCode Package Cache", "coding-agents", Path.Combine(home, ".cache", "opencode"), "Provider & plugin packages", CleanupSafetyLevel.Safe),
            new("agent-opencode-snapshot", "OpenCode Undo Snapshots", "coding-agents", Path.Combine(home, ".local", "share", "opencode", "snapshot"), "Git snapshots used for /undo (opencode.db & auth.json untouched)", CleanupSafetyLevel.OptIn, "Opt-in · Agent history"),
            new("agent-zed-logs", "Zed Logs", "coding-agents", Path.Combine(local, "Zed", "logs"), "Zed diagnostic logs", CleanupSafetyLevel.Safe),
            new("agent-cline-cli-tasks", "Cline CLI Task History", "coding-agents", Path.Combine(home, ".cline", "data", "tasks"), "Saved CLI task transcripts", CleanupSafetyLevel.OptIn, "Opt-in · Agent history"),
            .. BuildVsCodeAgentRules(roaming),

            // Local LLM Weights — STRICTLY OPT-IN (Unchecked by default!)
            new("llm-ollama", "Ollama Local Models", "llm-models", Path.Combine(home, ".ollama", "models"), "GGUF model manifests & tensor blobs", CleanupSafetyLevel.OptIn, "Opt-in · Local model weights"),
            new("llm-lmstudio", "LM Studio Model Library", "llm-models", Path.Combine(home, ".lmstudio", "models"), "Downloaded quantized GGUF weights", CleanupSafetyLevel.OptIn, "Opt-in · Local model weights"),
            new("llm-huggingface", "HuggingFace Hub Cache", "llm-models", Path.Combine(home, ".cache", "huggingface", "hub"), "Cached safetensors & tokenizer repos", CleanupSafetyLevel.OptIn, "Opt-in · Local model weights")
        ];
    }

    /// <summary>
    /// Cline and Roo Code keep per-task transcripts and shadow-git checkpoints inside each
    /// VS Code-family host's globalStorage.
    /// </summary>
    private static IEnumerable<AIRule> BuildVsCodeAgentRules(string roaming)
    {
        string[] hosts = ["Code", "Code - Insiders", "VSCodium", "Cursor", "Windsurf"];
        (string Id, string Name)[] agents = [("saoudrizwan.claude-dev", "Cline"), ("rooveterinaryinc.roo-cline", "Roo Code")];
        foreach (string host in hosts)
        {
            foreach ((string id, string name) in agents)
            {
                string root = Path.Combine(roaming, host, "User", "globalStorage", id);
                string slug = $"{name.Replace(" ", string.Empty).ToLowerInvariant()}-{host.Replace(" ", string.Empty).ToLowerInvariant()}";
                yield return new($"agent-{slug}-cache", $"{name} Model Cache ({host})", "coding-agents", Path.Combine(root, "cache"), "Cached provider model lists, refreshed automatically", CleanupSafetyLevel.Safe);
                yield return new($"agent-{slug}-tasks", $"{name} Task History ({host})", "coding-agents", Path.Combine(root, "tasks"), "Saved task transcripts & per-task checkpoints", CleanupSafetyLevel.OptIn, "Opt-in · Agent history");
                yield return new($"agent-{slug}-checkpoints", $"{name} Workspace Checkpoints ({host})", "coding-agents", Path.Combine(root, "checkpoints"), "Shadow git repos used to restore past edits", CleanupSafetyLevel.OptIn, "Opt-in · Agent history");
            }
        }
    }

    private async Task<int> ScanAgentWorktreesAsync(
        List<ScanItem> worktreeItems,
        IProgress<string>? progress,
        CancellationToken cancellationToken)
    {
        List<string> worktreeContainers =
        [
            Path.Combine(_paths.UserProfile, ".claude", "worktrees"),
            Path.Combine(_paths.UserProfile, ".codex", "worktrees"),
            Path.Combine(_paths.UserProfile, ".cursor", "worktrees")
        ];

        foreach (string workspace in _extraWorkspaceRoots)
        {
            if (string.IsNullOrWhiteSpace(workspace))
            {
                continue;
            }

            worktreeContainers.Add(Path.Combine(workspace, ".claude", "worktrees"));
            worktreeContainers.Add(Path.Combine(workspace, ".codex", "worktrees"));
            worktreeContainers.Add(Path.Combine(workspace, ".cursor", "worktrees"));
        }

        int scanned = 0;
        foreach (string container in DirectorySizer.DeduplicateNonOverlappingRoots(worktreeContainers))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Directory.Exists(container) || _exclusions?.IsExcluded(container) == true)
            {
                continue;
            }

            string agentName = container.Contains(".claude", StringComparison.OrdinalIgnoreCase)
                ? "Claude Code"
                : container.Contains(".codex", StringComparison.OrdinalIgnoreCase)
                    ? "OpenAI Codex"
                    : "Cursor Agent";

            DirectoryInfo containerDir = new(container);
            IEnumerable<DirectoryInfo> children;
            try
            {
                children = containerDir.EnumerateDirectories("*", DirectorySizer.SafeFlatEnumeration).ToList();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            foreach (DirectoryInfo worktreeDir in children)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_exclusions?.IsExcluded(worktreeDir.FullName) == true ||
                    SafetyPolicy.IsProtectedPath(worktreeDir.FullName, out _))
                {
                    continue;
                }

                scanned++;
                progress?.Report(worktreeDir.FullName);

                (long bytes, int fileCount, DateTimeOffset? mod) = await Task.Run(
                    () => DirectorySizer.MeasureDirectory(worktreeDir.FullName, _exclusions, cancellationToken),
                    cancellationToken);

                if (bytes <= 0)
                {
                    continue;
                }

                bool isDirty = await _gitDirtyChecker(worktreeDir.FullName, cancellationToken);
                CleanupSafetyLevel safety = isDirty
                    ? CleanupSafetyLevel.WarningDirtyWorktree
                    : CleanupSafetyLevel.OptIn;

                worktreeItems.Add(new ScanItem
                {
                    Id = $"worktree-{agentName.ToLowerInvariant().Replace(' ', '-')}-{worktreeDir.Name}",
                    Title = $"{agentName} Worktree · {worktreeDir.Name}",
                    Path = worktreeDir.FullName,
                    SizeBytes = bytes,
                    CategoryKey = "worktrees",
                    Subtitle = isDirty
                        ? $"Uncommitted changes detected · {fileCount:N0} files"
                        : $"Clean agent git worktree · {fileCount:N0} files",
                    SafetyLevel = safety,
                    IsSelectedByDefault = false, // Always unchecked by default!
                    WarningBadge = isDirty ? "Uncommitted changes" : "Opt-in · Git worktree",
                    LastModified = mod
                });
            }
        }

        return scanned;
    }

    public static async Task<bool> CheckGitWorktreeDirtyAsync(
        string worktreePath,
        CancellationToken cancellationToken = default)
    {
        string gitMarker = Path.Combine(worktreePath, ".git");
        if (!File.Exists(gitMarker) && !Directory.Exists(gitMarker))
        {
            return false;
        }

        try
        {
            ProcessStartInfo psi = new()
            {
                FileName = "git",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            psi.ArgumentList.Add("-C");
            psi.ArgumentList.Add(worktreePath);
            psi.ArgumentList.Add("status");
            psi.ArgumentList.Add("--porcelain");

            using Process? proc = Process.Start(psi);
            if (proc is null)
            {
                return false;
            }

            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(4));

            string stdout = await proc.StandardOutput.ReadToEndAsync(timeoutCts.Token);
            await proc.WaitForExitAsync(timeoutCts.Token);

            return proc.ExitCode == 0 && !string.IsNullOrWhiteSpace(stdout);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
