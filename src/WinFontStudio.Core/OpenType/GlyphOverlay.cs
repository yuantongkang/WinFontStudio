using static WinFontStudio.Core.OpenType.BigEndianIO;

namespace WinFontStudio.Core.OpenType;

internal static class GlyphOverlay
{
    private static readonly char[] IdeographSample =
        "中文系统设置文件管理显示网络字体大小菜单保存打开窗口桌面应用程序设备时间日期语言输入法工具选项名称图标浏览器移动电脑国田目回明東國學書門體設定網頁數據".Distinct().ToArray();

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
        var ideographs = new bool[target.Count];
        foreach (var (code, glyph) in target.Characters)
        {
            if (!donor.Characters.TryGetValue(code, out ushort source) || donor.Glyph(source).IsEmpty ||
                (replacements[glyph] != 0 && replacements[glyph] != source) ||
                KeepSymbol(code, target, glyph, donor, source))
                replacements[glyph] = -1;
            else
            {
                replacements[glyph] = source;
                ideographs[glyph] |= code is >= 0x3400 and <= 0x4DBF or >= 0x4E00 and <= 0x9FFF
                    or >= 0xF900 and <= 0xFAFF or >= 0x20000 and <= 0x2FA1F or >= 0x30000 and <= 0x3347F;
            }
        }

        byte[] head = Edit("head"), maxp = Edit("maxp"), hhea = Edit("hhea"), hmtx = Edit("hmtx");
        byte[] loca = new byte[(target.Count + 1) * 4];
        var outline = new TrueTypeOutline();
        var variations = GlyphVariations.Create(target, donor);
        using var output = new MemoryStream(original.Tables["glyf"].Length);
        double scale = (double)target.Units / donor.Units;
        var han = MeasureIdeographs(target, donor, replacements, scale);
        int ascent = os2.Length >= 78 ? ReadUInt16(os2, 74) : 0;
        int descent = os2.Length >= 78 ? ReadUInt16(os2, 76) : 0;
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
            double scaleX = scale, scaleY = scale;
            if (source > 0)
            {
                outline.Read(donor, source);
                int donorWidth = donor.Advance(source);
                double shiftY = 0;
                if (ideographs[glyph] && han is { } fit && advance > 0 && donorWidth > 0)
                    (scaleX, scaleY, shiftY) = FitIdeograph(donor.Glyph(source), fit, advance, donorWidth, ascent, descent);
                else
                    scaleX = FitWidth(scale, advance, donorWidth);
                double shift = (advance - donorWidth * scaleX) / 2;
                var replacement = outline.Encode(scaleX, scaleY, shift, shiftY);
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
            variations?.Append(glyph, changed, source, outline, scaleX, scaleY);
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

    private static double FitWidth(double scale, int advance, int width) =>
        advance > 0 && width > 0 ? Math.Min(scale, (double)advance / width) : scale;

    private static (double ScaleX, double ScaleY, double ShiftY) FitIdeograph(ReadOnlySpan<byte> bounds,
        (double Scale, double Shift) fit, int advance, int donorWidth, int ascent, int descent)
    {
        var (scale, shift) = fit;
        if (ascent > 0)
        {
            int bottom = ReadInt16(bounds, 4), top = ReadInt16(bounds, 8);
            if ((top - bottom) * scale > ascent + descent)
                scale = (double)(ascent + descent) / (top - bottom);
            shift = Math.Min(ascent - top * scale, Math.Max(-descent - bottom * scale, shift));
        }
        // The glyph is centered on its advance, so both side bearings constrain its width.
        int span = Math.Max(donorWidth - 2 * ReadInt16(bounds, 2), 2 * ReadInt16(bounds, 6) - donorWidth);
        return (FitWidth(scale, advance, span), scale, shift);
    }

    private static bool KeepSymbol(int code, TrueTypeFace target, int glyph, TrueTypeFace donor, int source)
    {
        // Box drawing and block elements must join their neighbours at the same edges.
        if (code is >= 0x2500 and <= 0x259F) return true;
        if (code is not (>= 0x25A0 and <= 0x25FF or >= 0x2190 and <= 0x21FF or >= 0x3001 and <= 0x301F)) return false;
        var original = target.Glyph(glyph);
        if (original.IsEmpty) return false;
        var incoming = donor.Glyph(source);
        double scale = (double)target.Units / donor.Units;
        double x = FitWidth(scale, target.Advance(glyph), donor.Advance(source));
        int width = ReadInt16(original, 6) - ReadInt16(original, 2);
        int height = ReadInt16(original, 8) - ReadInt16(original, 4);
        if (width <= 0 || height <= 0) return false;
        double widthRatio = x * (ReadInt16(incoming, 6) - ReadInt16(incoming, 2)) / width;
        double heightRatio = scale * (ReadInt16(incoming, 8) - ReadInt16(incoming, 4)) / height;
        return widthRatio is < 0.8 or > 1.2 || heightRatio is < 0.8 or > 1.2 ||
               Math.Abs(widthRatio - heightRatio) > 0.15;
    }

    // A single transform per face keeps strokes consistent across characters. Short
    // glyphs such as 一 and unusually tall decorations must not determine the scale.
    private static (double Scale, double Shift)? MeasureIdeographs(TrueTypeFace target, TrueTypeFace donor,
        int[] replacements, double scale)
    {
        Span<double> ratios = stackalloc double[IdeographSample.Length];
        Span<double> targetCenters = stackalloc double[IdeographSample.Length];
        Span<double> donorCenters = stackalloc double[IdeographSample.Length];
        int count = 0;
        foreach (char code in IdeographSample)
        {
            if (!target.Characters.TryGetValue(code, out ushort glyph) || replacements[glyph] <= 0) continue;
            var original = target.Glyph(glyph);
            var incoming = donor.Glyph(replacements[glyph]);
            if (original.IsEmpty) continue;
            int height = ReadInt16(original, 8) - ReadInt16(original, 4);
            int sourceHeight = ReadInt16(incoming, 8) - ReadInt16(incoming, 4);
            if (height < target.Units / 2 || sourceHeight < donor.Units / 2) continue;
            ratios[count] = (double)height / sourceHeight;
            targetCenters[count] = ReadInt16(original, 4) + height * 0.5;
            donorCenters[count] = ReadInt16(incoming, 4) + sourceHeight * 0.5;
            count++;
        }
        if (count < 12) return null;
        ratios[..count].Sort();
        double factor = Math.Clamp(ratios[count / 2], scale * 0.9, scale * 1.1);
        for (int i = 0; i < count; i++) targetCenters[i] -= donorCenters[i] * factor;
        targetCenters[..count].Sort();
        double limit = target.Units * 0.1;
        return (factor, Math.Clamp(targetCenters[count / 2], -limit, limit));
    }
}
