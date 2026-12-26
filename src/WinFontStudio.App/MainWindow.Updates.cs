using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using WinFontStudio.Core.Services;

namespace WinFontStudio.App;

public sealed partial class MainWindow
{
    private readonly ReleaseUpdateService _updates = new();
    private CancellationTokenSource? _updateTask;

    private async Task CheckUpdatesAsync()
    {
        if (_updateTask != null)
        {
            _updateTask.Cancel();
            return;
        }

        using var cancel = new CancellationTokenSource();
        _updateTask = cancel;
        UpdateItem.Content = "正在检查 · 取消";
        try
        {
            var assembly = typeof(MainWindow).Assembly.GetName().Version!;
            var current = new Version(assembly.Major, assembly.Minor, assembly.Build);
            var release = await _updates.CheckAsync(RuntimeInformation.OSArchitecture, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            var dialog = new ContentDialog { XamlRoot = RootGrid.XamlRoot, CloseButtonText = "关闭" };
            if (release.Version <= current)
            {
                dialog.Title = "没有可用更新";
                dialog.Content = $"当前版本 v{current}，GitHub 最新正式版 {release.Tag}。";
                await dialog.ShowAsync();
                return;
            }

            dialog.Title = $"发现新版本 {release.Tag}";
            dialog.Content = $"当前版本 v{current}。将下载 {release.AssetName}，并用 GitHub 官方 SHA-256 校验。\n\n加速下载会使用 gh-proxy.com 或 ghproxy.net，失败后自动切换到 GitHub。";
            dialog.PrimaryButtonText = "加速下载";
            dialog.SecondaryButtonText = "GitHub 直连";
            dialog.CloseButtonText = "稍后";
            var choice = await dialog.ShowAsync();
            if (choice == ContentDialogResult.None) return;

            var progress = new Progress<string>(message =>
            {
                if (_updateTask == cancel) UpdateItem.Content = message + " · 取消";
            });
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            var file = await _updates.DownloadAsync(release, folder, choice == ContentDialogResult.Primary, progress, cancel.Token);
            UpdateItem.Content = "校验通过";
            var done = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = "新版已下载，校验通过",
                Content = $"{file}\n\n请先完成当前任务并关闭旧版，再运行这个单文件。原程序和字体备份均已保留。",
                PrimaryButtonText = "在文件夹中显示", CloseButtonText = "关闭"
            };
            if (await done.ShowAsync() == ContentDialogResult.Primary)
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        catch (Exception ex)
        {
            var error = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = "未能完成更新操作",
                Content = ex is OperationCanceledException ? "连接超时，请稍后重试。" : ex.Message,
                PrimaryButtonText = "查看发布页", CloseButtonText = "关闭"
            };
            try
            {
                if (await error.ShowAsync() == ContentDialogResult.Primary)
                    await Windows.System.Launcher.LaunchUriAsync(new Uri(ReleaseUpdateService.Releases));
            }
            catch (COMException) { /* 窗口已关闭或另一个对话框正在显示。 */ }
        }
        finally
        {
            _updateTask = null;
            UpdateItem.Content = "检查更新";
        }
    }
}
