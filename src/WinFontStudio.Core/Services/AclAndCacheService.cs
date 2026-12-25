using System.Diagnostics;

namespace WinFontStudio.Core.Services;

public sealed class AclAndCacheService
{
    public const string WindowsFontsDir = @"C:\Windows\Fonts";
    public const string ReferenceFontPath = @"C:\Windows\Fonts\seguisym.ttf";

    /// <summary>
    /// Temporarily grants Administrators and SYSTEM FullControl so MoveFileEx / boot SMSS can replace
    /// TrustedInstaller-owned system font files cleanly.
    /// </summary>
    public void PrepareFileForReplacement(string filePath)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(filePath)) return;

        var (c1, o1) = RegistryFontService.RunNative("takeown.exe", new[] { "/f", filePath, "/a" });
        if (c1 != 0) throw new InvalidOperationException($"takeown 失败 ({Path.GetFileName(filePath)}): {o1}");

        var (c2, o2) = RegistryFontService.RunNative("icacls.exe", new[] { filePath, "/grant", "*S-1-5-18:(F)", "*S-1-5-32-544:(F)" });
        if (c2 != 0) throw new InvalidOperationException($"icacls 授权失败 ({Path.GetFileName(filePath)}): {o2}");
    }

    /// <summary>
    /// Restores standard Windows system font DACL + NT SERVICE\TrustedInstaller ownership
    /// by copying the security descriptor from an untouched system font (seguisym.ttf).
    /// Avoids FishLee's permanent Everyone:F security downgrade.
    /// </summary>
    public (int FixedCount, List<string> Warnings) RestoreStandardFontAcls(IEnumerable<string> fontFileNames)
    {
        var warnings = new List<string>();
        int fixedCount = 0;
        if (!OperatingSystem.IsWindows()) return (0, warnings);

        var fileList = fontFileNames
            .Select(name => Path.Combine(WindowsFontsDir, name))
            .Where(File.Exists)
            .ToList();

        if (fileList.Count == 0 || !File.Exists(ReferenceFontPath))
            return (0, warnings);

        // Using PowerShell Get-Acl | Set-Acl preserves TrustedInstaller owner & protected ALL APPLICATION PACKAGES ACEs in one atomic step.
        string tempList = Path.Combine(Path.GetTempPath(), $"wfs_acl_{Guid.NewGuid():N}.txt");
        File.WriteAllLines(tempList, fileList);
        try
        {
            string psCmd =
                $"$ErrorActionPreference='Continue'; " +
                $"$ref = Get-Acl -LiteralPath '{ReferenceFontPath}'; " +
                $"$ok=0; " +
                $"Get-Content -LiteralPath '{tempList}' | ForEach-Object {{ " +
                $"  try {{ Set-Acl -LiteralPath $_ -AclObject $ref; $ok++ }} catch {{ Write-Output ('WARN:' + $_ + ':' + $_.Exception.Message) }} " +
                $"}}; Write-Output ('FIXED:' + $ok)";

            var (_, output) = RegistryFontService.RunNative("powershell.exe", new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", psCmd });
            foreach (string line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (line.StartsWith("FIXED:", StringComparison.Ordinal) && int.TryParse(line[6..], out int n))
                    fixedCount = n;
                else if (line.StartsWith("WARN:", StringComparison.Ordinal))
                    warnings.Add(line[5..]);
            }
        }
        finally
        {
            try { File.Delete(tempList); } catch { /* ignore */ }
        }

        return (fixedCount, warnings);
    }

    /// <summary>
    /// Stops Windows FontCache service, clears ServiceProfiles\LocalService\AppData\Local\FontCache\*.dat
    /// and System32\FNTCACHE.DAT, then restarts FontCache.
    /// </summary>
    public (int DeletedCacheFiles, string Summary) ClearSystemFontCache()
    {
        if (!OperatingSystem.IsWindows())
            return (0, "非 Windows 环境，跳过字体缓存清理。");

        int deleted = 0;
        RegistryFontService.RunNative("sc.exe", new[] { "stop", "FontCache" });
        RegistryFontService.RunNative("sc.exe", new[] { "stop", "FontCache3.0.0.0" });
        Thread.Sleep(800);

        string fntCacheDat = Path.Combine(Environment.SystemDirectory, "FNTCACHE.DAT");
        if (TryDeleteFile(fntCacheDat)) deleted++;

        string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        string svcCacheDir = Path.Combine(winDir, @"ServiceProfiles\LocalService\AppData\Local\FontCache");
        if (Directory.Exists(svcCacheDir))
        {
            foreach (string dat in Directory.EnumerateFiles(svcCacheDir, "*.*", SearchOption.TopDirectoryOnly))
            {
                if (TryDeleteFile(dat)) deleted++;
            }
        }

        RegistryFontService.RunNative("sc.exe", new[] { "start", "FontCache" });
        return (deleted, $"已清理 {deleted} 个系统字体缓存文件并重启 FontCache 服务。");
    }

    public string GetFontCacheServiceStatus()
    {
        if (!OperatingSystem.IsWindows()) return "N/A";
        var (_, output) = RegistryFontService.RunNative("sc.exe", new[] { "query", "FontCache" });
        if (output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase)) return "Running";
        if (output.Contains("STOPPED", StringComparison.OrdinalIgnoreCase)) return "Stopped";
        return "Unknown";
    }

    public void TriggerSystemReboot(int delaySeconds = 5, string reason = "WinFontStudio 系统字体替换/还原生效重启")
    {
        if (!OperatingSystem.IsWindows()) return;
        Process.Start(new ProcessStartInfo
        {
            FileName = "shutdown.exe",
            Arguments = $"/r /t {delaySeconds} /f /c \"{reason}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    /// <summary>
    /// Reboots directly into Windows 11 Advanced Startup / WinRE recovery menu (shutdown /r /o)
    /// so the user can enter Safe Mode or Command Prompt to run WinRE-Apply.cmd / WinRE-Restore.cmd.
    /// </summary>
    public void RebootToAdvancedStartup(int delaySeconds = 5)
    {
        if (!OperatingSystem.IsWindows()) return;
        Process.Start(new ProcessStartInfo
        {
            FileName = "shutdown.exe",
            Arguments = $"/r /o /f /t {delaySeconds}",
            UseShellExecute = false,
            CreateNoWindow = true
        });
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
                return true;
            }
        }
        catch { /* locked cache file will rebuild after reboot */ }
        return false;
    }
}
