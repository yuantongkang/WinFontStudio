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
        using var file = File.OpenRead(path);
        return ReadFace(new Reader(file), faceIndex);
    }

    public static SfntFont LoadFromBytes(byte[] data, int faceIndex = 0) => ReadFace(new Reader(data), faceIndex);

    // The same bounds checks apply to buffered input and selective reads from an open font file.
    internal readonly ref struct Reader
    {
        private readonly ReadOnlySpan<byte> _bytes;
        private readonly FileStream? _file;
        public int Length { get; }
        public bool IsCollection { get; }
        public int FaceCount { get; }

        public Reader(ReadOnlySpan<byte> bytes) : this(bytes, null) { }
        public Reader(FileStream file, ReadOnlySpan<byte> prefix = default) : this(prefix, file) { }

        private Reader(ReadOnlySpan<byte> bytes, FileStream? file)
        {
            _file = file;
            _bytes = bytes;
            long length = file?.Length ?? bytes.Length;
            if (length < 12 || length > Array.MaxLength) throw new InvalidDataException("字体文件长度无效。");
            Length = (int)length;
            var header = Slice(0, 12);
            IsCollection = BigEndianIO.ReadUInt32(header, 0) == 0x74746366; // ttcf
            FaceCount = 1;
            if (!IsCollection) return;
            uint count = BigEndianIO.ReadUInt32(header, 8);
            if (BigEndianIO.ReadUInt32(header, 4) is not (0x10000 or 0x20000) || count == 0 || count > (Length - 12) / 4)
                throw new InvalidDataException("TTC 版本或字面目录无效。");
            FaceCount = (int)count;
        }

        public ReadOnlySpan<byte> Slice(int offset, int length) =>
            offset <= _bytes.Length - length ? _bytes.Slice(offset, length) : Copy(offset, length);

        public byte[] Copy(int offset, int length)
        {
            if (_file == null || offset <= _bytes.Length - length) return _bytes.Slice(offset, length).ToArray();
            var result = GC.AllocateUninitializedArray<byte>(length);
            _file.Position = offset;
            _file.ReadExactly(result);
            return result;
        }
    }

    internal static SfntFont ReadFace(Reader data, int faceIndex, Func<string, bool>? include = null, bool verifyTables = false)
    {
        if ((uint)faceIndex >= data.FaceCount) throw new ArgumentOutOfRangeException(nameof(faceIndex));
        uint start = data.IsCollection ? BigEndianIO.ReadUInt32(data.Slice(12 + faceIndex * 4, 4), 0) : 0;
        if (start > data.Length - 12) throw new InvalidDataException("字面位置超出字体文件范围。");
        var header = data.Slice((int)start, 12);
        var font = new SfntFont { SfntVersion = BigEndianIO.ReadUInt32(header, 0) };
        ushort numTables = BigEndianIO.ReadUInt16(header, 4);
        int dirBase = (int)start + 12;
        if (font.SfntVersion is not (0x10000 or 0x4F54544F or 0x74727565 or 0x74797031) ||
            numTables is 0 or > 4095 || numTables > (data.Length - dirBase) / 16)
            throw new InvalidDataException("无效的 SFNT 版本或表目录。");
        var directory = data.Slice(dirBase, numTables * 16);
        var seen = new HashSet<string>(numTables, StringComparer.Ordinal);
        long total = 0;

        for (int i = 0; i < numTables; i++)
        {
            int entryOff = i * 16;
            string tag = BigEndianIO.ReadTag(directory, entryOff);
            uint offset = BigEndianIO.ReadUInt32(directory, entryOff + 8);
            uint length = BigEndianIO.ReadUInt32(directory, entryOff + 12);

            total += length;
            if (!seen.Add(tag) || (long)offset + length > data.Length || total > data.Length)
                throw new InvalidDataException($"字体表 {tag} 重复或超出文件范围。");
            if (verifyTables)
            {
                var bytes = data.Slice((int)offset, (int)length);
                uint checksum = BigEndianIO.ComputeTableChecksum(bytes);
                if (tag == "head" && bytes.Length >= 12) checksum -= BigEndianIO.ReadUInt32(bytes, 8);
                if (checksum != BigEndianIO.ReadUInt32(directory, entryOff + 4))
                    throw new InvalidDataException($"字面 {faceIndex} 的 {tag} 表校验和不一致。");
            }
            if (include == null || include(tag)) font.Tables.Add(tag, data.Copy((int)offset, (int)length));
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

    internal void NameOpticalSizeAlias(FaceSpec spec)
    {
        Tables["name"] = NameTableEditor.Rewrite(Tables["name"], spec, IsVariable);
        if (!Tables.TryGetValue("STAT", out var source)) return;
        var stat = source.ToArray();
        int axisSize = BigEndianIO.ReadUInt16(stat, 4);
        int axisCount = BigEndianIO.ReadUInt16(stat, 6);
        int axes = checked((int)BigEndianIO.ReadUInt32(stat, 8));
        int valueCount = BigEndianIO.ReadUInt16(stat, 12);
        int values = checked((int)BigEndianIO.ReadUInt32(stat, 14));
        const ushort elidableAxisValueName = 2;
        for (int index = 0; index < valueCount; index++)
        {
            int offset = values + BigEndianIO.ReadUInt16(stat, values + index * 2);
            if (BigEndianIO.ReadUInt16(stat, offset) is not (1 or 2 or 3)) continue;
            int axis = BigEndianIO.ReadUInt16(stat, offset + 2);
            if (axis >= axisCount || BigEndianIO.ReadTag(stat, checked(axes + axis * axisSize)) != "opsz") continue;
            ushort flags = BigEndianIO.ReadUInt16(stat, offset + 4);
            BigEndianIO.WriteUInt16(stat, offset + 4, (ushort)(flags | elidableAxisValueName));
        }
        Tables["STAT"] = stat;
        Tables.Remove("DSIG");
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

    internal static void Validate(ReadOnlySpan<byte> data, string filePath)
    {
        if (data.Length < 64)
            throw new InvalidDataException($"生成的字体文件过小或已损坏: {Path.GetFileName(filePath)}");

        var reader = new Reader(data);
        if (!reader.IsCollection)
        {
            uint checksum = BigEndianIO.ComputeTableChecksum(data);
            if (checksum != 0xB1B0AFBAu)
                throw new InvalidDataException($"字体校验和异常 ({checksum:X8} != B1B0AFBA): {Path.GetFileName(filePath)}");
        }

        for (int i = 0; i < reader.FaceCount; i++)
        {
            var face = ReadFace(reader, i, static tag => tag is "head" or "name" or "cmap" or "OS/2", verifyTables: true);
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
        using var file = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.RandomAccess);
        if (file.Length < 12) return false;
        // A TTC lookup can alternate between the directory and distant name tables for each face.
        Span<byte> prefix = stackalloc byte[(int)Math.Min(file.Length, 4096)];
        file.ReadExactly(prefix);
        var data = new Reader(file, prefix);
        for (int i = 0; i < data.FaceCount; i++)
        {
            var face = ReadFace(data, i, static tag => tag == "name");
            if (face.Tables.TryGetValue("name", out var nameBytes) &&
                NameTableEditor.ContainsWindowsFamilyName(nameBytes, expectedFamilyName))
                return true;
        }
        return false;
    }

    public byte[] ToBytes()
    {
        byte[] output = [];
        WriteTo(ref output, exactSize: true);
        return output;
    }

    // A package worker can reuse a larger array. Only the returned prefix belongs to this face.
    internal int WriteTo(ref byte[] output, bool exactSize = false)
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

        output = BigEndianIO.OutputBuffer(output, totalSize, exactSize);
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

            BigEndianIO.CopyPaddedTable(tableData, output, cursor);
            cursor += BigEndianIO.Pad4(tableData.Length);
        }

        if (headOffset >= 0)
        {
            // Tables are 4-byte aligned and zero-padded, so their checksums add directly.
            uint wholeChecksum = unchecked(BigEndianIO.ComputeTableChecksum(output.AsSpan(0, headerSize)) + tableSum);
            uint adjustment = unchecked(0xB1B0AFBAu - wholeChecksum);
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(headOffset + 8, 4), adjustment);
        }

        return totalSize;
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
