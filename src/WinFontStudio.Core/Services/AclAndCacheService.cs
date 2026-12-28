using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace WinFontStudio.Core.Services;

public sealed partial class AclAndCacheService
{
    public static readonly string WindowsFontsDir = OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts") : @"C:\Windows\Fonts";
    public static readonly string ReferenceFontPath = Path.Combine(WindowsFontsDir, "seguisym.ttf");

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

    [SupportedOSPlatform("windows")]
    private static (string Sid, FileSystemRights Rights)[] GetRequiredBootAclRules() =>
    [
        ("S-1-5-18", FileSystemRights.FullControl),
        ("S-1-5-32-544", FileSystemRights.FullControl),
        ("S-1-5-32-545", FileSystemRights.ReadAndExecute),
        ("S-1-5-19", FileSystemRights.ReadAndExecute),
        ("S-1-15-2-1", FileSystemRights.ReadAndExecute),
        ("S-1-15-2-2", FileSystemRights.ReadAndExecute)
    ];

    private static bool _privilegesEnabled;

    public static string BuildIcaclsBootGrantCommandLine(string targetPattern) =>
        $"icacls \"{targetPattern}\" /grant " + string.Join(" ", RequiredBootGrantArgs.Select(a => $"\"{a}\""));

    /// <summary>
    /// Prepares an existing file in C:\Windows\Fonts (typically TrustedInstaller-owned) to be replaced/moved
    /// by SMSS at boot. Uses in-process Win32 SeTakeOwnershipPrivilege + FileSecurity (sub-millisecond, zero
    /// subprocess stutter) and falls back to takeown/icacls only if needed.
    /// </summary>
    public void PrepareFileForReplacement(string filePath)
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(filePath)) return;

        if (TryApplyBootAclInProcess(filePath, takeOwnership: true))
            return;

        var (c1, o1) = RegistryFontService.RunNative("takeown.exe", new[] { "/f", filePath, "/a" });
        if (c1 != 0) throw new InvalidOperationException($"takeown 失败 ({Path.GetFileName(filePath)}): {o1}");

        var icaclsArgs = new List<string> { filePath, "/grant" };
        icaclsArgs.AddRange(RequiredBootGrantArgs);
        var (c2, o2) = RegistryFontService.RunNative("icacls.exe", icaclsArgs);
        if (c2 != 0) throw new InvalidOperationException($"icacls 授权失败 ({Path.GetFileName(filePath)}): {o2}");
    }

    /// <summary>
    /// Prepares a staged replacement or restored font file BEFORE scheduling MoveFileEx into C:\Windows\Fonts.
    /// Grants all Windows 11 boot/UMFD/AppContainer/FontCache read SIDs in-process (<1ms per file, no UI lag)
    /// and verifies them fail-closed using native FileSecurity.
    /// </summary>
    public void PrepareStagedFontForBootMove(string stagedFilePath)
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!File.Exists(stagedFilePath))
            throw new FileNotFoundException("待部署暂存字体不存在，中止操作。", stagedFilePath);

        if (!TryApplyBootAclInProcess(stagedFilePath, takeOwnership: false))
        {
            PrepareFileForReplacement(stagedFilePath);
        }

        VerifyBootReadableAcl(stagedFilePath);
    }

    /// <summary>
    /// Fail-closed in-process verification (no PowerShell spawning!) that a font file grants ReadAndExecute/Full
    /// access to SYSTEM, Administrators, Users, LocalService, ALL APPLICATION PACKAGES, and
    /// ALL RESTRICTED APPLICATION PACKAGES before MoveFileEx is scheduled.
    /// </summary>
    public void VerifyBootReadableAcl(string filePath)
    {
        if (!OperatingSystem.IsWindows()) return;

        var fi = new FileInfo(filePath);
        FileSecurity security = fi.GetAccessControl(AccessControlSections.Access);
        AuthorizationRuleCollection rules = security.GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier));

        var missing = new List<string>();
        foreach (var (sidStr, requiredRights) in GetRequiredBootAclRules())
        {
            var expectedSid = new SecurityIdentifier(sidStr);
            bool hasAllow = false;
            foreach (FileSystemAccessRule rule in rules)
            {
                if (rule.AccessControlType == AccessControlType.Allow &&
                    rule.IdentityReference is SecurityIdentifier sid &&
                    sid.Equals(expectedSid) &&
                    (rule.FileSystemRights & requiredRights) == requiredRights)
                {
                    hasAllow = true;
                    break;
                }
            }

            if (!hasAllow) missing.Add(sidStr);
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"字体文件 {Path.GetFileName(filePath)} 缺少开机必需的 ACL 权限项 ({string.Join(", ", missing)})，已安全中止部署以防系统无法启动。");
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryApplyBootAclInProcess(string filePath, bool takeOwnership)
    {
        try
        {
            EnsureOwnershipPrivileges();
            var fi = new FileInfo(filePath);
            var adminsSid = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);

            if (takeOwnership)
            {
                var ownerSec = new FileSecurity();
                ownerSec.SetOwner(adminsSid);
                fi.SetAccessControl(ownerSec);
            }

            FileSecurity dacl = fi.GetAccessControl(AccessControlSections.Access);
            foreach (var (sidStr, rights) in GetRequiredBootAclRules())
            {
                var sid = new SecurityIdentifier(sidStr);
                dacl.AddAccessRule(new FileSystemAccessRule(sid, rights, AccessControlType.Allow));
            }
            fi.SetAccessControl(dacl);
            return true;
        }
        catch
        {
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void EnsureOwnershipPrivileges()
    {
        if (_privilegesEnabled) return;
        try
        {
            EnableProcessPrivilege("SeTakeOwnershipPrivilege");
            EnableProcessPrivilege("SeRestorePrivilege");
            EnableProcessPrivilege("SeSecurityPrivilege");
            _privilegesEnabled = true;
        }
        catch { /* fallback will handle if unavailable */ }
    }

    [SupportedOSPlatform("windows")]
    private static void EnableProcessPrivilege(string privilegeName)
    {
        if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008 /* TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY */, out IntPtr token))
            return;
        try
        {
            if (!LookupPrivilegeValueW(null, privilegeName, out LUID luid))
                return;
            var tp = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = 0x00000002 // SE_PRIVILEGE_ENABLED
            };
            AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            CloseHandle(token);
        }
    }

    /// <summary>
    /// Restores standard Windows system font DACL + NT SERVICE\TrustedInstaller ownership
    /// by copying the security descriptor from an untouched system font (seguisym.ttf).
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

        try
        {
            EnsureOwnershipPrivileges();
            var refSec = new FileInfo(ReferenceFontPath).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            byte[] rawSddlBytes = refSec.GetSecurityDescriptorBinaryForm();

            foreach (string path in fileList)
            {
                try
                {
                    var targetSec = new FileSecurity();
                    targetSec.SetSecurityDescriptorBinaryForm(rawSddlBytes, AccessControlSections.Owner | AccessControlSections.Access);
                    new FileInfo(path).SetAccessControl(targetSec);
                    fixedCount++;
                }
                catch (Exception ex)
                {
                    warnings.Add($"{Path.GetFileName(path)}: {ex.Message}");
                }
            }
            return (fixedCount, warnings);
        }
        catch (Exception ex)
        {
            warnings.Add($"批量恢复 ACL 失败: {ex.Message}");
            return (fixedCount, warnings);
        }
    }

    /// <summary>
    /// Stops Windows FontCache service, clears ServiceProfiles\LocalService\AppData\Local\FontCache\*.dat
    /// and System32\FNTCACHE.DAT, then restarts FontCache.
    /// </summary>
    public (int DeletedCacheFiles, string Summary) ClearSystemFontCache()
    {
        var result = ClearCache();
        return (result.DeletedCacheFiles, result.Summary);
    }

    public (int DeletedCacheFiles, string Summary, string? Warning) ClearCache()
    {
        if (!OperatingSystem.IsWindows())
            return (0, "非 Windows 环境，跳过字体缓存清理。", null);

        int deleted = 0;
        var stopped = new List<string>();
        var warnings = new List<string>();
        try
        {
            foreach (string service in new[] { "FontCache3.0.0.0", "FontCache" })
            {
                var result = RegistryFontService.RunNative("sc.exe", ["stop", service]);
                if (result.ExitCode == 0) stopped.Add(service);
                else if (result.ExitCode is not (1060 or 1062)) warnings.Add($"{service} 停止失败（{result.ExitCode}）");
            }
            foreach (string service in stopped)
            {
                var timer = Stopwatch.StartNew();
                while (timer.Elapsed < TimeSpan.FromSeconds(4))
                {
                    var result = RegistryFontService.RunNative("sc.exe", ["query", service]);
                    if (result.ExitCode != 0 || !result.Output.Contains("STOP_PENDING", StringComparison.OrdinalIgnoreCase)) break;
                    Thread.Sleep(120);
                }
            }
            if (TryDeleteFile(Path.Combine(Environment.SystemDirectory, "FNTCACHE.DAT"))) deleted++;
            string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string svcCacheDir = Path.Combine(winDir, @"ServiceProfiles\LocalService\AppData\Local\FontCache");
            if (Directory.Exists(svcCacheDir))
                foreach (string dat in Directory.EnumerateFiles(svcCacheDir, "*.dat"))
                    if (TryDeleteFile(dat)) deleted++;
        }
        finally
        {
            stopped.Reverse();
            foreach (string service in stopped)
            {
                try
                {
                    var result = RegistryFontService.RunNative("sc.exe", ["start", service]);
                    if (result.ExitCode is not (0 or 1056)) warnings.Add($"{service} 启动失败（{result.ExitCode}）");
                }
                catch (Exception ex) when (ex is TimeoutException or System.ComponentModel.Win32Exception or InvalidOperationException)
                {
                    warnings.Add($"{service} 启动失败，{ex.Message}");
                }
            }
        }
        string? warning = warnings.Count > 0 ? string.Join("；", warnings) : null;
        return (deleted, $"已清理 {deleted} 个缓存文件。" + warning, warning);
    }

    internal string? ClearAfterFontChange()
    {
        try { return ClearCache().Warning; }
        catch (Exception ex) { return $"字体文件已处理，但缓存清理失败：{ex.Message}"; }
    }

    public string GetFontCacheServiceStatus()
    {
        if (!OperatingSystem.IsWindows()) return "不适用";
        string output;
        try { (_, output) = RegistryFontService.RunNative("sc.exe", ["query", "FontCache"], TimeSpan.FromSeconds(5)); }
        catch (TimeoutException) { return "查询超时"; }
        if (output.Contains("RUNNING", StringComparison.OrdinalIgnoreCase)) return "运行中";
        if (output.Contains("STOPPED", StringComparison.OrdinalIgnoreCase)) return "已停止";
        return "未知";
    }

    public void TriggerSystemReboot(int delaySeconds = 5, string reason = "WinFontStudio 系统字体替换/还原生效重启")
    {
        if (!OperatingSystem.IsWindows()) return;
        RequestRestart(["/r", "/t", delaySeconds.ToString(), "/f", "/c", reason]);
    }

    public void RebootToAdvancedStartup(int delaySeconds = 5)
    {
        if (!OperatingSystem.IsWindows()) return;
        RequestRestart(["/r", "/o", "/f", "/t", delaySeconds.ToString()]);
    }

    private static void RequestRestart(string[] args)
    {
        var (code, output) = RegistryFontService.RunNative("shutdown.exe", args);
        if (code != 0) throw new InvalidOperationException($"Windows 拒绝了重启请求（{code}）。{output}");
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

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr GetCurrentProcess();

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(IntPtr hObject);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [LibraryImport("advapi32.dll", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool LookupPrivilegeValueW(string? lpSystemName, string lpName, out LUID lpLuid);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AdjustTokenPrivileges(
        IntPtr tokenHandle,
        [MarshalAs(UnmanagedType.Bool)] bool disableAllPrivileges,
        ref TOKEN_PRIVILEGES newState,
        uint bufferLength,
        IntPtr previousState,
        IntPtr returnLength);
}
