using System.Text;

namespace WinFontStudio.Core.Services;

internal static class WinReFontScript
{
    internal static Task WriteAsync(string directory, bool restore, CancellationToken ct)
    {
        string fileName = restore ? "WinRE-Restore.cmd" : "WinRE-Apply.cmd";
        string action = restore ? "还原" : "安装";
        string source = restore ? @"%~dp0fonts\" : "%~dp0";
        string mode = restore ? "restore" : "apply";
        string script = $$"""
            @echo off
            setlocal DisableDelayedExpansion
            chcp 65001 >nul
            echo WinFont Studio - 离线{{action}}字体文件
            set "SRC={{source}}"
            set "WIN_DRIVE="
            for %%D in (C D E F G H I J K L M N O P Q R S T U V W Y Z) do (
                if exist "%%D:\Windows\Fonts\seguisym.ttf" (
                    if defined WIN_DRIVE goto :multiple
                    set "WIN_DRIVE=%%D:"
                )
            )
            if not defined WIN_DRIVE (
                echo 找不到 Windows 字体目录。请检查系统分区是否已解锁。
                pause
                exit /b 1
            )
            echo 来源："%SRC%"
            echo 目标："%WIN_DRIVE%\Windows\Fonts"
            set "FOUND="
            for %%F in ("%SRC%*.ttf" "%SRC%*.ttc" "%SRC%*.otf") do if exist "%%~fF" (
                set "FOUND=1"
                set "COPY_FILE=1"
                if "{{mode}}"=="restore" (
                    fc /b "%%~fF" "%WIN_DRIVE%\Windows\Fonts\%%~nxF" >nul 2>nul
                    if not errorlevel 1 set "COPY_FILE="
                )
                if defined COPY_FILE (
                    xcopy "%%~fF" "%WIN_DRIVE%\Windows\Fonts\" /Y /H /R
                    if errorlevel 1 goto :failed
                    icacls "%WIN_DRIVE%\Windows\Fonts\%%~nxF" /grant "*S-1-5-18:(F)" "*S-1-5-32-544:(F)" "*S-1-5-32-545:(RX)" "*S-1-5-19:(RX)" "*S-1-15-2-1:(RX)" "*S-1-15-2-2:(RX)"
                    if errorlevel 1 goto :failed
                )
            )
            if not defined FOUND (
                echo 来源目录中没有字体文件。请检查文件夹是否完整。
                pause
                exit /b 1
            )
            del /F /Q "%WIN_DRIVE%\Windows\System32\FNTCACHE.DAT" 2>nul
            del /F /Q "%WIN_DRIVE%\Windows\ServiceProfiles\LocalService\AppData\Local\FontCache\*.*" 2>nul
            echo 字体文件已{{action}}。请重启 Windows，再核对字体映射。
            pause
            exit /b 0

            :multiple
            echo 检测到多个 Windows 分区，无法确定目标。已停止，未写入字体文件。
            pause
            exit /b 1

            :failed
            echo {{action}}中断。部分字体文件可能已写入，请检查上方的错误信息。
            pause
            exit /b 1
            """;
        return File.WriteAllTextAsync(Path.Combine(directory, fileName), script.ReplaceLineEndings("\r\n"),
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct);
    }
}
