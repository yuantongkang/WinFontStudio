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
        TargetCategory.Win11Variable => "Win11 可变界面字体",
        TargetCategory.SegoeUI => "Segoe UI 核心权重",
        TargetCategory.YaHei => "微软雅黑 / YaHei UI",
        TargetCategory.CjkSystem => "宋体 / 黑体 / 等线 / 楷仿",
        TargetCategory.TraditionalCjk => "正黑体（繁中回退）",
        TargetCategory.LegacyDialog => "经典 Win32 对话框",
        TargetCategory.WebAndOffice => "网页 / Office 常用西文",
        TargetCategory.Monospace => "等宽 / 终端 / 记事本",
        TargetCategory.ItalicCleanup => "原生斜体清理（自动合成斜体）",
        TargetCategory.ProtectedIcon => "受保护系统图标与符号（禁替换）",
        _ => Category.ToString()
    };

    public string ActionLabel => Action switch
    {
        TargetActionKind.ReplaceSingle => "重写并替换 TTF",
        TargetActionKind.ReplaceTtc => "双 Face TTC 替换",
        TargetActionKind.ReplaceVariable => "可变字体替换",
        TargetActionKind.AddVariable => "新增可变字体族",
        TargetActionKind.AddOriginalSource => "注册原始字体",
        TargetActionKind.RemoveFile => "移除并备份原文件",
        _ => Action.ToString()
    };
}
