using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI.Xaml.Input;
using Windows.System;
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
    private bool _isInitialized;
    private FontOperationProgress? _operation;
    private bool _pendingRestart;
    private readonly Queue<string> _logLines = new();
    private bool IsBusy => _operation != null;

    public ReplacePage()
    {
        InitializeComponent();
        PresetsRepeater.ItemsSource = SystemFontCatalog.OnlinePresets;
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _isInitialized = false;
        StatusBanner.IsOpen = false;
        RefreshPendingRestart();
        SyncOptionsFromState();
        if (AppState.Current.PrimarySourceFont != null && LoadedFontCard.Visibility != Visibility.Visible)
            RefreshLoadedFontUi();
        UpdatePlanSummary();
        _isInitialized = true;
    }

    private void RefreshPendingRestart()
    {
        try { _pendingRestart = new RegistryFontService().HasPendingFontMoves(); }
        catch (Exception ex) { StatusBanner.ShowStatus(InfoBarSeverity.Warning, "无法读取待重启的操作", ex.Message); }
        BtnRebootNow.Visibility = _pendingRestart ? Visibility.Visible : Visibility.Collapsed;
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
        SyncGroupChecks();
        ChkFontLink.IsChecked = opts.UpdateFontLink;
        ChkFontSubstitutes.IsChecked = opts.UpdateFontSubstitutes;
        ChkWindowMetrics.IsChecked = opts.SyncWindowMetrics;
        ChkClearCache.IsChecked = opts.ClearFontCache;
    }

    private void SyncGroupChecks()
    {
        ChkIncludeMono.IsChecked = AppState.Current.GroupState(TargetCategory.Monospace);
        ChkCleanItalics.IsChecked = AppState.Current.GroupState(TargetCategory.ItalicCleanup);
    }

    private void UpdatePlanSummary()
    {
        var state = AppState.Current;
        bool hasTargets = state.Targets.Any(t => t.IsEnabled && !t.IsProtected);
        bool hasFont = state.PrimarySourceFont != null;
        string scope = state.Options.Preset == ReplacementPreset.Custom ? "自定义 · " : "";
        string summary = hasTargets ? scope + state.DescribeSelection() : "请在系统字体清单中勾选要处理的字体";
        if (state.Options.Preset == ReplacementPreset.Custom) summary += "。切换预设会重置勾选，保留单独指定的字体";
        if (!hasFont) summary += "。请先选择字体";
        if (_pendingRestart) summary += "。上次操作需重启才能完成";
        PlanSummaryText.Text = summary + "。";
        BtnExportPack.IsEnabled = hasFont && hasTargets;
        BtnDeploy.IsEnabled = hasFont && hasTargets && !_pendingRestart;
    }

    private bool RefreshLoadedFontUi()
    {
        var font = AppState.Current.PrimarySourceFont;
        if (font == null)
        {
            LoadedFontCard.Visibility = Visibility.Collapsed;
            return false;
        }

        LoadedFontCard.Visibility = Visibility.Visible;
        LoadedFontTitle.Text = $"{font.FamilyName} ({font.FileName})";
        LoadedFontMeta.Text = font.FormatSummary;
        if (!font.Coverage.SupportsSimplifiedChinese) LoadedFontMeta.Text += " · 简体样字有缺字";
        if (!font.Coverage.SupportsTraditionalChinese) LoadedFontMeta.Text += " · 繁体样字有缺字";
        LoadedWeightsBadge.Text = AppState.Current.AdditionalWeights.Count > 0
            ? $"{AppState.Current.AdditionalWeights.Count + 1} 个字重"
            : (font.IsVariableFont ? "可变字体" : "单字重");

        try
        {
            var ff = new FontFamily($"{new Uri(font.FilePath).AbsoluteUri}#{font.FamilyName}");
            PreviewHeading.FontFamily = ff;
            PreviewBody.FontFamily = ff;
            PreviewSmall.FontFamily = ff;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or UriFormatException or System.Runtime.InteropServices.COMException)
        {
            PreviewHeading.ClearValue(TextBlock.FontFamilyProperty);
            PreviewBody.ClearValue(TextBlock.FontFamilyProperty);
            PreviewSmall.ClearValue(TextBlock.FontFamilyProperty);
            return false;
        }
    }

    private void ShowLoadedFont(FontBundleLoadResult bundle)
    {
        AppState.Current.SetLoadedFontBundle(bundle.PrimaryFont, bundle.AdditionalWeights);
        bool preview = RefreshLoadedFontUi();
        UpdatePlanSummary();
        string name = bundle.PrimaryFont.FamilyName;
        StatusBanner.ShowStatus(preview ? InfoBarSeverity.Success : InfoBarSeverity.Warning,
            $"已加载 {name}", preview ? "" : "无法预览此字体，样字使用系统字体。");
        DispatcherQueue.TryEnqueue(() => LoadedFontCard.StartBringIntoView(new BringIntoViewOptions { VerticalAlignmentRatio = 0 }));
    }

    private async void DownloadPreset_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy || sender is not Button { Tag: string id }) return;
        var preset = SystemFontCatalog.OnlinePresets.FirstOrDefault(p => p.Id == id);
        if (preset == null) return;

        await RunBusyAsync("下载字体", async (progress, ct) =>
        {
            string cacheRoot = Path.Combine(AppState.Current.Options.OutputDataRoot, "Downloads");
            AppendLog($"开始下载 {preset.DisplayName}");
            var bundle = await _downloader.DownloadPresetAsync(preset, cacheRoot, progress, ct);
            ct.ThrowIfCancellationRequested();
            ShowLoadedFont(bundle);
        });
    }

    private void CustomUrlBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        DownloadCustomUrl_Click(sender, e);
    }

    private async void DownloadCustomUrl_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        string url = CustomUrlBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            StatusBanner.ShowStatus(InfoBarSeverity.Warning, "下载链接无效", "请粘贴以 http:// 或 https:// 开头的字体或 ZIP 直链。");
            CustomUrlBox.Focus(FocusState.Programmatic);
            CustomUrlBox.SelectAll();
            return;
        }

        await RunBusyAsync("下载字体", async (progress, ct) =>
        {
            string cacheDir = Path.Combine(AppState.Current.Options.OutputDataRoot, "Downloads", $"custom-{DateTime.Now:HHmmss}");
            AppendLog($"开始下载 {uri.Host}");
            var bundle = await _downloader.DownloadAndLoadBundleAsync(url, cacheDir, null, null, progress, ct);
            ct.ThrowIfCancellationRequested();
            ShowLoadedFont(bundle);
        });
    }

    private async void PickLocalFile_Click(object sender, RoutedEventArgs e) =>
        await PickFontAsync(() => PickerHelper.PickSingleFileAsync(".ttf", ".otf", ".ttc", ".zip"));

    private async void PickLocalFolder_Click(object sender, RoutedEventArgs e) =>
        await PickFontAsync(PickerHelper.PickFolderAsync);

    private async Task PickFontAsync(Func<Task<string?>> pick)
    {
        if (IsBusy) return;
        try
        {
            string? path = await pick();
            if (!string.IsNullOrWhiteSpace(path)) await LoadLocalAsync([path]);
        }
        catch (Exception ex) { StatusBanner.ShowStatus(InfoBarSeverity.Error, "无法选择字体", ex.Message); }
    }

    private void DropZone_DragOver(object sender, DragEventArgs e)
    {
        if (IsBusy || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = "松开以加载字体";
    }

    private async void DropZone_Drop(object sender, DragEventArgs e)
    {
        if (IsBusy || !e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            if (items.Count > 0) await LoadLocalAsync(items.Select(item => item.Path).ToArray());
        }
        catch (Exception ex) { StatusBanner.ShowStatus(InfoBarSeverity.Error, "无法读取拖入的文件", ex.Message); }
    }

    private Task LoadLocalAsync(string[] paths) => RunBusyAsync("加载字体", async (_, ct) =>
    {
        string extractDir = Path.Combine(AppState.Current.Options.OutputDataRoot, "Extracted", $"local-{DateTime.Now:HHmmss}");
        var bundle = await Task.Run(() => paths.Length == 1
            ? FontDownloadService.LoadFromPathOrZip(paths[0], extractDir, ct: ct)
            : FontDownloadService.LoadFromFiles(paths, ct), ct);
        ct.ThrowIfCancellationRequested();
        ShowLoadedFont(bundle);
    });

    private void PresetRadios_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isInitialized) return;
        if (PresetRadios.SelectedItem is RadioButton rb && rb.Tag is string tag)
        {
            AppState.Current.Options.Preset = tag == "CoreSystemUi"
                ? ReplacementPreset.CoreSystemUi
                : ReplacementPreset.AggressiveFull;
            AppState.Current.ApplyCurrentPresetToTargets();
            SyncGroupChecks();
            UpdatePlanSummary();
        }
    }

    private void OptionCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (!_isInitialized) return;
        var opts = AppState.Current.Options;
        if (ReferenceEquals(sender, ChkIncludeMono))
            AppState.Current.SetGroup(TargetCategory.Monospace, ChkIncludeMono.IsChecked == true);
        if (ReferenceEquals(sender, ChkCleanItalics))
            AppState.Current.SetGroup(TargetCategory.ItalicCleanup, ChkCleanItalics.IsChecked == true);
        opts.UpdateFontLink = ChkFontLink.IsChecked == true;
        opts.UpdateFontSubstitutes = ChkFontSubstitutes.IsChecked == true;
        opts.SyncWindowMetrics = ChkWindowMetrics.IsChecked == true;
        opts.ClearFontCache = ChkClearCache.IsChecked == true;
        UpdatePlanSummary();
    }

    private async void Deploy_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        var primary = AppState.Current.PrimarySourceFont;
        if (primary == null) return;

        var plan = AppState.Current.CapturePlan();
        if (!plan.Targets.Any(t => t.IsEnabled && !t.IsProtected))
        {
            StatusBanner.ShowStatus(InfoBarSeverity.Warning, "尚未选择字体", "请在系统字体清单中选择要处理的字体。");
            return;
        }
        string timing = plan.Options.ExecutionMode == ExecutionMode.BootAtomicMoveFileEx
            ? "重启时替换字体文件。"
            : (plan.Options.KillExplorerOnHotSwap ? "将重启文件资源管理器。" : "") + "先尝试立即替换，无法替换的文件留到重启时处理。";
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = $"使用“{primary.FamilyName}”替换系统字体？",
            Content = $"{AppState.Current.DescribeSelection()}。另安装 {primary.FamilyName}。\n" +
                      "只覆盖两款字体共有的字符。新字体缺的字沿用原字形。\n" +
                      (plan.Options.SyncWindowMetrics ? "标题栏、菜单等 6 项将统一改为 9 pt 常规。\n" : "") +
                      $"\n先备份字体和注册表。{timing}写入系统设置后无法取消。",
            PrimaryButtonText = "备份并替换",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await confirm.ShowQueuedAsync() != ContentDialogResult.Primary) return;

        await RunBusyAsync("替换字体", async (progress, ct) =>
        {
            var outcome = await Task.Run(() => _deployer.DeployAsync(
                primary, plan.Weights, plan.Targets, plan.Options, progress, ct), ct);
            _pendingRestart = outcome.RebootRequired;
            BtnRebootNow.Visibility = _pendingRestart ? Visibility.Visible : Visibility.Collapsed;
            UpdatePlanSummary();
            string title = outcome.RebootRequired ? $"重启后完成替换 · {primary.FamilyName}"
                : outcome.HotSwappedCount > 0 ? "字体已替换" : "字体文件与所选内容一致";
            var severity = outcome.Snapshot.Note != null ? InfoBarSeverity.Warning
                : outcome.RebootRequired ? InfoBarSeverity.Informational : InfoBarSeverity.Success;
            StatusBanner.ShowStatus(severity, title, outcome.Summary);
        });
    }

    private async void ExportPackage_Click(object sender, RoutedEventArgs e)
    {
        if (IsBusy) return;
        var primary = AppState.Current.PrimarySourceFont;
        if (primary == null) return;

        string? folder;
        try { folder = await PickerHelper.PickFolderAsync(); }
        catch (Exception ex) { StatusBanner.ShowStatus(InfoBarSeverity.Error, "无法选择导出目录", ex.Message); return; }
        if (string.IsNullOrWhiteSpace(folder)) return;

        await RunBusyAsync("导出替换包", async (progress, ct) =>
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

            StatusBanner.ShowStatus(InfoBarSeverity.Success, "替换包已导出",
                $"{pkg.GeneratedFiles.Count} 个字体文件 · {outDir}");
        });
    }

    private void OpenTargets_Click(object sender, RoutedEventArgs e) => App.MainWindowInstance?.NavigateTo("targets");

    private void CancelTask_Click(object sender, RoutedEventArgs e)
    {
        if (_operation?.TryCancel() != true) return;
        BtnCancelTask.IsEnabled = false;
        StatusBanner.Title = "正在取消…";
        StatusBanner.Message = "";
    }

    private async void RebootNow_Click(object sender, RoutedEventArgs e) =>
        await StatusBanner.ConfirmRestartAsync(PageScroll, () => _acl.TriggerSystemReboot());

    private async Task RunBusyAsync(string action, Func<IProgress<OperationProgress>, CancellationToken, Task> work)
    {
        if (IsBusy) return;
        BtnCancelTask.Visibility = Visibility.Visible;
        BtnCancelTask.IsEnabled = true;
        TaskProgressBar.IsIndeterminate = true;
        TaskProgressBar.Value = 0;
        TaskProgressBar.Visibility = Visibility.Visible;
        string lastStage = "";
        bool active = true;
        using var progress = new FontOperationProgress(UpdateProgress);
        _operation = progress;

        void UpdateProgress(OperationProgress p)
        {
            if (!active || _operation == null || _operation.Token.IsCancellationRequested) return;
            if (_operation.HasStartedWriting) BtnCancelTask.Visibility = Visibility.Collapsed;
            TaskProgressBar.IsIndeterminate = p.Percent <= 0;
            TaskProgressBar.Value = Math.Clamp(p.Percent, TaskProgressBar.Value, 100);
            StatusBanner.Title = TaskProgressBar.IsIndeterminate ? p.Stage : $"{p.Stage} · {TaskProgressBar.Value:0}%";
            StatusBanner.Message = p.Message;
            if (lastStage != p.Stage || p.Stage is not ("下载字体" or "备份字体")) AppendLog(p.Message);
            lastStage = p.Stage;
        }
        try
        {
            await StatusBanner.RunAsync(PageScroll, action, async () =>
            {
                try
                {
                    await work(progress, progress.Token);
                }
                catch (OperationCanceledException) when (progress.Token.IsCancellationRequested)
                {
                    StatusBanner.ShowStatus(InfoBarSeverity.Informational, $"已取消{action}");
                }
                catch (OperationCanceledException) when (!progress.HasStartedWriting)
                {
                    StatusBanner.ShowStatus(InfoBarSeverity.Error, $"{action}超时", "请检查网络后重试。");
                }
                catch (Exception ex) when (progress.HasStartedWriting)
                {
                    RefreshPendingRestart();
                    UpdatePlanSummary();
                    StatusBanner.ShowStatus(InfoBarSeverity.Error, "替换未完成",
                        $"部分更改可能已写入。请先到“验证与高级工具”重新核验。\n{ex.Message}");
                }
            });
            AppendLog($"{StatusBanner.Title} {StatusBanner.Message}".TrimEnd());
        }
        finally
        {
            active = false;
            _operation = null;
            BtnCancelTask.Visibility = Visibility.Collapsed;
            TaskProgressBar.Visibility = Visibility.Collapsed;
            TaskProgressBar.IsIndeterminate = false;
        }
    }

    private void AppendLog(string line)
    {
        _logLines.Enqueue($"[{DateTime.Now:HH:mm:ss}] {line}");
        while (_logLines.Count > 120) _logLines.Dequeue();
        LogBox.Text = string.Join("\r\n", _logLines);
    }
}
