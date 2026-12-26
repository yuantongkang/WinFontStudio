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
