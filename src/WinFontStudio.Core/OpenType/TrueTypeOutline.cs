using static WinFontStudio.Core.OpenType.BigEndianIO;

namespace WinFontStudio.Core.OpenType;

internal sealed class TrueTypeOutline
{
    private struct Point
    {
        public double X, Y;
        public byte Flags;
    }

    private Point[] points = new Point[128];
    private readonly List<int> ends = [];
    private byte[] encoded = [];
    private int components;
    private int count;
    public int PointCount => count;
    public readonly record struct Component(int Glyph, int First, int Count, bool TranslatedOnly);
    public List<Component> Components { get; } = [];
    public int MaxPoints { get; private set; }
    public int MaxContours { get; private set; }

    public void Clear()
    {
        count = components = 0;
        Components.Clear();
        ends.Clear();
    }

    public void AddPoint(double x, double y, bool onCurve)
    {
        if (count >= ushort.MaxValue) throw new InvalidDataException("字形的轮廓点过多。");
        if (count == points.Length) Array.Resize(ref points, points.Length * 2);
        points[count++] = new Point { X = x, Y = y, Flags = (byte)(onCurve ? 1 : 0) };
    }

    public void EndContour()
    {
        if (count == 0 || ends.Count >= short.MaxValue || ends.Count > 0 && ends[^1] == count - 1)
            throw new InvalidDataException("字形的轮廓端点无效。");
        ends.Add(count - 1);
    }

    public bool Read(TrueTypeFace face, int glyph, int[]? replacements = null)
    {
        Clear();
        try { return Append(face, glyph, 0, replacements); }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException($"字形 {glyph} 的轮廓数据无效。", ex);
        }
    }

    private bool Append(TrueTypeFace face, int glyph, int depth, int[]? replacements)
    {
        if (depth > 32 || ++components > 4096) throw new InvalidDataException("复合字形嵌套过多或存在循环引用。");
        var data = face.Glyph(glyph);
        if (data.IsEmpty) return false;
        int contours = ReadInt16(data, 0);
        if (contours >= 0)
        {
            if (contours > 0) AppendSimple(data, contours);
            return false;
        }

        int start = count, cursor = 10;
        bool touched = false;
        int flags;
        do
        {
            flags = ReadUInt16(data, cursor);
            int child = ReadUInt16(data, cursor + 2);
            cursor += 4;
            bool xy = (flags & 2) != 0;
            int first, second;
            if ((flags & 1) != 0)
            {
                first = xy ? ReadInt16(data, cursor) : ReadUInt16(data, cursor);
                second = xy ? ReadInt16(data, cursor + 2) : ReadUInt16(data, cursor + 2);
                cursor += 4;
            }
            else
            {
                first = xy ? (sbyte)data[cursor] : data[cursor];
                second = xy ? (sbyte)data[cursor + 1] : data[cursor + 1];
                cursor += 2;
            }
            double xx = 1, yy = 1, xyScale = 0, yxScale = 0;
            if ((flags & 0x80) != 0)
            {
                xx = ReadInt16(data, cursor) / 16384.0;
                xyScale = ReadInt16(data, cursor + 2) / 16384.0;
                yxScale = ReadInt16(data, cursor + 4) / 16384.0;
                yy = ReadInt16(data, cursor + 6) / 16384.0;
                cursor += 8;
            }
            else if ((flags & 0x40) != 0)
            {
                xx = ReadInt16(data, cursor) / 16384.0;
                yy = ReadInt16(data, cursor + 2) / 16384.0;
                cursor += 4;
            }
            else if ((flags & 8) != 0)
            {
                xx = yy = ReadInt16(data, cursor) / 16384.0;
                cursor += 2;
            }

            int childStart = count;
            touched |= Append(face, child, depth + 1, replacements);
            touched |= replacements != null && replacements[child] > 0;
            if (depth == 0) Components.Add(new(child, childStart, count - childStart, xy && (flags & 0xC8) == 0));
            for (int index = childStart; index < count; index++)
            {
                ref var point = ref points[index];
                (point.X, point.Y) = (xx * point.X + yxScale * point.Y, xyScale * point.X + yy * point.Y);
            }
            double dx = first, dy = second;
            if (!xy)
            {
                if (first >= childStart - start || second >= count - childStart)
                    throw new InvalidDataException("复合字形的连接点不存在。");
                dx = points[start + first].X - points[childStart + second].X;
                dy = points[start + first].Y - points[childStart + second].Y;
            }
            else if ((flags & 0x800) != 0)
            {
                dx *= Math.Sqrt(xx * xx + xyScale * xyScale);
                dy *= Math.Sqrt(yy * yy + yxScale * yxScale);
            }
            for (int index = childStart; index < count; index++)
            {
                points[index].X += dx;
                points[index].Y += dy;
            }
        } while ((flags & 0x20) != 0);
        return touched;
    }

    private void AppendSimple(ReadOnlySpan<byte> data, int contours)
    {
        int start = count;
        int cursor = 10;
        for (int contour = 0; contour < contours; contour++)
        {
            int end = start + ReadUInt16(data, cursor);
            if (end < count || end >= ushort.MaxValue || ends.Count >= short.MaxValue)
                throw new InvalidDataException("字形的轮廓端点无效。");
            ends.Add(end);
            count = end + 1;
            cursor += 2;
        }
        if (count > points.Length) Array.Resize(ref points, Math.Max(points.Length * 2, count));
        cursor += 2 + ReadUInt16(data, cursor);
        for (int index = start; index < count;)
        {
            byte flags = data[cursor++];
            int run = (flags & 8) != 0 ? data[cursor++] + 1 : 1;
            if (index + run > count) throw new InvalidDataException("轮廓标记数量超过点数。");
            for (int repeat = 0; repeat < run; repeat++) points[index++].Flags = flags;
        }
        for (int axis = 0; axis < 2; axis++)
        {
            int coordinate = 0;
            for (int index = start; index < count; index++)
            {
                int flags = points[index].Flags >> axis;
                if ((flags & 2) != 0)
                {
                    int delta = data[cursor++];
                    coordinate += (flags & 16) != 0 ? delta : -delta;
                }
                else if ((flags & 16) == 0)
                {
                    coordinate += ReadInt16(data, cursor);
                    cursor += 2;
                }
                if (axis == 0) points[index].X = coordinate;
                else points[index].Y = coordinate;
            }
        }
    }

    public ReadOnlySpan<byte> Encode(double scaleX, double scaleY, double shift, double shiftY = 0)
    {
        if (count == 0) return [];
        MaxPoints = Math.Max(MaxPoints, count);
        MaxContours = Math.Max(MaxContours, ends.Count);
        int flagsStart = 12 + ends.Count * 2;
        int cursor = flagsStart + count;
        encoded = OutputBuffer(encoded, flagsStart + count * 5, false);
        WriteUInt16(encoded, 0, (ushort)ends.Count);
        for (int index = 0; index < ends.Count; index++) WriteUInt16(encoded, 10 + index * 2, (ushort)ends[index]);
        WriteUInt16(encoded, flagsStart - 2, 0);
        for (int index = 0; index < count; index++) encoded[flagsStart + index] = (byte)(points[index].Flags & 1);
        if (components > 1 || (points[0].Flags & 0x40) != 0) encoded[flagsStart] |= 0x40;
        for (int axis = 0; axis < 2; axis++)
        {
            int previous = 0, minimum = short.MaxValue, maximum = short.MinValue;
            for (int index = 0; index < count; index++)
            {
                double value = axis == 0 ? points[index].X * scaleX + shift : points[index].Y * scaleY + shiftY;
                int coordinate = checked((short)Math.Round(value));
                minimum = Math.Min(minimum, coordinate);
                maximum = Math.Max(maximum, coordinate);
                int delta = coordinate - previous;
                previous = coordinate;
                if (delta == 0) encoded[flagsStart + index] |= (byte)(16 << axis);
                else if (Math.Abs(delta) <= 255)
                {
                    encoded[flagsStart + index] |= (byte)((delta > 0 ? 18 : 2) << axis);
                    encoded[cursor++] = (byte)Math.Abs(delta);
                }
                else
                {
                    WriteUInt16(encoded, cursor, (ushort)checked((short)delta));
                    cursor += 2;
                }
            }
            WriteUInt16(encoded, 2 + axis * 2, (ushort)minimum);
            WriteUInt16(encoded, 6 + axis * 2, (ushort)maximum);
        }
        return encoded.AsSpan(0, cursor);
    }
}
