using Microsoft.UI.Xaml.Controls;

namespace WinFontStudio.App.Helpers;

internal static class PageFeedback
{
    // WinUI allows only one ContentDialog per window. An update check can finish during a confirmation.
    private static readonly SemaphoreSlim DialogSlot = new(1, 1);

    public static async Task<ContentDialogResult> ShowQueuedAsync(this ContentDialog dialog, CancellationToken ct = default)
    {
        await DialogSlot.WaitAsync(ct);
        try
        {
            ct.ThrowIfCancellationRequested();
            return await dialog.ShowAsync();
        }
        finally { DialogSlot.Release(); }
    }

    public static void ShowStatus(this InfoBar bar, InfoBarSeverity severity, string title, string message = "")
    {
        bar.Severity = severity;
        bar.Title = title;
        bar.Message = message;
        bar.IsClosable = true;
        bar.IsOpen = true;
    }

    public static void ShowBusy(this InfoBar bar, string title, string message = "")
    {
        bar.ShowStatus(InfoBarSeverity.Informational, title, message);
        bar.IsClosable = false;
    }

    public static async Task RunAsync(this InfoBar bar, Control controls, string action, Func<Task> work)
    {
        if (!controls.IsEnabled) return;
        controls.IsEnabled = false;
        App.MainWindowInstance?.SetOperationBusy(true);
        bar.ShowBusy($"正在{action}…");
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            bar.ShowStatus(InfoBarSeverity.Error, $"{action}失败", ex.Message);
        }
        finally
        {
            if (!bar.IsClosable) bar.IsOpen = false;
            controls.IsEnabled = true;
            App.MainWindowInstance?.SetOperationBusy(false);
        }
    }

    public static async Task ConfirmRestartAsync(this InfoBar bar, Control controls, Action restart, string? recoveryInstructions = null)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = bar.XamlRoot,
            Title = recoveryInstructions == null ? "立即重启电脑？" : "重启到 Windows 恢复环境？",
            Content = "请先保存工作。确认后，Windows 将在 5 秒后强制关闭应用并重启。" + recoveryInstructions,
            PrimaryButtonText = "立即重启",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowQueuedAsync() != ContentDialogResult.Primary) return;
        await bar.RunAsync(controls, "请求重启", async () =>
        {
            await Task.Run(restart);
            bar.ShowStatus(InfoBarSeverity.Informational, "已请求重启");
        });
    }
}
