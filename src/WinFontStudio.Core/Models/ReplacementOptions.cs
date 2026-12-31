namespace WinFontStudio.Core.Models;

public enum ReplacementPreset
{
    CoreSystemUi,
    AggressiveFull,
    Custom
}

public enum ExecutionMode
{
    BootAtomicMoveFileEx,
    HotSwapWithBootFallback
}

public sealed class ReplacementOptions
{
    public ReplacementOptions Copy() => (ReplacementOptions)MemberwiseClone();
    public ReplacementPreset Preset { get; set; } = ReplacementPreset.AggressiveFull;
    public ExecutionMode ExecutionMode { get; set; } = ExecutionMode.BootAtomicMoveFileEx;
    public bool IncludeMonospace { get; set; } = false;
    public bool CleanNativeItalics { get; set; }
    public bool UpdateFontLink { get; set; }
    public bool UpdateFontSubstitutes { get; set; }
    public bool SyncWindowMetrics { get; set; }
    public bool RequiresPrimaryInstallation => UpdateFontLink || UpdateFontSubstitutes || SyncWindowMetrics;
    // Offline package builders can explicitly request renamed copies for targets without a local original.
    public bool CreateMissingTargets { get; set; }
    public bool ClearFontCache { get; set; } = true;
    public bool PreferFontToolsInstancer { get; set; } = true;
    public bool KillExplorerOnHotSwap { get; set; } = false;
    public string OutputDataRoot { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinFontStudio");
    public string PrimaryFontDisplayName { get; set; } = string.Empty;
    public string PrimaryFontInstalledFileName { get; set; } = string.Empty;
}

public sealed class WindowMetricFontItem
{
    public string Key { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string FontFamily { get; set; } = "Microsoft YaHei UI";
    public int FontSizePt { get; set; } = 9;
    public int FontWeight { get; set; } = 400;
    public bool IsItalic { get; set; }
    public byte CharSet { get; set; } = 1; // DEFAULT_CHARSET
}

public sealed class WindowMetricsSnapshot
{
    public int Dpi { get; set; } = 96;
    public List<WindowMetricFontItem> Items { get; set; } = new();
}

public sealed class RenderingSettingsSnapshot
{
    public bool FontSmoothingEnabled { get; set; } = true;
    /// <summary>1 = Standard grayscale, 2 = ClearType</summary>
    public int FontSmoothingType { get; set; } = 2;
    /// <summary>0 = BGR, 1 = RGB</summary>
    public int FontSmoothingOrientation { get; set; } = 1;
    /// <summary>1000..2200, default 1200/1400</summary>
    public int FontSmoothingGamma { get; set; } = 1400;
    /// <summary>Avalon/DirectWrite ClearTypeLevel (0..100)</summary>
    public int ClearTypeLevel { get; set; } = 100;
    /// <summary>Avalon/DirectWrite EnhancedContrastLevel (0..100)</summary>
    public int EnhancedContrastLevel { get; set; } = 50;
    public bool MacTypeDetected { get; set; }
    public string? MacTypeInstallPath { get; set; }
    public string? MacTypeServiceStatus { get; set; }
}

public sealed class BackupFileRecord
{
    public string FileName { get; set; } = string.Empty;
    public string OriginalSha256 { get; set; } = string.Empty;
    public long OriginalSize { get; set; }
    public string BackupFilePath { get; set; } = string.Empty;
    public bool WasRemoved { get; set; }
    public bool Reused { get; set; }
}

public sealed class GeneratedFileRecord
{
    public string FileName { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty;
    public string Sha256 { get; set; } = string.Empty;
    public long Size { get; set; }
    public bool IsAddedFile { get; set; }
    public string? RegistryValueName { get; set; }
}

public sealed class BackupManifest
{
    public string Id { get; set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public string SourceFontName { get; set; } = string.Empty;
    public string SourceFontPath { get; set; } = string.Empty;
    public string SourceFontSha256 { get; set; } = string.Empty;
    public string PresetName { get; set; } = string.Empty;
    public string Status { get; set; } = "prepared"; // prepared | active | restored | exported
    public bool IsGoldenBaseline { get; set; }
    public string BackupDirectory { get; set; } = string.Empty;
    public List<BackupFileRecord> Originals { get; set; } = new();
    public List<GeneratedFileRecord> Generated { get; set; } = new();
    public List<string> RemovedRegistryValues { get; set; } = new();
    public Dictionary<string, string> AddedRegistryValues { get; set; } = new();
    public List<string> RegistryBackupFiles { get; set; } = new();
    public Dictionary<string, string> RegistryHashes { get; set; } = new();
    public string? Note { get; set; }
}

public sealed record OperationProgress(
    double Percent,
    string Stage,
    string Message,
    bool IsError = false)
{
    public bool CanCancel { get; init; } = true;
}

public sealed class VerifyItemResult
{
    public string FileName { get; init; } = string.Empty;
    public string FamilyLabel { get; init; } = string.Empty;
    public bool ExistsOnDisk { get; init; }
    public bool HashMatchesExpected { get; init; }
    public string StatusText { get; init; } = string.Empty;
    public string ActualSha256Short { get; init; } = string.Empty;
    public string ExpectedSha256Short { get; init; } = string.Empty;
    public string Owner { get; init; } = string.Empty;
}

public sealed class SystemVerifyReport
{
    public bool OperationIncomplete { get; init; }
    public IReadOnlyList<string> MissingItalics { get; init; } = [];
    public IReadOnlyList<string> UnregisteredItalics { get; init; } = [];
    public IReadOnlyList<string> MissingSegoeUiItalics { get; init; } = [];
    public IReadOnlyList<string> UnregisteredSegoeUiItalics { get; init; } = [];
    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.Now;
    public string LatestManifestId { get; init; } = string.Empty;
    public int TotalChecked { get; init; }
    public int PassedCount { get; init; }
    public int FailedCount { get; init; }
    public int PendingRenameCount { get; init; }
    public string FontCacheServiceStatus { get; init; } = string.Empty;
    public List<VerifyItemResult> Items { get; init; } = new();
}
