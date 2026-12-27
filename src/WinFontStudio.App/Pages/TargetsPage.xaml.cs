using System.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinFontStudio.App.Helpers;
using WinFontStudio.Core.Models;

namespace WinFontStudio.App.Pages;

public sealed class TargetRowViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public FontTargetEntry Model { get; }
    public TargetRowViewModel(FontTargetEntry model) => Model = model;

    public string FileName => Model.FileName;
    public string DisplayTitle => Model.DisplayTitle;
    public string Description => Model.Description;
    public string CategoryLabel => Model.CategoryLabel;
    public string ActionLabel => Model.IsProtected ? "已锁定" : Model.IsEnabled ? Model.ActionLabel : "保留";
    public bool CanToggle => !Model.IsProtected;
    public bool CanPickCustomSource => !Model.IsProtected && Model.Action != TargetActionKind.RemoveFile;
    public string SourceAction => Model.CustomSourceFilePath == null ? "指定字体" : "取消指定";
    public string CustomSourceHint => string.IsNullOrWhiteSpace(Model.CustomSourceFilePath)
        ? string.Empty
        : $"{(Model.IsEnabled ? "使用" : "勾选后使用")} {Path.GetFileName(Model.CustomSourceFilePath)}";

    public void SetSource(string? path)
    {
        Model.CustomSourceFilePath = path;
        if (path != null) IsEnabled = true;
        PropertyChanged?.Invoke(this, new(nameof(SourceAction)));
        PropertyChanged?.Invoke(this, new(nameof(CustomSourceHint)));
    }

    public bool? IsEnabled
    {
        get => Model.IsEnabled;
        set
        {
            if (Model.IsProtected || Model.IsEnabled == (value == true)) return;
            Model.IsEnabled = value == true;
            PropertyChanged?.Invoke(this, new(nameof(IsEnabled)));
            PropertyChanged?.Invoke(this, new(nameof(ActionLabel)));
            PropertyChanged?.Invoke(this, new(nameof(CustomSourceHint)));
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
        ("斜体文件", TargetCategory.ItalicCleanup),
        ("图标和符号（已锁定）", TargetCategory.ProtectedIcon)
    };

    public TargetsPage()
    {
        InitializeComponent();
        CategoryFilterBox.ItemsSource = _filters.Select(f => f.Label).ToList();
        CategoryFilterBox.SelectedIndex = 0;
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
        RefreshSummary();
    }

    private void RefreshSummary()
    {
        string scope = AppState.Current.Options.Preset switch
        {
            ReplacementPreset.AggressiveFull => "全量替换",
            ReplacementPreset.CoreSystemUi => "界面预设",
            _ => "自定义"
        };
        SummaryText.Text = $"{scope} · {AppState.Current.DescribeSelection()} · 锁定 {AppState.Current.Targets.Count(t => t.IsProtected)} 项";
    }

    private void CategoryFilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e) => RefreshList();

    private void ItemCheck_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { DataContext: TargetRowViewModel row } check || !row.CanToggle) return;
        row.IsEnabled = check.IsChecked;
        AppState.Current.Options.Preset = ReplacementPreset.Custom;
        RefreshSummary();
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
        if (sender is not Button { DataContext: TargetRowViewModel row } || !row.CanPickCustomSource) return;
        string? picked = null;
        if (row.Model.CustomSourceFilePath == null)
        {
            try { picked = await PickerHelper.PickSingleFileAsync(".ttf", ".otf", ".ttc"); }
            catch (Exception ex) { SummaryText.Text = $"无法选择字体。{ex.Message}"; return; }
            if (string.IsNullOrWhiteSpace(picked)) return;
        }

        row.SetSource(picked);
        AppState.Current.Options.Preset = ReplacementPreset.Custom;
        RefreshSummary();
    }
}
