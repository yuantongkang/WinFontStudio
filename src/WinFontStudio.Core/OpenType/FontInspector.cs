using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.OpenType;

public static class FontInspector
{
    public static SourceFontInfo InspectFile(string path) => InspectFile(path, computeHash: true);

    internal static SourceFontInfo InspectFile(string path, bool computeHash)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("找不到字体文件。", path);

        using var file = File.OpenRead(path);
        var data = new SfntFont.Reader(file);
        var font = SfntFont.ReadFace(data, 0, static tag => tag is "name" or "head" or "OS/2" or "cmap" or "fvar");
        var names = font.Tables.TryGetValue("name", out var nameBytes)
            ? NameTableEditor.Parse(nameBytes)
            : new List<NameRecordEntry>();

        string family = NameTableEditor.GetBestName(names, 16)
                        ?? NameTableEditor.GetBestName(names, 1)
                        ?? Path.GetFileNameWithoutExtension(path);
        string subfamily = NameTableEditor.GetBestName(names, 17)
                           ?? NameTableEditor.GetBestName(names, 2)
                           ?? "Regular";
        string fullName = NameTableEditor.GetBestName(names, 4) ?? family;
        string psName = NameTableEditor.GetBestName(names, 6) ?? family.Replace(" ", "");
        string version = NameTableEditor.GetBestName(names, 5) ?? string.Empty;
        string copyright = NameTableEditor.GetBestName(names, 0) ?? string.Empty;

        int weightClass = 400;
        bool isItalic = subfamily.Split(' ', '-').Any(word =>
            word.Equals("Italic", StringComparison.OrdinalIgnoreCase) || word.Equals("Oblique", StringComparison.OrdinalIgnoreCase));
        if (font.Tables.TryGetValue("OS/2", out var os2) && os2.Length >= 64)
        {
            weightClass = BigEndianIO.ReadUInt16(os2, 4);
            ushort fsSelection = BigEndianIO.ReadUInt16(os2, 62);
            isItalic |= (fsSelection & 0x0201) != 0; // ITALIC or OBLIQUE
        }

        int upm = 1000;
        if (font.Tables.TryGetValue("head", out var head) && head.Length >= 46)
        {
            upm = BigEndianIO.ReadUInt16(head, 18);
            ushort macStyle = BigEndianIO.ReadUInt16(head, 44);
            isItalic |= (macStyle & 0x02) != 0;
        }

        var axes = ParseFvarAxes(font);
        var coverage = AnalyzeCmap(font);

        return new SourceFontInfo
        {
            FilePath = path,
            FileSizeBytes = data.Length,
            Sha256 = computeHash ? BigEndianIO.HashOpenFile(file) : string.Empty,
            FamilyName = family,
            SubfamilyName = subfamily,
            FullName = fullName,
            PostScriptName = psName,
            Version = version,
            Copyright = copyright,
            WeightClass = weightClass,
            IsItalic = isItalic,
            IsVariableFont = axes.Count > 0,
            IsCollection = data.IsCollection,
            FaceCount = data.FaceCount,
            UnitsPerEm = upm,
            Axes = axes,
            Coverage = coverage
        };
    }

    private static List<VariableAxisInfo> ParseFvarAxes(SfntFont font)
    {
        var result = new List<VariableAxisInfo>();
        if (!font.Tables.TryGetValue("fvar", out var fvar) || fvar.Length < 16)
            return result;

        ushort axesOffset = BigEndianIO.ReadUInt16(fvar, 4);
        ushort axisCount = BigEndianIO.ReadUInt16(fvar, 8);
        ushort axisSize = BigEndianIO.ReadUInt16(fvar, 10);
        if (axisSize < 20 || axesOffset < 16 || axesOffset + (long)axisCount * axisSize > fvar.Length)
            throw new InvalidDataException("可变字体轴目录无效。");

        for (int i = 0; i < axisCount; i++)
        {
            int off = axesOffset + i * axisSize;
            if (off + 20 > fvar.Length) break;

            string tag = BigEndianIO.ReadTag(fvar, off);
            float min = BigEndianIO.ReadFixed1616(fvar, off + 4);
            float def = BigEndianIO.ReadFixed1616(fvar, off + 8);
            float max = BigEndianIO.ReadFixed1616(fvar, off + 12);
            result.Add(new VariableAxisInfo(tag, min, def, max));
        }

        return result;
    }

    private static readonly char[] Simplified = "系统字体设置文件管理简体中文".Order().ToArray();
    private static readonly char[] Traditional = "系統字體設定檔案繁體中文臺灣".Order().ToArray();
    private const string BasicLatin = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    // Valid cmap groups are sorted and disjoint. Count each run once and advance through
    // sorted sample characters. A missing character can never occur in a later run.
    private static void CountSample(ReadOnlySpan<char> sample, ref int index, int start, int end)
    {
        while (index < sample.Length && sample[index] >= start && sample[index] <= end) index++;
    }

    private static (int Offset, int Format) SelectCmap(byte[] cmap)
    {
        ushort numTables = BigEndianIO.ReadUInt16(cmap, 2);
        int chosenOffset = -1;
        int chosenFormat = -1;

        for (int i = 0; i < numTables; i++)
        {
            int recOff = 4 + i * 8;
            if (recOff + 8 > cmap.Length) break;

            ushort pid = BigEndianIO.ReadUInt16(cmap, recOff);
            ushort eid = BigEndianIO.ReadUInt16(cmap, recOff + 2);
            uint offset = BigEndianIO.ReadUInt32(cmap, recOff + 4);
            if (offset > cmap.Length - 2) continue;
            int subOff = (int)offset;

            ushort fmt = BigEndianIO.ReadUInt16(cmap, subOff);
            if (pid == 3 && eid == 10 && fmt == 12)
            {
                chosenOffset = subOff;
                chosenFormat = 12;
                break;
            }
            if ((pid == 3 && eid == 1 && fmt == 4) || (pid == 0 && (fmt == 4 || fmt == 12)))
            {
                if (chosenFormat != 12)
                {
                    chosenOffset = subOff;
                    chosenFormat = fmt;
                }
            }
        }

        return (chosenOffset, chosenFormat);
    }

    private static FontCoverageInfo AnalyzeCmap(SfntFont font)
    {
        if (!font.Tables.TryGetValue("cmap", out var cmap) || cmap.Length < 4)
            return new FontCoverageInfo(0, 0, 0, 0, 0, false, false, false);

        int total = 0, cjkUnified = 0, cjkExtA = 0, latin = 0, punct = 0;
        int simplified = 0, traditional = 0, basic = 0;
        void AddRange(int start, int end)
        {
            if (start > end) return;
            int Overlap(int low, int high) => Math.Max(0, Math.Min(end, high) - Math.Max(start, low) + 1);
            total += end - start + 1;
            cjkUnified += Overlap(0x4E00, 0x9FFF);
            cjkExtA += Overlap(0x3400, 0x4DBF);
            latin += Overlap(0, 0x024F);
            punct += Overlap(0x3000, 0x303F) + Overlap(0xFF00, 0xFFEF);
            CountSample(Simplified, ref simplified, start, end);
            CountSample(Traditional, ref traditional, start, end);
            CountSample(BasicLatin, ref basic, start, end);
        }
        ReadCmap(cmap, AddRange, null);
        return new FontCoverageInfo(total, cjkUnified, cjkExtA, latin, punct,
            simplified == Simplified.Length, traditional == Traditional.Length, basic == BasicLatin.Length);
    }

    internal static Dictionary<int, ushort> GlyphMap(byte[] cmap, int glyphCount)
    {
        var glyphs = new Dictionary<int, ushort>(glyphCount);
        ReadCmap(cmap, null, (code, glyph) =>
        {
            if (glyph >= glyphCount) throw new InvalidDataException("字符映射指向不存在的字形。");
            if (glyph != 0) glyphs.Add(code, (ushort)glyph);
        });
        if (glyphs.Count == 0) throw new InvalidDataException("字体没有可用的 Unicode 字符映射。");
        return glyphs;
    }

    private static void ReadCmap(byte[] cmap, Action<int, int>? addRange, Action<int, uint>? map)
    {
        if (cmap.Length < 4) throw new InvalidDataException("字符映射表不完整。");
        var (chosenOffset, chosenFormat) = SelectCmap(cmap);
        if (chosenOffset >= 0)
        {
            if (chosenFormat == 12 && chosenOffset + 16 <= cmap.Length)
            {
                uint numGroups = BigEndianIO.ReadUInt32(cmap, chosenOffset + 12);
                uint length = BigEndianIO.ReadUInt32(cmap, chosenOffset + 4);
                if (length > cmap.Length - chosenOffset || 16L + numGroups * 12L > length)
                    throw new InvalidDataException("cmap 格式 12 分组目录不完整。");
                uint previousEnd = 0;
                for (uint g = 0; g < numGroups; g++)
                {
                    int gOff = chosenOffset + 16 + (int)g * 12;
                    if (gOff + 12 > cmap.Length) break;
                    uint start = BigEndianIO.ReadUInt32(cmap, gOff);
                    uint end = BigEndianIO.ReadUInt32(cmap, gOff + 4);
                    if (start > end || end > 0x10FFFF || (g > 0 && start <= previousEnd))
                        throw new InvalidDataException("cmap 分组范围无效。");
                    previousEnd = end;
                    uint glyph = BigEndianIO.ReadUInt32(cmap, gOff + 8);
                    if (map != null)
                        for (uint code = start; code <= end; code++) map((int)code, checked(glyph + (code - start)));
                    if (glyph == 0) start++;
                    addRange?.Invoke((int)start, (int)end);
                }
            }
            else if (chosenFormat == 4 && chosenOffset + 14 <= cmap.Length)
            {
                int length = BigEndianIO.ReadUInt16(cmap, chosenOffset + 2);
                int countX2 = BigEndianIO.ReadUInt16(cmap, chosenOffset + 6);
                int segCount = countX2 / 2;
                if (length > cmap.Length - chosenOffset || segCount == 0 || countX2 % 2 != 0 || length < 16 + segCount * 8)
                    throw new InvalidDataException("cmap 格式 4 分段目录不完整。");
                int endCodesOff = chosenOffset + 14;
                int startCodesOff = endCodesOff + segCount * 2 + 2;
                int idDeltaOff = startCodesOff + segCount * 2;
                int idRangeOff = idDeltaOff + segCount * 2;

                int previousEnd = -1;
                for (int s = 0; s < segCount; s++)
                {
                    ushort end = BigEndianIO.ReadUInt16(cmap, endCodesOff + s * 2);
                    ushort start = BigEndianIO.ReadUInt16(cmap, startCodesOff + s * 2);
                    if (start == 0xFFFF && end == 0xFFFF) break;
                    if (start > end || start <= previousEnd) throw new InvalidDataException("cmap 字符范围重叠或无效。");
                    previousEnd = end;
                    short delta = BigEndianIO.ReadInt16(cmap, idDeltaOff + s * 2);
                    ushort rangeOffset = BigEndianIO.ReadUInt16(cmap, idRangeOff + s * 2);
                    int glyphStart = idRangeOff + s * 2 + rangeOffset;
                    if (rangeOffset != 0 && (rangeOffset % 2 != 0 || glyphStart < idRangeOff + segCount * 2 ||
                        (long)glyphStart + (end - start + 1) * 2 > chosenOffset + length))
                        throw new InvalidDataException("cmap 字形索引超出子表范围。");

                    if (rangeOffset == 0)
                    {
                        int missing = (-delta) & 0xFFFF;
                        addRange?.Invoke(start, Math.Min(end, missing - 1));
                        addRange?.Invoke(Math.Max(start, missing + 1), end);
                        if (map != null)
                            for (int code = start; code <= end; code++) map(code, (ushort)(code + delta));
                        continue;
                    }

                    int run = start;
                    for (int cp = start; cp <= end; cp++)
                    {
                        int glyph = BigEndianIO.ReadUInt16(cmap, glyphStart + (cp - start) * 2);
                        if (glyph != 0 && ((glyph + delta) & 0xFFFF) != 0)
                        {
                            map?.Invoke(cp, (ushort)(glyph + delta));
                            continue;
                        }
                        addRange?.Invoke(run, cp - 1);
                        run = cp + 1;
                    }
                    addRange?.Invoke(run, end);
                }
            }
        }
    }
}
