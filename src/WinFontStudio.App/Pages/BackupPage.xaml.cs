using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinFontStudio.App.Helpers;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.Services;

namespace WinFontStudio.App.Pages;

public sealed class BackupRowViewModel
{
    public BackupManifest Manifest { get; }
    public BackupRowViewModel(BackupManifest manifest) => Manifest = manifest;

    public string Id => Manifest.Id;
    public string Title => Manifest.IsGoldenBaseline
        ? "首次备份"
        : $"{Manifest.CreatedAtUtc.LocalDateTime:yyyy-MM-dd HH:mm:ss} · {SourceLabel}";
    private string SourceLabel => Manifest.PresetName == "GoldenBaseline" ? "首次备份"
        : string.IsNullOrWhiteSpace(Manifest.SourceFontName) ? "字体快照" : $"更换为 {Manifest.SourceFontName} 前";
    public bool IsImported => Id.StartsWith("imported-", StringComparison.OrdinalIgnoreCase);
    public string BadgeText => Manifest.IsGoldenBaseline
        ? "已锁定"
        : IsImported ? "导入的备份" : $"{FormatPreset(Manifest.PresetName)} · {FormatStatus(Manifest.Status)}";
    public string Subtitle
    {
        get
        {
            int reused = Manifest.Originals.Count(r => r.Reused);
            string fonts = $"{Manifest.Originals.Count} 个字体文件";
            if (reused > 0) fonts += $"（复用 {reused} 个）";
            return $"{fonts} · {Manifest.RegistryBackupFiles.Count} 组注册表";
        }
    }
    public string PathText => Manifest.BackupDirectory;
    public bool CanDelete => !Manifest.IsGoldenBaseline;

    private static string FormatPreset(string? preset) => preset switch
    {
        "GoldenBaseline" => "首次备份",
        "AggressiveFull" => "全量替换",
        "CoreSystemUi" => "界面预设",
        "Custom" => "自定义",
        _ => string.IsNullOrWhiteSpace(preset) ? "自定义" : preset
    };

    private static string FormatStatus(string? status) => status switch
    {
        "baseline" => "首次备份",
        "prepared" => "已备份",
        "imported" => "已导入",
        "deploying" => "替换结果待核验",
        "prepared-pending-reboot" => "重启时替换",
        "active" => "已执行替换",
        "restore-scheduled" => "重启时还原",
        "restored" => "已还原",
        _ => status ?? string.Empty
    };
}

public sealed partial class BackupPage : Page
{
    private readonly BackupRestoreService _service = new();
    private readonly AclAndCacheService _acl = new();
    private List<BackupManifest> _backups = new();

    public BackupPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;
    }

    protected override void OnNavigatedTo(Microsoft.UI.Xaml.Navigation.NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        BackupBanner.IsOpen = false;
        RefreshBackups();
    }

    private bool RefreshBackups()
    {
        try
        {
            _backups = _service.ListBackups(AppState.Current.Options.OutputDataRoot);
            BackupListView.ItemsSource = _backups.Select(b => new BackupRowViewModel(b)).ToList();
            HistoryHeader.Text = _backups.Count == 0 ? "暂无备份" : $"全部备份（{_backups.Count}）";
            var baseline = _backups.FirstOrDefault(b => b.IsGoldenBaseline);
            BaselineStatusText.Text = baseline == null
                ? "首次替换前会自动保存清单中的字体和相关注册表。"
                : $"{baseline.CreatedAtUtc.LocalDateTime:yyyy-MM-dd HH:mm} · {baseline.Originals.Count} 个字体文件 · {baseline.RegistryBackupFiles.Count} 组注册表";
            BtnCreateBaseline.Visibility = baseline == null ? Visibility.Visible : Visibility.Collapsed;
            BtnRestoreBaseline.Visibility = baseline == null ? Visibility.Collapsed : Visibility.Visible;
            if (BtnRebootAfterRestore.Visibility == Visibility.Visible && !new RegistryFontService().HasPendingFontMoves())
                BtnRebootAfterRestore.Visibility = Visibility.Collapsed;
            return true;
        }
        catch (Exception ex)
        {
            BackupBanner.ShowStatus(InfoBarSeverity.Error, "无法刷新备份列表", ex.Message);
            return false;
        }
    }

    private async Task RunBackupAsync(string action, Func<IProgress<OperationProgress>, Task> work)
    {
        await BackupBanner.RunAsync(PageScroll, action, async () =>
        {
            bool active = true;
            BackupProgressBar.Visibility = Visibility.Visible;
            BackupProgressBar.IsIndeterminate = true;
            BackupProgressBar.Value = 0;
            using var progress = new FontOperationProgress(p =>
            {
                if (!active) return;
                BackupProgressBar.IsIndeterminate = false;
                BackupProgressBar.Value = p.Percent;
                BackupBanner.Title = p.Stage;
                BackupBanner.Message = p.Message;
            });
            try { await work(progress); }
            catch (Exception ex) when (progress.HasStartedWriting)
            {
                BackupBanner.ShowStatus(InfoBarSeverity.Error, "还原未完成",
                    $"部分更改可能已写入。请先到“验证与高级工具”重新核验。\n{ex.Message}");
            }
            finally
            {
                active = false;
                BackupProgressBar.Visibility = Visibility.Collapsed;
                BackupProgressBar.IsIndeterminate = false;
            }
        });
    }

    private async void CreateBaseline_Click(object sender, RoutedEventArgs e)
    {
        await RunBackupAsync("备份字体", async progress =>
        {
            var m = await Task.Run(() => _service.EnsureGoldenBaselineAsync(AppState.Current.Options.OutputDataRoot, progress));
            if (RefreshBackups())
                BackupBanner.ShowStatus(InfoBarSeverity.Success, "已保存首次备份",
                    $"{m.Originals.Count} 个字体文件 · {m.RegistryBackupFiles.Count} 组注册表");
        });
    }

    private async void RestoreBaseline_Click(object sender, RoutedEventArgs e)
    {
        var baseline = _backups.FirstOrDefault(b => b.IsGoldenBaseline);
        if (baseline != null) await ConfirmAndRestoreAsync(baseline);
    }

    private async void RestoreSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: BackupRowViewModel row }) await ConfirmAndRestoreAsync(row.Manifest);
    }

    private async Task ConfirmAndRestoreAsync(BackupManifest manifest)
    {
        var row = new BackupRowViewModel(manifest);
        string source = manifest.IsGoldenBaseline ? $"首次备份 · {manifest.CreatedAtUtc.LocalDateTime:yyyy-MM-dd HH:mm:ss}" : row.Title;
        string scope = row.IsImported
            ? "将写入这份 ZIP 中的字体和注册表。请确认备份来源可信。"
            : "将还原字体和注册表，同时撤销之后的本机替换。后来由本工具添加且内容未变的字体会被移除。";
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = row.IsImported ? "还原导入的备份？" : "还原到这个时间点？",
            Content = $"{source}\n{row.Subtitle}\n\n{scope}\n如需更换文件，请按提示重启。",
            PrimaryButtonText = "还原",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowQueuedAsync() != ContentDialogResult.Primary) return;

        await RunBackupAsync("还原备份", async progress =>
        {
            var result = await Task.Run(() => _service.RestoreChangesAsync(manifest, AppState.Current.Options.OutputDataRoot, progress));
            BtnRebootAfterRestore.Visibility = result.RebootRequired ? Visibility.Visible : Visibility.Collapsed;
            if (!RefreshBackups()) return;
            if (!result.HasChanges)
            {
                BackupBanner.ShowStatus(InfoBarSeverity.Informational, "字体和注册表与备份一致");
                return;
            }
            string title = result.RebootRequired ? "重启后完成还原" : "注册表已还原";
            var details = new List<string>();
            if (result.Replaced > 0) details.Add($"待还原 {result.Replaced} 个文件");
            if (result.Removed > 0) details.Add($"待移除 {result.Removed} 个文件");
            if (result.RegistryBranches > 0) details.Add($"已恢复 {result.RegistryBranches} 组注册表");
            if (result.Skipped > 0) details.Add($"跳过 {result.Skipped} 个相同文件");
            var severity = result.Warning != null ? InfoBarSeverity.Warning
                : result.RebootRequired ? InfoBarSeverity.Informational : InfoBarSeverity.Success;
            BackupBanner.ShowStatus(severity, title, string.Join("，", details) + "。" + result.Warning);
        });
    }

    private async void VerifySnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: BackupRowViewModel row }) return;
        await RunBackupAsync("校验备份", async _ =>
        {
            BackupBanner.Message = row.Title;
            var report = await Task.Run(() => _service.VerifyBackupIntegrity(row.Manifest));
            if (report.IsHealthy)
                BackupBanner.ShowStatus(InfoBarSeverity.Success, "备份校验通过",
                    $"{row.Title} · {report.VerifiedFiles}/{report.TotalFiles} 个字体文件 · {report.RegistryBackupsPresent} 组注册表");
            else
                BackupBanner.ShowStatus(InfoBarSeverity.Error, $"备份有 {report.Issues.Count} 项异常",
                    $"{row.Title} · {string.Join("；", report.Issues.Take(5))}");
        });
    }

    private async void ExportZip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: BackupRowViewModel row }) return;
        string? path;
        try { path = await PickerHelper.PickSaveZipAsync($"WinFontStudio-Backup-{row.Id}"); }
        catch (Exception ex) { BackupBanner.ShowStatus(InfoBarSeverity.Error, "无法选择保存位置", ex.Message); return; }
        if (string.IsNullOrWhiteSpace(path)) return;

        await RunBackupAsync("导出备份", async _ =>
        {
            BackupBanner.Message = row.Title;
            await _service.ExportBackupToZipAsync(row.Manifest, path);
            BackupBanner.ShowStatus(InfoBarSeverity.Success, "备份已导出", path);
        });
    }

    private async void ImportZip_Click(object sender, RoutedEventArgs e)
    {
        string? path;
        try { path = await PickerHelper.PickSingleFileAsync(".zip"); }
        catch (Exception ex) { BackupBanner.ShowStatus(InfoBarSeverity.Error, "无法选择备份", ex.Message); return; }
        if (string.IsNullOrWhiteSpace(path)) return;

        await RunBackupAsync("导入备份", async _ =>
        {
            BackupBanner.Message = Path.GetFileName(path);
            var imported = await _service.ImportBackupFromZipAsync(path, AppState.Current.Options.OutputDataRoot);
            if (!RefreshBackups()) return;
            var row = ((IEnumerable<BackupRowViewModel>)BackupListView.ItemsSource).FirstOrDefault(b => b.Id == imported.Id);
            if (row != null) BackupListView.ScrollIntoView(row);
            BackupBanner.ShowStatus(InfoBarSeverity.Success, "备份已导入", $"{Path.GetFileName(path)} · {imported.Originals.Count} 个字体文件");
        });
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: BackupRowViewModel row }) return;
        if (!Directory.Exists(row.PathText))
        {
            BackupBanner.ShowStatus(InfoBarSeverity.Warning, "找不到备份目录", "请刷新备份列表。");
            return;
        }
        try { Process.Start(new ProcessStartInfo(row.PathText) { UseShellExecute = true }); }
        catch (Exception ex) { BackupBanner.ShowStatus(InfoBarSeverity.Error, "无法打开备份目录", ex.Message); }
    }

    private async void DeleteSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: BackupRowViewModel row } || !row.CanDelete) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "永久删除这个快照？",
            Content = $"{row.Title}\n{row.PathText}\n\n删除后将失去这个还原点。",
            PrimaryButtonText = "永久删除",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowQueuedAsync() != ContentDialogResult.Primary) return;
        await RunBackupAsync("删除快照", async _ =>
        {
            await Task.Run(() => _service.DeleteBackup(row.Manifest));
            if (RefreshBackups()) BackupBanner.ShowStatus(InfoBarSeverity.Success, "快照已删除", row.Title);
        });
    }

    private void RefreshBackups_Click(object sender, RoutedEventArgs e)
    {
        if (RefreshBackups()) BackupBanner.ShowStatus(InfoBarSeverity.Informational, "备份列表已刷新", $"共 {_backups.Count} 份备份");
    }

    private async void RebootAfterRestore_Click(object sender, RoutedEventArgs e) =>
        await BackupBanner.ConfirmRestartAsync(PageScroll, () => _acl.TriggerSystemReboot(5, "WinFont Studio 还原系统字体"));
}
