using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace WinFontStudio.Core.OpenType;

internal static class BigEndianIO
{
    public static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));

    public static short ReadInt16(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt16BigEndian(data.Slice(offset, 2));

    public static uint ReadUInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));

    public static int ReadInt32(ReadOnlySpan<byte> data, int offset) =>
        BinaryPrimitives.ReadInt32BigEndian(data.Slice(offset, 4));

    public static float ReadFixed1616(ReadOnlySpan<byte> data, int offset) =>
        ReadInt32(data, offset) / 65536f;

    public static string ReadTag(ReadOnlySpan<byte> data, int offset) =>
        Encoding.ASCII.GetString(data.Slice(offset, 4));

    public static void WriteUInt16(Span<byte> data, int offset, ushort value) =>
        BinaryPrimitives.WriteUInt16BigEndian(data.Slice(offset, 2), value);

    public static void WriteUInt32(Span<byte> data, int offset, uint value) =>
        BinaryPrimitives.WriteUInt32BigEndian(data.Slice(offset, 4), value);

    public static void WriteInt32(Span<byte> data, int offset, int value) =>
        BinaryPrimitives.WriteInt32BigEndian(data.Slice(offset, 4), value);

    public static void WriteTag(Span<byte> data, int offset, string tag)
    {
        if (tag.Length != 4) throw new ArgumentException($"SFNT tag must be 4 ASCII chars: {tag}");
        Encoding.ASCII.GetBytes(tag, data.Slice(offset, 4));
    }

    public static void WriteUInt16(Stream stream, ushort value)
    {
        Span<byte> buf = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(buf, value);
        stream.Write(buf);
    }

    public static void WriteUInt32(Stream stream, uint value)
    {
        Span<byte> buf = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buf, value);
        stream.Write(buf);
    }

    public static void WriteTag(Stream stream, string tag)
    {
        if (tag.Length != 4) throw new ArgumentException($"SFNT tag must be 4 ASCII chars: {tag}");
        Span<byte> buf = stackalloc byte[4];
        Encoding.ASCII.GetBytes(tag, buf);
        stream.Write(buf);
    }

    public static uint ComputeTableChecksum(ReadOnlySpan<byte> data)
    {
        uint sum = 0;
        int fullWords = data.Length / 4;
        for (int i = 0; i < fullWords; i++)
        {
            sum += BinaryPrimitives.ReadUInt32BigEndian(data.Slice(i * 4, 4));
        }

        int rem = data.Length % 4;
        if (rem > 0)
        {
            Span<byte> tail = stackalloc byte[4];
            tail.Clear();
            data.Slice(fullWords * 4, rem).CopyTo(tail);
            sum += BinaryPrimitives.ReadUInt32BigEndian(tail);
        }

        return sum;
    }

    public static int Pad4(int length) => (length + 3) & ~3;

    public static string Sha256Hex(ReadOnlySpan<byte> data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string Sha256FileHex(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }
}
