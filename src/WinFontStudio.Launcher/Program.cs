using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WinFontStudio.Launcher;

internal static partial class Program
{
    private const string ResourceName = "payload.zip";
    private const string MainExeName = "WinFontStudio.exe";

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var assembly = Assembly.GetExecutingAssembly();
            using var payloadStream = assembly.GetManifestResourceStream(ResourceName);
            if (payloadStream == null)
            {
                ShowError("安装包不完整：未找到内置应用资源 (payload.zip)。请重新从 Releases 下载完整版 WinFontStudio.exe。");
                return 1;
            }

            string buildId = ComputeShortSha256(payloadStream);
            payloadStream.Position = 0;

            string baseRoot = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WinFontStudio",
                "runtime");
            Directory.CreateDirectory(baseRoot);

            string runtimeDir = Path.Combine(baseRoot, buildId);
            string readyFlag = Path.Combine(runtimeDir, ".ready");
            string appExe = Path.Combine(runtimeDir, MainExeName);

            using var mutex = new Mutex(false, $"Local\\WinFontStudio_Extract_{buildId}");
            bool acquired = false;
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(60));
                if (!File.Exists(readyFlag) || !File.Exists(appExe))
                {
                    ExtractPayloadAtomically(payloadStream, runtimeDir, readyFlag);
                    CleanupOldVersions(baseRoot, buildId);
                }
            }
            finally
            {
                if (acquired) mutex.ReleaseMutex();
            }

            var psi = new ProcessStartInfo
            {
                FileName = appExe,
                WorkingDirectory = runtimeDir,
                UseShellExecute = false
            };
            foreach (string arg in args)
            {
                psi.ArgumentList.Add(arg);
            }

            using var child = Process.Start(psi);
            if (child == null)
            {
                ShowError($"无法启动主程序：{appExe}");
                return 2;
            }

            return 0;
        }
        catch (Exception ex)
        {
            ShowError($"WinFont Studio 启动失败：\n\n{ex.Message}");
            return 1;
        }
    }

    private static string ComputeShortSha256(Stream stream)
    {
        byte[] hash = SHA256.HashData(stream);
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private static void ExtractPayloadAtomically(Stream zipStream, string runtimeDir, string readyFlag)
    {
        string tempDir = $"{runtimeDir}.tmp.{Environment.ProcessId}";
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
        Directory.CreateDirectory(tempDir);

        try
        {
            using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true))
            {
                foreach (var entry in archive.Entries)
                {
                    string rel = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    if (string.IsNullOrEmpty(rel)) continue;

                    string fullDest = Path.GetFullPath(Path.Combine(tempDir, rel));
                    if (!fullDest.StartsWith(Path.GetFullPath(tempDir), StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (rel.EndsWith(Path.DirectorySeparatorChar))
                    {
                        Directory.CreateDirectory(fullDest);
                        continue;
                    }

                    string? parent = Path.GetDirectoryName(fullDest);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

                    using var src = entry.Open();
                    using var dst = File.Create(fullDest);
                    src.CopyTo(dst);
                }
            }

            if (Directory.Exists(runtimeDir))
            {
                try { Directory.Delete(runtimeDir, recursive: true); } catch { /* ignore */ }
            }

            if (!Directory.Exists(runtimeDir))
            {
                Directory.Move(tempDir, runtimeDir);
            }
            else
            {
                CopyDirectoryOverwrite(tempDir, runtimeDir);
                Directory.Delete(tempDir, recursive: true);
            }

            File.WriteAllText(readyFlag, DateTimeOffset.UtcNow.ToString("O"));
        }
        catch
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
            throw;
        }
    }

    private static void CopyDirectoryOverwrite(string sourceDir, string destDir)
    {
        foreach (string dir in Directory.EnumerateDirectories(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, dir);
            Directory.CreateDirectory(Path.Combine(destDir, rel));
        }

        foreach (string file in Directory.EnumerateFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            string rel = Path.GetRelativePath(sourceDir, file);
            string target = Path.Combine(destDir, rel);
            File.Copy(file, target, overwrite: true);
        }
    }

    private static void CleanupOldVersions(string baseRoot, string keepBuildId)
    {
        try
        {
            foreach (string dir in Directory.EnumerateDirectories(baseRoot))
            {
                string name = Path.GetFileName(dir);
                if (!string.Equals(name, keepBuildId, StringComparison.OrdinalIgnoreCase) &&
                    !name.Contains(".tmp.", StringComparison.OrdinalIgnoreCase))
                {
                    try { Directory.Delete(dir, recursive: true); } catch { /* in use */ }
                }
            }
        }
        catch { /* ignore */ }
    }

    private static void ShowError(string message)
    {
        MessageBoxW(IntPtr.Zero, message, "WinFont Studio", 0x00000010u /* MB_ICONERROR */);
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);
}
