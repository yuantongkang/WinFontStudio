using System.Buffers.Binary;
using System.Text;

namespace WinFontStudio.Launcher.Compression;

/// <summary>
/// Shared container layout between PayloadPacker (build time) and the NativeAOT launcher (first run).
///
/// Embedded payload file:
///   "WFS1" (4 bytes) | uncompressedLength (int64 LE) | LZMA properties (5 bytes) | raw LZMA1 stream
///
/// Uncompressed archive (after LZMA decode + x86 BCJ decode):
///   "WFS2" (4 bytes) | fileCount (int32 LE)
///   fileCount * [ pathLength (uint16 LE) | UTF-8 relative path | contentLength (uint32 LE) | dataOffset (uint64 LE) ]
///   file contents at dataOffset, each starting at a 4096-byte boundary.
/// </summary>
public static class PayloadFormat
{
    public static readonly byte[] CompressedMagic = "WFS1"u8.ToArray();
    public static readonly byte[] ArchiveMagic = "WFS2"u8.ToArray();

    public const int CompressedHeaderLength = 4 + 8 + 5;
    public const int DataAlignment = 4096;

    public static long AlignUp(long value, int alignment)
        => (value + alignment - 1) / alignment * alignment;

    public static void WriteUInt16(byte[] buffer, ref int offset, ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset), value);
        offset += 2;
    }

    public static void WriteUInt32(byte[] buffer, ref int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset), value);
        offset += 4;
    }

    public static void WriteUInt64(byte[] buffer, ref int offset, ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(offset), value);
        offset += 8;
    }

    public static void WriteBytes(byte[] buffer, ref int offset, ReadOnlySpan<byte> value)
    {
        value.CopyTo(buffer.AsSpan(offset));
        offset += value.Length;
    }

    public static bool MatchesMagic(byte[] buffer, int offset, byte[] magic)
        => offset >= 0 && offset + magic.Length <= buffer.Length &&
           buffer.AsSpan(offset, magic.Length).SequenceEqual(magic);
}
