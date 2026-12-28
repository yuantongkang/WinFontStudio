using static WinFontStudio.Core.OpenType.BigEndianIO;

namespace WinFontStudio.Core.OpenType;

internal sealed class GlyphVariations
{
    private sealed class Index
    {
        private readonly byte[] table;
        private readonly int[] offsets;
        public readonly string[] Axes;
        public readonly byte[] Tuples;

        public Index(TrueTypeFace face)
        {
            table = face.Font.Tables["gvar"];
            int axes = ReadUInt16(table, 4);
            if (axes == 0 || !face.Font.Tables.TryGetValue("fvar", out var fvar) ||
                ReadUInt16(fvar, 8) != axes || ReadUInt16(table, 12) != face.Count)
                throw new InvalidDataException("可变字体的轴数或字形数不一致。");
            Axes = new string[axes];
            for (int axis = 0; axis < axes; axis++)
                Axes[axis] = ReadTag(fvar, ReadUInt16(fvar, 4) + axis * ReadUInt16(fvar, 10));
            int tupleSize = checked(ReadUInt16(table, 6) * axes * 2);
            Tuples = table.AsSpan((int)ReadUInt32(table, 8), tupleSize).ToArray();
            int start = checked((int)ReadUInt32(table, 16));
            bool wide = (ReadUInt16(table, 14) & 1) != 0;
            offsets = new int[face.Count + 1];
            for (int glyph = 0; glyph <= face.Count; glyph++)
            {
                int offset = wide ? checked((int)ReadUInt32(table, 20 + glyph * 4)) : ReadUInt16(table, 20 + glyph * 2) * 2;
                offsets[glyph] = checked(start + offset);
                if (offsets[glyph] > table.Length || glyph > 0 && offsets[glyph] < offsets[glyph - 1])
                    throw new InvalidDataException("可变字形索引无效。");
            }
        }

        public ReadOnlySpan<byte> Get(int glyph) => table.AsSpan(offsets[glyph], offsets[glyph + 1] - offsets[glyph]);
    }

    private readonly Index original;
    private readonly Index? source;
    private readonly TrueTypeFace donor;
    private readonly int[] axes;
    private readonly byte[] directory;
    private readonly MemoryStream blocks = new();

    public static GlyphVariations? Create(TrueTypeFace target, TrueTypeFace donor) =>
        target.Font.Tables.ContainsKey("gvar") ? new GlyphVariations(target, donor) : null;

    private GlyphVariations(TrueTypeFace target, TrueTypeFace donor)
    {
        this.donor = donor;
        original = new Index(target);
        if (donor.Font.Tables.ContainsKey("gvar"))
        {
            var candidate = new Index(donor);
            if (candidate.Axes.All(original.Axes.Contains)) source = candidate;
        }
        axes = original.Axes.Select(tag => source == null ? -1 : Array.IndexOf(source.Axes, tag)).ToArray();
        directory = new byte[20 + (target.Count + 1) * 4];
        target.Font.Tables["gvar"].AsSpan(0, 20).CopyTo(directory);
        WriteUInt32(directory, 8, (uint)directory.Length);
        WriteUInt16(directory, 14, 1);
        WriteUInt32(directory, 16, (uint)(directory.Length + original.Tuples.Length));
    }

    public void Append(int glyph, bool changed, int replacement, TrueTypeOutline outline, double scaleX, double scaleY)
    {
        if (!changed) blocks.Write(original.Get(glyph));
        else if (source != null && replacement > 0 && outline.PointCount > 0)
        {
            headers.SetLength(0);
            deltas.SetLength(0);
            tupleCount = 0;
            if (outline.Components.Count == 0)
                Transfer(source.Get(replacement), outline.PointCount, scaleX, scaleY, 0, null);
            else
            {
                Transfer(source.Get(replacement), outline.Components.Count, scaleX, scaleY, 0, outline.Components);
                foreach (var component in outline.Components)
                {
                    if (!component.TranslatedOnly || component.Count == 0 || ReadInt16(donor.Glyph(component.Glyph), 0) <= 0) continue;
                    Transfer(source.Get(component.Glyph), component.Count, scaleX, scaleY, component.First, null);
                }
            }
            if (tupleCount > 0)
            {
                if (tupleCount > 4095) throw new InvalidDataException("可变字形的元组过多。");
                WriteUInt16(blocks, (ushort)tupleCount);
                WriteUInt16(blocks, checked((ushort)(headers.Length + 4)));
                headers.WriteTo(blocks);
                deltas.WriteTo(blocks);
            }
        }
        WriteUInt32(directory, 20 + (glyph + 1) * 4, (uint)blocks.Length);
    }

    public byte[] Build()
    {
        var data = new byte[checked(directory.Length + original.Tuples.Length + (int)blocks.Length)];
        directory.CopyTo(data, 0);
        original.Tuples.CopyTo(data, directory.Length);
        blocks.GetBuffer().AsSpan(0, (int)blocks.Length).CopyTo(data.AsSpan(directory.Length + original.Tuples.Length));
        return data;
    }

    private readonly MemoryStream headers = new();
    private readonly MemoryStream deltas = new();
    private int tupleCount;
    private readonly List<int> selection = [];
    private readonly List<int> horizontal = [];
    private readonly List<int> vertical = [];

    private void Transfer(ReadOnlySpan<byte> block, int count, double scaleX, double scaleY, int first,
        List<TrueTypeOutline.Component>? components)
    {
        if (source == null || block.IsEmpty) return;
        int flags = ReadUInt16(block, 0);
        int header = 4, payload = ReadUInt16(block, 2);
        int[]? shared = (flags & 0x8000) != 0 ? ReadPoints(block, ref payload, count + 4) : null;
        int tupleSize = source.Axes.Length * 2;
        for (int index = 0; index < (flags & 0xFFF); index++)
        {
            int length = ReadUInt16(block, header);
            int kind = ReadUInt16(block, header + 2);
            header += 4;
            var data = block.Slice(payload, length);
            payload += length;
            var peak = (kind & 0x8000) == 0 ? source.Tuples.AsSpan((kind & 0xfff) * tupleSize, tupleSize) : block.Slice(header, tupleSize);
            if ((kind & 0x8000) != 0) header += tupleSize;
            var bounds = block.Slice(header, (kind & 0x4000) == 0 ? 0 : tupleSize * 2);
            header += bounds.Length;
            if (header > ReadUInt16(block, 2)) throw new InvalidDataException("可变轮廓的元组目录已损坏。");
            int cursor = 0;
            var indices = (kind & 0x2000) != 0 ? ReadPoints(data, ref cursor, count + 4) : shared;
            int size = indices?.Length ?? count + 4;
            var dx = ReadDeltas(data, ref cursor, size);
            var dy = ReadDeltas(data, ref cursor, size);
            selection.Clear();
            horizontal.Clear();
            vertical.Clear();
            for (int point = 0; point < size; point++)
            {
                int local = indices?[point] ?? point;
                if (local >= count) break;
                int start = components?[local].First ?? first + local;
                int range = components?[local].Count ?? 1;
                for (int offset = 0; offset < range; offset++)
                {
                    selection.Add(start + offset);
                    horizontal.Add(checked((short)Math.Round(dx[point] * scaleX)));
                    vertical.Add(checked((short)Math.Round(dy[point] * scaleY)));
                }
            }
            if (selection.Count == 0) continue;
            tupleCount++;
            long position = deltas.Position;
            WritePoints();
            WriteDeltas(horizontal);
            WriteDeltas(vertical);
            WriteUInt16(headers, checked((ushort)(deltas.Position - position)));
            WriteUInt16(headers, (ushort)(0xA000 | (kind & 0x4000)));
            WriteTuple(peak);
            if (bounds.IsEmpty) continue;
            WriteTuple(bounds[..tupleSize]);
            WriteTuple(bounds[tupleSize..]);
        }
    }

    private void WriteTuple(ReadOnlySpan<byte> coordinates)
    {
        foreach (int axis in axes) WriteUInt16(headers, axis < 0 ? (ushort)0 : ReadUInt16(coordinates, axis * 2));
    }

    private static int[]? ReadPoints(ReadOnlySpan<byte> data, ref int cursor, int maximum)
    {
        int count = data[cursor++];
        if (count >= 128) count = (count & 127) * 256 + data[cursor++];
        if (count == 0) return null;
        if (count > maximum) throw new InvalidDataException("可变轮廓的点数无效。");
        var result = new int[count];
        int point = 0;
        for (int index = 0; index < count;)
        {
            int control = data[cursor++];
            int run = (control & 127) + 1;
            if (index + run > count) throw new InvalidDataException("可变轮廓的点数无效。");
            for (int repeat = 0; repeat < run; repeat++)
            {
                point += control < 128 ? data[cursor++] : ReadUInt16(data, cursor);
                if (control >= 128) cursor += 2;
                if (point >= maximum || index > 0 && point <= result[index - 1])
                    throw new InvalidDataException("可变轮廓的点索引无效。");
                result[index++] = point;
            }
        }
        return result;
    }

    private void WritePoints()
    {
        if (selection.Count > 32767) throw new InvalidDataException("可变轮廓的点数超出限制。");
        if (selection.Count < 128) deltas.WriteByte((byte)selection.Count);
        else WriteUInt16(deltas, (ushort)(selection.Count | 0x8000));
        int previous = 0;
        for (int start = 0; start < selection.Count;)
        {
            int run = Math.Min(128, selection.Count - start);
            bool wide = selection[start + run - 1] - previous > 255;
            deltas.WriteByte((byte)((wide ? 128 : 0) | (run - 1)));
            for (int index = 0; index < run; index++)
            {
                int point = selection[start++];
                if (wide) WriteUInt16(deltas, (ushort)(point - previous));
                else deltas.WriteByte((byte)(point - previous));
                previous = point;
            }
        }
    }

    private static int[] ReadDeltas(ReadOnlySpan<byte> data, ref int cursor, int count)
    {
        var values = new int[count];
        for (int index = 0; index < count;)
        {
            int control = data[cursor++];
            int run = (control & 63) + 1;
            if (run + index > count) throw new InvalidDataException("可变字形的偏移数量无效。");
            for (int repeat = 0; repeat < run; repeat++)
            {
                values[index++] = (control >> 6) switch
                {
                    0 => (sbyte)data[cursor++],
                    1 => ReadInt16(data, cursor),
                    2 => 0,
                    _ => ReadInt32(data, cursor)
                };
                if (control >> 6 == 1) cursor += 2;
                if (control >> 6 == 3) cursor += 4;
            }
        }
        return values;
    }

    private void WriteDeltas(List<int> values)
    {
        for (int index = 0; index < values.Count;)
        {
            int run = Math.Min(64, values.Count - index);
            bool wide = false;
            for (int offset = 0; offset < run; offset++)
                wide |= values[index + offset] is < -128 or > 127;
            deltas.WriteByte((byte)((wide ? 64 : 0) | (run - 1)));
            for (int offset = 0; offset < run; offset++)
            {
                if (wide) WriteUInt16(deltas, (ushort)values[index++]);
                else deltas.WriteByte((byte)values[index++]);
            }
        }
    }
}
