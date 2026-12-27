using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;
using WinFontStudio.App.Helpers;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.Services;

namespace WinFontStudio.App.Pages;

public sealed partial class RenderingPage : Page
{
    private readonly RenderingTuningService _service = new();

    private RenderingSettingsSnapshot? _current;
    private bool _binding;

    public RenderingPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        PageScroll.SizeChanged += (_, e) => PageContent.Width = Math.Max(0, Math.Min(e.NewSize.Width, 980));
        ToggleSmoothing.Toggled += (_, _) => UpdateEditorState();
        SmoothingTypeBox.SelectionChanged += (_, _) => UpdateEditorState();
        OrientationBox.SelectionChanged += (_, _) => UpdateEditorState();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (_current == null || !ApplyRenderButton.IsEnabled) LoadCurrent();
    }

    private bool LoadCurrent(bool afterWrite = false)
    {
        try
        {
            var snap = _service.ReadCurrent();
            _current = snap;
            BindSnapshot(snap);
            RenderStatusBanner.IsOpen = false;
            MacTypeInfoBar.Severity = snap.MacTypeDetected ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
            MacTypeInfoBar.Message = snap.MacTypeDetected
                ? $"已安装 MacType（{snap.MacTypeInstallPath}），部分应用可能使用它的渲染设置。"
                : !snap.FontSmoothingEnabled ? "字体平滑已关闭。"
                : snap.FontSmoothingType == 1 ? "灰度抗锯齿" : "ClearType 子像素";
            return true;
        }
        catch (Exception ex)
        {
            _current = null;
            ApplyRenderButton.IsEnabled = false;
            ReloadButton.Content = "重新读取";
            MacTypeInfoBar.Message = "无法读取当前渲染设置。";
            RenderStatusBanner.ShowStatus(InfoBarSeverity.Warning,
                afterWrite ? "无法核对写入结果" : "读取渲染设置失败", $"{ex.Message} 请点击“重新读取”。");
            return false;
        }
    }

    private void BindSnapshot(RenderingSettingsSnapshot snap)
    {
        _binding = true;
        ToggleSmoothing.IsOn = snap.FontSmoothingEnabled;
        SmoothingTypeBox.SelectedIndex = snap.FontSmoothingType == 1 ? 0 : 1;
        OrientationBox.SelectedIndex = snap.FontSmoothingOrientation == 0 ? 1 : 0;
        GammaSlider.Value = Math.Clamp(snap.FontSmoothingGamma, 1000, 2200);
        ClearTypeLevelSlider.Value = Math.Clamp(snap.ClearTypeLevel, 0, 100);
        ContrastSlider.Value = Math.Clamp(snap.EnhancedContrastLevel, 0, 100);
        _binding = false;
        UpdateEditorState();
    }

    private RenderingSettingsSnapshot ReadFromUi() => new()
    {
        FontSmoothingEnabled = ToggleSmoothing.IsOn,
        FontSmoothingType = SmoothingTypeBox.SelectedIndex == 0 ? 1 : 2,
        FontSmoothingOrientation = OrientationBox.SelectedIndex == 1 ? 0 : 1,
        FontSmoothingGamma = (int)Math.Round(GammaSlider.Value),
        ClearTypeLevel = (int)Math.Round(ClearTypeLevelSlider.Value),
        EnhancedContrastLevel = (int)Math.Round(ContrastSlider.Value)
    };

    private void Slider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => UpdateEditorState();

    private static bool Matches(RenderingSettingsSnapshot a, RenderingSettingsSnapshot b) =>
        a.FontSmoothingEnabled == b.FontSmoothingEnabled && a.FontSmoothingType == b.FontSmoothingType &&
        a.FontSmoothingOrientation == b.FontSmoothingOrientation && a.FontSmoothingGamma == b.FontSmoothingGamma &&
        a.ClearTypeLevel == b.ClearTypeLevel && a.EnhancedContrastLevel == b.EnhancedContrastLevel;

    private void UpdateEditorState()
    {
        if (_binding || ApplyRenderButton == null) return;
        bool enabled = ToggleSmoothing.IsOn;
        bool clearType = enabled && SmoothingTypeBox.SelectedIndex == 1;
        SmoothingTypeBox.IsEnabled = enabled;
        OrientationBox.IsEnabled = GammaSlider.IsEnabled = ClearTypeLevelSlider.IsEnabled = clearType;
        ContrastSlider.IsEnabled = enabled;
        GammaLabel.Text = $"Gamma {GammaSlider.Value:0}";
        ClearTypeLevelLabel.Text = $"ClearType 强度 {ClearTypeLevelSlider.Value:0}";
        ContrastLabel.Text = $"对比度增强 {ContrastSlider.Value:0}";
        bool wasChanged = ApplyRenderButton.IsEnabled;
        bool changed = _current != null && !Matches(_current, ReadFromUi());
        ApplyRenderButton.IsEnabled = changed;
        ReloadButton.Content = changed ? "放弃修改" : "重新读取";
        if (changed && !wasChanged)
            RenderStatusBanner.ShowStatus(InfoBarSeverity.Informational, "修改尚未应用", "点“应用到所有显示器”保存。");
        else if (!changed && wasChanged)
            RenderStatusBanner.IsOpen = false;
    }

    private async Task ApplyAsync(RenderingSettingsSnapshot requested)
    {
        await RenderStatusBanner.RunAsync(PageScroll, "应用渲染设置", async () =>
        {
            try { await Task.Run(() => _service.Apply(requested)); }
            catch (Exception ex)
            {
                bool read = LoadCurrent(afterWrite: true);
                string next = read ? "已重新读取系统设置。" : "请重新读取系统设置。";
                RenderStatusBanner.ShowStatus(InfoBarSeverity.Error, "渲染设置未能全部应用", $"{ex.Message} {next}");
                return;
            }
            if (!LoadCurrent(afterWrite: true)) return;
            if (!Matches(_current!, requested))
            {
                RenderStatusBanner.ShowStatus(InfoBarSeverity.Warning, "部分设置未生效", "已显示 Windows 返回的参数。");
                return;
            }
            RenderStatusBanner.ShowStatus(InfoBarSeverity.Success, "已应用渲染设置", "部分应用需要重新打开才能看到变化。");
        });
    }

    private async void ApplyRender_Click(object sender, RoutedEventArgs e) => await ApplyAsync(ReadFromUi());

    private void PresetMacLike_Click(object sender, RoutedEventArgs e) =>
        SelectPreset(RenderingTuningService.CreatePresetCrispMacLike());

    private void PresetWinDefault_Click(object sender, RoutedEventArgs e) =>
        SelectPreset(RenderingTuningService.CreatePresetWindowsDefault());

    private void SelectPreset(RenderingSettingsSnapshot preset)
    {
        if (_current == null && !LoadCurrent()) return;
        BindSnapshot(preset);
        if (ApplyRenderButton.IsEnabled)
            RenderStatusBanner.ShowStatus(InfoBarSeverity.Informational, "已选预设，尚未应用", $"Gamma {preset.FontSmoothingGamma} · 对比度 {preset.EnhancedContrastLevel}");
        else
            RenderStatusBanner.ShowStatus(InfoBarSeverity.Informational, "当前设置已与预设一致");
    }

    private void ReloadRender_Click(object sender, RoutedEventArgs e)
    {
        if (LoadCurrent()) RenderStatusBanner.ShowStatus(InfoBarSeverity.Informational, "已读取当前渲染设置");
    }
}
