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
        PlanSummaryText.Text = $"当前方案将生成并部署 {replaceCount + 1} 个字体文件（含原始主字体注册），清理 {removeCount} 个原生斜体文件，并严格保护 {protectedCount} 个系统图标/符号字体。";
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
        LoadedFontMeta.Text = $"{font.FormatSummary} · 简中 {(font.Coverage.SupportsSimplifiedChinese ? "完整" : "缺失")} · 繁中 {(font.Coverage.SupportsTraditionalChinese ? "完整" : "部分")}";
        LoadedWeightsBadge.Text = AppState.Current.AdditionalWeights.Count > 0
            ? $"已识别 {AppState.Current.AdditionalWeights.Count + 1} 个同族静态字重"
            : (font.IsVariableFont ? "可变字体引擎就绪" : "单字重源字体");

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
            AppendLog($"开始下载内置字体：{preset.DisplayName} ({preset.DownloadUrl})");
            var bundle = await _downloader.DownloadPresetAsync(preset, cacheRoot, progress, ct);
            AppState.Current.SetLoadedFontBundle(bundle.PrimaryFont, bundle.AdditionalWeights);
            RefreshLoadedFontUi();
            ShowBanner(InfoBarSeverity.Success, "字体下载并解析成功",
                $"已加载 {bundle.PrimaryFont.FamilyName}（附带 {bundle.AdditionalWeights.Count} 个同族字重），可直接点击下方“一键备份并彻底部署”。");
        });
    }

    private async void DownloadCustomUrl_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        string url = CustomUrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            ShowBanner(InfoBarSeverity.Warning, "请输入有效的 URL", "支持直接粘贴 .zip / .ttf / .otf 下载直链。");
            return;
        }

        await RunBusyAsync(async (progress, ct) =>
        {
            string cacheDir = Path.Combine(AppState.Current.Options.OutputDataRoot, "Downloads", $"custom-{DateTime.Now:HHmmss}");
            AppendLog($"开始下载自定义链接：{url}");
            var bundle = await _downloader.DownloadAndLoadBundleAsync(url, cacheDir, null, null, progress, ct);
            AppState.Current.SetLoadedFontBundle(bundle.PrimaryFont, bundle.AdditionalWeights);
            RefreshLoadedFontUi();
            ShowBanner(InfoBarSeverity.Success, "自定义字体已加载", $"{bundle.PrimaryFont.FamilyName} · {bundle.PrimaryFont.FormatSummary}");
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
        e.DragUIOverride.Caption = "松开以加载字体或 ZIP 字体包";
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
            progress.Report(new OperationProgress(30, "解析本地字体", $"正在解析 {path}..."));
            string extractDir = Path.Combine(AppState.Current.Options.OutputDataRoot, "Extracted", $"local-{DateTime.Now:HHmmss}");
            var bundle = await Task.Run(() => FontDownloadService.LoadFromPathOrZip(path, extractDir), ct);
            AppState.Current.SetLoadedFontBundle(bundle.PrimaryFont, bundle.AdditionalWeights);
            RefreshLoadedFontUi();
            progress.Report(new OperationProgress(100, "加载完成", $"已加载 {bundle.PrimaryFont.FamilyName}"));
            ShowBanner(InfoBarSeverity.Success, "本地字体加载成功", $"{bundle.PrimaryFont.FamilyName} · {bundle.PrimaryFont.FormatSummary}");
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
            ShowBanner(InfoBarSeverity.Warning, "请先选择或下载一个源字体", "你可以直接点击上方 OPPO Sans / 鸿蒙 / 小米 一键下载，或拖入本地 .ttf/.zip 文件。");
            return;
        }

        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "确认执行彻底系统字体替换？",
            Content = $"即将使用「{primary.FamilyName}」替换 Windows 系统字体。\n\n" +
                      $"• 首次执行会自动创建受锁定保护的「系统出厂原版基线备份」\n" +
                      $"• 每次部署前均会导出完整原字体与 5 组注册表备份及 EmergencyRestore.ps1\n" +
                      $"• 文件采用重启前原子替换（不强制杀掉你的工作软件），完成后重启即可全面生效。",
            PrimaryButtonText = "开始备份并部署",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;

        await RunBusyAsync(async (progress, ct) =>
        {
            var outcome = await Task.Run(() => _deployer.DeployAsync(
                primary,
                AppState.Current.AdditionalWeights,
                AppState.Current.Targets,
                AppState.Current.Options,
                progress,
                ct), ct);

            AppendLog(outcome.Summary);
            BtnRebootNow.Visibility = Visibility.Visible;
            ShowBanner(InfoBarSeverity.Success, "系统字体替换已部署就绪！",
                $"{outcome.Summary} 点击“立即重启使字体生效”后，全系统与内置应用将全面切换为 {primary.FamilyName}。");
        });
    }

    private async void ExportPackage_Click(object sender, RoutedEventArgs e)
    {
        if (_isBusy) return;
        var primary = AppState.Current.PrimarySourceFont;
        if (primary == null)
        {
            ShowBanner(InfoBarSeverity.Warning, "请先加载源字体", "需要先加载或下载字体才能生成独立替换字体包。");
            return;
        }

        string? folder = await PickerHelper.PickFolderAsync();
        if (string.IsNullOrWhiteSpace(folder)) return;

        await RunBusyAsync(async (progress, ct) =>
        {
            string outDir = Path.Combine(folder, $"FontPack-{FontPackageGenerator.MakeSafeFontFileName(primary.FamilyName, "")}");
            var pkg = await Task.Run(() => _generator.GeneratePackageAsync(
                primary,
                AppState.Current.AdditionalWeights,
                AppState.Current.Targets,
                AppState.Current.Options,
                outDir,
                progress,
                ct), ct);

            ShowBanner(InfoBarSeverity.Success, "独立替换字体包已导出",
                $"已生成 {pkg.GeneratedFiles.Count} 个重命名/多 Face TTC 字体到：{outDir}");
        });
    }

    private void OpenTargets_Click(object sender, RoutedEventArgs e) => App.MainWindowInstance?.NavigateTo("targets");

    private void CancelTask_Click(object sender, RoutedEventArgs e)
    {
        _cts?.Cancel();
        BtnCancelTask.IsEnabled = false;
        TaskStageText.Text = "正在取消当前任务...";
    }

    private async void RebootNow_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "立即重启电脑？",
            Content = "系统将在 5 秒后重启以执行启动前原子字体替换。请先保存所有未保存的文档。",
            PrimaryButtonText = "立即重启",
            CloseButtonText = "稍后手动重启"
        };

        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            _acl.TriggerSystemReboot(5);
        }
    }

    private async Task RunBusyAsync(Func<IProgress<OperationProgress>, CancellationToken, Task> work)
    {
        _isBusy = true;
        _lastLoggedStage = string.Empty;
        _cts?.Dispose();
        _cts = new CancellationTokenSource();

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
            double pct = Math.Clamp(p.Percent, 0, 100);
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
            await work(progress, _cts.Token);
        }
        catch (OperationCanceledException)
        {
            AppendLog("[已取消] 用户中止了当前操作。");
            ShowBanner(InfoBarSeverity.Warning, "操作已取消", "任务已安全中止。");
        }
        catch (Exception ex)
        {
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
