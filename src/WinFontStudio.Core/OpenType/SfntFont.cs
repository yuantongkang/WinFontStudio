using System.Buffers.Binary;
using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.OpenType;

public sealed class SfntFont
{
    public uint SfntVersion { get; private set; }
    public Dictionary<string, byte[]> Tables { get; } = new(StringComparer.Ordinal);

    public bool IsVariable => Tables.ContainsKey("fvar");

    public static SfntFont LoadFromFile(string path, int faceIndex = 0)
    {
        byte[] data = File.ReadAllBytes(path);
        return LoadFromBytes(data, faceIndex);
    }

    public static SfntFont LoadFromBytes(byte[] data, int faceIndex = 0)
    {
        if (data.Length < 12) throw new InvalidDataException("Font file too short.");

        string magic = BigEndianIO.ReadTag(data, 0);
        int sfntOffset = 0;

        if (magic == "ttcf")
        {
            uint numFonts = BigEndianIO.ReadUInt32(data, 8);
            if (faceIndex < 0 || faceIndex >= numFonts)
                throw new ArgumentOutOfRangeException(nameof(faceIndex), $"TTC has {numFonts} faces.");
            sfntOffset = checked((int)BigEndianIO.ReadUInt32(data, 12 + faceIndex * 4));
        }

        var font = new SfntFont
        {
            SfntVersion = BigEndianIO.ReadUInt32(data, sfntOffset)
        };

        ushort numTables = BigEndianIO.ReadUInt16(data, sfntOffset + 4);
        int dirBase = sfntOffset + 12;

        for (int i = 0; i < numTables; i++)
        {
            int entryOff = dirBase + i * 16;
            if (entryOff + 16 > data.Length)
                throw new InvalidDataException("Truncated SFNT table directory.");

            string tag = BigEndianIO.ReadTag(data, entryOff);
            uint offset = BigEndianIO.ReadUInt32(data, entryOff + 8);
            uint length = BigEndianIO.ReadUInt32(data, entryOff + 12);

            if ((long)offset + length > data.Length)
                throw new InvalidDataException($"Table '{tag}' exceeds file length.");

            byte[] bytes = new byte[length];
            Buffer.BlockCopy(data, checked((int)offset), bytes, 0, checked((int)length));
            font.Tables[tag] = bytes;
        }

        return font;
    }

    /// <summary>
    /// Shallow copy-on-write clone: shares large immutable glyph/layout tables (glyf/loca/cmap/GSUB/GPOS)
    /// across generated faces because ApplyFaceSpec always allocates new byte arrays for mutated tables
    /// (name, OS/2, head, post). Eliminates ~1 GB of redundant allocations when generating 45+ fonts.
    /// </summary>
    public SfntFont Clone()
    {
        var copy = new SfntFont { SfntVersion = SfntVersion };
        foreach (var (tag, bytes) in Tables)
        {
            copy.Tables[tag] = bytes;
        }
        return copy;
    }

    public void ApplyFaceSpec(FaceSpec spec, bool keepVariableTables)
    {
        if (!Tables.TryGetValue("name", out var origName))
            throw new InvalidDataException("Font is missing required 'name' table.");

        bool preserveVar = keepVariableTables && IsVariable;
        Tables["name"] = NameTableEditor.Rewrite(origName, spec, preserveVar);

        if (Tables.TryGetValue("OS/2", out var os2) && os2.Length >= 64)
        {
            var patched = os2.ToArray();
            ushort os2Version = BigEndianIO.ReadUInt16(patched, 0);
            BigEndianIO.WriteUInt16(patched, 4, (ushort)Math.Clamp(spec.TargetWeight, 1, 1000));

            ushort fsSelection = spec.EffectiveFsSelection;
            // Clear bits 7..9 (USE_TYPO_METRICS / WWS / OBLIQUE) when OS/2 version < 4
            if (os2Version < 4)
            {
                fsSelection = (ushort)(fsSelection & ~0x0380);
            }
            BigEndianIO.WriteUInt16(patched, 62, fsSelection);
            // Ensure Simplified Chinese CP936 bit (bit 18 = 0x00040000) is present on zh-CN faces for kernel FontAssoc
            if (!string.IsNullOrWhiteSpace(spec.FamilyZhCn) && os2Version >= 1 && patched.Length >= 86)
            {
                uint cp1 = BigEndianIO.ReadUInt32(patched, 78);
                BigEndianIO.WriteUInt32(patched, 78, cp1 | 0x00040000u);
            }
            Tables["OS/2"] = patched;
        }

        if (Tables.TryGetValue("head", out var head) && head.Length >= 54)
        {
            var patched = head.ToArray();
            BigEndianIO.WriteUInt16(patched, 44, spec.EffectiveMacStyle);
            Tables["head"] = patched;
        }

        if (Tables.TryGetValue("post", out var post) && post.Length >= 8)
        {
            var patched = post.ToArray();
            BigEndianIO.WriteInt32(patched, 4, 0); // upright italicAngle = 0
            Tables["post"] = patched;
        }

        // Strip DSIG (invalid after modifying tables)
        Tables.Remove("DSIG");

        if (!preserveVar)
        {
            // Always strip OpenType variation tables for static single/TTC slots so we never emit a
            // malformed hybrid font with mismatched fvar default weight vs OS/2/head Bold/Light flags.
            // TrueType VF glyf already stores valid default-instance outlines.
            Tables.Remove("fvar");
            Tables.Remove("gvar");
            Tables.Remove("STAT");
            Tables.Remove("avar");
            Tables.Remove("cvar");
            Tables.Remove("HVAR");
            Tables.Remove("MVAR");
            Tables.Remove("VVAR");
        }
    }

    /// <summary>
    /// Validates a generated TTF/TTC file before deployment (SFNT/TTC header, required tables,
    /// OS/2 v3 flag legality, and whole-file head checksum 0xB1B0AFBA for single TTFs).
    /// </summary>
    public static void ValidateFontFile(string filePath)
    {
        byte[] data = File.ReadAllBytes(filePath);
        if (data.Length < 64)
            throw new InvalidDataException($"生成的字体文件过小或已损坏: {Path.GetFileName(filePath)}");

        string magic = BigEndianIO.ReadTag(data, 0);
        int faceCount = magic == "ttcf" ? checked((int)BigEndianIO.ReadUInt32(data, 8)) : 1;
        if (faceCount <= 0)
            throw new InvalidDataException($"无效的字体文件 face 数量: {Path.GetFileName(filePath)}");

        if (magic != "ttcf")
        {
            uint checksum = BigEndianIO.ComputeTableChecksum(data);
            if (checksum != 0xB1B0AFBAu)
                throw new InvalidDataException($"字体校验和异常 ({checksum:X8} != B1B0AFBA): {Path.GetFileName(filePath)}");
        }

        for (int i = 0; i < faceCount; i++)
        {
            var face = LoadFromBytes(data, i);
            foreach (string req in new[] { "head", "name", "cmap", "OS/2" })
            {
                if (!face.Tables.ContainsKey(req))
                    throw new InvalidDataException($"字体缺少必需表 '{req}': {Path.GetFileName(filePath)}");
            }

            byte[] os2 = face.Tables["OS/2"];
            if (os2.Length >= 64)
            {
                ushort ver = BigEndianIO.ReadUInt16(os2, 0);
                ushort fsSel = BigEndianIO.ReadUInt16(os2, 62);
                if (ver < 4 && (fsSel & 0x0380) != 0)
                    throw new InvalidDataException($"OS/2 v{ver} 含有仅 v4+ 合法的 fsSelection 位 ({fsSel:X4}): {Path.GetFileName(filePath)}");
            }
        }
    }

    /// <summary>
    /// Verifies that a TTF/TTC file contains at least one face whose Windows (platformID=3)
    /// nameID=1 family name exactly matches expectedFamilyName (critical for win32kfull!vInitializeFontAssocStatus).
    /// </summary>
    public static bool ContainsWindowsFamilyName(string filePath, string expectedFamilyName)
    {
        byte[] data = File.ReadAllBytes(filePath);
        if (data.Length < 12) return false;

        string magic = BigEndianIO.ReadTag(data, 0);
        int faceCount = magic == "ttcf" ? checked((int)BigEndianIO.ReadUInt32(data, 8)) : 1;

        for (int i = 0; i < faceCount; i++)
        {
            var face = LoadFromBytes(data, i);
            if (!face.Tables.TryGetValue("name", out var nameBytes)) continue;
            var entries = NameTableEditor.Parse(nameBytes);
            if (entries.Any(r => r.PlatformId == 3 && r.NameId == 1 &&
                                 string.Equals(r.DecodeString(), expectedFamilyName, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }
        return false;
    }

    public byte[] ToBytes()
    {
        var orderedTags = Tables.Keys.OrderBy(t => t, StringComparer.Ordinal).ToList();
        ushort numTables = checked((ushort)orderedTags.Count);
        (ushort searchRange, ushort entrySelector, ushort rangeShift) = ComputeSearchParams(numTables);

        int headerSize = 12 + numTables * 16;
        int totalSize = headerSize;
        foreach (string tag in orderedTags)
        {
            totalSize += BigEndianIO.Pad4(Tables[tag].Length);
        }

        byte[] output = new byte[totalSize];
        BigEndianIO.WriteUInt32(output, 0, SfntVersion);
        BigEndianIO.WriteUInt16(output, 4, numTables);
        BigEndianIO.WriteUInt16(output, 6, searchRange);
        BigEndianIO.WriteUInt16(output, 8, entrySelector);
        BigEndianIO.WriteUInt16(output, 10, rangeShift);

        int cursor = headerSize;
        int headOffset = -1;

        for (int i = 0; i < numTables; i++)
        {
            string tag = orderedTags[i];
            byte[] tableData = Tables[tag];
            if (tag == "head" && tableData.Length >= 12)
            {
                headOffset = cursor;
                // Zero checkSumAdjustment before computing checksum
                tableData = tableData.ToArray();
                BigEndianIO.WriteUInt32(tableData, 8, 0);
            }

            uint checksum = BigEndianIO.ComputeTableChecksum(tableData);
            int recOff = 12 + i * 16;
            BigEndianIO.WriteTag(output, recOff, tag);
            BigEndianIO.WriteUInt32(output, recOff + 4, checksum);
            BigEndianIO.WriteUInt32(output, recOff + 8, (uint)cursor);
            BigEndianIO.WriteUInt32(output, recOff + 12, (uint)tableData.Length);

            Buffer.BlockCopy(tableData, 0, output, cursor, tableData.Length);
            cursor += BigEndianIO.Pad4(tableData.Length);
        }

        if (headOffset >= 0)
        {
            uint wholeChecksum = BigEndianIO.ComputeTableChecksum(output);
            uint adjustment = unchecked(0xB1B0AFBAu - wholeChecksum);
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(headOffset + 8, 4), adjustment);
        }

        return output;
    }

    public void SaveToFile(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllBytes(path, ToBytes());
    }

    internal static (ushort SearchRange, ushort EntrySelector, ushort RangeShift) ComputeSearchParams(ushort numTables)
    {
        int power = 1;
        ushort entrySelector = 0;
        while (power * 2 <= numTables)
        {
            power *= 2;
            entrySelector++;
        }
        ushort searchRange = (ushort)(power * 16);
        ushort rangeShift = (ushort)(numTables * 16 - searchRange);
        return (searchRange, entrySelector, rangeShift);
    }
}
