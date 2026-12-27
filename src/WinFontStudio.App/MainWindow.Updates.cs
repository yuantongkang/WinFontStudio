using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml.Controls;
using WinFontStudio.App.Helpers;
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
            UpdateItem.Content = "正在取消…";
            _updateTask.Cancel();
            return;
        }

        using var cancel = new CancellationTokenSource();
        _updateTask = cancel;
        UpdateItem.Content = "检查中 · 点击取消";
        ToolTipService.SetToolTip(UpdateItem, "取消检查更新");
        string action = "检查更新";
        try
        {
            var assembly = typeof(MainWindow).Assembly.GetName().Version!;
            var current = new Version(assembly.Major, assembly.Minor, assembly.Build);
            var release = await _updates.CheckAsync(RuntimeInformation.OSArchitecture, cancel.Token);
            cancel.Token.ThrowIfCancellationRequested();
            var dialog = new ContentDialog { XamlRoot = RootGrid.XamlRoot, CloseButtonText = "关闭" };
            if (release.Version <= current)
            {
                dialog.Title = "已是最新版本";
                dialog.Content = $"当前版本 v{current}";
                await dialog.ShowQueuedAsync(cancel.Token);
                return;
            }

            dialog.Title = $"发现新版本 {release.Tag}";
            dialog.Content = $"当前版本 v{current}。下载 {release.AssetName} 后会核对 SHA-256。\n\n加速下载依次尝试 gh-proxy.com、ghproxy.net 和 GitHub。";
            dialog.PrimaryButtonText = "加速下载";
            dialog.SecondaryButtonText = "GitHub 直连";
            dialog.CloseButtonText = "稍后";
            var choice = await dialog.ShowQueuedAsync(cancel.Token);
            if (choice == ContentDialogResult.None) return;

            action = "下载更新";
            UpdateItem.Content = "下载中 · 点击取消";
            ToolTipService.SetToolTip(UpdateItem, "取消下载更新");
            bool downloading = true;
            var progress = new Progress<string>(message =>
            {
                if (_updateTask != cancel || !downloading || cancel.IsCancellationRequested) return;
                UpdateItem.Content = message + " · 取消";
                ToolTipService.SetToolTip(UpdateItem, $"{message}，点击取消下载");
            });
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            var file = await _updates.DownloadAsync(release, folder, choice == ContentDialogResult.Primary, progress, cancel.Token);
            downloading = false;
            UpdateItem.Content = "校验通过";
            var done = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = $"{release.Tag} 已下载并通过校验",
                Content = $"{file}\n\n关闭当前版本后，双击下载的文件启动新版。",
                PrimaryButtonText = "在文件夹中显示", CloseButtonText = "关闭"
            };
            if (await done.ShowQueuedAsync(cancel.Token) == ContentDialogResult.Primary)
            {
                action = "打开下载目录";
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            UpdateItem.Content = $"已取消{action}";
            ToolTipService.SetToolTip(UpdateItem, "检查更新");
            _updateTask = null;
            await Task.Delay(1200);
        }
        catch (Exception ex)
        {
            var error = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot, Title = $"{action}失败",
                Content = ex is OperationCanceledException ? "连接超时，请稍后重试。" : ex.Message,
                PrimaryButtonText = "查看发布页", CloseButtonText = "关闭"
            };
            try
            {
                if (await error.ShowQueuedAsync() == ContentDialogResult.Primary)
                    await Windows.System.Launcher.LaunchUriAsync(new Uri(ReleaseUpdateService.Releases));
            }
            catch (COMException) { /* 窗口已关闭或另一个对话框正在显示。 */ }
        }
        finally
        {
            if (_updateTask == cancel || _updateTask == null)
            {
                _updateTask = null;
                UpdateItem.Content = "检查更新";
                ToolTipService.SetToolTip(UpdateItem, "检查 GitHub 正式版更新");
            }
        }
    }
}
