using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinFontStudio.App.Helpers;
using WinFontStudio.Core.Models;

namespace WinFontStudio.App.Pages;

public sealed class TargetRowViewModel
{
    public FontTargetEntry Model { get; }
    public TargetRowViewModel(FontTargetEntry model) => Model = model;

    public string FileName => Model.FileName;
    public string DisplayTitle => Model.DisplayTitle;
    public string Description => Model.Description;
    public string CategoryLabel => Model.CategoryLabel;
    public string ActionLabel => Model.IsProtected ? "已锁定" : Model.ActionLabel;
    public bool CanToggle => !Model.IsProtected;
    public bool CanPickCustomSource => !Model.IsProtected && Model.Action != TargetActionKind.RemoveFile;
    public string CustomSourceHint => string.IsNullOrWhiteSpace(Model.CustomSourceFilePath)
        ? string.Empty
        : $"指定字体：{Path.GetFileName(Model.CustomSourceFilePath)}";

    public bool? IsEnabled
    {
        get => Model.IsEnabled;
        set
        {
            if (!Model.IsProtected) Model.IsEnabled = value == true;
        }
    }
}

public sealed partial class TargetsPage : Page
{
    private readonly List<(string Label, TargetCategory? Filter)> _filters = new()
    {
        ("全部分类", null),
        ("Windows 11 界面字体", TargetCategory.Win11Variable),
        ("Segoe UI", TargetCategory.SegoeUI),
        ("微软雅黑", TargetCategory.YaHei),
        ("宋体 / 黑体 / 等线", TargetCategory.CjkSystem),
        ("繁体中文", TargetCategory.TraditionalCjk),
        ("经典对话框", TargetCategory.LegacyDialog),
        ("网页与 Office", TargetCategory.WebAndOffice),
        ("等宽字体", TargetCategory.Monospace),
        ("原版斜体", TargetCategory.ItalicCleanup),
        ("受保护字体（锁定）", TargetCategory.ProtectedIcon)
    };

    public TargetsPage()
    {
        InitializeComponent();
        CategoryFilterBox.ItemsSource = _filters.Select(f => f.Label).ToList();
        CategoryFilterBox.SelectedIndex = 0;
        RefreshList();
    }

    private void RefreshList()
    {
        int idx = Math.Clamp(CategoryFilterBox.SelectedIndex, 0, _filters.Count - 1);
        TargetCategory? filter = _filters[idx].Filter;

        var items = AppState.Current.Targets
            .Where(t => filter == null || t.Category == filter.Value)
            .Select(t => new TargetRowViewModel(t))
            .ToList();

        TargetsListView.ItemsSource = items;

        int enabledReplace = AppState.Current.Targets.Count(t => t.IsEnabled && t.Action != TargetActionKind.RemoveFile);
        int enabledRemove = AppState.Current.Targets.Count(t => t.IsEnabled && t.Action == TargetActionKind.RemoveFile);
        int protectedCnt = AppState.Current.Targets.Count(t => t.IsProtected);
        SummaryText.Text = $"已选：替换 {enabledReplace} · 清理 {enabledRemove} · 锁定 {protectedCnt}";
    }

    private void CategoryFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshList();

    private void ItemCheck_Click(object sender, RoutedEventArgs e)
    {
        AppState.Current.Options.Preset = ReplacementPreset.Custom;
        RefreshList();
    }

    private void ApplyAggressive_Click(object sender, RoutedEventArgs e)
    {
        AppState.Current.Options.Preset = ReplacementPreset.AggressiveFull;
        AppState.Current.ApplyCurrentPresetToTargets();
        RefreshList();
    }

    private void ApplyCore_Click(object sender, RoutedEventArgs e)
    {
        AppState.Current.Options.Preset = ReplacementPreset.CoreSystemUi;
        AppState.Current.ApplyCurrentPresetToTargets();
        RefreshList();
    }

    private async void PickCustomForTarget_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string fileName) return;
        var entry = AppState.Current.Targets.FirstOrDefault(t => t.FileName.Equals(fileName, StringComparison.OrdinalIgnoreCase));
        if (entry == null) return;

        string? picked = await PickerHelper.PickSingleFileAsync(".ttf", ".otf", ".ttc");
        if (string.IsNullOrWhiteSpace(picked)) return;

        entry.CustomSourceFilePath = picked;
        entry.IsEnabled = true;
        AppState.Current.Options.Preset = ReplacementPreset.Custom;
        RefreshList();
    }
}
