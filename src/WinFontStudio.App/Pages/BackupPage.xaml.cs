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
        ? "系统原始出厂基线（Golden Baseline）"
        : $"{Manifest.CreatedAtUtc.LocalDateTime:yyyy-MM-dd HH:mm:ss} · {Manifest.SourceFontName}";
    public string BadgeText => Manifest.IsGoldenBaseline ? "锁定保护 · 原始微软字体" : $"预设：{Manifest.PresetName} · {Manifest.Status}";
    public string Subtitle => $"备份原字体 {Manifest.Originals.Count} 个 · 注册表导出 {Manifest.RegistryBackupFiles.Count} 组 · 含 EmergencyRestore.ps1 应急恢复脚本";
    public string PathText => Manifest.BackupDirectory;
    public bool CanDelete => !Manifest.IsGoldenBaseline;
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
            BaselineStatusText.Text = $"已就绪：创建于 {baseline.CreatedAtUtc.LocalDateTime:yyyy-MM-dd HH:mm}，包含 {baseline.Originals.Count} 个原始系统字体文件与 {baseline.RegistryBackupFiles.Count} 组注册表备份。无论你更换多少次字体，均可随时无损回到最初状态。";
            BtnCreateBaseline.Visibility = Visibility.Collapsed;
            BtnRestoreBaseline.IsEnabled = true;
        }
        else
        {
            BaselineStatusText.Text = "尚未建立系统出厂基线（首次执行替换前也会自动建立）。建议趁当前系统原版字体完好时先点右侧按钮立即锁定一份基线。";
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
            ShowBanner(InfoBarSeverity.Success, "系统出厂基线建立完成",
                $"已锁定备份 {m.Originals.Count} 个原始系统字体和 {m.RegistryBackupFiles.Count} 组注册表，同时生成了 EmergencyRestore.ps1。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "建立基线失败", ex.Message);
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
            Title = manifest.IsGoldenBaseline ? "确认一键还原到 Windows 出厂原版字体？" : $"确认还原到快照 {manifest.Id}？",
            Content = $"此操作将：\n1) 逐文件核验备份 SHA-256 完整性\n2) 恢复该快照导出的全部注册表分支并移除新增字体注册\n3) 调度 {manifest.Originals.Count} 个原字体在下次启动前原子还原（不会消耗或破坏备份原件）\n4) 清理 FontCache 系统缓存。",
            PrimaryButtonText = "开始校验并调度还原",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        BackupProgressBar.Visibility = Visibility.Visible;
        var progress = new Progress<OperationProgress>(p => BackupProgressBar.Value = p.Percent);
        try
        {
            await Task.Run(() => _service.ScheduleRestoreAsync(manifest, AppState.Current.Options.OutputDataRoot, progress));
            RefreshBackups();
            BtnRebootAfterRestore.Visibility = Visibility.Visible;
            ShowBanner(InfoBarSeverity.Success, "还原已调度完成",
                "原版字体与注册表已准备就绪，请点击右上角“立即重启完成还原”按钮重启电脑，开机后可在「验证与高级工具」页一键修复 TrustedInstaller 权限。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "调度还原失败", ex.Message);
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

        var report = await Task.Run(() => _service.VerifyBackupIntegrity(m));
        if (report.IsHealthy)
        {
            ShowBanner(InfoBarSeverity.Success, $"备份完整健康 ({m.Id})",
                $"全部 {report.VerifiedFiles}/{report.TotalFiles} 个字体文件 SHA-256 校验通过，包含 {report.RegistryBackupsPresent} 个注册表 .reg 备份文件。");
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
            ShowBanner(InfoBarSeverity.Success, "备份包已导出", $"已归档保存至：{outZip}");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "导出 ZIP 失败", ex.Message);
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
            ShowBanner(InfoBarSeverity.Success, "外部备份已导入", $"已导入快照 {imported.Id}（含 {imported.Originals.Count} 个字体文件）。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "导入备份失败", ex.Message);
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
            Title = "确认删除此备份快照？",
            Content = $"将永久删除 {m.BackupDirectory}，此操作不可撤销（系统出厂基线不会受影响）。",
            PrimaryButtonText = "删除",
            CloseButtonText = "取消"
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        try
        {
            _service.DeleteBackup(m);
            RefreshBackups();
            ShowBanner(InfoBarSeverity.Informational, "快照已删除", m.Id);
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "删除失败", ex.Message);
        }
    }

    private void RefreshBackups_Click(object sender, RoutedEventArgs e) => RefreshBackups();

    private void RebootAfterRestore_Click(object sender, RoutedEventArgs e) =>
        _acl.TriggerSystemReboot(5, "WinFontStudio 还原原始系统字体重启");

    private void ShowBanner(InfoBarSeverity severity, string title, string message)
    {
        BackupBanner.Severity = severity;
        BackupBanner.Title = title;
        BackupBanner.Message = message;
        BackupBanner.IsOpen = true;
    }
}
