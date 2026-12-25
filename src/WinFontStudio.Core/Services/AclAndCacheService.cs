using System.Diagnostics;

namespace WinFontStudio.Core.Services;

public sealed class AclAndCacheService
{
    public const string WindowsFontsDir = @"C:\Windows\Fonts";
    public const string ReferenceFontPath = @"C:\Windows\Fonts\seguisym.ttf";

    /// <summary>
    /// Security IDs that MUST have ReadAndExecute (or FullControl) on every font file in C:\Windows\Fonts
    /// BEFORE Windows 11 reboots. Same-volume MoveFileEx preserves the staged file's ACL instead of
    /// inheriting C:\Windows\Fonts's ACL — missing S-1-15-2-1 / S-1-15-2-2 / S-1-5-32-545 / S-1-5-19
    /// causes fontdrvhost (UMFD) and FontCache to get Access Denied at boot and fail startup!
    /// </summary>
    public static readonly string[] RequiredBootGrantArgs =
    {
        "*S-1-5-18:(F)",      // NT AUTHORITY\SYSTEM (required for SMSS MoveFileEx)
        "*S-1-5-32-544:(F)",  // BUILTIN\Administrators
        "*S-1-5-32-545:(RX)", // BUILTIN\Users (GDI / Win32 / Logon)
        "*S-1-5-19:(RX)",     // NT AUTHORITY\LOCAL SERVICE (FontCache service)
        "*S-1-15-2-1:(RX)",   // ALL APPLICATION PACKAGES (fontdrvhost UMFD / WinUI / UWP)
        "*S-1-15-2-2:(RX)"    // ALL RESTRICTED APPLICATION PACKAGES (sandboxed UMFD / Shell)
    };

    public static string BuildIcaclsBootGrantCommandLine(string targetPattern) =>
        $"icacls \"{targetPattern}\" /grant " + string.Join(" ", RequiredBootGrantArgs.Select(a => $"\"{a}\""));

    /// <summary>
    /// Prepares an existing file in C:\Windows\Fonts to be replaced/moved by SMSS at boot,
    /// without ever stripping its existing read permissions.
    /// </summary>
    public void PrepareFileForReplacement(string filePath)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(filePath)) return;

        var (c1, o1) = RegistryFontService.RunNative("takeown.exe", new[] { "/f", filePath, "/a" });
        if (c1 != 0) throw new InvalidOperationException($"takeown 失败 ({Path.GetFileName(filePath)}): {o1}");

        var icaclsArgs = new List<string> { filePath, "/grant" };
        icaclsArgs.AddRange(RequiredBootGrantArgs);
        var (c2, o2) = RegistryFontService.RunNative("icacls.exe", icaclsArgs);
        if (c2 != 0) throw new InvalidOperationException($"icacls 授权失败 ({Path.GetFileName(filePath)}): {o2}");
    }

    /// <summary>
    /// Prepares a staged replacement or restored font file BEFORE scheduling MoveFileEx into C:\Windows\Fonts.
    /// Grants all Windows 11 boot/UMFD/AppContainer/FontCache read SIDs and verifies them fail-closed.
    /// </summary>
    public void PrepareStagedFontForBootMove(string stagedFilePath)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!File.Exists(stagedFilePath))
            throw new FileNotFoundException("待部署暂存字体不存在，中止操作。", stagedFilePath);

        PrepareFileForReplacement(stagedFilePath);
        VerifyBootReadableAcl(stagedFilePath);
    }

    /// <summary>
    /// Fail-closed verification that a font file grants Read access to SYSTEM, Users, LocalService,
    /// ALL APPLICATION PACKAGES, and ALL RESTRICTED APPLICATION PACKAGES before MoveFileEx is scheduled.
    /// </summary>
    public void VerifyBootReadableAcl(string filePath)
    {
        if (!OperatingSystem.IsWindows()) return;

        var (code, sddlOut) = RegistryFontService.RunNative("powershell.exe", new[]
        {
            "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command",
            $"(Get-Acl -LiteralPath '{filePath.Replace("'", "''")}').GetSecurityDescriptorSddlForm('Access')"
        });

        if (code != 0 || string.IsNullOrWhiteSpace(sddlOut))
            throw new InvalidOperationException($"无法校验字体文件 ACL（安全中止）: {Path.GetFileName(filePath)}");

        // In SDDL: SY = S-1-5-18, BA = S-1-5-32-544, BU = S-1-5-32-545, LS = S-1-5-19, AC = S-1-15-2-1, S-1-15-2-2
        string[] requiredTokens = { ";SY)", ";BA)", ";BU)", ";LS)", ";AC)", ";S-1-15-2-2)" };
        var missing = requiredTokens.Where(t => !sddlOut.Contains(t, StringComparison.OrdinalIgnoreCase)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"字体文件 {Path.GetFileName(filePath)} 缺少开机必需的 ACL 权限项 ({string.Join(", ", missing)})，已安全中止部署以防系统无法启动。");
        }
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
