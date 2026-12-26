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
    private readonly DirectWriteFontProbeService _dwrite = new();
    private readonly FontLockInspectorService _lockInspector = new();
    private readonly AclAndCacheService _acl = new();
    private readonly FontToolsBridge _fontTools = new();
    private readonly bool _isInitialized;

    public VerifySettingsPage()
    {
        InitializeComponent();
        var opts = AppState.Current.Options;
        ExecModeRadios.SelectedIndex = opts.ExecutionMode == ExecutionMode.HotSwapWithBootFallback ? 1 : 0;
        ToggleKillExplorer.IsOn = opts.KillExplorerOnHotSwap;
        TogglePreferFontTools.IsOn = opts.PreferFontToolsInstancer;
        _isInitialized = true;
        Loaded += async (_, _) => await RefreshAsync();
    }

    private bool _refreshing;

    private async Task RefreshAsync(bool notify = false)
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var root = AppState.Current.Options.OutputDataRoot;
            var report = await Task.Run(() => _verify.RunVerification(root));
            BindReport(report);
            RunDirectWriteProbe();
            if (notify) ShowBanner(InfoBarSeverity.Informational, "校验已刷新", VerifySummaryText.Text);
        }
        catch (Exception ex) { ShowBanner(InfoBarSeverity.Error, "校验失败", ex.Message); }
        finally { _refreshing = false; }
    }

    private void BindReport(SystemVerifyReport report)
    {
        VerifyListView.ItemsSource = report.Items;
        string cacheText = report.FontCacheServiceStatus switch
        {
            "Running" => "运行中",
            "Stopped" => "已停止",
            "Unknown" => "未知",
            "N/A" => "不适用",
            _ => report.FontCacheServiceStatus
        };
        VerifySummaryText.Text = $"最近部署：{report.LatestManifestId} · 校验通过 {report.PassedCount}/{report.TotalChecked} · 待重启 {report.PendingRenameCount} 项 · 字体缓存：{cacheText}";
    }

    private void RunDirectWriteProbe()
    {
        var list = _dwrite.ProbeFamilies();
        DirectWriteListView.ItemsSource = list;
    }

    private void ProbeDirectWrite_Click(object sender, RoutedEventArgs e)
    {
        RunDirectWriteProbe();
        ShowBanner(InfoBarSeverity.Success, "检测完成", "已重新读取各字体当前使用的文件。");
    }

    private async void RunVerify_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync(notify: true);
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

    private void AdvancedOpt_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;
        AppState.Current.Options.KillExplorerOnHotSwap = ToggleKillExplorer.IsOn;
        AppState.Current.Options.PreferFontToolsInstancer = TogglePreferFontTools.IsOn;
    }

    private async void ScanLocks_Click(object sender, RoutedEventArgs e)
    {
        string[] coreFiles =
        {
            Path.Combine(AclAndCacheService.WindowsFontsDir, "segoeui.ttf"),
            Path.Combine(AclAndCacheService.WindowsFontsDir, "SegUIVar.ttf"),
            Path.Combine(AclAndCacheService.WindowsFontsDir, "msyh.ttc"),
            Path.Combine(AclAndCacheService.WindowsFontsDir, "simsun.ttc")
        };

        List<LockingProcessInfo> locks;
        try { locks = await Task.Run(() => _lockInspector.InspectLocks(coreFiles)); }
        catch (Exception ex) { ShowBanner(InfoBarSeverity.Error, "检查占用失败", ex.Message); return; }
        if (locks.Count == 0)
        {
            ShowBanner(InfoBarSeverity.Success, "没有发现占用字体的程序",
                "未发现阻止替换的普通程序，重启时会自动完成替换。");
        }
        else
        {
            string detail = string.Join("、", locks.Take(10).Select(l => $"{l.ApplicationName} (PID {l.ProcessId})"));
            ShowBanner(InfoBarSeverity.Informational, $"有 {locks.Count} 个程序正在使用系统字体",
                $"占用进程：{detail}。建议使用默认的“重启前替换”，无需关闭这些程序。");
        }
    }

    private async void FixAcls_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var (fixedCnt, warns) = await Task.Run(() => _verify.FinalizeLatestDeploymentAcls(AppState.Current.Options.OutputDataRoot));
            ShowBanner(
                warns.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                $"权限已恢复（{fixedCnt} 个文件）",
                warns.Count == 0
                    ? "字体所有者已恢复为 NT SERVICE\\TrustedInstaller。"
                    : $"已处理 {fixedCnt} 个文件，另有 {warns.Count} 条提示：{string.Join("；", warns.Take(3))}");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "恢复权限失败", ex.Message);
        }
    }

    private async void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var (_, summary) = await Task.Run(() => _acl.ClearSystemFontCache());
            ShowBanner(InfoBarSeverity.Success, "字体缓存已清理", summary);
            await RefreshAsync();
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
            ShowBanner(InfoBarSeverity.Success, "已检测到 fontTools",
                $"Python：{probe.PythonExecutable} · fontTools {probe.VersionText}。可变字体会生成 300/350/400/600/700 静态字重。");
        }
        else
        {
            ShowBanner(InfoBarSeverity.Informational, "未检测到 fontTools",
                "不影响使用：鸿蒙、小米等字体自带多个字重，可变字体会用内置方式处理。如需精确静态字重，可安装 Python 和 fonttools。");
        }
    }

    private async void RebootWinRe_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "重启到 Windows 恢复环境？",
            Content = "电脑将在 5 秒后重启并进入 Windows 恢复环境，可在“疑难解答 → 高级选项 → 命令提示符”中操作。\n\n" +
                      "备份目录（C:\\ProgramData\\WinFontStudio\\Backups\\）和导出的替换包内都有 WinRE 恢复脚本，运行后会按实际盘符完成恢复。",
            PrimaryButtonText = "重启到恢复环境",
            CloseButtonText = "取消"
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            _acl.RebootToAdvancedStartup(5);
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
