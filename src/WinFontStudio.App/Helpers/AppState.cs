using WinFontStudio.Core.Catalog;
using WinFontStudio.Core.Models;

namespace WinFontStudio.App.Helpers;

public sealed class AppState
{
    public static AppState Current { get; } = new();

    public SourceFontInfo? PrimarySourceFont { get; set; }
    public List<SourceFontInfo> AdditionalWeights { get; } = new();
    public List<FontTargetEntry> Targets { get; } = SystemFontCatalog.CreateDefaultCatalog();
    public ReplacementOptions Options { get; } = new();

    public string DescribeSelection()
    {
        var selected = Targets.Where(t => t.IsEnabled && !t.IsProtected).ToList();
        if (selected.Count == 0) return "尚未选择要处理的字体";
        int remove = selected.Count(t => t.Action == TargetActionKind.RemoveFile);
        int add = selected.Count(t => t.Action == TargetActionKind.AddVariable);
        int replace = selected.Count - remove - add;
        int custom = selected.Count(t => !string.IsNullOrEmpty(t.CustomSourceFilePath));
        var changes = new List<string>();
        if (replace > 0) changes.Add($"覆盖原字体 {replace} 项");
        if (add > 0) changes.Add($"添加可变字体 {add} 项");
        if (custom > 0) changes.Add($"其中单独指定 {custom} 项");
        if (remove > 0) changes.Add($"移除 {remove} 个斜体文件（部分英文可能变成斜体）");
        return string.Join("，", changes);
    }

    public bool? GroupState(TargetCategory category)
    {
        if (Options.Preset != ReplacementPreset.Custom)
            return category == TargetCategory.Monospace ? Options.IncludeMonospace : Options.CleanNativeItalics;

        var group = Targets.Where(t => t.Category == category && !t.IsProtected).ToList();
        int selected = group.Count(t => t.IsEnabled);
        if (selected == 0) return false;
        return selected == group.Count ? true : null;
    }

    public void SetGroup(TargetCategory category, bool selected)
    {
        if (category == TargetCategory.Monospace) Options.IncludeMonospace = selected;
        else if (category == TargetCategory.ItalicCleanup) Options.CleanNativeItalics = selected;
        else throw new ArgumentOutOfRangeException(nameof(category));

        if (Options.Preset != ReplacementPreset.Custom)
        {
            ApplyCurrentPresetToTargets();
            return;
        }
        foreach (var target in Targets.Where(t => t.Category == category && !t.IsProtected))
            target.IsEnabled = selected;
    }

    public (SourceFontInfo[] Weights, FontTargetEntry[] Targets, ReplacementOptions Options) CapturePlan() =>
        (AdditionalWeights.ToArray(), Targets.Select(t => t.Copy()).ToArray(), Options.Copy());

    public void SetLoadedFontBundle(SourceFontInfo primary, IReadOnlyList<SourceFontInfo> additionalWeights)
    {
        PrimarySourceFont = primary;
        AdditionalWeights.Clear();
        AdditionalWeights.AddRange(additionalWeights);
        Options.PrimaryFontDisplayName = primary.FamilyName;
    }

    public void ApplyCurrentPresetToTargets()
    {
        if (Options.Preset != ReplacementPreset.Custom)
        {
            SystemFontCatalog.ApplyPreset(
                Targets,
                Options.Preset,
                Options.IncludeMonospace,
                Options.CleanNativeItalics);
        }
    }
}
