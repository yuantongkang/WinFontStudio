using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using WinFontStudio.App.Pages;

namespace WinFontStudio.App;

public sealed partial class MainWindow : Window
{
    private const double InitialWidthDip = 1260;
    private const double InitialHeightDip = 840;
    private const double InitialMarginDip = 16;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    private int _themeMode; // 0 = Default, 1 = Light, 2 = Dark

    public MainWindow()
    {
        InitializeComponent();
        Closed += (_, _) => _updateTask?.Cancel();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        ApplyInitialWindowBounds();

        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "WinFontStudio.ico");
            if (File.Exists(iconPath))
            {
                AppWindow.SetIcon(iconPath);
                AppTitleBar.IconSource = new ImageIconSource
                {
                    ImageSource = new BitmapImage(new Uri(iconPath))
                };
            }
        }
        catch { /* ignore if unsupported */ }

        NavView.SelectedItem = NavView.MenuItems[0];
        NavigateTo("replace");
    }

    private void ApplyInitialWindowBounds()
    {
        try
        {
            IntPtr hwnd = Win32Interop.GetWindowFromWindowId(AppWindow.Id);
            uint dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 96;
            if (dpi == 0) dpi = 96;

            double scale = dpi / 96.0;
            RectInt32 workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            int margin = (int)Math.Round(InitialMarginDip * scale);

            int maxWidth = Math.Max(1, workArea.Width - margin * 2);
            int maxHeight = Math.Max(1, workArea.Height - margin * 2);
            int width = Math.Min((int)Math.Round(InitialWidthDip * scale), maxWidth);
            int height = Math.Min((int)Math.Round(InitialHeightDip * scale), maxHeight);

            AppWindow.Resize(new SizeInt32(width, height));
            AppWindow.Move(new PointInt32(
                workArea.X + (workArea.Width - width) / 2,
                workArea.Y + (workArea.Height - height) / 2));
        }
        catch
        {
            try { AppWindow.Resize(new SizeInt32((int)InitialWidthDip, (int)InitialHeightDip)); }
            catch { /* ignore if unsupported */ }
        }
    }

    public void NavigateTo(string tag)
    {
        var item = NavigationItems().FirstOrDefault(i => i.Tag as string == tag);
        if (item is not { IsEnabled: true }) return;
        if (item != null && !ReferenceEquals(NavView.SelectedItem, item)) NavView.SelectedItem = item;
        var pageType = tag switch
        {
            "replace" => typeof(ReplacePage),
            "targets" => typeof(TargetsPage),
            "metrics" => typeof(MetricsPage),
            "rendering" => typeof(RenderingPage),
            "backup" => typeof(BackupPage),
            "verify" => typeof(VerifySettingsPage),
            _ => typeof(ReplacePage)
        };

        if (ContentFrame.CurrentSourcePageType != pageType)
        {
            ContentFrame.Navigate(pageType);
            ContentFrame.BackStack.Clear();
        }
    }

    private IEnumerable<NavigationViewItem> NavigationItems() => NavView.MenuItems.Concat(NavView.FooterMenuItems)
        .OfType<NavigationViewItem>().Where(i => i.SelectsOnInvoked);

    internal void SetOperationBusy(bool busy)
    {
        foreach (var item in NavigationItems()) item.IsEnabled = !busy;
        UpdateItem.IsEnabled = !busy || _updateTask != null;
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is string tag)
        {
            NavigateTo(tag);
        }
    }

    private void AppTitleBar_PaneToggleRequested(TitleBar sender, object args)
    {
        NavView.IsPaneOpen = !NavView.IsPaneOpen;
    }

    private async void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        switch (args.InvokedItemContainer?.Tag as string)
        {
            case "theme": ToggleTheme(); break;
            case "update": await CheckUpdatesAsync(); break;
        }
    }

    private void ToggleTheme()
    {
        _themeMode = (_themeMode + 1) % 3;
        RootGrid.RequestedTheme = _themeMode switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        ThemeToggleButton.Content = _themeMode switch
        {
            1 => "浅色",
            2 => "深色",
            _ => "跟随系统"
        };
        ThemeIcon.Glyph = _themeMode switch
        {
            1 => "\uE706",
            2 => "\uE708",
            _ => "\uE793"
        };
    }
}
