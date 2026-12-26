using System.Buffers.Binary;
using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.OpenType;

public sealed class SfntFont
{
    public uint SfntVersion { get; private set; } = 0x00010000;
    public Dictionary<string, byte[]> Tables { get; } = new(StringComparer.Ordinal);

    public bool IsVariable => Tables.ContainsKey("fvar");

    public static SfntFont LoadFromFile(string path, int faceIndex = 0)
    {
        byte[] data = File.ReadAllBytes(path);
        return LoadFromBytes(data, faceIndex);
    }

    public static SfntFont LoadFromBytes(byte[] data, int faceIndex = 0) => ReadFace(data, faceIndex);

    internal static int FaceCount(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12) throw new InvalidDataException("字体文件头不完整。");
        if (BigEndianIO.ReadTag(data, 0) != "ttcf") return 1;
        uint count = BigEndianIO.ReadUInt32(data, 8);
        if (BigEndianIO.ReadUInt32(data, 4) is not (0x10000 or 0x20000) || count == 0 || count > (data.Length - 12) / 4)
            throw new InvalidDataException("TTC 版本或字面目录无效。");
        return (int)count;
    }

    // Always check the complete directory, but materialize only tables the caller needs.
    internal static SfntFont ReadFace(byte[] data, int faceIndex, Func<string, bool>? include = null, bool verifyTables = false)
    {
        if ((uint)faceIndex >= FaceCount(data)) throw new ArgumentOutOfRangeException(nameof(faceIndex));
        uint start = BigEndianIO.ReadTag(data, 0) == "ttcf" ? BigEndianIO.ReadUInt32(data, 12 + faceIndex * 4) : 0;
        if (start > data.Length - 12) throw new InvalidDataException("字面位置超出字体文件范围。");
        int sfntOffset = (int)start;

        var font = new SfntFont
        {
            SfntVersion = BigEndianIO.ReadUInt32(data, sfntOffset)
        };

        ushort numTables = BigEndianIO.ReadUInt16(data, sfntOffset + 4);
        int dirBase = sfntOffset + 12;
        if (font.SfntVersion is not (0x10000 or 0x4F54544F or 0x74727565 or 0x74797031) ||
            numTables is 0 or > 4095 || numTables > (data.Length - dirBase) / 16)
            throw new InvalidDataException("无效的 SFNT 版本或表目录。");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        long total = 0;

        for (int i = 0; i < numTables; i++)
        {
            int entryOff = dirBase + i * 16;
            string tag = BigEndianIO.ReadTag(data, entryOff);
            uint offset = BigEndianIO.ReadUInt32(data, entryOff + 8);
            uint length = BigEndianIO.ReadUInt32(data, entryOff + 12);

            total += length;
            if (!seen.Add(tag) || (long)offset + length > data.Length || total > data.Length)
                throw new InvalidDataException($"字体表 {tag} 重复或超出文件范围。");
            var bytes = data.AsSpan((int)offset, (int)length);
            if (verifyTables)
            {
                uint checksum = BigEndianIO.ComputeTableChecksum(bytes);
                if (tag == "head" && bytes.Length >= 12) checksum -= BigEndianIO.ReadUInt32(bytes, 8);
                if (checksum != BigEndianIO.ReadUInt32(data, entryOff + 4))
                    throw new InvalidDataException($"字面 {faceIndex} 的 {tag} 表校验和不一致。");
            }
            if (include == null || include(tag)) font.Tables.Add(tag, bytes.ToArray());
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
    public static void ValidateFontFile(string filePath) => Validate(File.ReadAllBytes(filePath), filePath);

    internal static void Validate(byte[] data, string filePath)
    {
        if (data.Length < 64)
            throw new InvalidDataException($"生成的字体文件过小或已损坏: {Path.GetFileName(filePath)}");

        string magic = BigEndianIO.ReadTag(data, 0);
        int faceCount = FaceCount(data);

        if (magic != "ttcf")
        {
            uint checksum = BigEndianIO.ComputeTableChecksum(data);
            if (checksum != 0xB1B0AFBAu)
                throw new InvalidDataException($"字体校验和异常 ({checksum:X8} != B1B0AFBA): {Path.GetFileName(filePath)}");
        }

        for (int i = 0; i < faceCount; i++)
        {
            var face = ReadFace(data, i, static tag => tag is "head" or "name" or "cmap" or "OS/2", verifyTables: true);
            foreach (var (req, minimum) in new[] { ("head", 54), ("name", 6), ("cmap", 4), ("OS/2", 64) })
            {
                if (!face.Tables.TryGetValue(req, out var table) || table.Length < minimum)
                    throw new InvalidDataException($"字体必需表 '{req}' 缺失或不完整: {Path.GetFileName(filePath)}");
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

        int faceCount = FaceCount(data);

        for (int i = 0; i < faceCount; i++)
        {
            var face = ReadFace(data, i, static tag => tag == "name");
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
            totalSize = checked(totalSize + BigEndianIO.Pad4(Tables[tag].Length));
        }

        byte[] output = new byte[totalSize];
        BigEndianIO.WriteUInt32(output, 0, SfntVersion);
        BigEndianIO.WriteUInt16(output, 4, numTables);
        BigEndianIO.WriteUInt16(output, 6, searchRange);
        BigEndianIO.WriteUInt16(output, 8, entrySelector);
        BigEndianIO.WriteUInt16(output, 10, rangeShift);

        int cursor = headerSize;
        int headOffset = -1;
        uint tableSum = 0;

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
            tableSum = unchecked(tableSum + checksum);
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
            // Tables are 4-byte aligned and zero-padded, so their checksums add directly.
            uint wholeChecksum = unchecked(BigEndianIO.ComputeTableChecksum(output.AsSpan(0, headerSize)) + tableSum);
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
