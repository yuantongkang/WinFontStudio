using System.Diagnostics;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WinFontStudio.Core.Models;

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

    public static Task RunWithProgressAsync(this InfoBar bar, Control controls, ProgressBar meter, string action,
        Func<FontOperationProgress, Task> work, Action<OperationProgress>? onUpdate = null)
    {
        return bar.RunAsync(controls, action, async () =>
        {
            var elapsed = Stopwatch.StartNew();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            var window = App.MainWindowInstance?.AppWindow;
            string stage = bar.Title;
            bool closeRequested = false;
            meter.Value = 0;
            meter.IsIndeterminate = true;
            meter.Visibility = Visibility.Visible;
            using var progress = new FontOperationProgress();

            void ShowTime()
            {
                if (bar.IsClosable || progress.Token.IsCancellationRequested) return;
                string time = elapsed.Elapsed.TotalSeconds < 3 ? "" : $" · 已用 {(int)elapsed.Elapsed.TotalSeconds} 秒";
                string hint = closeRequested ? " · 写入完成后可关闭" : progress.HasStartedWriting ? " · 请勿关闭" : "";
                bar.Title = stage + time + hint;
            }

            void Update(object? sender, OperationProgress value)
            {
                if (bar.IsClosable || progress.Token.IsCancellationRequested) return;
                meter.Value = Math.Clamp(value.Percent, meter.Value, 100);
                meter.IsIndeterminate = meter.Value == 0;
                stage = meter.IsIndeterminate ? value.Stage : $"{value.Stage} · {meter.Value:0}%";
                bar.Message = value.Message;
                ShowTime();
                onUpdate?.Invoke(value);
            }

            void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
            {
                // Claim cancellation before the worker can switch from staging to writing.
                if (progress.TryCancel() || !progress.HasStartedWriting) return;
                args.Cancel = true;
                closeRequested = true;
                ShowTime();
            }

            void OnTick(object? sender, object args) => ShowTime();
            progress.ProgressChanged += Update;
            timer.Tick += OnTick;
            if (window != null) window.Closing += OnClosing;
            timer.Start();
            try { await work(progress); }
            finally
            {
                progress.ProgressChanged -= Update;
                timer.Stop();
                timer.Tick -= OnTick;
                if (window != null) window.Closing -= OnClosing;
                meter.Visibility = Visibility.Collapsed;
                meter.IsIndeterminate = false;
            }
        });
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
