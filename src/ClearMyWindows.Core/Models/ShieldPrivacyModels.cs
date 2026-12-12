namespace ClearMyWindows.Core.Models;

public enum BrowserEngineKind
{
    Chromium,
    Firefox
}

public enum BrowserPushRiskLevel
{
    Trusted,
    Normal,
    Suspicious,
    HighRiskScareware
}

public sealed record BrowserNotificationGrant
{
    public required string Id { get; init; }
    public required string BrowserName { get; init; }
    public required string ProcessName { get; init; }
    public required BrowserEngineKind Engine { get; init; }
    public required string ProfileName { get; init; }
    public required string SourceFilePath { get; init; }
    public required string RawPatternKey { get; init; }
    public required string Origin { get; init; }
    public required int RiskScore { get; init; }
    public required BrowserPushRiskLevel RiskLevel { get; init; }
    public required IReadOnlyList<string> RiskReasons { get; init; }
    public bool IsSelectedByDefault => RiskLevel is BrowserPushRiskLevel.Suspicious or BrowserPushRiskLevel.HighRiskScareware;
}

public sealed record BrowserPolicyFinding
{
    public required string BrowserName { get; init; }
    public required string RegistryKeyPath { get; init; }
    public required string PolicyName { get; init; }
    public required string PolicyValue { get; init; }
    public required bool IsSuspiciousHijack { get; init; }
    public required string Explanation { get; init; }
}

public sealed record BrowserPushScanReport
{
    public required IReadOnlyList<BrowserNotificationGrant> Grants { get; init; }
    public required IReadOnlyList<BrowserPolicyFinding> PolicyFindings { get; init; }
}

public sealed record BrowserPushRevokeResult
{
    public int RevokedCount { get; init; }
    public IReadOnlyList<string> BackupFilePaths { get; init; } = [];
    public IReadOnlyList<string> BlockedRunningBrowsers { get; init; } = [];
    public IReadOnlyList<string> Errors { get; init; } = [];
    public bool WasDemoNoOp { get; init; }
}

public sealed record VhdxDiskEntry
{
    public required string Id { get; init; }
    public required string DisplayName { get; init; }
    public required string SourceKind { get; init; } // "WSL2" or "Docker"
    public required string FilePath { get; init; }
    public required long SizeOnDiskBytes { get; init; }
    public DateTimeOffset? LastModified { get; init; }
}

public sealed record VhdxCompactResult
{
    public bool Succeeded { get; init; }
    public bool RequiresElevation { get; init; }
    public bool WslWasRunning { get; init; }
    public long SizeBeforeBytes { get; init; }
    public long SizeAfterBytes { get; init; }
    public long ReclaimedBytes => Math.Max(0, SizeBeforeBytes - SizeAfterBytes);
    public string Message { get; init; } = string.Empty;
    public bool WasDemoNoOp { get; init; }
}

public sealed record DriverPackageEntry
{
    public required string PublishedInfName { get; init; }
    public required string OriginalInfName { get; init; }
    public required string ProviderName { get; init; }
    public required string ClassName { get; init; }
    public DateTimeOffset? DriverDate { get; init; }
    public string DriverVersion { get; init; } = string.Empty;
    public string? RepositoryFolderPath { get; init; }
    public long SizeBytes { get; init; }
    public bool IsProtectedLatest { get; init; }
    public string ProtectionReason { get; init; } = string.Empty;
    public bool IsSelectedByDefault => !IsProtectedLatest && SizeBytes > 0;
}

public sealed record DriverStoreReport
{
    public required IReadOnlyList<DriverPackageEntry> Packages { get; init; }
    public required bool IsProcessElevated { get; init; }
    public long TotalSupersededBytes => Packages.Where(p => !p.IsProtectedLatest).Sum(p => p.SizeBytes);
}

public sealed record RegistryDwordTarget(
    string SubKeyPath,
    string ValueName,
    int QuietDeNagValue,
    int DefaultAdEnabledValue);

public sealed record HygieneToggleState
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Description { get; init; }
    public required bool IsDeNagEnabled { get; init; }
    public required IReadOnlyList<RegistryDwordTarget> Targets { get; init; }
}

public sealed record ContextMenuGhostEntry
{
    public required string Id { get; init; }
    public required string MenuLabel { get; init; }
    public required string RegistrySubKeyPath { get; init; }
    public required string MissingBinaryPath { get; init; }
    public required string HandlerKind { get; init; } // "Shell Command" or "COM ContextMenuHandler"
}

public sealed record SystemSpaceGiantEntry
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Path { get; init; }
    public required long SizeBytes { get; init; }
    public required string Explanation { get; init; }
    public required string SafeActionHint { get; init; }
    public bool CanToggleHibernation { get; init; }
}

public sealed record ShieldPrivacyReport
{
    public required BrowserPushScanReport BrowserPush { get; init; }
    public required IReadOnlyList<HygieneToggleState> HygieneToggles { get; init; }
    public required IReadOnlyList<ContextMenuGhostEntry> ContextMenuGhosts { get; init; }
    public required IReadOnlyList<SystemSpaceGiantEntry> SpaceGiants { get; init; }
    public TimeSpan Duration { get; init; }
    public bool IsDemo { get; init; }
}

public sealed record MetadataScrubFileResult
{
    public required string SourcePath { get; init; }
    public required string OutputPath { get; init; }
    public required string Format { get; init; }
    public required bool Succeeded { get; init; }
    public int StrippedFieldsCount { get; init; }
    public string Summary { get; init; } = string.Empty;
}

public sealed record ClipboardSanitizeResult
{
    public required string OriginalText { get; init; }
    public required string SanitizedText { get; init; }
    public required int UrlsCleanedCount { get; init; }
    public required int ParametersStrippedCount { get; init; }
    public required IReadOnlyList<string> StrippedParameterNames { get; init; }
    public bool WasModified => !string.Equals(OriginalText, SanitizedText, StringComparison.Ordinal);
}
