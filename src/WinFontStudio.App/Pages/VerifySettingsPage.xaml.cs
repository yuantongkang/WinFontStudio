using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinFontStudio.App.Helpers;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;
using WinFontStudio.Core.Services;

namespace WinFontStudio.App.Pages;

public sealed partial class VerifySettingsPage : Page
{
    private readonly SystemVerifyService _verify = new();
    private readonly AclAndCacheService _acl = new();
    private readonly FontToolsBridge _fontTools = new();
    private readonly bool _isInitialized;

    public VerifySettingsPage()
    {
        InitializeComponent();
        var opts = AppState.Current.Options;
        ExecModeRadios.SelectedIndex = opts.ExecutionMode == ExecutionMode.HotSwapWithBootFallback ? 1 : 0;
        ChkKillExplorer.IsChecked = opts.KillExplorerOnHotSwap;
        ChkPreferFontTools.IsChecked = opts.PreferFontToolsInstancer;
        _isInitialized = true;
        RunVerification();
    }

    private void RunVerification()
    {
        var report = _verify.RunVerification(AppState.Current.Options.OutputDataRoot);
        VerifyListView.ItemsSource = report.Items;
        VerifySummaryText.Text = $"最近部署：{report.LatestManifestId} · 核验通过 {report.PassedCount}/{report.TotalChecked} · 待重启队列 {report.PendingRenameCount} 项 · FontCache：{report.FontCacheServiceStatus}";
    }

    private void RunVerify_Click(object sender, RoutedEventArgs e)
    {
        RunVerification();
        ShowBanner(InfoBarSeverity.Informational, "系统核验已刷新", VerifySummaryText.Text);
    }

    private void ExecModeRadios_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        if (ExecModeRadios.SelectedItem is RadioButton rb && rb.Tag is string tag)
        {
            AppState.Current.Options.ExecutionMode = tag == "HotSwap"
                ? ExecutionMode.HotSwapWithBootFallback
                : ExecutionMode.BootAtomicMoveFileEx;
        }
    }

    private void AdvancedOpt_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;
        AppState.Current.Options.KillExplorerOnHotSwap = ChkKillExplorer.IsChecked == true;
        AppState.Current.Options.PreferFontToolsInstancer = ChkPreferFontTools.IsChecked == true;
    }

    private async void FixAcls_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var (fixedCnt, warns) = await Task.Run(() => _verify.FinalizeLatestDeploymentAcls(AppState.Current.Options.OutputDataRoot));
            ShowBanner(
                warns.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                $"ACL 修复完成（{fixedCnt} 个文件）",
                warns.Count == 0
                    ? "已将所有已替换系统字体的所有者与访问控制列表还原为标准 NT SERVICE\\TrustedInstaller 权限。"
                    : $"修复 {fixedCnt} 个文件，另有 {warns.Count} 条提示：{string.Join("；", warns.Take(3))}");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "ACL 修复失败", ex.Message);
        }
    }

    private async void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var (_, summary) = await Task.Run(() => _acl.ClearSystemFontCache());
            RunVerification();
            ShowBanner(InfoBarSeverity.Success, "系统字体缓存已清理", summary);
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "清理缓存失败", ex.Message);
        }
    }

    private async void ProbeFontTools_Click(object sender, RoutedEventArgs e)
    {
        var probe = await _fontTools.ProbeAsync();
        if (probe.IsAvailable)
        {
            ShowBanner(InfoBarSeverity.Success, "已检测到本机 fontTools 精确静态化引擎",
                $"可执行程序：{probe.PythonExecutable} · fontTools 版本：{probe.VersionText}。单文件可变字体（如 OPPO Sans 4.0）将自动导出 300/350/400/600/700 精确静态字重。");
        }
        else
        {
            ShowBanner(InfoBarSeverity.Informational, "未检测到 Python fontTools（纯 C# 引擎仍可正常工作）",
                "鸿蒙（HarmonyOS Sans）/ 小米（MiSans）自带原生多静态字重，无需 fontTools。如需对单文件可变字体做精确多字重静态化，可安装 Python 并执行 pip install fonttools。");
        }
    }

    private void ShowBanner(InfoBarSeverity severity, string title, string message)
    {
        ToolBanner.Severity = severity;
        ToolBanner.Title = title;
        ToolBanner.Message = message;
        ToolBanner.IsOpen = true;
    }
}
