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
    private string SourceLabel => Manifest.PresetName == "GoldenBaseline"
        ? "首次备份" : $"更换为 {Manifest.SourceFontName} 前";
    public string BadgeText => Manifest.IsGoldenBaseline
        ? "已锁定"
        : $"{FormatPreset(Manifest.PresetName)} · {FormatStatus(Manifest.Status)}";
    public string Subtitle
    {
        get
        {
            int reused = Manifest.Originals.Count(r => r.Reused);
            string fonts = reused == 0 ? $"字体 {Manifest.Originals.Count} 个" : $"新存 {Manifest.Originals.Count - reused} 个 · 复用 {reused} 个";
            return $"{fonts} · 注册表 {Manifest.RegistryBackupFiles.Count} 组 · 含恢复脚本";
        }
    }
    public string PathText => Manifest.BackupDirectory;
    public bool CanDelete => !Manifest.IsGoldenBaseline;

    private static string FormatPreset(string? preset) => preset switch
    {
        "GoldenBaseline" => "首次备份",
        "AggressiveFull" => "全量替换",
        "CoreSystemUi" => "系统界面",
        "Custom" => "自定义",
        _ => string.IsNullOrWhiteSpace(preset) ? "自定义" : preset
    };

    private static string FormatStatus(string? status) => status switch
    {
        "baseline" => "首次备份",
        "prepared" => "已备份",
        "imported" => "已导入",
        "deploying" => "替换未确认完成",
        "prepared-pending-reboot" => "已安排重启时替换",
        "active" => "已执行替换",
        "restore-scheduled" => "已安排重启时还原",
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
            HistoryHeader.Text = _backups.Count == 0 ? "暂无快照" : $"历史快照（{_backups.Count}）";
            var baseline = _backups.FirstOrDefault(b => b.IsGoldenBaseline);
            BaselineStatusText.Text = baseline == null
                ? "首次替换前会自动备份当前字体和注册表，也可以现在备份。"
                : $"{baseline.CreatedAtUtc.LocalDateTime:yyyy-MM-dd HH:mm} · {baseline.Originals.Count} 个字体文件 · {baseline.RegistryBackupFiles.Count} 组注册表";
            BtnCreateBaseline.Visibility = baseline == null ? Visibility.Visible : Visibility.Collapsed;
            BtnRestoreBaseline.IsEnabled = baseline != null;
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
            bool writing = false;
            BackupProgressBar.Visibility = Visibility.Visible;
            BackupProgressBar.IsIndeterminate = true;
            BackupProgressBar.Value = 0;
            var progress = new Progress<OperationProgress>(p =>
            {
                if (!active) return;
                writing |= !p.CanCancel;
                BackupProgressBar.IsIndeterminate = false;
                BackupProgressBar.Value = p.Percent;
                BackupBanner.Title = p.Stage;
                BackupBanner.Message = p.Message;
            });
            try { await work(progress); }
            catch (Exception ex) when (writing)
            {
                BackupBanner.ShowStatus(InfoBarSeverity.Error, "还原未完成",
                    $"{ex.Message} 部分更改可能已写入，请先到“验证与高级工具”重新核验。");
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
        bool imported = manifest.Id.StartsWith("imported-", StringComparison.OrdinalIgnoreCase);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = manifest.IsGoldenBaseline ? "还原到首次备份？" : "还原这个快照？",
            Content = $"{new BackupRowViewModel(manifest).Title}\n{manifest.BackupDirectory}\n\n" +
                      (imported ? "将用导入的字体和注册表覆盖本机设置。请确认备份来源可信。"
                          : "将恢复当时的字体和注册表，并移除后来由本工具添加且未改动的字体。") +
                      "如需替换文件，重启后生效。",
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
            string files = result.RebootRequired ? $"待还原 {result.Replaced} 个字体，移除 {result.Removed} 个。" : "";
            string registry = result.RegistryBranches > 0 ? $"已还原 {result.RegistryBranches} 组注册表。" : "";
            var severity = result.Warning != null ? InfoBarSeverity.Warning
                : result.RebootRequired ? InfoBarSeverity.Informational : InfoBarSeverity.Success;
            BackupBanner.ShowStatus(severity, title, $"{files}{registry}已跳过 {result.Skipped} 个相同文件。{result.Warning}");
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
            Content = $"{row.Title}\n{row.PathText}\n\n删除后无法从该快照还原。",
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
