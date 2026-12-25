namespace WinFontStudio.Core.Models;

public sealed record VariableAxisInfo(
    string Tag,
    float MinValue,
    float DefaultValue,
    float MaxValue);

public sealed record FontCoverageInfo(
    int TotalCodepoints,
    int CjkUnifiedCount,
    int CjkExtACount,
    int LatinCount,
    int PunctuationCount,
    bool SupportsSimplifiedChinese,
    bool SupportsTraditionalChinese,
    bool SupportsBasicLatinAndDigits);

public sealed class SourceFontInfo
{
    public string FilePath { get; init; } = string.Empty;
    public string FileName => Path.GetFileName(FilePath);
    public long FileSizeBytes { get; init; }
    public string Sha256 { get; init; } = string.Empty;
    public string FamilyName { get; init; } = string.Empty;
    public string SubfamilyName { get; init; } = "Regular";
    public string FullName { get; init; } = string.Empty;
    public string PostScriptName { get; init; } = string.Empty;
    public string Version { get; init; } = string.Empty;
    public string Copyright { get; init; } = string.Empty;
    public int WeightClass { get; init; } = 400;
    public bool IsItalic { get; init; }
    public bool IsVariableFont { get; init; }
    public bool IsCollection { get; init; }
    public int FaceCount { get; init; } = 1;
    public int UnitsPerEm { get; init; } = 1000;
    public IReadOnlyList<VariableAxisInfo> Axes { get; init; } = Array.Empty<VariableAxisInfo>();
    public FontCoverageInfo Coverage { get; init; } = new(0, 0, 0, 0, 0, false, false, false);

    public string FormatSummary
    {
        get
        {
            var kind = IsVariableFont
                ? $"可变字体 ({string.Join(", ", Axes.Select(a => $"{a.Tag} {a.MinValue:0}-{a.MaxValue:0}"))})"
                : IsCollection
                    ? $"TTC 字体合集 ({FaceCount} faces)"
                    : $"静态字体 (字重 {WeightClass}{(IsItalic ? " Italic" : "")})";
            return $"{kind} · {FileSizeBytes / (1024.0 * 1024.0):F1} MB · {Coverage.TotalCodepoints:N0} 字符";
        }
    }
}

public sealed record OnlineFontPreset(
    string Id,
    string DisplayName,
    string Vendor,
    string SizeHint,
    string Description,
    string DownloadUrl,
    string RefererUrl,
    string RecommendedHint,
    string? PreferredPathHint = null);
