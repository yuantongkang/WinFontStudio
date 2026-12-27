using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WinFontStudio.Launcher.Compression;

namespace WinFontStudio.Launcher;

internal static partial class Program
{
    private const string ResourceName = "payload.bin";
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
                ShowError("程序文件不完整，缺少 payload.bin。请从 GitHub 发布页重新下载。");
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
                try { acquired = mutex.WaitOne(TimeSpan.FromSeconds(60)); }
                catch (AbandonedMutexException) { acquired = true; }
                if (!acquired) throw new TimeoutException("正在解压应用文件，请稍后重试。");
                if (!File.Exists(readyFlag) || !PayloadReader.HasRequiredFiles(runtimeDir))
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

    private static void ExtractPayloadAtomically(Stream payloadStream, string runtimeDir, string readyFlag)
    {
        string tempDir = $"{runtimeDir}.tmp.{Guid.NewGuid():N}";
        Directory.CreateDirectory(tempDir);

        try
        {
            ExtractCompressedPayload(payloadStream, tempDir);

            if (!PayloadReader.HasRequiredFiles(tempDir)) throw new InvalidDataException("应用归档缺少主程序或界面资源。");
            File.WriteAllText(Path.Combine(tempDir, Path.GetFileName(readyFlag)), DateTimeOffset.UtcNow.ToString("O"));
            if (Directory.Exists(runtimeDir)) Directory.Delete(runtimeDir, recursive: true);
            Directory.Move(tempDir, runtimeDir);
        }
        catch
        {
            try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, recursive: true); } catch { /* ignore */ }
            throw;
        }
    }

    private static void ExtractCompressedPayload(Stream payloadStream, string destinationDir)
    {
        byte[] data = PayloadReader.Decode(payloadStream);
        string root = Path.GetFullPath(destinationDir) + Path.DirectorySeparatorChar;
        foreach (var entry in PayloadReader.DirectoryEntries(data))
        {
            string path = Path.GetFullPath(Path.Combine(root, entry.Name));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("内置应用归档包含越界路径。");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            destination.Write(data.AsSpan(entry.Offset, entry.Length));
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
                    name.Length == 16 && name.All(char.IsAsciiHexDigit) &&
                    Directory.GetLastWriteTimeUtc(dir) < DateTime.UtcNow.AddDays(-7))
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
