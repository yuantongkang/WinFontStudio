using Microsoft.Win32;
using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.Services;

/// <summary>
/// MacType-inspired Windows font rendering & ClearType / DirectWrite tuning service.
/// Adjusts GDI ClearType parameters, Avalon/DirectWrite contrast & gamma, and detects MacType presence.
/// </summary>
public sealed class RenderingTuningService
{
    public RenderingSettingsSnapshot ReadCurrent()
    {
        var snap = new RenderingSettingsSnapshot();
        if (!OperatingSystem.IsWindows()) return snap;

        static int ReadSetting(uint action, string name)
        {
            uint value = 0;
            if (!WindowsInterop.SystemParametersInfoW(action, 0, ref value, 0))
                throw new InvalidOperationException($"无法读取{name}（Win32={System.Runtime.InteropServices.Marshal.GetLastWin32Error()}）。");
            return (int)value;
        }

        snap.FontSmoothingEnabled = ReadSetting(WindowsInterop.SPI_GETFONTSMOOTHING, "字体平滑状态") != 0;
        snap.FontSmoothingType = ReadSetting(WindowsInterop.SPI_GETFONTSMOOTHINGTYPE, "平滑模式");
        snap.FontSmoothingOrientation = ReadSetting(WindowsInterop.SPI_GETFONTSMOOTHINGORIENTATION, "子像素排列");
        snap.FontSmoothingGamma = ReadSetting(WindowsInterop.SPI_GETFONTSMOOTHINGCONTRAST, "Gamma");
        using var display1 = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Avalon.Graphics\DISPLAY1");
        if (display1 != null)
        {
            snap.ClearTypeLevel = Convert.ToInt32(display1.GetValue("ClearTypeLevel", 100));
            snap.EnhancedContrastLevel = Convert.ToInt32(display1.GetValue("EnhancedContrastLevel", 50));
        }

        DetectMacType(snap);
        return snap;
    }

    public void Apply(RenderingSettingsSnapshot settings)
    {
        if (!OperatingSystem.IsWindows()) return;

        bool changed = false;
        void Set(uint action, uint param, int value)
        {
            if (!WindowsInterop.SystemParametersInfoW(action, param, new IntPtr(value), WindowsInterop.SPIF_UPDATEINIFILE))
                throw new InvalidOperationException($"写入渲染参数 0x{action:X} 失败 (Win32={System.Runtime.InteropServices.Marshal.GetLastWin32Error()})。");
            changed = true;
        }
        try
        {
            Set(WindowsInterop.SPI_SETFONTSMOOTHING, settings.FontSmoothingEnabled ? 1u : 0u, 0);
            Set(WindowsInterop.SPI_SETFONTSMOOTHINGTYPE, 0, Math.Clamp(settings.FontSmoothingType, 1, 2));
            Set(WindowsInterop.SPI_SETFONTSMOOTHINGORIENTATION, 0, Math.Clamp(settings.FontSmoothingOrientation, 0, 1));
            Set(WindowsInterop.SPI_SETFONTSMOOTHINGCONTRAST, 0, Math.Clamp(settings.FontSmoothingGamma, 1000, 2200));
            ApplyDisplaySettings(settings);
        }
        finally
        {
            if (changed) WindowsInterop.BroadcastSettingsChanged();
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void ApplyDisplaySettings(RenderingSettingsSnapshot settings)
    {
        using var graphics = Registry.CurrentUser.CreateSubKey(@"SOFTWARE\Microsoft\Avalon.Graphics")
            ?? throw new InvalidOperationException("无法打开当前用户的字体渲染设置。");
        foreach (string display in DisplayKeys(graphics.GetSubKeyNames()))
        {
            using var key = graphics.CreateSubKey(display) ?? throw new InvalidOperationException($"无法更新 {display} 的字体渲染设置。");
            key.SetValue("ClearTypeLevel", Math.Clamp(settings.ClearTypeLevel, 0, 100), RegistryValueKind.DWord);
            key.SetValue("EnhancedContrastLevel", Math.Clamp(settings.EnhancedContrastLevel, 0, 100), RegistryValueKind.DWord);
            key.SetValue("GammaLevel", Math.Clamp(settings.FontSmoothingGamma, 1000, 2200), RegistryValueKind.DWord);
            key.SetValue("PixelStructure", Math.Clamp(settings.FontSmoothingOrientation, 0, 1) == 1 ? 1 : 2, RegistryValueKind.DWord);
        }
    }

    internal static IEnumerable<string> DisplayKeys(IEnumerable<string> names) => names
        .Where(n => n.StartsWith("DISPLAY", StringComparison.OrdinalIgnoreCase) && n.Length > 7 && n[7..].All(char.IsAsciiDigit))
        .Prepend("DISPLAY1").Distinct(StringComparer.OrdinalIgnoreCase);

    public static RenderingSettingsSnapshot CreatePresetCrispMacLike() => new()
    {
        FontSmoothingEnabled = true,
        FontSmoothingType = 2,
        FontSmoothingOrientation = 1,
        FontSmoothingGamma = 1800,
        ClearTypeLevel = 100,
        EnhancedContrastLevel = 80
    };

    public static RenderingSettingsSnapshot CreatePresetWindowsDefault() => new()
    {
        FontSmoothingEnabled = true,
        FontSmoothingType = 2,
        FontSmoothingOrientation = 1,
        FontSmoothingGamma = 1200,
        ClearTypeLevel = 100,
        EnhancedContrastLevel = 50
    };

    private static void DetectMacType(RenderingSettingsSnapshot snap)
    {
        string[] paths =
        {
            @"C:\Program Files\MacType\MacType.exe",
            @"C:\Program Files (x86)\MacType\MacType.exe"
        };
        foreach (string p in paths)
        {
            if (File.Exists(p))
            {
                snap.MacTypeDetected = true;
                snap.MacTypeInstallPath = Path.GetDirectoryName(p);
                snap.MacTypeServiceStatus = "检测到已安装 MacType";
                return;
            }
        }
        snap.MacTypeDetected = false;
        snap.MacTypeServiceStatus = "使用 Windows 自带的 ClearType / DirectWrite 渲染";
    }
}
