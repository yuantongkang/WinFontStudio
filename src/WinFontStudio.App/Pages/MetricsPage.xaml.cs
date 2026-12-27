using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using WinFontStudio.App.Helpers;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.Services;

namespace WinFontStudio.App.Pages;

public sealed partial class MetricsPage : Page
{
    private readonly WindowMetricsService _service = new();
    private readonly RegistryFontService _registry = new();
    private WindowMetricsSnapshot _snapshot = new();
    private bool _binding;
    private bool _hasEdits;
    private (string Font, double Size, int WeightIndex) _uniformValues;
    private readonly List<(WindowMetricFontItem Item, ComboBox FontBox, NumberBox SizeBox, ComboBox WeightBox)> _rowEditors = new();

    public MetricsPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required;
        PageScroll.SizeChanged += (_, e) => PageContent.Width = Math.Max(0, Math.Min(e.NewSize.Width, 980));
        UniformFontBox.RegisterPropertyChangedCallback(ComboBox.TextProperty, (_, _) => MarkEdited());
        UniformSizeBox.RegisterPropertyChangedCallback(NumberBox.TextProperty, (_, _) => MarkEdited());
        UniformWeightBox.SelectionChanged += (_, _) => MarkEdited();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        if (!_hasEdits) Reload(false);
    }

    private string[] LoadAvailableFonts()
    {
        var set = new HashSet<string>(_snapshot.Items.Select(item => item.FontFamily), StringComparer.OrdinalIgnoreCase);
        foreach (var regName in _registry.ReadInstalledFontRegistryValues().Keys)
        {
            string clean = regName.Replace(" (TrueType)", "").Replace(" (OpenType)", "").Trim();
            if (!string.IsNullOrWhiteSpace(clean) && !clean.Contains('&'))
            {
                set.Add(clean);
            }
        }

        string[] families = set.Order(StringComparer.OrdinalIgnoreCase).ToArray();
        UniformFontBox.ItemsSource = families;
        var first = _snapshot.Items.FirstOrDefault();
        UniformFontBox.SelectedItem = first?.FontFamily;
        UniformFontBox.Text = first?.FontFamily ?? "";
        UniformSizeBox.Value = first?.FontSizePt ?? 9;
        UniformWeightBox.SelectedItem = UniformWeightBox.Items.OfType<ComboBoxItem>()
            .FirstOrDefault(item => item.Tag?.ToString() == first?.FontWeight.ToString()) ?? UniformWeightBox.Items[1];
        return families;
    }

    private void LoadCurrentMetrics()
    {
        _binding = true;
        try
        {
            _snapshot = _service.ReadCurrent();
            RebuildRowEditors(LoadAvailableFonts());
            _uniformValues = (UniformFontBox.Text, UniformSizeBox.Value, UniformWeightBox.SelectedIndex);
        }
        finally { _binding = false; }
        MarkEdited();
    }

    private void RebuildRowEditors(string[] families)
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
                ItemsSource = families,
                Text = item.FontFamily,
                SelectedItem = families.First(f => f.Equals(item.FontFamily, StringComparison.OrdinalIgnoreCase)),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(fontBox, 1);

            var sizeBox = new NumberBox
            {
                Value = item.FontSizePt,
                Minimum = 6,
                Maximum = 36,
                ValidationMode = NumberBoxValidationMode.Disabled,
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
            if (!weights.Contains(item.FontWeight))
            {
                selIdx = weightBox.Items.Count;
                weightBox.Items.Add(new ComboBoxItem { Content = $"当前 {item.FontWeight}", Tag = item.FontWeight });
            }
            weightBox.SelectedIndex = selIdx;
            Grid.SetColumn(weightBox, 3);

            AutomationProperties.SetName(fontBox, item.Label);
            AutomationProperties.SetName(sizeBox, $"{item.Label}字号（pt）");
            AutomationProperties.SetName(weightBox, $"{item.Label}字重");
            var preview = new TextBlock
            {
                Text = "文件 Aa 123",
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = item.FontSizePt * 96.0 / 72,
                FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)item.FontWeight },
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            TryApplyPreviewFont(preview, item.FontFamily);
            Grid.SetColumn(preview, 4);

            fontBox.RegisterPropertyChangedCallback(ComboBox.TextProperty, (_, _) =>
            {
                TryApplyPreviewFont(preview, fontBox.Text);
                MarkEdited();
            });
            weightBox.SelectionChanged += (_, _) =>
            {
                MarkEdited();
                if (weightBox.SelectedItem is ComboBoxItem { Tag: int weight })
                    preview.FontWeight = new Windows.UI.Text.FontWeight { Weight = (ushort)weight };
            };
            sizeBox.RegisterPropertyChangedCallback(NumberBox.TextProperty, (_, _) => MarkEdited());
            sizeBox.ValueChanged += (_, args) =>
            {
                if (args.NewValue is >= 6 and <= 36) preview.FontSize = args.NewValue * 96.0 / 72;
            };

            grid.Children.Add(labelStack);
            grid.Children.Add(fontBox);
            grid.Children.Add(sizeBox);
            grid.Children.Add(weightBox);
            grid.Children.Add(preview);

            card.Child = grid;
            MetricsRowsHost.Children.Add(card);
            _rowEditors.Add((item, fontBox, sizeBox, weightBox));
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

    private void MarkEdited()
    {
        if (_binding || _rowEditors.Count == 0) return;
        int count = _rowEditors.Count(row => row.FontBox.Text?.Trim() != row.Item.FontFamily
            || !double.TryParse(row.SizeBox.Text, out double size) || size != row.Item.FontSizePt
            || row.WeightBox.SelectedItem is ComboBoxItem { Tag: int w } && w != row.Item.FontWeight);
        bool uniformChanged = UniformFontBox.Text != _uniformValues.Font
            || !double.TryParse(UniformSizeBox.Text, out double uniformSize) || uniformSize != _uniformValues.Size
            || UniformWeightBox.SelectedIndex != _uniformValues.WeightIndex;
        _hasEdits = count > 0 || uniformChanged;
        ApplyChangesButton.IsEnabled = count > 0;
        DpiHintText.Text = count > 0 ? $"{count} 项未应用" : $"{_snapshot.Dpi} DPI · {Math.Round(_snapshot.Dpi / 96.0 * 100)}%";
        ReloadButton.Content = _hasEdits ? "放弃修改" : "重新读取";
        ApplyUniformButton.Content = count > 0 ? "覆盖全部 6 项" : "应用到全部 6 项";
        UniformTitle.Text = uniformChanged ? "统一设置 · 未应用" : "统一设置";
        MetricsBanner.IsOpen = false;
    }

    private bool TryReadFont(string label, ComboBox fontBox, NumberBox sizeBox, out string family, out int size)
    {
        family = fontBox.Text?.Trim() ?? "";
        size = 0;
        if (family.Length is 0 or > 31 || family.Any(char.IsControl))
        {
            MetricsBanner.ShowStatus(InfoBarSeverity.Warning, label, "字体名应为 1 至 31 个字符。");
            fontBox.Focus(FocusState.Programmatic);
            return false;
        }
        if (!double.TryParse(sizeBox.Text, out double value) || !double.IsFinite(value)
            || value is < 6 or > 36 || value != Math.Truncate(value))
        {
            MetricsBanner.ShowStatus(InfoBarSeverity.Warning, label, "字号应为 6 至 36 之间的整数。");
            sizeBox.Focus(FocusState.Programmatic);
            return false;
        }
        size = (int)value;
        return true;
    }

    private async void ApplyUniform_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadFont("统一设置", UniformFontBox, UniformSizeBox, out var family, out int size)) return;
        if (UniformWeightBox.SelectedItem is not ComboBoxItem selected || !int.TryParse(selected.Tag?.ToString(), out int weight)) return;
        var expected = WindowMetricsService.CreateWindows11Defaults(_snapshot.Dpi, family);
        foreach (var item in expected.Items)
        {
            item.FontSizePt = size;
            item.FontWeight = weight;
        }
        await ApplyAsync(expected, () => _service.ApplyUniformFont(family, size, weight));
    }

    private async void ApplyIndividual_Click(object sender, RoutedEventArgs e)
    {
        var changes = new WindowMetricsSnapshot { Dpi = _snapshot.Dpi };
        foreach (var (item, fontBox, sizeBox, weightBox) in _rowEditors)
        {
            if (!TryReadFont(item.Label, fontBox, sizeBox, out var family, out int size)) return;
            int weight = weightBox.SelectedItem is ComboBoxItem { Tag: int w } ? w : item.FontWeight;
            if (family == item.FontFamily && size == item.FontSizePt && weight == item.FontWeight) continue;
            changes.Items.Add(new WindowMetricFontItem
            {
                Key = item.Key, Label = item.Label, FontFamily = family, FontSizePt = size, FontWeight = weight,
                IsItalic = item.IsItalic, CharSet = family == item.FontFamily ? item.CharSet : (byte)1
            });
        }
        if (changes.Items.Count == 0)
        {
            MetricsBanner.ShowStatus(InfoBarSeverity.Informational, "没有需要应用的修改");
            return;
        }
        await ApplyAsync(changes, () => _service.Apply(changes));
    }

    private async void RestoreDefaultMetrics_Click(object sender, RoutedEventArgs e)
    {
        var defaults = WindowMetricsService.CreateWindows11Defaults(_snapshot.Dpi);
        await ApplyAsync(defaults, () => _service.Apply(defaults));
    }

    private async Task ApplyAsync(WindowMetricsSnapshot requested, Action apply)
    {
        await MetricsBanner.RunAsync(PageScroll, "应用界面字体", async () =>
        {
            try { await Task.Run(apply); }
            catch (Exception ex)
            {
                MetricsBanner.ShowStatus(InfoBarSeverity.Error, "界面字体未能全部应用", $"请重新读取系统设置。\n{ex.Message}");
                return;
            }
            try { LoadCurrentMetrics(); }
            catch (Exception ex)
            {
                MetricsBanner.ShowStatus(InfoBarSeverity.Warning, "已写入，无法核对结果", ex.Message);
                return;
            }
            var different = requested.Items.Where(wanted => !_snapshot.Items.Any(actual =>
                actual.Key == wanted.Key && actual.FontFamily.Equals(wanted.FontFamily, StringComparison.OrdinalIgnoreCase) &&
                actual.FontSizePt == wanted.FontSizePt && actual.FontWeight == wanted.FontWeight && actual.IsItalic == wanted.IsItalic))
                .Select(i => i.Label).ToList();
            if (different.Count > 0)
                MetricsBanner.ShowStatus(InfoBarSeverity.Warning, "部分设置未生效", $"已按系统记录刷新{string.Join("、", different)}。");
            else
                MetricsBanner.ShowStatus(InfoBarSeverity.Success, $"已应用 {requested.Items.Count} 项设置", "部分窗口需要重新打开。");
        });
    }

    private void ReloadMetrics_Click(object sender, RoutedEventArgs e) => Reload(true);

    private void Reload(bool notify)
    {
        try
        {
            LoadCurrentMetrics();
            if (notify) MetricsBanner.ShowStatus(InfoBarSeverity.Informational, "已读取当前界面字体");
        }
        catch (Exception ex)
        {
            ApplyChangesButton.IsEnabled = false;
            MetricsBanner.ShowStatus(InfoBarSeverity.Error, "无法读取界面字体", ex.Message);
        }
    }
}
