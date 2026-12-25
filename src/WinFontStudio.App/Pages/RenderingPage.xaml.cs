using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.Services;

namespace WinFontStudio.App.Pages;

public sealed partial class RenderingPage : Page
{
    private readonly RenderingTuningService _service = new();

    public RenderingPage()
    {
        InitializeComponent();
        LoadCurrent();
    }

    private void LoadCurrent()
    {
        var snap = _service.ReadCurrent();
        BindSnapshot(snap);
        MacTypeInfoBar.Severity = snap.MacTypeDetected ? InfoBarSeverity.Warning : InfoBarSeverity.Informational;
        MacTypeInfoBar.Message = snap.MacTypeDetected
            ? $"{snap.MacTypeServiceStatus}（{snap.MacTypeInstallPath}）。若同时开启 MacType 服务加载，请实测兼容性；仅用本页系统级 ClearType 参数零侵入更稳定。"
            : snap.MacTypeServiceStatus ?? "当前使用 Windows 原生 ClearType / DirectWrite 渲染引擎。";
    }

    private void BindSnapshot(RenderingSettingsSnapshot snap)
    {
        ToggleSmoothing.IsOn = snap.FontSmoothingEnabled;
        SmoothingTypeBox.SelectedIndex = snap.FontSmoothingType == 1 ? 0 : 1;
        OrientationBox.SelectedIndex = snap.FontSmoothingOrientation == 0 ? 1 : 0;
        GammaSlider.Value = Math.Clamp(snap.FontSmoothingGamma, 1000, 2200);
        ClearTypeLevelSlider.Value = Math.Clamp(snap.ClearTypeLevel, 0, 100);
        ContrastSlider.Value = Math.Clamp(snap.EnhancedContrastLevel, 0, 100);
        UpdateSliderLabels();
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

    private void Slider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e) => UpdateSliderLabels();

    private void UpdateSliderLabels()
    {
        if (GammaLabel == null || ClearTypeLevelLabel == null || ContrastLabel == null
            || GammaSlider == null || ClearTypeLevelSlider == null || ContrastSlider == null)
        {
            return;
        }
        GammaLabel.Text = $"笔画浓度 Gamma：{(int)Math.Round(GammaSlider.Value)}（数值越大笔画越饱满深沉）";
        ClearTypeLevelLabel.Text = $"DirectWrite ClearType 强度：{(int)Math.Round(ClearTypeLevelSlider.Value)}";
        ContrastLabel.Text = $"DirectWrite 对比度增强：{(int)Math.Round(ContrastSlider.Value)}";
    }

    private void ApplyRender_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var cfg = ReadFromUi();
            _service.Apply(cfg);
            ShowBanner(InfoBarSeverity.Success, "渲染参数已生效",
                $"已写入 ClearType / Avalon.Graphics（Gamma={cfg.FontSmoothingGamma}，对比度={cfg.EnhancedContrastLevel}），部分应用重新打开后观感更新。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "应用渲染参数失败", ex.Message);
        }
    }

    private void PresetMacLike_Click(object sender, RoutedEventArgs e)
    {
        var preset = RenderingTuningService.CreatePresetCrispMacLike();
        BindSnapshot(preset);
        _service.Apply(preset);
        ShowBanner(InfoBarSeverity.Success, "已应用类 macOS / MacType 饱满锐利预设", "Gamma=1800，DirectWrite 对比度增强=80，已广播生效。");
    }

    private void PresetWinDefault_Click(object sender, RoutedEventArgs e)
    {
        var preset = RenderingTuningService.CreatePresetWindowsDefault();
        BindSnapshot(preset);
        _service.Apply(preset);
        ShowBanner(InfoBarSeverity.Success, "已恢复 Windows 11 默认渲染参数", "Gamma=1200，DirectWrite 对比度增强=50。");
    }

    private void ReloadRender_Click(object sender, RoutedEventArgs e)
    {
        LoadCurrent();
        ShowBanner(InfoBarSeverity.Informational, "已刷新", "已重新读取当前系统的 ClearType 与 DirectWrite 参数。");
    }

    private void ShowBanner(InfoBarSeverity severity, string title, string message)
    {
        RenderStatusBanner.Severity = severity;
        RenderStatusBanner.Title = title;
        RenderStatusBanner.Message = message;
        RenderStatusBanner.IsOpen = true;
    }
}
