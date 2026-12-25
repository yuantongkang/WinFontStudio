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
        RunVerification();
        RunDirectWriteProbe();
    }

    private void RunVerification()
    {
        var report = _verify.RunVerification(AppState.Current.Options.OutputDataRoot);
        VerifyListView.ItemsSource = report.Items;
        VerifySummaryText.Text = $"最近部署：{report.LatestManifestId} · 核验通过 {report.PassedCount}/{report.TotalChecked} · 待重启队列 {report.PendingRenameCount} 项 · FontCache：{report.FontCacheServiceStatus}";
    }

    private void RunDirectWriteProbe()
    {
        var list = _dwrite.ProbeFamilies();
        DirectWriteListView.ItemsSource = list;
    }

    private void ProbeDirectWrite_Click(object sender, RoutedEventArgs e)
    {
        RunDirectWriteProbe();
        ShowBanner(InfoBarSeverity.Success, "DirectWrite 实时探测完成", "已通过原生 dwrite.dll COM 接口刷新全部核心系统字体族的实际文件映射。");
    }

    private void RunVerify_Click(object sender, RoutedEventArgs e)
    {
        RunVerification();
        RunDirectWriteProbe();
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

        var locks = await Task.Run(() => _lockInspector.InspectLocks(coreFiles));
        if (locks.Count == 0)
        {
            ShowBanner(InfoBarSeverity.Success, "未检测到用户态进程独占锁定",
                "Restart Manager 未发现阻止替换的普通用户态进程（系统内核/fontdrvhost 映射由启动前原子替换 MoveFileEx 无缝处理）。");
        }
        else
        {
            string detail = string.Join("、", locks.Take(10).Select(l => $"{l.ApplicationName} (PID {l.ProcessId})"));
            ShowBanner(InfoBarSeverity.Informational, $"检测到 {locks.Count} 个进程正在使用核心系统字体",
                $"占用进程：{detail}。建议使用默认的“启动前原子替换”模式，无需强杀进程。");
        }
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

    private async void RebootWinRe_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "确认重启进入 Windows 11 高级启动（WinRE）？",
            Content = "系统将在 5 秒后重启并进入「疑难解答 -> 高级选项 -> 命令提示符 / 启动设置（安全模式）」。\n\n" +
                      "你的备份目录（C:\\ProgramData\\WinFontStudio\\Backups\\）与导出字体包内均已自动生成 WinRE-Restore.cmd / WinRE-Apply.cmd，进入恢复命令行直接运行即可自动识别系统盘符完成恢复或覆盖。",
            PrimaryButtonText = "立即进入高级启动",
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
