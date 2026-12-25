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
    public string ActionLabel => Model.IsProtected ? "受保护锁定" : Model.ActionLabel;
    public bool CanToggle => !Model.IsProtected;
    public bool CanPickCustomSource => !Model.IsProtected && Model.Action != TargetActionKind.RemoveFile;
    public string CustomSourceHint => string.IsNullOrWhiteSpace(Model.CustomSourceFilePath)
        ? string.Empty
        : $"已单独指定：{Path.GetFileName(Model.CustomSourceFilePath)}";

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
        ("Win11 可变界面字体", TargetCategory.Win11Variable),
        ("Segoe UI 核心权重", TargetCategory.SegoeUI),
        ("微软雅黑 / YaHei UI", TargetCategory.YaHei),
        ("宋体 / 黑体 / 等线 / 楷仿", TargetCategory.CjkSystem),
        ("正黑体（繁中回退）", TargetCategory.TraditionalCjk),
        ("经典 Win32 对话框", TargetCategory.LegacyDialog),
        ("网页 / Office 常用西文", TargetCategory.WebAndOffice),
        ("等宽 / 终端 / 记事本", TargetCategory.Monospace),
        ("原生斜体清理", TargetCategory.ItalicCleanup),
        ("受保护系统图标（锁定）", TargetCategory.ProtectedIcon)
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
        SummaryText.Text = $"已勾选替换 {enabledReplace} 项 · 清理斜体 {enabledRemove} 项 · 锁定保护 {protectedCnt} 项";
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
