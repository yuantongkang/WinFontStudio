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

    // Some fonts use a separate legacy family for each weight. Only strip a suffix
    // when the font's own weight agrees, and keep language and width qualifiers.
    private static readonly Dictionary<int, string[]> WeightSuffixes = new()
    {
        [100] = [" Thin"],
        [200] = [" Extra Light", " ExtraLight", " Ultra Light", " UltraLight"],
        [300] = [" Light"],
        [350] = [" Semi Light", " SemiLight"],
        [400] = [" Regular", " Normal"],
        [500] = [" Medium"],
        [600] = [" Semi Bold", " SemiBold", " Demi Bold", " DemiBold"],
        [700] = [" Bold"],
        [800] = [" Extra Bold", " ExtraBold", " Ultra Bold", " UltraBold"],
        [900] = [" Black", " Heavy"]
    };

    private string WeightFamily
    {
        get
        {
            string family = FamilyName.Trim();
            if (!WeightSuffixes.TryGetValue(WeightClass, out var suffixes)) return family;
            foreach (string suffix in suffixes)
                if (family.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    return family[..^suffix.Length].TrimEnd();
            return family;
        }
    }

    internal bool MatchesFamily(SourceFontInfo other) =>
        FamilyName.Equals(other.FamilyName, StringComparison.OrdinalIgnoreCase) ||
        WeightFamily.Equals(other.WeightFamily, StringComparison.OrdinalIgnoreCase);

    public string FormatSummary
    {
        get
        {
            var kind = IsVariableFont
                ? $"可变字体 ({string.Join(", ", Axes.Select(a => $"{a.Tag} {a.MinValue:0}-{a.MaxValue:0}"))})"
                : IsCollection
                    ? $"TTC 字体集（{FaceCount} 款字体）"
                    : $"静态字体 (字重 {WeightClass}{(IsItalic ? " 斜体" : "")})";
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
