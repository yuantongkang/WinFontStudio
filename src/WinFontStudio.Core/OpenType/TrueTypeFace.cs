using static WinFontStudio.Core.OpenType.BigEndianIO;

namespace WinFontStudio.Core.OpenType;

internal sealed class TrueTypeFace
{
    private readonly byte[] glyphs;
    private readonly int[] offsets;
    private readonly int metricCount;
    private readonly byte[] metrics;
    public SfntFont Font { get; }
    public int Units { get; }
    public int Count => offsets.Length - 1;
    public IReadOnlyDictionary<int, ushort> Characters { get; }

    public TrueTypeFace(SfntFont font)
    {
        Font = font;
        byte[] Table(string tag, int minimum)
        {
            if (!font.Tables.TryGetValue(tag, out var table) || table.Length < minimum)
                throw new InvalidDataException($"字体表 {tag} 缺失或不完整。");
            return table;
        }

        byte[] head = Table("head", 54);
        Units = ReadUInt16(head, 18);
        int count = ReadUInt16(Table("maxp", 32), 4);
        metricCount = ReadUInt16(Table("hhea", 36), 34);
        int format = ReadInt16(head, 50);
        if (Units is < 16 or > 16384 || metricCount == 0 || metricCount > count || format is not (0 or 1))
            throw new InvalidDataException("字体设计单位、字宽数量或轮廓索引格式无效。");
        metrics = Table("hmtx", (count + metricCount) * 2);
        glyphs = Table("glyf", 0);
        byte[] loca = Table("loca", (count + 1) * (format == 0 ? 2 : 4));
        offsets = new int[count + 1];
        for (int index = 0; index <= count; index++)
        {
            uint offset = format == 0 ? ReadUInt16(loca, index * 2) * 2u : ReadUInt32(loca, index * 4);
            if (offset > glyphs.Length || (index > 0 && offset < offsets[index - 1]))
                throw new InvalidDataException("字形轮廓索引越界或顺序错误。");
            offsets[index] = (int)offset;
        }
        Characters = FontInspector.GlyphMap(Table("cmap", 4), count);
    }

    public int Advance(int glyph) => ReadUInt16(metrics, Math.Min(glyph, metricCount - 1) * 4);
    public int BearingOffset(int glyph) => glyph < metricCount ? glyph * 4 + 2 : (metricCount + glyph) * 2;
    public int Bearing(int glyph) => ReadInt16(metrics, BearingOffset(glyph));

    public ReadOnlySpan<byte> Glyph(int glyph)
    {
        if ((uint)glyph >= Count) throw new InvalidDataException("复合字形引用了不存在的部件。");
        int length = offsets[glyph + 1] - offsets[glyph];
        if (length is > 0 and < 10) throw new InvalidDataException("字形轮廓头不完整。");
        return glyphs.AsSpan(offsets[glyph], length);
    }
}
