using System.Buffers.Binary;
using System.Text;

namespace WinFontStudio.Launcher.Compression;

// The packer and launcher deliberately use the same decoder and directory reader.
internal static class PayloadReader
{
    internal static readonly string[] RequiredFiles =
    [
        "WinFontStudio.exe", "App.xbf", "MainWindow.xbf", "Assets/WinFontStudio.ico",
        "Pages/ReplacePage.xbf", "Pages/TargetsPage.xbf", "Pages/MetricsPage.xbf",
        "Pages/RenderingPage.xbf", "Pages/BackupPage.xbf", "Pages/VerifySettingsPage.xbf"
    ];

    internal static bool HasRequiredFiles(string directory)
    {
        bool Present(string relative) => new FileInfo(Path.Combine(directory, relative)) is { Exists: true, Length: > 0 };
        return RequiredFiles.All(Present) && (Present("WinFontStudio.pri") || Present("resources.pri"));
    }

    internal static byte[] Decode(Stream stream)
    {
        var header = new byte[PayloadFormat.CompressedHeaderLength];
        stream.ReadExactly(header);
        long length = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(4));
        if (!PayloadFormat.MatchesMagic(header, 0, PayloadFormat.CompressedMagic) || length is < 8 or > int.MaxValue)
            throw new InvalidDataException("内置应用负载格式或大小无效。");
        var decoder = new SevenZip.Compression.LZMA.Decoder();
        decoder.SetDecoderProperties(header[12..]);
        using var output = new MemoryStream((int)length);
        decoder.Code(stream, output, -1, length, null);
        if (output.Length != length) throw new InvalidDataException("内置应用负载解压不完整。");
        var data = output.GetBuffer();
        BcjX86Filter.Decode(data, 0, (int)length);
        return data;
    }

    internal readonly record struct Entry(string Name, int Offset, int Length);

    internal static List<Entry> DirectoryEntries(byte[] data)
    {
        if (data.Length < 8 || !PayloadFormat.MatchesMagic(data, 0, PayloadFormat.ArchiveMagic))
            throw new InvalidDataException("应用归档头无效。");
        int count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (count is < 1 or > 100_000) throw new InvalidDataException("应用归档条目数量无效。");
        var entries = new List<Entry>(count);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var utf8 = new UTF8Encoding(false, true);
        int cursor = 8, previousEnd = 0;
        for (int i = 0; i < count; i++)
        {
            if (data.Length - cursor < 14) throw new InvalidDataException("应用归档目录不完整。");
            int size = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(cursor));
            cursor += 2;
            if (size > data.Length - cursor - 12) throw new InvalidDataException("应用归档文件名不完整。");
            string name = utf8.GetString(data, cursor, size);
            cursor += size;
            if (name.IndexOfAny(['\\', ':', '\0']) >= 0 || name.Split('/').Any(part => part is "" or "." or "..") || !names.Add(name))
                throw new InvalidDataException($"应用归档路径无效或重复：{name}");
            int length = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(cursor));
            long offset = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(cursor + 4));
            cursor += 12;
            if (length < 0 || offset < previousEnd || offset % PayloadFormat.DataAlignment != 0 || offset > data.Length - length)
                throw new InvalidDataException($"应用归档文件范围无效：{name}");
            entries.Add(new(name, (int)offset, length));
            previousEnd = (int)offset + length;
        }
        if (entries[0].Offset < cursor) throw new InvalidDataException("应用归档数据与目录重叠。");
        return entries;
    }
}
