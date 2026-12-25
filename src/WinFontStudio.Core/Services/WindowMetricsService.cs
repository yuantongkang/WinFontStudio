using System.Runtime.InteropServices;
using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.Services;

/// <summary>
/// noMeiryoUI / DesktopOK-inspired WindowMetrics font manager.
/// Reads and updates all 6 Windows non-client / icon LOGFONT entries via SystemParametersInfoW
/// with immediate WM_SETTINGCHANGE broadcast and one-click Windows 11 defaults restore.
/// </summary>
public sealed class WindowMetricsService
{
    public WindowMetricsSnapshot ReadCurrent()
    {
        int dpi = WindowsInterop.SafeGetSystemDpi();
        if (!OperatingSystem.IsWindows())
        {
            return CreateWindows11Defaults(dpi);
        }

        var ncm = new WindowsInterop.NONCLIENTMETRICSW
        {
            cbSize = Marshal.SizeOf<WindowsInterop.NONCLIENTMETRICSW>()
        };
        if (!WindowsInterop.SystemParametersInfoW(WindowsInterop.SPI_GETNONCLIENTMETRICS, (uint)ncm.cbSize, ref ncm, 0))
        {
            return CreateWindows11Defaults(dpi);
        }

        var iconLf = new WindowsInterop.LOGFONTW();
        WindowsInterop.SystemParametersInfoW(
            WindowsInterop.SPI_GETICONTITLELOGFONT,
            (uint)Marshal.SizeOf<WindowsInterop.LOGFONTW>(),
            ref iconLf,
            0);

        return new WindowMetricsSnapshot
        {
            Dpi = dpi,
            Items = new List<WindowMetricFontItem>
            {
                FromLogFont("CaptionFont", "标题栏字体", "经典窗口标题栏文字", ncm.lfCaptionFont, dpi),
                FromLogFont("IconFont", "桌面图标字体", "桌面与资源管理器图标文字", iconLf, dpi),
                FromLogFont("MenuFont", "菜单字体", "右键菜单与传统菜单栏文字", ncm.lfMenuFont, dpi),
                FromLogFont("MessageFont", "消息框 / 对话框字体", "弹窗、提示框与常规控件文字", ncm.lfMessageFont, dpi),
                FromLogFont("SmCaptionFont", "小标题 / 调色板字体", "工具浮窗小标题文字", ncm.lfSmCaptionFont, dpi),
                FromLogFont("StatusFont", "状态栏 / 提示条字体", "底部状态栏与 Tooltip 文字", ncm.lfStatusFont, dpi)
            }
        };
    }

    public void Apply(WindowMetricsSnapshot snapshot)
    {
        if (!OperatingSystem.IsWindows()) return;

        int dpi = snapshot.Dpi > 0 ? snapshot.Dpi : WindowsInterop.SafeGetSystemDpi();
        var byKey = snapshot.Items.ToDictionary(i => i.Key, StringComparer.OrdinalIgnoreCase);

        var ncm = new WindowsInterop.NONCLIENTMETRICSW
        {
            cbSize = Marshal.SizeOf<WindowsInterop.NONCLIENTMETRICSW>()
        };
        if (!WindowsInterop.SystemParametersInfoW(WindowsInterop.SPI_GETNONCLIENTMETRICS, (uint)ncm.cbSize, ref ncm, 0))
            throw new InvalidOperationException($"读取 NONCLIENTMETRICS 失败 (Win32={Marshal.GetLastWin32Error()})。");

        if (byKey.TryGetValue("CaptionFont", out var cap)) ncm.lfCaptionFont = PatchLogFont(ncm.lfCaptionFont, cap, dpi);
        if (byKey.TryGetValue("MenuFont", out var menu)) ncm.lfMenuFont = PatchLogFont(ncm.lfMenuFont, menu, dpi);
        if (byKey.TryGetValue("MessageFont", out var msg)) ncm.lfMessageFont = PatchLogFont(ncm.lfMessageFont, msg, dpi);
        if (byKey.TryGetValue("SmCaptionFont", out var smCap)) ncm.lfSmCaptionFont = PatchLogFont(ncm.lfSmCaptionFont, smCap, dpi);
        if (byKey.TryGetValue("StatusFont", out var status)) ncm.lfStatusFont = PatchLogFont(ncm.lfStatusFont, status, dpi);

        uint flags = WindowsInterop.SPIF_UPDATEINIFILE | WindowsInterop.SPIF_SENDCHANGE;
        if (!WindowsInterop.SystemParametersInfoW(WindowsInterop.SPI_SETNONCLIENTMETRICS, (uint)ncm.cbSize, ref ncm, flags))
            throw new InvalidOperationException($"写入 NONCLIENTMETRICS 失败 (Win32={Marshal.GetLastWin32Error()})。");

        if (byKey.TryGetValue("IconFont", out var icon))
        {
            var iconLf = new WindowsInterop.LOGFONTW();
            WindowsInterop.SystemParametersInfoW(
                WindowsInterop.SPI_GETICONTITLELOGFONT,
                (uint)Marshal.SizeOf<WindowsInterop.LOGFONTW>(),
                ref iconLf,
                0);
            iconLf = PatchLogFont(iconLf, icon, dpi);
            if (!WindowsInterop.SystemParametersInfoW(
                WindowsInterop.SPI_SETICONTITLELOGFONT,
                (uint)Marshal.SizeOf<WindowsInterop.LOGFONTW>(),
                ref iconLf,
                flags))
            {
                throw new InvalidOperationException($"写入 IconTitleLogFont 失败 (Win32={Marshal.GetLastWin32Error()})。");
            }
        }

        WindowsInterop.BroadcastSettingsChanged();
    }

    public void ApplyUniformFont(string fontFamily, int sizePt = 9, int weight = 400)
    {
        var snap = ReadCurrent();
        foreach (var item in snap.Items)
        {
            item.FontFamily = fontFamily;
            item.FontSizePt = sizePt;
            item.FontWeight = weight;
            item.IsItalic = false;
        }
        Apply(snap);
    }

    public static WindowMetricsSnapshot CreateWindows11Defaults(int dpi = 96, string zhDefaultFamily = "Microsoft YaHei UI") => new()
    {
        Dpi = dpi,
        Items = new List<WindowMetricFontItem>
        {
            new() { Key = "CaptionFont", Label = "标题栏字体", Description = "经典窗口标题栏文字", FontFamily = zhDefaultFamily, FontSizePt = 9, FontWeight = 400 },
            new() { Key = "IconFont", Label = "桌面图标字体", Description = "桌面与资源管理器图标文字", FontFamily = zhDefaultFamily, FontSizePt = 9, FontWeight = 400 },
            new() { Key = "MenuFont", Label = "菜单字体", Description = "右键菜单与传统菜单栏文字", FontFamily = zhDefaultFamily, FontSizePt = 9, FontWeight = 400 },
            new() { Key = "MessageFont", Label = "消息框 / 对话框字体", Description = "弹窗、提示框与常规控件文字", FontFamily = zhDefaultFamily, FontSizePt = 9, FontWeight = 400 },
            new() { Key = "SmCaptionFont", Label = "小标题 / 调色板字体", Description = "工具浮窗小标题文字", FontFamily = zhDefaultFamily, FontSizePt = 9, FontWeight = 400 },
            new() { Key = "StatusFont", Label = "状态栏 / 提示条字体", Description = "底部状态栏与 Tooltip 文字", FontFamily = zhDefaultFamily, FontSizePt = 9, FontWeight = 400 }
        }
    };

    private static WindowMetricFontItem FromLogFont(string key, string label, string desc, WindowsInterop.LOGFONTW lf, int dpi)
    {
        int pt = lf.lfHeight == 0 ? 9 : Math.Clamp((int)Math.Round(Math.Abs(lf.lfHeight) * 72.0 / dpi), 6, 36);
        return new WindowMetricFontItem
        {
            Key = key,
            Label = label,
            Description = desc,
            FontFamily = string.IsNullOrWhiteSpace(lf.lfFaceName) ? "Microsoft YaHei UI" : lf.lfFaceName,
            FontSizePt = pt,
            FontWeight = lf.lfWeight <= 0 ? 400 : lf.lfWeight,
            IsItalic = lf.lfItalic != 0,
            CharSet = lf.lfCharSet
        };
    }

    private static WindowsInterop.LOGFONTW PatchLogFont(WindowsInterop.LOGFONTW existing, WindowMetricFontItem item, int dpi)
    {
        existing.lfFaceName = item.FontFamily.Length > 31 ? item.FontFamily[..31] : item.FontFamily;
        existing.lfHeight = -(int)Math.Round(Math.Clamp(item.FontSizePt, 6, 36) * dpi / 72.0);
        existing.lfWeight = Math.Clamp(item.FontWeight, 100, 900);
        existing.lfItalic = (byte)(item.IsItalic ? 1 : 0);
        existing.lfCharSet = 1; // DEFAULT_CHARSET
        existing.lfQuality = 5; // CLEARTYPE_QUALITY
        return existing;
    }
}
