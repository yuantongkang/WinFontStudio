using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using SevenZip;
using WinFontStudio.Launcher.Compression;

namespace PayloadPacker;

internal static class Program
{
    private const int DictionarySize = 64 * 1024 * 1024;

    private static readonly HashSet<string> ExcludedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        // .NET diagnostics / debugger / alternative GC files: never loaded by the app at runtime.
        "Microsoft.DiaSymReader.Native.amd64.dll",
        "mscordaccore.dll",
        "mscordbi.dll",
        "createdump.exe",
        "clretwrc.dll",
        "clrgcexp.dll",
        "clrgc.dll",
        "mscorrc.dll",

        // Windows App SDK components unused by this desktop app (verified against loaded modules on Windows 11).
        "DwmSceneI.dll",
        "Microsoft.Web.WebView2.Core.dll",
        "WebView2Loader.dll",
        "msquic.dll",
        "Microsoft.WindowsAppRuntime.Bootstrap.dll",
        "RestartAgent.exe",
        "PushNotificationsLongRunningTask.ProxyStub.dll",
        "Microsoft.Windows.ApplicationModel.Background.UniversalBGTask.dll",
        "Microsoft.UI.Designer.dll",
        "Microsoft.UI.Xaml.Internal.dll",
    };

    private static readonly HashSet<string> KeptLocaleDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        "zh-CN",
        "en-US",
    };

    private static readonly Regex LocaleDirectoryRegex = new(
        @"^[a-z]{2,3}(-[A-Za-z0-9]{2,8}){1,2}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] RequiredFiles =
    {
        "WinFontStudio.exe",
        "App.xbf",
        "MainWindow.xbf",
        "Pages/ReplacePage.xbf",
        "Assets/WinFontStudio.ico",
    };

    private sealed record ArchiveEntry(string RelativePath, string FullPath, int Length, ulong Offset);

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length != 2)
            {
                Console.Error.WriteLine("Usage: PayloadPacker <publish-dir> <output.bin>");
                return 1;
            }

            Run(Path.GetFullPath(args[0]), Path.GetFullPath(args[1]));
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("PayloadPacker failed: " + ex);
            return 1;
        }
    }

    private static void Run(string inputDir, string outputPath)
    {
        if (!Directory.Exists(inputDir))
        {
            throw new DirectoryNotFoundException($"Publish directory not found: {inputDir}");
        }

        PruneUnusedFiles(inputDir);
        VerifyRequiredFiles(inputDir);

        string? outputDir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        List<ArchiveEntry> entries = BuildEntries(inputDir);
        long headerLength = 4 + 4;
        foreach (ArchiveEntry entry in entries)
        {
            string relative = entry.RelativePath;
            headerLength += 2 + Encoding.UTF8.GetByteCount(relative) + 4 + 8;
        }

        long dataStart = PayloadFormat.AlignUp(headerLength, PayloadFormat.DataAlignment);
        long dataPosition = dataStart;
        var placed = new List<ArchiveEntry>(entries.Count);
        foreach (ArchiveEntry entry in entries)
        {
            placed.Add(entry with { Offset = (ulong)dataPosition });
            dataPosition = PayloadFormat.AlignUp(dataPosition + entry.Length, PayloadFormat.DataAlignment);
        }

        int totalLength = checked((int)dataPosition);
        byte[] blob = new byte[totalLength];
        int cursor = 0;
        PayloadFormat.WriteBytes(blob, ref cursor, PayloadFormat.ArchiveMagic);
        PayloadFormat.WriteUInt32(blob, ref cursor, (uint)placed.Count);

        foreach (ArchiveEntry entry in placed)
        {
            byte[] pathBytes = Encoding.UTF8.GetBytes(entry.RelativePath);
            PayloadFormat.WriteUInt16(blob, ref cursor, checked((ushort)pathBytes.Length));
            PayloadFormat.WriteBytes(blob, ref cursor, pathBytes);
            PayloadFormat.WriteUInt32(blob, ref cursor, checked((uint)entry.Length));
            PayloadFormat.WriteUInt64(blob, ref cursor, entry.Offset);
        }

        foreach (ArchiveEntry entry in placed)
        {
            using FileStream source = File.OpenRead(entry.FullPath);
            source.ReadExactly(blob.AsSpan(checked((int)entry.Offset), entry.Length));
        }

        byte[] expectedHash = SHA256.HashData(blob);

        // x86 CALL/JMP preprocessing makes the compressed payload ~1.4 MiB smaller.
        BcjX86Filter.Encode(blob, 0, blob.Length);

        using (FileStream output = File.Create(outputPath))
        {
            output.Write(PayloadFormat.CompressedMagic);
            Span<byte> lengthBytes = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(lengthBytes, blob.Length);
            output.Write(lengthBytes);

            var encoder = new SevenZip.Compression.LZMA.Encoder();
            CoderPropID[] propIds =
            {
                CoderPropID.DictionarySize,
                CoderPropID.PosStateBits,
                CoderPropID.LitContextBits,
                CoderPropID.LitPosBits,
                CoderPropID.Algorithm,
                CoderPropID.NumFastBytes,
                CoderPropID.MatchFinder,
                CoderPropID.EndMarker,
            };
            object[] properties =
            {
                DictionarySize,
                2,
                3,
                0,
                2,
                128,
                "bt4",
                false,
            };
            encoder.SetCoderProperties(propIds, properties);
            encoder.WriteCoderProperties(output);

            using var input = new MemoryStream(blob, writable: false);
            encoder.Code(input, output, -1, -1, null);
        }

        VerifyPayload(outputPath, blob.Length, expectedHash);

        long compressedLength = new FileInfo(outputPath).Length;
        Console.WriteLine(
            $"Payload packed: {outputPath} ({compressedLength / 1048576.0:F2} MiB, raw {blob.Length / 1048576.0:F2} MiB, files {placed.Count})");
    }

    private static void PruneUnusedFiles(string inputDir)
    {
        int removedCount = 0;
        long removedBytes = 0;

        foreach (string directory in Directory.GetDirectories(inputDir))
        {
            string name = Path.GetFileName(directory);
            if (LocaleDirectoryRegex.IsMatch(name) && !KeptLocaleDirectories.Contains(name))
            {
                removedCount += CountFiles(directory);
                removedBytes += SumBytes(directory);
                Directory.Delete(directory, recursive: true);
            }
        }

        foreach (string file in Directory.EnumerateFiles(inputDir, "*", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            string relative = Path.GetRelativePath(inputDir, file).Replace('\\', '/');

            bool shouldRemove =
                ExcludedFileNames.Contains(name) ||
                name.StartsWith("mscordaccore_", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".winmd", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase) ||
                relative.Equals("Microsoft.UI.Xaml/Assets/map.html", StringComparison.OrdinalIgnoreCase);

            if (!shouldRemove) continue;

            removedCount++;
            removedBytes += new FileInfo(file).Length;
            File.Delete(file);
        }

        Console.WriteLine($"Pruned {removedCount} unused files ({removedBytes / 1048576.0:F2} MiB raw)");
    }

    private static int CountFiles(string directory)
        => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Count();

    private static long SumBytes(string directory)
        => Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);

    private static void VerifyRequiredFiles(string inputDir)
    {
        foreach (string required in RequiredFiles)
        {
            if (!File.Exists(Path.Combine(inputDir, required.Replace('/', Path.DirectorySeparatorChar))))
            {
                throw new InvalidOperationException($"Missing required WinUI 3 asset in publish output: {required}");
            }
        }

        if (!File.Exists(Path.Combine(inputDir, "WinFontStudio.pri")) &&
            !File.Exists(Path.Combine(inputDir, "resources.pri")))
        {
            throw new InvalidOperationException($"Missing required WinUI 3 app PRI (resources.pri or WinFontStudio.pri) in {inputDir}");
        }
    }

    private static List<ArchiveEntry> BuildEntries(string inputDir)
    {
        var entries = new List<ArchiveEntry>();
        foreach (string file in Directory.EnumerateFiles(inputDir, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(inputDir, file).Replace('\\', '/');
            long length = new FileInfo(file).Length;
            if (length > int.MaxValue)
            {
                throw new InvalidOperationException($"File too large for payload archive: {relative}");
            }
            entries.Add(new ArchiveEntry(relative, file, (int)length, 0));
        }

        entries.Sort((a, b) => StringComparer.Ordinal.Compare(a.RelativePath, b.RelativePath));
        return entries;
    }

    private static void VerifyPayload(string payloadPath, long expectedLength, byte[] expectedHash)
    {
        using FileStream stream = File.OpenRead(payloadPath);
        byte[] header = new byte[PayloadFormat.CompressedHeaderLength];
        stream.ReadExactly(header);

        if (!PayloadFormat.MatchesMagic(header, 0, PayloadFormat.CompressedMagic))
        {
            throw new InvalidOperationException("Packed payload has an invalid header.");
        }

        long uncompressedLength = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(4, 8));
        if (uncompressedLength != expectedLength)
        {
            throw new InvalidOperationException($"Packed payload size mismatch: {uncompressedLength} != {expectedLength}");
        }

        var decoder = new SevenZip.Compression.LZMA.Decoder();
        decoder.SetDecoderProperties(header.AsSpan(12, 5).ToArray());

        using var decoded = new MemoryStream(checked((int)uncompressedLength));
        decoder.Code(stream, decoded, stream.Length - PayloadFormat.CompressedHeaderLength, uncompressedLength, null);
        if (decoded.Length != uncompressedLength)
        {
            throw new InvalidOperationException("Packed payload did not round-trip to the expected length.");
        }

        byte[] buffer = decoded.GetBuffer();
        int length = checked((int)uncompressedLength);
        BcjX86Filter.Decode(buffer, 0, length);
        byte[] actualHash = SHA256.HashData(buffer.AsSpan(0, length));
        if (!CryptographicOperations.FixedTimeEquals(actualHash, expectedHash))
        {
            throw new InvalidOperationException("Packed payload round-trip hash mismatch.");
        }
    }
}
