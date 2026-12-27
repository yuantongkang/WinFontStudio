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
        ToggleKillExplorer.IsEnabled = opts.ExecutionMode == ExecutionMode.HotSwapWithBootFallback;
        TogglePreferFontTools.IsOn = opts.PreferFontToolsInstancer;
        _isInitialized = true;
        Loaded += async (_, _) => await RefreshAsync();
    }

    private SystemVerifyReport? _report;

    private async Task RefreshAsync(bool notify = false)
    {
        ProbeButton.IsEnabled = VerifyButton.IsEnabled = false;
        foreach (var control in MaintenancePanel.Children.OfType<Control>()) control.IsEnabled = false;
        ProbeButton.Content = "检测中…";
        VerifyButton.Content = "核验中…";
        VerifySummaryText.Text = "正在核对字体文件…";
        ToolBanner.ShowBusy("正在检测字体映射和文件…");
        var reportTask = Task.Run(() => _verify.RunVerification(AppState.Current.Options.OutputDataRoot));
        var probeTask = Task.Run(() => _dwrite.ProbeFamilies());
        try
        {
            await Task.WhenAll(reportTask, probeTask);
        }
        catch (Exception ex)
        {
            string title = reportTask.IsCompletedSuccessfully ? "无法检测字体映射"
                : probeTask.IsCompletedSuccessfully ? "无法核验字体文件" : "无法读取字体状态";
            ToolBanner.ShowStatus(InfoBarSeverity.Error, title, ex.Message);
        }
        finally
        {
            ProbeButton.Content = "重新检测";
            VerifyButton.Content = "重新核验";
            ProbeButton.IsEnabled = VerifyButton.IsEnabled = true;
            foreach (var control in MaintenancePanel.Children.OfType<Control>()) control.IsEnabled = true;
        }
        DirectWriteListView.ItemsSource = probeTask.IsCompletedSuccessfully ? await probeTask : null;
        if (!reportTask.IsCompletedSuccessfully)
        {
            _report = null;
            VerifyListView.ItemsSource = null;
            VerifySummaryText.Text = "读取失败，请重新核验。";
            return;
        }
        var report = await reportTask;
        _report = report;
        VerifyListView.ItemsSource = report.Items;
        UpdateSummary(report.FontCacheServiceStatus);
        if (probeTask.IsCompletedSuccessfully) ShowReportStatus(report, notify);
    }

    private void ShowReportStatus(SystemVerifyReport report, bool notify)
    {
        if (report.OperationIncomplete)
            ToolBanner.ShowStatus(InfoBarSeverity.Warning, "上次操作未确认完成", "请先核对待重启的文件和备份，再决定是否重新替换或还原。");
        else if (report.PendingRenameCount > 0)
            ToolBanner.ShowStatus(InfoBarSeverity.Informational, $"{report.PendingRenameCount} 项等待重启", "重启电脑后再核验。");
        else if (report.FailedCount > 0)
            ToolBanner.ShowStatus(InfoBarSeverity.Warning, $"{report.FailedCount} 项与记录不符", "请在“文件校验”中查看详情。");
        else if (notify && report.TotalChecked == 0)
            ToolBanner.ShowStatus(InfoBarSeverity.Informational, "暂无可核验的文件");
        else if (notify)
            ToolBanner.ShowStatus(InfoBarSeverity.Success, $"{report.PassedCount} 项文件校验通过");
        else ToolBanner.IsOpen = false;
    }

    private void UpdateSummary(string cacheStatus)
    {
        if (_report == null) return;
        string result = _report.TotalChecked == 0 ? "暂无可核验的文件"
            : $"最近操作 {_report.LatestManifestId} · 通过 {_report.PassedCount}/{_report.TotalChecked}";
        VerifySummaryText.Text = $"{result} · 待重启 {_report.PendingRenameCount} 项 · 字体缓存{cacheStatus}";
    }

    private async void ProbeDirectWrite_Click(object sender, RoutedEventArgs e)
    {
        await ToolBanner.RunAsync(PageScroll, "检测字体映射", async () =>
        {
            var entries = await Task.Run(() => _dwrite.ProbeFamilies());
            DirectWriteListView.ItemsSource = entries;
            int found = entries.Count(entry => entry.Found);
            ToolBanner.ShowStatus(found > 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                $"找到 {found}/{entries.Count} 个字体族", found == 0 ? "请查看各行的检测结果。" : "");
        });
    }

    private async void RunVerify_Click(object sender, RoutedEventArgs e) => await RefreshAsync(notify: true);

    private void ExecModeRadios_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        if (ExecModeRadios.SelectedItem is RadioButton rb && rb.Tag is string tag)
        {
            AppState.Current.Options.ExecutionMode = tag == "HotSwap"
                ? ExecutionMode.HotSwapWithBootFallback
                : ExecutionMode.BootAtomicMoveFileEx;
            ToggleKillExplorer.IsEnabled = tag == "HotSwap";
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
        await ToolBanner.RunAsync(PageScroll, "检查字体占用", async () =>
        {
            var coreFiles = AppState.Current.Targets.Where(t => t.IsEnabled && !t.IsProtected)
                .Select(t => Path.Combine(AclAndCacheService.WindowsFontsDir, t.FileName)).Where(File.Exists).ToArray();
            if (coreFiles.Length == 0)
            {
                ToolBanner.ShowStatus(InfoBarSeverity.Informational, "没有可检查的文件", "请在系统字体清单中勾选已安装的字体。");
                return;
            }
            var locks = await Task.Run(() => _lockInspector.InspectLocks(coreFiles));
            if (locks.Count == 0)
            {
                ToolBanner.ShowStatus(InfoBarSeverity.Success, $"已检查 {coreFiles.Length} 个文件，未发现占用");
                return;
            }
            string detail = string.Join("、", locks.Take(10).Select(l => $"{l.ApplicationName} (PID {l.ProcessId})"));
            ToolBanner.ShowStatus(InfoBarSeverity.Informational, $"{locks.Count} 个程序正在使用所选字体",
                $"{detail}。选择“重启时替换”就不用手动关闭这些程序。");
        });
    }

    private async void FixAcls_Click(object sender, RoutedEventArgs e)
    {
        await ToolBanner.RunAsync(PageScroll, "恢复字体权限", async () =>
        {
            var (count, warnings) = await Task.Run(() => _verify.FinalizeLatestDeploymentAcls(AppState.Current.Options.OutputDataRoot));
            string title = count == 0 ? "未恢复任何文件的权限" : $"已恢复 {count} 个文件的权限";
            ToolBanner.ShowStatus(warnings.Count == 0 ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
                title, string.Join("；", warnings.Take(3)));
        });
    }

    private async void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        await ToolBanner.RunAsync(PageScroll, "清理字体缓存", async () =>
        {
            var (_, summary, warning) = await Task.Run(() => _acl.ClearCache());
            ToolBanner.ShowStatus(warning == null ? InfoBarSeverity.Success : InfoBarSeverity.Warning, summary);
            try { UpdateSummary(await Task.Run(() => _acl.GetFontCacheServiceStatus())); }
            catch (Exception) { UpdateSummary("状态未知"); }
        });
    }

    private async void ProbeFontTools_Click(object sender, RoutedEventArgs e)
    {
        await ToolBanner.RunAsync(PageScroll, "检测 fontTools", async () =>
        {
            var probe = await _fontTools.ProbeAsync();
            if (probe.IsAvailable)
                ToolBanner.ShowStatus(InfoBarSeverity.Success, $"已找到 fontTools {probe.VersionText}", probe.PythonExecutable ?? "");
            else
                ToolBanner.ShowStatus(InfoBarSeverity.Informational, "未找到 fontTools", "仍可使用内置处理方式，部分字重可能显示相同。");
        });
    }

    private async void RebootWinRe_Click(object sender, RoutedEventArgs e)
    {
        string backups = Path.Combine(AppState.Current.Options.OutputDataRoot, "Backups");
        await ToolBanner.ConfirmRestartAsync(PageScroll, () => _acl.RebootToAdvancedStartup(),
            $"\n\n进入“疑难解答 → 高级选项 → 命令提示符”，在 {backups} 对应的快照目录中运行 WinRE-Restore.cmd。");
    }
}
