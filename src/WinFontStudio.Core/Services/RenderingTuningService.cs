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

        uint enabled = 1;
        if (WindowsInterop.SystemParametersInfoW(WindowsInterop.SPI_GETFONTSMOOTHING, 0, ref enabled, 0))
            snap.FontSmoothingEnabled = enabled != 0;

        uint type = 2;
        if (WindowsInterop.SystemParametersInfoW(WindowsInterop.SPI_GETFONTSMOOTHINGTYPE, 0, ref type, 0))
            snap.FontSmoothingType = (int)type;

        uint orient = 1;
        if (WindowsInterop.SystemParametersInfoW(WindowsInterop.SPI_GETFONTSMOOTHINGORIENTATION, 0, ref orient, 0))
            snap.FontSmoothingOrientation = (int)orient;

        uint gamma = 1400;
        if (WindowsInterop.SystemParametersInfoW(WindowsInterop.SPI_GETFONTSMOOTHINGCONTRAST, 0, ref gamma, 0))
            snap.FontSmoothingGamma = (int)gamma;

        try
        {
            using var display1 = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Avalon.Graphics\DISPLAY1");
            if (display1 != null)
            {
                snap.ClearTypeLevel = Convert.ToInt32(display1.GetValue("ClearTypeLevel", 100));
                snap.EnhancedContrastLevel = Convert.ToInt32(display1.GetValue("EnhancedContrastLevel", 50));
            }
        }
        catch { /* ignore */ }

        DetectMacType(snap);
        return snap;
    }

    public void Apply(RenderingSettingsSnapshot settings)
    {
        if (!OperatingSystem.IsWindows()) return;

        uint flags = WindowsInterop.SPIF_UPDATEINIFILE | WindowsInterop.SPIF_SENDCHANGE;
        WindowsInterop.SystemParametersInfoW(
            WindowsInterop.SPI_SETFONTSMOOTHING,
            settings.FontSmoothingEnabled ? 1u : 0u,
            IntPtr.Zero,
            flags);

        WindowsInterop.SystemParametersInfoW(
            WindowsInterop.SPI_SETFONTSMOOTHINGTYPE,
            0,
            new IntPtr(Math.Clamp(settings.FontSmoothingType, 1, 2)),
            flags);

        WindowsInterop.SystemParametersInfoW(
            WindowsInterop.SPI_SETFONTSMOOTHINGORIENTATION,
            0,
            new IntPtr(Math.Clamp(settings.FontSmoothingOrientation, 0, 1)),
            flags);

        WindowsInterop.SystemParametersInfoW(
            WindowsInterop.SPI_SETFONTSMOOTHINGCONTRAST,
            0,
            new IntPtr(Math.Clamp(settings.FontSmoothingGamma, 1000, 2200)),
            flags);

        for (int i = 1; i <= 4; i++)
        {
            string subKey = $@"SOFTWARE\Microsoft\Avalon.Graphics\DISPLAY{i}";
            using var key = Registry.CurrentUser.CreateSubKey(subKey);
            if (key == null) continue;
            key.SetValue("ClearTypeLevel", Math.Clamp(settings.ClearTypeLevel, 0, 100), RegistryValueKind.DWord);
            key.SetValue("EnhancedContrastLevel", Math.Clamp(settings.EnhancedContrastLevel, 0, 100), RegistryValueKind.DWord);
            key.SetValue("GammaLevel", Math.Clamp(settings.FontSmoothingGamma, 1000, 2200), RegistryValueKind.DWord);
            key.SetValue("PixelStructure", Math.Clamp(settings.FontSmoothingOrientation, 0, 1) == 1 ? 1 : 2, RegistryValueKind.DWord);
        }

        WindowsInterop.BroadcastSettingsChanged();
    }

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
                snap.MacTypeServiceStatus = "已检测到本机安装 MacType";
                return;
            }
        }
        snap.MacTypeDetected = false;
        snap.MacTypeServiceStatus = "未检测到 MacType（当前由 Windows ClearType / DirectWrite 渲染）";
    }
}
