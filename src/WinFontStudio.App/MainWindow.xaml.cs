using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using WinFontStudio.App.Pages;

namespace WinFontStudio.App;

public sealed partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);

        try
        {
            AppWindow.Resize(new SizeInt32(1240, 820));
        }
        catch { /* ignore on constrained environments */ }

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
}
