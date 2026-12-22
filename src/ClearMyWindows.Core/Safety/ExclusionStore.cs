using System.Text.Json;
using ClearMyWindows.Core.Utilities;

namespace ClearMyWindows.Core.Safety;

public sealed record ExclusionRule(
    string Path,
    string? Note = null,
    DateTimeOffset AddedAt = default);

/// <summary>
/// Persistent JSON exclusion store (%LOCALAPPDATA%\ClearMyWindows\exclusions.json)
/// supporting exact path matching and boundary-safe directory prefix matching.
/// </summary>
public sealed class ExclusionStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly List<ExclusionRule> _rules = [];
    private readonly object _sync = new();

    public string StorageFilePath { get; }

    public ExclusionStore(string? storageFilePath = null, EnvironmentPaths? paths = null)
    {
        if (!string.IsNullOrWhiteSpace(storageFilePath))
        {
            StorageFilePath = storageFilePath;
        }
        else
        {
            EnvironmentPaths env = paths ?? new EnvironmentPaths();
            StorageFilePath = Path.Combine(env.LocalAppData, "ClearMyWindows", "exclusions.json");
        }

        Load();
    }

    public IReadOnlyList<ExclusionRule> GetAll()
    {
        lock (_sync)
        {
            return _rules.ToList();
        }
    }

    public void Load()
    {
        lock (_sync)
        {
            _rules.Clear();
            if (!File.Exists(StorageFilePath))
            {
                return;
            }

            try
            {
                string json = File.ReadAllText(StorageFilePath);
                List<ExclusionRule>? loaded = JsonSerializer.Deserialize<List<ExclusionRule>>(json, JsonOptions);
                if (loaded is not null)
                {
                    foreach (ExclusionRule rule in loaded)
                    {
                        if (!string.IsNullOrWhiteSpace(rule.Path))
                        {
                            _rules.Add(rule);
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Keep empty exclusions if file is unreadable or malformed.
            }
        }
    }

    public void Save()
    {
        List<ExclusionRule> snapshot;
        lock (_sync)
        {
            snapshot = _rules.ToList();
        }

        string? directory = Path.GetDirectoryName(StorageFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string json = JsonSerializer.Serialize(snapshot, JsonOptions);
        File.WriteAllText(StorageFilePath, json);
    }

    public bool Add(string path, string? note = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = SafetyPolicy.NormalizeForComparison(path);
        lock (_sync)
        {
            if (_rules.Any(r => SafetyPolicy.NormalizeForComparison(r.Path)
                .Equals(normalized, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            _rules.Add(new ExclusionRule(path.Trim(), note, DateTimeOffset.UtcNow));
        }

        Save();
        return true;
    }

    public bool Remove(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized = SafetyPolicy.NormalizeForComparison(path);
        bool removed;
        lock (_sync)
        {
            removed = _rules.RemoveAll(r =>
                SafetyPolicy.NormalizeForComparison(r.Path)
                    .Equals(normalized, StringComparison.OrdinalIgnoreCase)) > 0;
        }

        if (removed)
        {
            Save();
        }

        return removed;
    }

    /// <summary>
    /// True when an excluded path lies inside this folder. Removing the folder as a whole would
    /// remove the excluded path with it.
    /// </summary>
    public bool HasExclusionInside(string? folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return false;
        }

        string prefix = SafetyPolicy.NormalizeForComparison(folderPath).TrimEnd('/') + "/";
        lock (_sync)
        {
            return _rules.Any(rule => SafetyPolicy.NormalizeForComparison(rule.Path)
                .StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }
    }

    public bool IsExcluded(string? candidatePath)
    {
        if (string.IsNullOrWhiteSpace(candidatePath))
        {
            return false;
        }

        string candidateNorm = SafetyPolicy.NormalizeForComparison(candidatePath);
        lock (_sync)
        {
            foreach (ExclusionRule rule in _rules)
            {
                string ruleNorm = SafetyPolicy.NormalizeForComparison(rule.Path);
                if (string.IsNullOrEmpty(ruleNorm))
                {
                    continue;
                }

                // Exact path match
                if (candidateNorm.Equals(ruleNorm, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // Directory prefix match (boundary-safe: "/Projects" matches "/Projects/App" but NOT "/ProjectsArchive")
                if (candidateNorm.StartsWith(ruleNorm + "/", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        return false;
    }
}
