using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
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
                ShowError("安装包不完整：未找到内置应用资源 (payload.bin)。请重新从 Releases 下载完整版 WinFontStudio.exe。");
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

    private static void ExtractPayloadAtomically(Stream payloadStream, string runtimeDir, string readyFlag)
    {
        string tempDir = $"{runtimeDir}.tmp.{Environment.ProcessId}";
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
        Directory.CreateDirectory(tempDir);

        try
        {
            ExtractCompressedPayload(payloadStream, tempDir);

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

    private static void ExtractCompressedPayload(Stream payloadStream, string destinationDir)
    {
        byte[] header = new byte[PayloadFormat.CompressedHeaderLength];
        payloadStream.ReadExactly(header);
        if (!PayloadFormat.MatchesMagic(header, 0, PayloadFormat.CompressedMagic))
        {
            throw new InvalidDataException("内置应用负载格式无效。");
        }

        long uncompressedLength = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(4, 8));
        if (uncompressedLength <= 0 || uncompressedLength > int.MaxValue)
        {
            throw new InvalidDataException("内置应用负载大小无效。");
        }

        var decoder = new SevenZip.Compression.LZMA.Decoder();
        decoder.SetDecoderProperties(header.AsSpan(12, 5).ToArray());

        using var decoded = new MemoryStream(checked((int)uncompressedLength));
        decoder.Code(payloadStream, decoded, -1, uncompressedLength, null);
        if (decoded.Length != uncompressedLength)
        {
            throw new InvalidDataException("内置应用负载解压不完整。");
        }

        byte[] blob = decoded.GetBuffer();
        int blobLength = checked((int)uncompressedLength);
        BcjX86Filter.Decode(blob, 0, blobLength);
        ExtractArchive(blob, blobLength, destinationDir);
    }

    private static void ExtractArchive(byte[] blob, int blobLength, string destinationDir)
    {
        if (!PayloadFormat.MatchesMagic(blob, 0, PayloadFormat.ArchiveMagic))
        {
            throw new InvalidDataException("内置应用归档格式无效。");
        }

        int cursor = 4;
        if (cursor + 4 > blobLength)
        {
            throw new InvalidDataException("内置应用归档已损坏。");
        }

        int fileCount = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan(cursor));
        cursor += 4;
        if (fileCount < 0 || fileCount > 100_000)
        {
            throw new InvalidDataException("内置应用归档条目数量无效。");
        }

        string destRoot = Path.GetFullPath(destinationDir);
        if (!destRoot.EndsWith(Path.DirectorySeparatorChar))
        {
            destRoot += Path.DirectorySeparatorChar;
        }

        for (int i = 0; i < fileCount; i++)
        {
            if (cursor + 2 > blobLength)
            {
                throw new InvalidDataException("内置应用归档已损坏。");
            }

            int pathLength = BinaryPrimitives.ReadUInt16LittleEndian(blob.AsSpan(cursor));
            cursor += 2;
            if (cursor + pathLength + 12 > blobLength)
            {
                throw new InvalidDataException("内置应用归档已损坏。");
            }

            string relativePath = Encoding.UTF8.GetString(blob, cursor, pathLength);
            cursor += pathLength;
            uint contentLength = BinaryPrimitives.ReadUInt32LittleEndian(blob.AsSpan(cursor));
            cursor += 4;
            ulong dataOffset = BinaryPrimitives.ReadUInt64LittleEndian(blob.AsSpan(cursor));
            cursor += 8;

            string normalized = relativePath.Replace('/', Path.DirectorySeparatorChar);
            if (normalized.Length == 0 || Path.IsPathRooted(normalized))
            {
                throw new InvalidDataException("内置应用归档包含非法路径。");
            }

            string fullDestination = Path.GetFullPath(Path.Combine(destinationDir, normalized));
            if (!fullDestination.StartsWith(destRoot, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("内置应用归档包含越界路径。");
            }

            if (dataOffset > (ulong)blobLength || contentLength > (uint)(blobLength - (int)dataOffset))
            {
                throw new InvalidDataException("内置应用归档数据范围无效。");
            }

            string? parent = Path.GetDirectoryName(fullDestination);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            using var destination = File.Create(fullDestination);
            destination.Write(blob, checked((int)dataOffset), checked((int)contentLength));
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
