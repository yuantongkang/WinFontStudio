using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinFontStudio.App.Helpers;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.Services;

namespace WinFontStudio.App.Pages;

public sealed partial class MetricsPage : Page
{
    private readonly WindowMetricsService _service = new();
    private readonly RegistryFontService _registry = new();
    private WindowMetricsSnapshot _snapshot = new();
    private readonly List<string> _availableFamilies = new();
    private readonly List<(WindowMetricFontItem Item, ComboBox FontBox, NumberBox SizeBox, ComboBox WeightBox, TextBlock Preview)> _rowEditors = new();

    public MetricsPage()
    {
        InitializeComponent();
        LoadAvailableFonts();
        LoadCurrentMetrics();
    }

    private void LoadAvailableFonts()
    {
        _availableFamilies.Clear();
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "OPPO Sans 4.0",
            "HarmonyOS Sans SC",
            "MiSans",
            "Microsoft YaHei UI",
            "Segoe UI",
            "Segoe UI Variable Text",
            "DengXian",
            "SimSun",
            "Tahoma"
        };

        if (AppState.Current.PrimarySourceFont != null)
        {
            set.Add(AppState.Current.PrimarySourceFont.FamilyName);
        }

        foreach (var regName in _registry.ReadInstalledFontRegistryValues().Keys)
        {
            string clean = regName.Replace(" (TrueType)", "").Replace(" (OpenType)", "").Trim();
            if (!string.IsNullOrWhiteSpace(clean) && !clean.Contains('&'))
            {
                set.Add(clean);
            }
        }

        _availableFamilies.AddRange(set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));
        UniformFontBox.ItemsSource = _availableFamilies;
        UniformFontBox.Text = AppState.Current.PrimarySourceFont?.FamilyName ?? "Microsoft YaHei UI";
    }

    private void LoadCurrentMetrics()
    {
        _snapshot = _service.ReadCurrent();
        DpiHintText.Text = $"当前系统 DPI：{_snapshot.Dpi}（{Math.Round(_snapshot.Dpi / 96.0 * 100)}%）";
        RebuildRowEditors();
    }

    private void RebuildRowEditors()
    {
        MetricsRowsHost.Children.Clear();
        _rowEditors.Clear();

        foreach (var item in _snapshot.Items)
        {
            var card = new Border
            {
                Style = (Style)Application.Current.Resources["SubCardStyle"]
            };

            var grid = new Grid { ColumnSpacing = 12 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(175) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(105) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(115) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });

            var labelStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            labelStack.Children.Add(new TextBlock { Text = item.Label, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
            labelStack.Children.Add(new TextBlock
            {
                Text = item.Description,
                FontSize = 11,
                Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
            });
            Grid.SetColumn(labelStack, 0);

            var fontBox = new ComboBox
            {
                IsEditable = true,
                ItemsSource = _availableFamilies,
                Text = item.FontFamily,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(fontBox, 1);

            var sizeBox = new NumberBox
            {
                Value = item.FontSizePt,
                Minimum = 6,
                Maximum = 24,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Inline,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(sizeBox, 2);

            var weightBox = new ComboBox
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center
            };
            int[] weights = { 300, 400, 500, 600, 700 };
            string[] labels = { "细体 300", "常规 400", "中等 500", "半粗 600", "粗体 700" };
            int selIdx = 1;
            for (int i = 0; i < weights.Length; i++)
            {
                weightBox.Items.Add(new ComboBoxItem { Content = labels[i], Tag = weights[i] });
                if (Math.Abs(weights[i] - item.FontWeight) < Math.Abs(weights[selIdx] - item.FontWeight))
                    selIdx = i;
            }
            weightBox.SelectedIndex = selIdx;
            Grid.SetColumn(weightBox, 3);

            var preview = new TextBlock
            {
                Text = "窗口示例 Aa 123",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = Math.Clamp(item.FontSizePt * 1.33, 10, 22),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            TryApplyPreviewFont(preview, item.FontFamily);
            Grid.SetColumn(preview, 4);

            fontBox.TextSubmitted += (_, _) => TryApplyPreviewFont(preview, fontBox.Text);
            fontBox.SelectionChanged += (_, _) =>
            {
                if (fontBox.SelectedItem is string s) TryApplyPreviewFont(preview, s);
            };
            sizeBox.ValueChanged += (_, args) =>
            {
                if (!double.IsNaN(args.NewValue)) preview.FontSize = Math.Clamp(args.NewValue * 1.33, 10, 22);
            };

            grid.Children.Add(labelStack);
            grid.Children.Add(fontBox);
            grid.Children.Add(sizeBox);
            grid.Children.Add(weightBox);
            grid.Children.Add(preview);

            card.Child = grid;
            MetricsRowsHost.Children.Add(card);
            _rowEditors.Add((item, fontBox, sizeBox, weightBox, preview));
        }
    }

    private static void TryApplyPreviewFont(TextBlock tb, string familyName)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(familyName))
                tb.FontFamily = new FontFamily(familyName);
        }
        catch { /* ignore invalid family */ }
    }

    private void ApplyUniform_Click(object sender, RoutedEventArgs e)
    {
        string family = UniformFontBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(family)) return;
        int pt = double.IsNaN(UniformSizeBox.Value) ? 9 : (int)Math.Round(UniformSizeBox.Value);
        int weight = UniformWeightBox.SelectedItem is ComboBoxItem cbi && int.TryParse(cbi.Tag?.ToString(), out int w) ? w : 400;

        try
        {
            _service.ApplyUniformFont(family, pt, weight);
            LoadCurrentMetrics();
            ShowBanner(InfoBarSeverity.Success, "已统一应用界面字体", $"全部 6 项 WindowMetrics 已切换为 {family} {pt}pt (字重 {weight}) 并广播生效。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "应用失败", ex.Message);
        }
    }

    private void ApplyIndividual_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            foreach (var (item, fontBox, sizeBox, weightBox, _) in _rowEditors)
            {
                item.FontFamily = string.IsNullOrWhiteSpace(fontBox.Text) ? "Microsoft YaHei UI" : fontBox.Text.Trim();
                item.FontSizePt = double.IsNaN(sizeBox.Value) ? 9 : (int)Math.Round(sizeBox.Value);
                item.FontWeight = weightBox.SelectedItem is ComboBoxItem cbi && cbi.Tag is int w ? w : 400;
            }
            _service.Apply(_snapshot);
            ShowBanner(InfoBarSeverity.Success, "分项微调已生效", "已写入 NONCLIENTMETRICS / IconTitleLogFont 并通知所有窗口刷新（部分应用重新打开后生效）。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "应用失败", ex.Message);
        }
    }

    private void RestoreDefaultMetrics_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var def = WindowMetricsService.CreateWindows11Defaults(_snapshot.Dpi, "Microsoft YaHei UI");
            _service.Apply(def);
            LoadCurrentMetrics();
            ShowBanner(InfoBarSeverity.Success, "已恢复 Windows 11 默认界面字体", "全部 6 项指标已恢复为 Microsoft YaHei UI 9pt。");
        }
        catch (Exception ex)
        {
            ShowBanner(InfoBarSeverity.Error, "恢复失败", ex.Message);
        }
    }

    private void ReloadMetrics_Click(object sender, RoutedEventArgs e)
    {
        LoadAvailableFonts();
        LoadCurrentMetrics();
        ShowBanner(InfoBarSeverity.Informational, "已刷新", "已重新读取当前 Windows Metrics 字体设置。");
    }

    private void ShowBanner(InfoBarSeverity severity, string title, string msg)
    {
        MetricsBanner.Severity = severity;
        MetricsBanner.Title = title;
        MetricsBanner.Message = msg;
        MetricsBanner.IsOpen = true;
    }
}
