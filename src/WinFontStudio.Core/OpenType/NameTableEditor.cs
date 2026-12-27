using System.Text;
using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.OpenType;

public sealed record NameRecordEntry(
    ushort PlatformId,
    ushort EncodingId,
    ushort LanguageId,
    ushort NameId,
    byte[] RawBytes)
{
    public string DecodeString()
    {
        if (PlatformId == 3 || PlatformId == 0)
        {
            return Encoding.BigEndianUnicode.GetString(RawBytes);
        }

        if (PlatformId == 1 && EncodingId == 0)
        {
            return Encoding.Latin1.GetString(RawBytes);
        }

        return Encoding.UTF8.GetString(RawBytes);
    }
}

public static class NameTableEditor
{
    private static readonly HashSet<ushort> PreservedMetadataIds = new()
    {
        0,  // Copyright
        5,  // Version
        7,  // Trademark
        8,  // Manufacturer
        9,  // Designer
        10, // Description
        11, // Vendor URL
        12, // Designer URL
        13, // License
        14, // License Info URL
        19  // Sample text
    };

    private static bool TryReadText(ReadOnlySpan<byte> table, int record, int storage, out ReadOnlySpan<byte> text)
    {
        int length = BigEndianIO.ReadUInt16(table, record + 8);
        int offset = storage + BigEndianIO.ReadUInt16(table, record + 10);
        if (offset + length > table.Length)
        {
            text = default;
            return false;
        }
        text = table.Slice(offset, length);
        return true;
    }

    internal static bool ContainsWindowsFamilyName(ReadOnlySpan<byte> table, string expected)
    {
        if (table.Length < 6) return false;
        int count = Math.Min(BigEndianIO.ReadUInt16(table, 2), (table.Length - 6) / 12);
        int storage = BigEndianIO.ReadUInt16(table, 4);
        for (int i = 0; i < count; i++)
        {
            int record = 6 + 12 * i;
            if (BigEndianIO.ReadUInt16(table, record) != 3 || BigEndianIO.ReadUInt16(table, record + 6) != 1) continue;
            if (TryReadText(table, record, storage, out var text) &&
                Encoding.BigEndianUnicode.GetString(text).Equals(expected, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    public static List<NameRecordEntry> Parse(ReadOnlySpan<byte> tableBytes)
    {
        var records = new List<NameRecordEntry>();
        if (tableBytes.Length < 6) return records;

        ushort count = BigEndianIO.ReadUInt16(tableBytes, 2);
        ushort stringOffset = BigEndianIO.ReadUInt16(tableBytes, 4);

        for (int i = 0; i < count; i++)
        {
            int recOff = 6 + i * 12;
            if (recOff + 12 > tableBytes.Length) break;

            ushort platformId = BigEndianIO.ReadUInt16(tableBytes, recOff);
            ushort encodingId = BigEndianIO.ReadUInt16(tableBytes, recOff + 2);
            ushort languageId = BigEndianIO.ReadUInt16(tableBytes, recOff + 4);
            ushort nameId = BigEndianIO.ReadUInt16(tableBytes, recOff + 6);
            if (!TryReadText(tableBytes, recOff, stringOffset, out var text)) continue;

            records.Add(new NameRecordEntry(
                platformId,
                encodingId,
                languageId,
                nameId,
                text.ToArray()));
        }

        return records;
    }

    public static string? GetBestName(IEnumerable<NameRecordEntry> records, ushort nameId)
    {
        var list = records.Where(r => r.NameId == nameId).ToList();
        if (list.Count == 0) return null;

        var winEn = list.FirstOrDefault(r => r.PlatformId == 3 && r.EncodingId == 1 && r.LanguageId == 0x0409);
        if (winEn != null) return winEn.DecodeString();

        var winAny = list.FirstOrDefault(r => r.PlatformId == 3);
        if (winAny != null) return winAny.DecodeString();

        var macEn = list.FirstOrDefault(r => r.PlatformId == 1 && r.EncodingId == 0 && r.LanguageId == 0);
        if (macEn != null) return macEn.DecodeString();

        return list[0].DecodeString();
    }

    public static byte[] Rewrite(
        ReadOnlySpan<byte> originalNameTable,
        FaceSpec spec,
        bool preserveVariationNameIds,
        string versionTag = "1.000;WinFontStudio")
    {
        var existing = Parse(originalNameTable);
        var kept = new List<NameRecordEntry>();

        foreach (var rec in existing)
        {
            if (PreservedMetadataIds.Contains(rec.NameId))
            {
                kept.Add(rec);
            }
            else if (preserveVariationNameIds && rec.NameId >= 256)
            {
                kept.Add(rec);
            }
        }

        void SetBothEn(ushort nameId, string value)
        {
            kept.RemoveAll(r => r.NameId == nameId && ((r.PlatformId == 3 && r.EncodingId == 1 && r.LanguageId == 0x0409) ||
                                                       (r.PlatformId == 1 && r.EncodingId == 0 && r.LanguageId == 0)));
            kept.Add(new NameRecordEntry(3, 1, 0x0409, nameId, Encoding.BigEndianUnicode.GetBytes(value)));
            kept.Add(new NameRecordEntry(1, 0, 0, nameId, Encoding.Latin1.GetBytes(ToAsciiSafe(value))));
        }

        void SetWinLang(ushort langId, ushort nameId, string value)
        {
            kept.RemoveAll(r => r.NameId == nameId && r.PlatformId == 3 && r.EncodingId == 1 && r.LanguageId == langId);
            kept.Add(new NameRecordEntry(3, 1, langId, nameId, Encoding.BigEndianUnicode.GetBytes(value)));
        }

        string ps = spec.EffectivePostScriptName;
        string fullEn = spec.EffectiveFullNameEn;

        SetBothEn(1, spec.FamilyEn);
        SetBothEn(2, spec.SubfamilyEn);
        SetBothEn(3, $"{versionTag};{ps}");
        SetBothEn(4, fullEn);
        SetBothEn(6, ps);

        if (!string.IsNullOrWhiteSpace(spec.TypoFamilyEn))
        {
            SetBothEn(16, spec.TypoFamilyEn);
            SetBothEn(17, spec.TypoSubfamilyEn ?? spec.SubfamilyEn);
        }
        else if (preserveVariationNameIds)
        {
            SetBothEn(16, spec.FamilyEn);
            SetBothEn(17, spec.SubfamilyEn);
            SetBothEn(25, ps);
        }

        // Add Chinese Windows localized names (0x0804 zh-CN, 0x1004 zh-SG, 0x0404 zh-TW) so both apps
        // and Windows kernel FontAssoc (win32kfull!vInitializeFontAssocStatus looking for "新宋体") resolve cleanly.
        if (!string.IsNullOrWhiteSpace(spec.FamilyZhCn))
        {
            string styleZhCn = spec.SubfamilyEn switch
            {
                "Bold" => "粗体",
                "Italic" => "斜体",
                "Bold Italic" => "粗斜体",
                _ => "常规"
            };
            foreach (ushort zhLang in new ushort[] { 0x0804, 0x1004 })
            {
                SetWinLang(zhLang, 1, spec.FamilyZhCn);
                SetWinLang(zhLang, 2, styleZhCn);
                SetWinLang(zhLang, 4, spec.FullNameZhCn ?? spec.FamilyZhCn);
            }
        }

        if (!string.IsNullOrWhiteSpace(spec.FamilyZhTw))
        {
            SetWinLang(0x0404, 1, spec.FamilyZhTw);
            SetWinLang(0x0404, 2, spec.SubfamilyEn);
            SetWinLang(0x0404, 4, spec.FullNameZhTw ?? spec.FamilyZhTw);
        }

        return Serialize(kept);
    }

    public static byte[] Serialize(IEnumerable<NameRecordEntry> entries)
    {
        var sorted = entries
            .GroupBy(e => (e.PlatformId, e.EncodingId, e.LanguageId, e.NameId))
            .Select(g => g.Last())
            .OrderBy(e => e.PlatformId)
            .ThenBy(e => e.EncodingId)
            .ThenBy(e => e.LanguageId)
            .ThenBy(e => e.NameId)
            .ToList();

        if (sorted.Count > (ushort.MaxValue - 6) / 12) throw new InvalidDataException("字体名称记录过多。");
        ushort count = (ushort)sorted.Count;
        ushort stringOffset = (ushort)(6 + count * 12);

        using var stringPool = new MemoryStream();
        var offsets = new Dictionary<string, ushort>(StringComparer.Ordinal);
        var recordLayouts = new List<(NameRecordEntry Entry, ushort Offset)>(count);

        foreach (var entry in sorted)
        {
            string key = Convert.ToBase64String(entry.RawBytes);
            if (!offsets.TryGetValue(key, out ushort off))
            {
                off = checked((ushort)stringPool.Position);
                stringPool.Write(entry.RawBytes);
                offsets[key] = off;
            }
            recordLayouts.Add((entry, off));
        }

        using var ms = new MemoryStream(stringOffset + (int)stringPool.Length);
        BigEndianIO.WriteUInt16(ms, 0); // format 0
        BigEndianIO.WriteUInt16(ms, count);
        BigEndianIO.WriteUInt16(ms, stringOffset);

        foreach (var (entry, off) in recordLayouts)
        {
            BigEndianIO.WriteUInt16(ms, entry.PlatformId);
            BigEndianIO.WriteUInt16(ms, entry.EncodingId);
            BigEndianIO.WriteUInt16(ms, entry.LanguageId);
            BigEndianIO.WriteUInt16(ms, entry.NameId);
            BigEndianIO.WriteUInt16(ms, checked((ushort)entry.RawBytes.Length));
            BigEndianIO.WriteUInt16(ms, off);
        }

        stringPool.Position = 0;
        stringPool.CopyTo(ms);
        return ms.ToArray();
    }

    private static string ToAsciiSafe(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (char c in value)
        {
            sb.Append(c <= 0x7E && c >= 0x20 ? c : '?');
        }
        return sb.ToString();
    }
}
