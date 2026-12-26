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
        ? "系统原版字体备份"
        : $"{Manifest.CreatedAtUtc.LocalDateTime:yyyy-MM-dd HH:mm:ss} · {Manifest.SourceFontName}";
    public string BadgeText => Manifest.IsGoldenBaseline
        ? "原始微软字体 · 已锁定"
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
        "AggressiveFull" => "全量替换",
        "CoreSystemUi" => "系统界面",
        "Custom" => "自定义",
        _ => string.IsNullOrWhiteSpace(preset) ? "自定义" : preset
    };

    private static string FormatStatus(string? status) => status switch
    {
        "baseline" => "原始备份",
        "prepared" => "已备份",
        "imported" => "已导入",
        "deploying" => "部署尚未确认完成",
        "prepared-pending-reboot" => "待重启生效",
        "active" => "当前生效",
        "restore-scheduled" => "待重启还原",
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
        RefreshBackups();
    }

    private void RefreshBackups()
    {
        string root = AppState.Current.Options.OutputDataRoot;
        _backups = _service.ListBackups(root);
        BackupListView.ItemsSource = _backups.Select(b => new BackupRowViewModel(b)).ToList();

        var baseline = _backups.FirstOrDefault(b => b.IsGoldenBaseline);
        if (baseline != null)
        {
            BaselineStatusText.Text = $"上次备份：{baseline.CreatedAtUtc.LocalDateTime:yyyy-MM-dd HH:mm}，共保存 {baseline.Originals.Count} 个字体文件和 {baseline.RegistryBackupFiles.Count} 组注册表。换字体后随时可以恢复到这里。";
            BtnCreateBaseline.Visibility = Visibility.Collapsed;
            BtnRestoreBaseline.IsEnabled = true;
        }
        else
        {
            BaselineStatusText.Text = "还没有备份系统原版字体。首次替换前会自动创建，也可以现在手动建立。";
            BtnCreateBaseline.Visibility = Visibility.Visible;
            BtnRestoreBaseline.IsEnabled = false;
        }
    }

    private async void CreateBaseline_Click(object sender, RoutedEventArgs e)
    {
        BackupProgressBar.Visibility = Visibility.Visible;
        var progress = new Progress<OperationProgress>(p => BackupProgressBar.Value = p.Percent);
        try
        {
            var m = await Task.Run(() => _service.EnsureGoldenBaselineAsync(AppState.Current.Options.OutputDataRoot, progress));
            RefreshBackups();
            ShowBanner(InfoBarSeverity.Success, "系统原版字体已备份",
                $"已保存 {m.Originals.Count} 个字体和 {m.RegistryBackupFiles.Count} 组注册表，并生成应急恢复脚本。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "备份失败", ex.Message);
        }
        finally
        {
            BackupProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private async void RestoreBaseline_Click(object sender, RoutedEventArgs e)
    {
        var baseline = _backups.FirstOrDefault(b => b.IsGoldenBaseline);
        if (baseline != null) await ConfirmAndRestoreAsync(baseline);
    }

    private async void RestoreSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var m = _backups.FirstOrDefault(b => b.Id == id);
        if (m != null) await ConfirmAndRestoreAsync(m);
    }

    private async Task ConfirmAndRestoreAsync(BackupManifest manifest)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = manifest.IsGoldenBaseline ? "还原为 Windows 原版字体？" : $"还原到快照 {manifest.Id}？",
            Content = "将校验备份，跳过内容相同的字体和注册表分支。仅还原缺失或有变化的字体，并移除本工具在此后添加且未被其他程序修改的字体。",
            PrimaryButtonText = "开始还原",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        BackupProgressBar.Visibility = Visibility.Visible;
        var progress = new Progress<OperationProgress>(p => BackupProgressBar.Value = p.Percent);
        try
        {
            var result = await Task.Run(() => _service.RestoreChangesAsync(manifest, AppState.Current.Options.OutputDataRoot, progress));
            RefreshBackups();
            BtnRebootAfterRestore.Visibility = result.RebootRequired ? Visibility.Visible : Visibility.Collapsed;
            string title = result.RebootRequired ? "还原已准备好" : result.HasChanges ? "注册表已还原" : "与备份一致，无需还原";
            ShowBanner(InfoBarSeverity.Success, title,
                $"还原 {result.Replaced} 个字体，移除 {result.Removed} 个，跳过 {result.Skipped} 个相同文件，恢复 {result.RegistryBranches} 组注册表。" +
                (result.RebootRequired ? "请重启电脑完成还原。" : "无需重启。"));
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "还原失败", ex.Message);
        }
        finally
        {
            BackupProgressBar.Visibility = Visibility.Collapsed;
        }
    }

    private async void VerifySnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var m = _backups.FirstOrDefault(b => b.Id == id);
        if (m == null) return;

        BackupIntegrityReport report;
        try { report = await Task.Run(() => _service.VerifyBackupIntegrity(m)); }
        catch (Exception ex) { ShowBanner(InfoBarSeverity.Error, "备份校验失败", ex.Message); return; }
        if (report.IsHealthy)
        {
            ShowBanner(InfoBarSeverity.Success, "备份校验通过",
                $"{report.VerifiedFiles}/{report.TotalFiles} 个字体文件校验一致，包含 {report.RegistryBackupsPresent} 个注册表备份。");
        }
        else
        {
            ShowBanner(InfoBarSeverity.Error, $"备份校验发现 {report.Issues.Count} 项异常",
                string.Join("；", report.Issues.Take(5)));
        }
    }

    private async void ExportZip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var m = _backups.FirstOrDefault(b => b.Id == id);
        if (m == null) return;

        string? outZip = await PickerHelper.PickSaveZipAsync($"WinFontStudio-Backup-{m.Id}");
        if (string.IsNullOrWhiteSpace(outZip)) return;

        try
        {
            await _service.ExportBackupToZipAsync(m, outZip);
            ShowBanner(InfoBarSeverity.Success, "备份已导出", $"已保存到：{outZip}");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "导出失败", ex.Message);
        }
    }

    private async void ImportZip_Click(object sender, RoutedEventArgs e)
    {
        string? zipPath = await PickerHelper.PickSingleFileAsync(".zip");
        if (string.IsNullOrWhiteSpace(zipPath)) return;

        try
        {
            var imported = await _service.ImportBackupFromZipAsync(zipPath, AppState.Current.Options.OutputDataRoot);
            RefreshBackups();
            ShowBanner(InfoBarSeverity.Success, "备份已导入", $"已导入快照 {imported.Id}（{imported.Originals.Count} 个字体文件）。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "导入失败", ex.Message);
        }
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var m = _backups.FirstOrDefault(b => b.Id == id);
        if (m == null || !Directory.Exists(m.BackupDirectory)) return;

        Process.Start(new ProcessStartInfo("explorer.exe", m.BackupDirectory) { UseShellExecute = true });
    }

    private async void DeleteSnapshot_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        var m = _backups.FirstOrDefault(b => b.Id == id);
        if (m == null) return;

        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = "删除这个备份？",
            Content = $"将删除 {m.BackupDirectory}，删除后无法恢复。系统原版字体备份不受影响。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            _service.DeleteBackup(m);
            RefreshBackups();
            ShowBanner(InfoBarSeverity.Informational, "已删除", m.Id);
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "删除失败", ex.Message);
        }
    }

    private void RefreshBackups_Click(object sender, RoutedEventArgs e) => RefreshBackups();

    private void RebootAfterRestore_Click(object sender, RoutedEventArgs e) =>
        _acl.TriggerSystemReboot(5, "WinFontStudio 还原系统原版字体重启");

    private void ShowBanner(InfoBarSeverity severity, string title, string message)
    {
        BackupBanner.Severity = severity;
        BackupBanner.Title = title;
        BackupBanner.Message = message;
        BackupBanner.IsOpen = true;
    }
}
