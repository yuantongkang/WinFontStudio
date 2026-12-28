using System.Diagnostics;
using Microsoft.Win32;

namespace WinFontStudio.Core.Services;

public sealed class RegistryFontService
{
    public const string FontsKeyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";
    public const string FontSubstitutesKeyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\FontSubstitutes";
    public const string FontLinkSystemLinkKeyPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\FontLink\SystemLink";
    public const string SessionManagerKeyPath = @"SYSTEM\CurrentControlSet\Control\Session Manager";
    public const string FontAssocDefaultFontsKeyPath = @"SYSTEM\CurrentControlSet\Control\FontAssoc\Associated DefaultFonts";

    public (string? AssocSystemFont, string? FontPackage) ReadKernelFontAssoc()
    {
        if (!OperatingSystem.IsWindows()) return (null, null);
        using var key = Registry.LocalMachine.OpenSubKey(FontAssocDefaultFontsKeyPath, writable: false);
        if (key == null) return (null, null);
        string? file = key.GetValue("AssocSystemFont")?.ToString();
        string? pkg = key.GetValue("FontPackage")?.ToString();
        return (file, pkg);
    }

    public static readonly (string Name, string HiveKey)[] BackupKeys =
    {
        ("Fonts", @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts"),
        ("FontSubstitutes", @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\FontSubstitutes"),
        ("FontLink", @"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\FontLink"),
        ("WindowMetrics", @"HKCU\Control Panel\Desktop\WindowMetrics"),
        ("AvalonGraphics", @"HKCU\SOFTWARE\Microsoft\Avalon.Graphics")
    };

    public List<string> ExportAllFontRegistryBackups(string regBackupDir)
    {
        Directory.CreateDirectory(regBackupDir);
        var exported = new List<string>();
        if (!OperatingSystem.IsWindows()) return exported;

        foreach (var (name, hiveKey) in BackupKeys)
        {
            string outFile = Path.Combine(regBackupDir, $"{name}.reg");
            // Avalon.Graphics is absent until the user configures WPF text rendering.
            if (name == "AvalonGraphics")
            {
                using var key = Registry.CurrentUser.OpenSubKey(hiveKey[5..]);
                if (key == null) continue;
            }
            var (code, output) = RunNative("reg.exe", new[] { "export", hiveKey, outFile, "/y" });
            if (code != 0 || !File.Exists(outFile) || new FileInfo(outFile).Length == 0)
                throw new IOException($"导出注册表 {name} 失败：{output}");
            exported.Add(outFile);
        }
        return exported;
    }

    public void ImportRegistryBackupFile(string regFilePath)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("还原注册表需要 Windows。");
        if (!File.Exists(regFilePath)) throw new FileNotFoundException("注册表备份不存在。", regFilePath);
        var (code, output) = RunNative("reg.exe", new[] { "import", regFilePath });
        if (code != 0)
            throw new InvalidOperationException($"导入注册表备份失败 ({Path.GetFileName(regFilePath)}): {output}");
    }

    public Dictionary<string, string> ReadInstalledFontRegistryValues()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!OperatingSystem.IsWindows()) return result;

        using var key = Registry.LocalMachine.OpenSubKey(FontsKeyPath, writable: false);
        if (key == null) return result;
        foreach (string name in key.GetValueNames())
        {
            result[name] = key.GetValue(name)?.ToString() ?? string.Empty;
        }
        return result;
    }

    public List<string> ApplyFontsRegistryChanges(
        IEnumerable<string> removeValueNames,
        IEnumerable<string> removeFileNames,
        IDictionary<string, string> addValues)
    {
        var actuallyRemoved = new List<string>();
        if (!OperatingSystem.IsWindows()) return actuallyRemoved;

        var removeNameSet = new HashSet<string>(removeValueNames, StringComparer.OrdinalIgnoreCase);
        var removeFileSet = new HashSet<string>(removeFileNames, StringComparer.OrdinalIgnoreCase);

        using var key = Registry.LocalMachine.OpenSubKey(FontsKeyPath, writable: true)
            ?? throw new UnauthorizedAccessException("无法以管理员权限打开 HKLM\\...\\Fonts 注册表项。");

        foreach (string valName in key.GetValueNames().ToList())
        {
            string val = key.GetValue(valName)?.ToString() ?? string.Empty;
            if (removeNameSet.Contains(valName) || removeFileSet.Contains(val))
            {
                key.DeleteValue(valName, throwOnMissingValue: false);
                actuallyRemoved.Add(valName);
            }
        }

        foreach (var (name, file) in addValues)
        {
            if (string.Equals(key.GetValue(name) as string, file, StringComparison.OrdinalIgnoreCase)) continue;
            key.SetValue(name, file, RegistryValueKind.String);
        }

        return actuallyRemoved;
    }

    public void RemoveAddedFontsRegistryValues(IEnumerable<string> addedValueNames, IEnumerable<string> addedFileNames)
    {
        if (!OperatingSystem.IsWindows()) return;

        var nameSet = new HashSet<string>(addedValueNames, StringComparer.OrdinalIgnoreCase);
        var fileSet = new HashSet<string>(addedFileNames, StringComparer.OrdinalIgnoreCase);

        using var key = Registry.LocalMachine.OpenSubKey(FontsKeyPath, writable: true)
            ?? throw new UnauthorizedAccessException("无法打开字体注册表，已停止清理新增字体。");

        foreach (string valName in key.GetValueNames().ToList())
        {
            string val = key.GetValue(valName)?.ToString() ?? string.Empty;
            if (nameSet.Contains(valName) || fileSet.Contains(val))
            {
                key.DeleteValue(valName, throwOnMissingValue: false);
            }
        }
    }

    /// <summary>
    /// Prepends the chosen primary font to key FontLink\SystemLink chains so mixed Latin/CJK text
    /// always falls back to the user's new font first.
    /// </summary>
    public int PrependToFontLinkSystemLink(string installedFontFileName, string primaryFamilyName)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(installedFontFileName) || string.IsNullOrWhiteSpace(primaryFamilyName))
            return 0;

        string entry = $"{installedFontFileName.ToUpperInvariant()},{primaryFamilyName}";
        string[] targetChains =
        {
            "Segoe UI", "Segoe UI Bold", "Segoe UI Light", "Segoe UI Semilight", "Segoe UI Semibold",
            "Segoe UI Variable Text", "Segoe UI Variable Text Bold", "Segoe UI Variable Text Light",
            "Segoe UI Variable Display", "Segoe UI Variable Display Bold", "Segoe UI Variable Small",
            "Tahoma", "Microsoft Sans Serif", "Lucida Sans Unicode"
        };

        using var key = Registry.LocalMachine.OpenSubKey(FontLinkSystemLinkKeyPath, writable: true);
        if (key == null) return 0;

        int updated = 0;
        foreach (string chainName in targetChains)
        {
            if (key.GetValue(chainName) is not string[] existing || existing.Length == 0)
                continue;

            var list = PrependChain(existing, entry);
            if (existing.SequenceEqual(list, StringComparer.OrdinalIgnoreCase)) continue;
            key.SetValue(chainName, list, RegistryValueKind.MultiString);
            updated++;
        }

        return updated;
    }

    internal static string[] PrependChain(string[] existing, string entry) => existing
        .Where(line => !line.Equals(entry, StringComparison.OrdinalIgnoreCase))
        .Prepend(entry).ToArray();

    public void UpdateFontSubstitutes(string primaryFamilyName)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(primaryFamilyName)) return;

        using var key = Registry.LocalMachine.OpenSubKey(FontSubstitutesKeyPath, writable: true);
        if (key == null) return;

        foreach (string name in new[] { "MS Shell Dlg", "MS Shell Dlg 2" })
            if (!string.Equals(key.GetValue(name) as string, primaryFamilyName, StringComparison.OrdinalIgnoreCase))
                key.SetValue(name, primaryFamilyName, RegistryValueKind.String);
    }

    public string[] ReadPendingFileRenameOperations()
    {
        if (!OperatingSystem.IsWindows()) return Array.Empty<string>();
        using var key = Registry.LocalMachine.OpenSubKey(SessionManagerKeyPath, writable: false);
        return key?.GetValue("PendingFileRenameOperations") as string[] ?? Array.Empty<string>();
    }

    internal List<string> PendingFontMoves() => ParseFontMoves(ReadPendingFileRenameOperations(), AclAndCacheService.WindowsFontsDir);

    internal static List<string> ParseFontMoves(string[] paths, string directory)
    {
        string prefix = directory.TrimEnd('\\') + "\\";
        string? Name(string path)
        {
            string normalized = path.TrimStart('!').Replace(@"\??\", "", StringComparison.Ordinal);
            return normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? normalized[prefix.Length..] : null;
        }
        var names = new List<string>();
        for (int i = 0; i < paths.Length; i += 2)
        {
            string? name = (i + 1 < paths.Length ? Name(paths[i + 1]) : null) ?? Name(paths[i]);
            if (name != null) names.Add(name);
        }
        return names;
    }

    public bool HasPendingFontMoves() => PendingFontMoves().Count != 0;

    internal void EnsureNoPendingFontMoves()
    {
        if (HasPendingFontMoves())
            throw new InvalidOperationException("有字体文件等待重启。请先重启电脑，在“验证与高级工具”里重新核验。");
    }

    internal static (int ExitCode, string Output) RunNative(string exe, IEnumerable<string> args, TimeSpan? timeout = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (string a in args) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"无法启动 {exe}");
        var output = proc.StandardOutput.ReadToEndAsync();
        var error = proc.StandardError.ReadToEndAsync();
        var limit = timeout ?? TimeSpan.FromSeconds(30);
        try
        {
            Task.WhenAll(proc.WaitForExitAsync(), output, error).WaitAsync(limit).GetAwaiter().GetResult();
        }
        catch (TimeoutException ex)
        {
            try { proc.Kill(); }
            catch (InvalidOperationException) { /* 进程已退出。 */ }
            proc.WaitForExit(2000);
            throw new TimeoutException($"{exe} 在 {limit.TotalSeconds:0.##} 秒内未返回结果。", ex);
        }
        return (proc.ExitCode, (output.Result + "\n" + error.Result).Trim());
    }
}
