namespace WinFontStudio.Core.Models;

public enum TargetCategory
{
    Win11Variable,
    SegoeUI,
    YaHei,
    CjkSystem,
    TraditionalCjk,
    LegacyDialog,
    WebAndOffice,
    Monospace,
    ItalicCleanup,
    ProtectedIcon
}

public enum TargetActionKind
{
    ReplaceSingle,
    ReplaceTtc,
    ReplaceVariable,
    AddVariable,
    AddOriginalSource,
    RemoveFile
}

public sealed record FaceSpec(
    int TargetWeight,
    string FamilyEn,
    string SubfamilyEn = "Regular",
    string? FullNameEn = null,
    string? PostScriptName = null,
    string? TypoFamilyEn = null,
    string? TypoSubfamilyEn = null,
    string? FamilyZhCn = null,
    string? FullNameZhCn = null,
    string? FamilyZhTw = null,
    string? FullNameZhTw = null,
    ushort? FsSelectionOverride = null,
    ushort? MacStyleOverride = null,
    int? InstanceWeightOverride = null)
{
    public bool IsBold => SubfamilyEn is "Bold" or "Bold Italic";
    public int EffectiveInstanceWeight => InstanceWeightOverride ?? Math.Clamp(TargetWeight, 100, 700);
    public string EffectiveFullNameEn => FullNameEn ?? (SubfamilyEn == "Regular" ? FamilyEn : $"{FamilyEn} {SubfamilyEn}");
    public string EffectivePostScriptName => PostScriptName ?? EffectiveFullNameEn.Replace(" ", string.Empty);
    public ushort EffectiveFsSelection => FsSelectionOverride ?? (ushort)(IsBold ? 0x0020 : 0x0040);
    public ushort EffectiveMacStyle => MacStyleOverride ?? (ushort)(IsBold ? 0x0001 : 0x0000);
}

public sealed class FontTargetEntry
{
    public FontTargetEntry Copy() => (FontTargetEntry)MemberwiseClone();
    public string FileName { get; init; } = string.Empty;
    public string DisplayTitle { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public TargetCategory Category { get; init; }
    public TargetActionKind Action { get; init; }
    public bool IsProtected { get; init; }
    public bool DefaultCoreEnabled { get; init; }
    public bool DefaultAggressiveEnabled { get; init; }
    public bool IsEnabled { get; set; }
    public string? RegistryValueName { get; init; }
    public IReadOnlyList<FaceSpec> Faces { get; init; } = Array.Empty<FaceSpec>();
    public string? CustomSourceFilePath { get; set; }

    public string CategoryLabel => Category switch
    {
        TargetCategory.Win11Variable => "Windows 11 界面字体",
        TargetCategory.SegoeUI => "Segoe UI",
        TargetCategory.YaHei => "微软雅黑",
        TargetCategory.CjkSystem => "宋体 / 黑体 / 等线",
        TargetCategory.TraditionalCjk => "繁体中文",
        TargetCategory.LegacyDialog => "经典对话框",
        TargetCategory.WebAndOffice => "网页 / Office",
        TargetCategory.Monospace => "等宽 / 终端",
        TargetCategory.ItalicCleanup => "原版斜体",
        TargetCategory.ProtectedIcon => "受保护字体",
        _ => Category.ToString()
    };

    public string ActionLabel => Action switch
    {
        TargetActionKind.ReplaceSingle => "替换为 TTF",
        TargetActionKind.ReplaceTtc => "替换 TTC",
        TargetActionKind.ReplaceVariable => "替换可变字体",
        TargetActionKind.AddVariable => "添加可变字体",
        TargetActionKind.AddOriginalSource => "添加原字体",
        TargetActionKind.RemoveFile => "移除原文件",
        _ => Action.ToString()
    };
}
