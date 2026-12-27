using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.Intrinsics;
using System.Security.Cryptography;
using System.Text;

namespace WinFontStudio.Core.OpenType;

public static class BigEndianIO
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
        if (Vector128.IsHardwareAccelerated && BitConverter.IsLittleEndian && data.Length >= 16)
        {
            // Each SFNT word is big-endian. Sum four lanes modulo 2^32, then fold them once.
            var reverse = Vector128.Create((byte)3, 2, 1, 0, 7, 6, 5, 4, 11, 10, 9, 8, 15, 14, 13, 12);
            var lanes = Vector128<uint>.Zero;
            while (data.Length >= 16)
            {
                lanes += Vector128.Shuffle(Vector128.Create(data), reverse).AsUInt32();
                data = data[16..];
            }
            sum = Vector128.Sum(lanes);
        }
        while (data.Length >= 4)
        {
            sum += BinaryPrimitives.ReadUInt32BigEndian(data);
            data = data[4..];
        }
        if (!data.IsEmpty)
        {
            Span<byte> tail = stackalloc byte[4];
            tail.Clear();
            data.CopyTo(tail);
            sum += BinaryPrimitives.ReadUInt32BigEndian(tail);
        }

        return sum;
    }

    public static int Pad4(int length) => (length + 3) & ~3;

    internal static byte[] OutputBuffer(byte[] buffer, int length, bool exactSize)
    {
        if (buffer.Length >= length) return buffer;
        // Names vary slightly between faces. Round worker buffers up to a 64 KiB boundary.
        const int block = 64 * 1024;
        int size = exactSize || length > Array.MaxLength - block ? length : (length + block - 1) & -block;
        return GC.AllocateUninitializedArray<byte>(size);
    }

    internal static void CopyPaddedTable(byte[] table, byte[] output, int offset)
    {
        var destination = output.AsSpan(offset, Pad4(table.Length));
        table.CopyTo(destination);
        destination[table.Length..].Clear();
    }

    public static string Sha256Hex(ReadOnlySpan<byte> data) =>
        Convert.ToHexStringLower(SHA256.HashData(data));

    internal static string HashOpenFile(FileStream stream)
    {
        stream.Position = 0;
        if (stream.Length <= 4096) return Convert.ToHexStringLower(SHA256.HashData(stream));
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(128 * 1024);
        try
        {
            int read;
            while ((read = stream.Read(buffer)) > 0) hash.AppendData(buffer, 0, read);
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    public static string Sha256FileHex(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan);
        return HashOpenFile(fs);
    }
}
