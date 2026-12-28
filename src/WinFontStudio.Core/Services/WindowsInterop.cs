using System.Runtime.InteropServices;

namespace WinFontStudio.Core.Services;

public static class WindowsInterop
{
    public const int MOVEFILE_REPLACE_EXISTING = 0x00000001;
    public const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x00000004;

    public const uint SPI_GETICONTITLELOGFONT = 0x001F;
    public const uint SPI_SETICONTITLELOGFONT = 0x0022;
    public const uint SPI_GETNONCLIENTMETRICS = 0x0029;
    public const uint SPI_SETNONCLIENTMETRICS = 0x002A;
    public const uint SPI_GETFONTSMOOTHING = 0x004A;
    public const uint SPI_SETFONTSMOOTHING = 0x004B;
    public const uint SPI_GETFONTSMOOTHINGTYPE = 0x200A;
    public const uint SPI_SETFONTSMOOTHINGTYPE = 0x200B;
    public const uint SPI_GETFONTSMOOTHINGCONTRAST = 0x200C;
    public const uint SPI_SETFONTSMOOTHINGCONTRAST = 0x200D;
    public const uint SPI_GETFONTSMOOTHINGORIENTATION = 0x2012;
    public const uint SPI_SETFONTSMOOTHINGORIENTATION = 0x2013;

    public const uint SPIF_UPDATEINIFILE = 0x0001;
    public const uint SPIF_SENDCHANGE = 0x0002;

    public const uint WM_SETTINGCHANGE = 0x001A;
    public const uint WM_FONTCHANGE = 0x001D;
    public const uint SMTO_ABORTIFHUNG = 0x0002;
    public static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct LOGFONTW
    {
        public int lfHeight;
        public int lfWidth;
        public int lfEscapement;
        public int lfOrientation;
        public int lfWeight;
        public byte lfItalic;
        public byte lfUnderline;
        public byte lfStrikeOut;
        public byte lfCharSet;
        public byte lfOutPrecision;
        public byte lfClipPrecision;
        public byte lfQuality;
        public byte lfPitchAndFamily;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string lfFaceName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct NONCLIENTMETRICSW
    {
        public int cbSize;
        public int iBorderWidth;
        public int iScrollWidth;
        public int iScrollHeight;
        public int iCaptionWidth;
        public int iCaptionHeight;
        public LOGFONTW lfCaptionFont;
        public int iSmCaptionWidth;
        public int iSmCaptionHeight;
        public LOGFONTW lfSmCaptionFont;
        public int iMenuWidth;
        public int iMenuHeight;
        public LOGFONTW lfMenuFont;
        public LOGFONTW lfStatusFont;
        public LOGFONTW lfMessageFont;
        public int iPaddedBorderWidth;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool MoveFileExW(string lpExistingFileName, string? lpNewFileName, int dwFlags);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, ref NONCLIENTMETRICSW pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, ref LOGFONTW pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, ref uint pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    public static extern IntPtr SendMessageTimeoutW(
        IntPtr hWnd, uint msg, UIntPtr wParam, string? lParam,
        uint fuFlags, uint uTimeout, out UIntPtr lpdwResult);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessageW(IntPtr hWnd, uint msg, UIntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern uint GetDpiForSystem();

    public static int SafeGetSystemDpi()
    {
        if (!OperatingSystem.IsWindows()) return 96;
        try
        {
            uint dpi = GetDpiForSystem();
            return dpi >= 72 ? (int)dpi : 96;
        }
        catch
        {
            return 96;
        }
    }

    public static void BroadcastSettingsChanged()
    {
        if (!OperatingSystem.IsWindows()) return;
        // Asynchronous broadcasts must not carry a pointer to a temporary string.
        SendNotifyMessageW(HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero, IntPtr.Zero);
        SendNotifyMessageW(HWND_BROADCAST, WM_FONTCHANGE, UIntPtr.Zero, IntPtr.Zero);
    }
}
