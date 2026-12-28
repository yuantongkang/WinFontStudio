using static WinFontStudio.Core.OpenType.BigEndianIO;

namespace WinFontStudio.Core.OpenType;

internal static class GlyphOverlay
{
    public static SfntFont Apply(SfntFont original, TrueTypeFace donor, CancellationToken ct)
    {
        var target = new TrueTypeFace(original);
        var result = original.Clone();
        byte[] Edit(string tag) => result.Tables[tag] = original.Tables[tag].ToArray();
        if (!original.Tables.TryGetValue("OS/2", out var os2) || os2.Length < 64)
            throw new InvalidDataException("原字体的 OS/2 表缺失或不完整。");
        if (os2.Length >= 96 && ReadUInt16(os2, 0) == 3 && (ReadUInt16(os2, 62) & 0x0380) != 0)
            WriteUInt16(Edit("OS/2"), 0, 4);
        result.Tables.Remove("DSIG");
        if (target.Units == donor.Units && original.Tables["glyf"].AsSpan().SequenceEqual(donor.Font.Tables["glyf"]) &&
            original.Tables["loca"].AsSpan().SequenceEqual(donor.Font.Tables["loca"]) &&
            original.Tables["cmap"].AsSpan().SequenceEqual(donor.Font.Tables["cmap"])) return result;
        var replacements = new int[target.Count];
        foreach (var (code, glyph) in target.Characters)
        {
            if (!donor.Characters.TryGetValue(code, out ushort source) || donor.Glyph(source).IsEmpty ||
                (replacements[glyph] != 0 && replacements[glyph] != source))
                replacements[glyph] = -1;
            else
                replacements[glyph] = source;
        }

        byte[] head = Edit("head"), maxp = Edit("maxp"), hhea = Edit("hhea"), hmtx = Edit("hmtx");
        byte[] loca = new byte[(target.Count + 1) * 4];
        var outline = new TrueTypeOutline();
        var variations = GlyphVariations.Create(target, donor);
        using var output = new MemoryStream(original.Tables["glyf"].Length);
        double scale = (double)target.Units / donor.Units;
        int left = short.MaxValue, right = short.MaxValue, extent = short.MinValue;
        int replaced = 0;
        for (int glyph = 0; glyph < target.Count; glyph++)
        {
            if ((glyph & 127) == 0) ct.ThrowIfCancellationRequested();
            WriteUInt32(loca, glyph * 4, (uint)output.Position);
            var data = target.Glyph(glyph);
            int source = replacements[glyph];
            int advance = target.Advance(glyph);
            int bearing = target.Bearing(glyph);
            bool changed = false;
            double scaleX = scale;
            if (source > 0)
            {
                outline.Read(donor, source);
                int donorWidth = donor.Advance(source);
                if (advance > 0 && donorWidth > 0) scaleX = Math.Min(scale, (double)advance / donorWidth);
                double shift = (advance - donorWidth * scaleX) / 2;
                var replacement = outline.Encode(scaleX, scale, shift);
                if (!replacement.IsEmpty)
                {
                    data = replacement;
                    changed = true;
                    replaced++;
                }
            }
            else if (!data.IsEmpty && ReadInt16(data, 0) < 0 && outline.Read(target, glyph, replacements))
            {
                data = outline.Encode(1, 1, 0);
                changed = true;
            }
            if (changed && !data.IsEmpty)
            {
                bearing = ReadInt16(data, 2);
                WriteUInt16(hmtx, target.BearingOffset(glyph), (ushort)bearing);
            }
            variations?.Append(glyph, changed, source, outline, scaleX, scale);
            if (data.IsEmpty) continue;
            int width = ReadInt16(data, 6) - ReadInt16(data, 2);
            left = Math.Min(left, bearing);
            right = Math.Min(right, advance - bearing - width);
            extent = Math.Max(extent, bearing + width);
            for (int axis = 0; axis < 4; axis++)
            {
                int offset = 36 + axis * 2;
                short limit = ReadInt16(head, offset), edge = ReadInt16(data, 2 + axis * 2);
                if (axis < 2 ? edge < limit : edge > limit) WriteUInt16(head, offset, (ushort)edge);
            }
            output.Write(data);
            if ((output.Position & 1) != 0) output.WriteByte(0);
        }
        if (replaced == 0) return result;
        WriteUInt16(hhea, 12, (ushort)checked((short)left));
        WriteUInt16(hhea, 14, (ushort)checked((short)right));
        WriteUInt16(hhea, 16, (ushort)checked((short)extent));
        WriteUInt16(maxp, 6, (ushort)Math.Max(ReadUInt16(maxp, 6), outline.MaxPoints));
        WriteUInt16(maxp, 8, (ushort)Math.Max(ReadUInt16(maxp, 8), outline.MaxContours));
        WriteUInt16(head, 50, 1);
        WriteUInt32(loca, target.Count * 4, (uint)output.Position);
        result.Tables["glyf"] = output.ToArray();
        result.Tables["loca"] = loca;
        if (variations != null) result.Tables["gvar"] = variations.Build();
        foreach (string tag in new[] { "hdmx", "LTSH", "VDMX", "EBDT", "EBLC", "EBSC", "bdat", "bloc", "sbix" })
            result.Tables.Remove(tag);
        return result;
    }
}
