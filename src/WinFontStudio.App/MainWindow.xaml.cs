using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics;
using WinFontStudio.App.Pages;

namespace WinFontStudio.App;

public sealed partial class MainWindow : Window
{
    private int _themeMode; // 0 = Default, 1 = Light, 2 = Dark

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        try
        {
            AppWindow.Resize(new SizeInt32(1260, 840));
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
        ContentFrame.Navigate(typeof(ReplacePage));
    }

    public void NavigateTo(string tag)
    {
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
        }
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

    private void ThemeToggleButton_Click(object sender, RoutedEventArgs e)
    {
        _themeMode = (_themeMode + 1) % 3;
        RootGrid.RequestedTheme = _themeMode switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        ThemeLabel.Text = _themeMode switch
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
