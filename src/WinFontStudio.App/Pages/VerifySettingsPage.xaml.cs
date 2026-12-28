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
        Unloaded += (_, _) => _probeCancellation?.Cancel();
    }

    private SystemVerifyReport? _report;
    private CancellationTokenSource? _probeCancellation;

    private async Task RefreshAsync()
    {
        foreach (var control in MaintenancePanel.Children.OfType<Control>()) control.IsEnabled = false;
        try { await Task.WhenAll(LoadMappingsAsync(), VerifyFilesAsync()); }
        finally
        {
            foreach (var control in MaintenancePanel.Children.OfType<Control>()) control.IsEnabled = true;
        }
    }

    private async Task LoadMappingsAsync()
    {
        ProbeButton.IsEnabled = false;
        ProbeButton.Content = "检测中…";
        MappingSummaryText.Text = "正在读取字体映射…";
        try
        {
            var entries = await Task.Run(() => _dwrite.ProbeFamilies());
            DirectWriteListView.ItemsSource = entries;
            int resolved = entries.Count(entry => entry.HasLocalFile);
            MappingSummaryText.Text = resolved == 0 ? "未找到本地字体文件，请查看下方原因。"
                : $"已查到 {resolved}/{entries.Count} 个字体族的本地文件";
        }
        catch (Exception ex)
        {
            DirectWriteListView.ItemsSource = null;
            MappingSummaryText.Text = $"读取字体映射失败。{ex.Message}";
        }
        finally
        {
            ProbeButton.Content = "重新检测";
            ProbeButton.IsEnabled = true;
        }
    }

    private async Task VerifyFilesAsync(bool notify = false)
    {
        VerifyButton.IsEnabled = false;
        VerifyButton.Content = "核验中…";
        VerifySummaryText.Text = "正在核对字体文件…";
        try
        {
            var report = await Task.Run(() => _verify.RunVerification(AppState.Current.Options.OutputDataRoot));
            _report = report;
            VerifyListView.ItemsSource = report.Items;
            UpdateSummary(report.FontCacheServiceStatus);
            ShowReportStatus(report, notify);
        }
        catch (Exception ex)
        {
            _report = null;
            VerifyListView.ItemsSource = null;
            VerifySummaryText.Text = "读取失败，请重新核验。";
            ToolBanner.ShowStatus(InfoBarSeverity.Error, "无法核验字体文件", ex.Message);
        }
        finally
        {
            VerifyButton.Content = "重新核验";
            VerifyButton.IsEnabled = true;
        }
    }

    private void ShowReportStatus(SystemVerifyReport report, bool notify)
    {
        if (report.OperationIncomplete)
            ToolBanner.ShowStatus(InfoBarSeverity.Warning, "上次操作可能中断", report.PendingRenameCount > 0
                ? $"有 {report.PendingRenameCount} 项等待重启。请先重启电脑，再点“重新核验”。"
                : "请核对下方文件。需要撤销时，到“备份与还原”选择操作前的快照。");
        else if (report.PendingRenameCount > 0)
            ToolBanner.ShowStatus(InfoBarSeverity.Informational, $"{report.PendingRenameCount} 项等待重启", "重启电脑后再核验。");
        else if (report.MissingItalics.Count > 0 || report.UnregisteredItalics.Count > 0)
        {
            var details = new List<string>();
            if (report.MissingItalics.Count > 0)
                details.Add($"缺少文件：{string.Join("、", report.MissingItalics)}");
            if (report.UnregisteredItalics.Count > 0)
                details.Add($"缺少注册项：{string.Join("、", report.UnregisteredItalics)}");
            details.Add("若界面出现倾斜，请从本机备份的 fonts 文件夹中选中这些文件，右键选择“为所有用户安装”，再重新打开应用。");
            ToolBanner.ShowStatus(InfoBarSeverity.Warning, "系统斜体安装不完整", string.Join("\n", details));
        }
        else if (report.FailedCount > 0)
            ToolBanner.ShowStatus(InfoBarSeverity.Warning, $"{report.FailedCount} 项与记录不符", "请在“文件校验”中查看详情。");
        else if (notify && report.TotalChecked == 0)
            ToolBanner.ShowStatus(InfoBarSeverity.Informational, "暂无可核验的文件");
        else if (notify)
            ToolBanner.ShowStatus(InfoBarSeverity.Success, $"{report.PassedCount} 项文件校验通过");
    }

    private void UpdateSummary(string cacheStatus)
    {
        if (_report == null) return;
        string result = _report.TotalChecked == 0 ? "暂无可核验的文件"
            : $"与上次记录一致 {_report.PassedCount}/{_report.TotalChecked} 项";
        if (_report.OperationIncomplete) result += " · 上次操作可能中断";
        if (_report.PendingRenameCount > 0) result += $" · 待重启 {_report.PendingRenameCount} 项";
        VerifySummaryText.Text = $"{result} · 字体缓存服务{cacheStatus}";
        ToolTipService.SetToolTip(VerifySummaryText, _report.LatestManifestId);
    }

    private async void ProbeDirectWrite_Click(object sender, RoutedEventArgs e) => await LoadMappingsAsync();

    private async void RunVerify_Click(object sender, RoutedEventArgs e) =>
        await ToolBanner.RunAsync(PageScroll, "核验字体文件", () => VerifyFilesAsync(notify: true));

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
        if (_probeCancellation != null)
        {
            _probeCancellation.Cancel();
            return;
        }
        if (sender is not Button button) return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        _probeCancellation = cancel;
        button.Content = "取消检测";
        FontToolsCard.Description = "正在检测 Python 和 fontTools…";
        try
        {
            var probe = await _fontTools.ProbeAsync(cancel.Token);
            if (probe.IsAvailable)
                FontToolsCard.Description = $"{probe.PythonExecutable} · fontTools {probe.VersionText}";
            else
                FontToolsCard.Description = "未找到 fontTools。使用内置方式时，部分字重可能相同。";
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            FontToolsCard.Description = timeout.IsCancellationRequested ? "检测超时，请重试。" : "已取消检测。";
        }
        catch (Exception ex) { FontToolsCard.Description = $"检测失败。{ex.Message}"; }
        finally
        {
            button.Content = "开始检测";
            _probeCancellation = null;
        }
    }

    private async void RebootWinRe_Click(object sender, RoutedEventArgs e)
    {
        string backups = Path.Combine(AppState.Current.Options.OutputDataRoot, "Backups");
        await ToolBanner.ConfirmRestartAsync(PageScroll, () => _acl.RebootToAdvancedStartup(),
            $"\n\n备份位置：{backups}\n\n打开“疑难解答 → 高级选项 → 命令提示符”。恢复环境中的盘符可能改变。快照里的 WinRE-Restore.cmd 只恢复字体文件。");
    }
}
