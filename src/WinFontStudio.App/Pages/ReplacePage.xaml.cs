using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using WinFontStudio.App.Helpers;
using WinFontStudio.Core.Catalog;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.Services;

namespace WinFontStudio.App.Pages;

public sealed partial class ReplacePage : Page
{
    private readonly FontDownloadService _downloader = new();
    private readonly DeploymentEngine _deployer = new();
    private readonly FontPackageGenerator _generator = new();
    private readonly AclAndCacheService _acl = new();
    private bool _isBusy;
    private readonly bool _isInitialized;
    private CancellationTokenSource? _cts;
    private readonly Queue<string> _logLines = new();
    private string _lastLoggedStage = string.Empty;

    public ReplacePage()
    {
        InitializeComponent();
        PresetsRepeater.ItemsSource = SystemFontCatalog.OnlinePresets;
        SyncOptionsFromState();
        RefreshLoadedFontUi();
        UpdatePlanSummary();
        _isInitialized = true;
    }

    private void SyncOptionsFromState()
    {
        var opts = AppState.Current.Options;
        PresetRadios.SelectedIndex = opts.Preset switch
        {
            ReplacementPreset.AggressiveFull => 0,
            ReplacementPreset.CoreSystemUi => 1,
            _ => -1
        };
        ChkIncludeMono.IsChecked = opts.IncludeMonospace;
        ChkCleanItalics.IsChecked = opts.CleanNativeItalics;
        ChkFontLink.IsChecked = opts.UpdateFontLink;
        ChkFontSubstitutes.IsChecked = opts.UpdateFontSubstitutes;
        ChkWindowMetrics.IsChecked = opts.SyncWindowMetrics;
        ChkClearCache.IsChecked = opts.ClearFontCache;
    }

    private void UpdatePlanSummary()
    {
        var targets = AppState.Current.Targets;
        int replaceCount = targets.Count(t => t.IsEnabled && !t.IsProtected && t.Action != TargetActionKind.RemoveFile);
        int removeCount = targets.Count(t => t.IsEnabled && t.Action == TargetActionKind.RemoveFile);
        int protectedCount = targets.Count(t => t.IsProtected);
        PlanSummaryText.Text = $"将部署 {replaceCount + 1} 个字体文件，清理 {removeCount} 个原版斜体，保留 {protectedCount} 个图标和符号字体。";
    }

    private void RefreshLoadedFontUi()
    {
        var font = AppState.Current.PrimarySourceFont;
        if (font == null)
        {
            LoadedFontCard.Visibility = Visibility.Collapsed;
            return;
        }

        LoadedFontCard.Visibility = Visibility.Visible;
        LoadedFontTitle.Text = $"{font.FamilyName} ({font.FileName})";
        LoadedFontMeta.Text = $"{font.FormatSummary} · 简体中文：{(font.Coverage.SupportsSimplifiedChinese ? "完整" : "缺失")} · 繁体中文：{(font.Coverage.SupportsTraditionalChinese ? "完整" : "部分")}";
        LoadedWeightsBadge.Text = AppState.Current.AdditionalWeights.Count > 0
            ? $"{AppState.Current.AdditionalWeights.Count + 1} 个字重"
            : (font.IsVariableFont ? "可变字体" : "单字重");

        try
        {
            var ff = new FontFamily($"{font.FilePath}#{font.FamilyName}");
            PreviewHeading.FontFamily = ff;
            PreviewBody.FontFamily = ff;
            PreviewSmall.FontFamily = ff;
        }
        catch { /* fallback to default preview font */ }
    }

    private async void DownloadPreset_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy || sender is not Button btn || btn.Tag is not string id) return;
        var preset = SystemFontCatalog.OnlinePresets.FirstOrDefault(p => p.Id == id);
        if (preset == null) return;

        await RunBusyAsync(async (progress, ct) =>
        {
            string cacheRoot = Path.Combine(AppState.Current.Options.OutputDataRoot, "Downloads");
            AppendLog($"开始下载：{preset.DisplayName}");
            var bundle = await _downloader.DownloadPresetAsync(preset, cacheRoot, progress, ct);
            AppState.Current.SetLoadedFontBundle(bundle.PrimaryFont, bundle.AdditionalWeights);
            RefreshLoadedFontUi();
            ShowBanner(InfoBarSeverity.Success, "字体已下载",
                $"已加载 {bundle.PrimaryFont.FamilyName}（{bundle.AdditionalWeights.Count + 1} 个字重）。下一步点击“备份并替换”。");
        });
    }

    private async void DownloadCustomUrl_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        string url = CustomUrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            ShowBanner(InfoBarSeverity.Warning, "下载链接无效", "请粘贴 .zip / .ttf / .otf 文件的直链地址。");
            return;
        }

        await RunBusyAsync(async (progress, ct) =>
        {
            string cacheDir = Path.Combine(AppState.Current.Options.OutputDataRoot, "Downloads", $"custom-{DateTime.Now:HHmmss}");
            AppendLog($"开始下载：{uri.Host}");
            var bundle = await _downloader.DownloadAndLoadBundleAsync(url, cacheDir, null, null, progress, ct);
            AppState.Current.SetLoadedFontBundle(bundle.PrimaryFont, bundle.AdditionalWeights);
            RefreshLoadedFontUi();
            ShowBanner(InfoBarSeverity.Success, "字体已加载", $"{bundle.PrimaryFont.FamilyName} · {bundle.PrimaryFont.FormatSummary}");
        });
    }

    private async void PickLocalFile_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        string? path = await PickerHelper.PickSingleFileAsync(".ttf", ".otf", ".ttc", ".zip");
        if (string.IsNullOrWhiteSpace(path)) return;
        await LoadLocalPathAsync(path);
    }

    private async void PickLocalFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        string? folder = await PickerHelper.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;
        await LoadLocalPathAsync(folder);
    }

    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "松开以加载字体";
    }

    private async void DropZone_Drop(object sender, DragEventArgs e)
    {
        if (_isBusy || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        var items = await e.DataView.GetStorageItemsAsync();
        if (items.FirstOrDefault() is IStorageItem first)
        {
            await LoadLocalPathAsync(first.Path);
        }
    }

    private async Task LoadLocalPathAsync(string path)
    {
        await RunBusyAsync(async (progress, ct) =>
        {
            progress.Report(new OperationProgress(30, "读取本地字体", $"正在读取 {Path.GetFileName(path)}..."));
            string extractDir = Path.Combine(AppState.Current.Options.OutputDataRoot, "Extracted", $"local-{DateTime.Now:HHmmss}");
            var bundle = await Task.Run(() => FontDownloadService.LoadFromPathOrZip(path, extractDir, ct: ct), ct);
            AppState.Current.SetLoadedFontBundle(bundle.PrimaryFont, bundle.AdditionalWeights);
            RefreshLoadedFontUi();
            progress.Report(new OperationProgress(100, "加载完成", $"已加载 {bundle.PrimaryFont.FamilyName}"));
            ShowBanner(InfoBarSeverity.Success, "字体已加载", $"{bundle.PrimaryFont.FamilyName} · {bundle.PrimaryFont.FormatSummary}");
        });
    }

    private void PresetRadios_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        if (PresetRadios.SelectedItem is RadioButton rb && rb.Tag is string tag)
        {
            AppState.Current.Options.Preset = tag == "CoreSystemUi"
                ? ReplacementPreset.CoreSystemUi
                : ReplacementPreset.AggressiveFull;
            AppState.Current.ApplyCurrentPresetToTargets();
            UpdatePlanSummary();
        }
    }

    private void OptionCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;
        var opts = AppState.Current.Options;
        opts.IncludeMonospace = ChkIncludeMono.IsChecked == true;
        opts.CleanNativeItalics = ChkCleanItalics.IsChecked == true;
        opts.UpdateFontLink = ChkFontLink.IsChecked == true;
        opts.UpdateFontSubstitutes = ChkFontSubstitutes.IsChecked == true;
        opts.SyncWindowMetrics = ChkWindowMetrics.IsChecked == true;
        opts.ClearFontCache = ChkClearCache.IsChecked == true;
        AppState.Current.ApplyCurrentPresetToTargets();
        UpdatePlanSummary();
    }

    private async void Deploy_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var primary = AppState.Current.PrimarySourceFont;
        if (primary == null)
        {
            ShowBanner(InfoBarSeverity.Warning, "请先选择字体", "可以下载上方内置字体，或导入本地字体文件。");
            return;
        }

        var plan = AppState.Current.CapturePlan();
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "开始替换系统字体？",
            Content = $"将使用「{primary.FamilyName}」替换系统字体。\n\n" +
                      "• 替换前会备份原版字体和注册表\n" +
                      (plan.Options.ExecutionMode == ExecutionMode.BootAtomicMoveFileEx
                          ? "• 下次重启时完成文件替换\n"
                          : plan.Options.KillExplorerOnHotSwap ? "• 将关闭资源管理器并尝试立即替换，失败项将在重启时处理\n" : "• 尝试立即替换，失败项将在重启时处理\n") +
                      "• 重启后生效，之后可在“备份与还原”中恢复原版字体",
            PrimaryButtonText = "开始替换",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;

        await RunBusyAsync(async (progress, ct) =>
        {
            var outcome = await Task.Run(() => _deployer.DeployAsync(
                primary,
                plan.Weights,
                plan.Targets,
                plan.Options,
                progress,
                ct), ct);

            AppendLog(outcome.Summary);
            BtnRebootNow.Visibility = Visibility.Visible;
            ShowBanner(InfoBarSeverity.Success, "替换准备完成",
                $"{outcome.Summary} 重启电脑后生效。");
        });
    }

    private async void ExportPackage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var primary = AppState.Current.PrimarySourceFont;
        if (primary == null)
        {
            ShowBanner(InfoBarSeverity.Warning, "请先选择字体", "需要先加载字体才能导出替换包。");
            return;
        }

        string? folder = await PickerHelper.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        await RunBusyAsync(async (progress, ct) =>
        {
            string outDir = Path.Combine(folder, $"FontPack-{Path.GetFileNameWithoutExtension(FontPackageGenerator.MakeSafeFontFileName(primary.FamilyName, ""))}");
            if (Directory.Exists(outDir)) outDir += $"-{Guid.NewGuid():N}";
            var plan = AppState.Current.CapturePlan();
            var pkg = await Task.Run(() => _generator.GeneratePackageAsync(
                primary,
                plan.Weights,
                plan.Targets,
                plan.Options,
                outDir,
                progress,
                ct), ct);

            ShowBanner(InfoBarSeverity.Success, "替换包已导出",
                $"共生成 {pkg.GeneratedFiles.Count} 个字体文件，保存在：{outDir}");
        });
    }

    private void OpenTargets_Click(object sender, RoutedEventArgs e) => App.MainWindowInstance?.NavigateTo("targets");

    private void CancelTask_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        BtnCancelTask.IsEnabled = false;
        TaskStageText.Text = "正在取消…";
    }

    private async void RebootNow_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "立即重启电脑？",
            Content = "电脑将在 5 秒后重启并完成字体替换，请先保存当前工作。",
            PrimaryButtonText = "立即重启",
            CloseButtonText = "稍后重启"
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            _acl.TriggerSystemReboot(5);
        }
    }

    private async Task RunBusyAsync(Func<IProgress<OperationProgress>, CancellationToken, Task> work)
    {
        if (_isBusy) return;
        _isBusy = true;
        _lastLoggedStage = string.Empty;
        _cts?.Dispose();
        var current = _cts = new CancellationTokenSource();

        BtnDeploy.IsEnabled = false;
        BtnExportPack.IsEnabled = false;
        BtnCancelTask.Visibility = Visibility.Visible;
        BtnCancelTask.IsEnabled = true;
        TaskProgressRing.Visibility = Visibility.Visible;
        TaskProgressRing.IsActive = true;
        TaskProgressBar.Visibility = Visibility.Visible;
        TaskProgressBar.Value = 0;
        TaskPercentText.Text = "0%";

        var progress = new Progress<OperationProgress>(p =>
        {
            if (!_isBusy || current != _cts) return;
            if (!p.CanCancel) BtnCancelTask.IsEnabled = false;
            double pct = Math.Clamp(p.Percent, TaskProgressBar.Value, 100);
            TaskProgressBar.Value = pct;
            TaskPercentText.Text = $"{Math.Round(pct):0}%";
            TaskStageText.Text = $"[{p.Stage}] {p.Message}";

            // Avoid flooding TextBox on high-frequency download ticks; log stage transitions & milestones only
            if (p.Stage != "下载字体" || _lastLoggedStage != p.Stage)
            {
                _lastLoggedStage = p.Stage;
                AppendLog($"[{p.Stage}] {p.Message}");
            }
        });

        try
        {
            await work(progress, current.Token);
            TaskProgressBar.Value = 100;
            TaskPercentText.Text = "100%";
            TaskStageText.Text = "已完成";
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested)
        {
            TaskStageText.Text = "已取消";
            AppendLog("[已取消] 用户取消了操作。");
            ShowBanner(InfoBarSeverity.Warning, "已取消", "操作已停止。");
        }
        catch (Exception ex)
        {
            TaskStageText.Text = "操作失败";
            AppendLog($"[错误] {ex.Message}");
            ShowBanner(InfoBarSeverity.Error, "操作失败", ex.Message);
        }
        finally
        {
            _isBusy = false;
            BtnDeploy.IsEnabled = true;
            BtnExportPack.IsEnabled = true;
            BtnCancelTask.Visibility = Visibility.Collapsed;
            TaskProgressRing.IsActive = false;
            TaskProgressRing.Visibility = Visibility.Collapsed;
        }
    }

    private void AppendLog(string line)
    {
        _logLines.Enqueue($"[{DateTime.Now:HH:mm:ss}] {line}");
        while (_logLines.Count > 120) _logLines.Dequeue();
        LogBox.Text = string.Join("\r\n", _logLines);
    }

    private void ShowBanner(InfoBarSeverity severity, string title, string message)
    {
        StatusBanner.Severity = severity;
        StatusBanner.Title = title;
        StatusBanner.Message = message;
        StatusBanner.IsOpen = true;
    }
}
