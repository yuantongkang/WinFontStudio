using System.Text;
using WinFontStudio.Launcher.Compression;
using Xunit;

namespace WinFontStudio.Core.Tests;

public sealed class PayloadReaderTests
{
    private static byte[] Archive(params (string Name, int Offset, int Size)[] files)
    {
        byte[] bytes = new byte[12288];
        int cursor = 0;
        PayloadFormat.WriteBytes(bytes, ref cursor, PayloadFormat.ArchiveMagic);
        PayloadFormat.WriteUInt32(bytes, ref cursor, (uint)files.Length);
        foreach (var file in files)
        {
            byte[] name = Encoding.UTF8.GetBytes(file.Name);
            PayloadFormat.WriteUInt16(bytes, ref cursor, (ushort)name.Length);
            PayloadFormat.WriteBytes(bytes, ref cursor, name);
            PayloadFormat.WriteUInt32(bytes, ref cursor, (uint)file.Size);
            PayloadFormat.WriteUInt64(bytes, ref cursor, (ulong)file.Offset);
        }
        return bytes;
    }

    [Fact]
    public void ArchiveReaderAcceptsPackerLayoutAndRejectsTruncation()
    {
        byte[] data = Archive(("App.xbf", 4096, 100), ("Pages/BackupPage.xbf", 8192, 4096));
        var entries = PayloadReader.DirectoryEntries(data);
        Assert.Equal(2, entries.Count);
        Assert.Equal("Pages/BackupPage.xbf", entries[1].Name);
        Assert.Throws<InvalidDataException>(() => PayloadReader.DirectoryEntries(data[..^1]));
        Assert.Throws<InvalidDataException>(() => PayloadReader.DirectoryEntries(data[..13]));
        Assert.Throws<EndOfStreamException>(() => PayloadReader.Decode(new MemoryStream(new byte[4])));
    }

    [Theory]
    [InlineData("App.xbf", 8192)]
    [InlineData("pages/../test.xbf", 8192)]
    [InlineData("page.xbf", 4096)]
    [InlineData("page.xbf", 8000)]
    public void InvalidDirectoryIsRejectedBeforeExtraction(string name, int offset)
    {
        var data = Archive(("app.xbf", 4096, 16), (name, offset, 100));
        Assert.Throws<InvalidDataException>(() => PayloadReader.DirectoryEntries(data));
    }

    [Fact]
    public void MissingOrEmptyPageInvalidatesTheRuntimeCache()
    {
        var dir = Directory.CreateTempSubdirectory("wfs-runtime-");
        try
        {
            foreach (string name in PayloadReader.RequiredFiles.Append("resources.pri"))
            {
                string path = Path.Combine(dir.FullName, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, name);
            }
            Assert.True(PayloadReader.HasRequiredFiles(dir.FullName));
            string page = Path.Combine(dir.FullName, "Pages/BackupPage.xbf");
            File.WriteAllBytes(page, []);
            Assert.False(PayloadReader.HasRequiredFiles(dir.FullName));
            File.Delete(page);
            Assert.False(PayloadReader.HasRequiredFiles(dir.FullName));
        }
        finally { dir.Delete(true); }
    }
}
