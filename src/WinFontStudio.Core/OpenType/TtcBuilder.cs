namespace WinFontStudio.Core.OpenType;

/// <summary>
/// Builds a TrueType Collection (.ttc v1.0) with byte-for-byte table deduplication
/// so dual-face collections (e.g. Microsoft YaHei + Microsoft YaHei UI) share glyf/loca/cmap/GSUB/GPOS.
/// </summary>
public static class TtcBuilder
{
    public static byte[] Build(IReadOnlyList<SfntFont> faces)
    {
        byte[] output = [];
        WriteTo(faces, ref output, exactSize: true);
        return output;
    }

    internal static int WriteTo(IReadOnlyList<SfntFont> faces, ref byte[] output, bool exactSize = false)
    {
        if (faces.Count == 0)
            throw new ArgumentException("At least one face is required for a TTC.", nameof(faces));

        int numFonts = faces.Count;
        // TTC v1.0 header: 'ttcf' (4) + version 0x00010000 (4) + numFonts (4) + numFonts * offset (4)
        int ttcHeaderSize = 12 + numFonts * 4;

        var faceTags = new List<List<string>>(numFonts);
        var sfntOffsets = new int[numFonts];
        int dirCursor = ttcHeaderSize;

        for (int f = 0; f < numFonts; f++)
        {
            var tags = faces[f].Tables.Keys.OrderBy(t => t, StringComparer.Ordinal).ToList();
            faceTags.Add(tags);
            sfntOffsets[f] = dirCursor;
            dirCursor += 12 + tags.Count * 16;
        }

        // Deduplicate table blobs across all faces while keeping 'head' separate per face if bytes differ
        var uniqueTables = new List<(byte[] Bytes, uint Checksum, int Offset)>();
        var dedupMap = new Dictionary<(string Tag, int Length, uint Checksum), List<int>>();
        var shared = new Dictionary<(string Tag, byte[] Bytes), int>();
        var faceTableRefs = new List<List<(string Tag, int UniqueIndex)>>(numFonts);

        int dataCursor = BigEndianIO.Pad4(dirCursor);

        for (int f = 0; f < numFonts; f++)
        {
            var refs = new List<(string Tag, int UniqueIndex)>(faceTags[f].Count);
            foreach (string tag in faceTags[f])
            {
                byte[] bytes = faces[f].Tables[tag];
                if (shared.TryGetValue((tag, bytes), out int existing))
                {
                    refs.Add((tag, existing));
                    continue;
                }
                if (tag == "head" && bytes.Length >= 12)
                {
                    bytes = bytes.ToArray();
                    BigEndianIO.WriteUInt32(bytes, 8, 0);
                }

                uint checksum = BigEndianIO.ComputeTableChecksum(bytes);
                var key = (tag, bytes.Length, checksum);
                if (!dedupMap.TryGetValue(key, out var candidates))
                    dedupMap[key] = candidates = new List<int>(1);

                // A table checksum is only a bucket key. Distinct tables may have equal sums.
                int idx = -1;
                foreach (int candidate in candidates)
                {
                    if (!bytes.AsSpan().SequenceEqual(uniqueTables[candidate].Bytes)) continue;
                    idx = candidate;
                    break;
                }
                if (idx < 0)
                {
                    idx = uniqueTables.Count;
                    uniqueTables.Add((bytes, checksum, dataCursor));
                    candidates.Add(idx);
                    dataCursor = checked(dataCursor + BigEndianIO.Pad4(bytes.Length));
                }
                shared.Add((tag, faces[f].Tables[tag]), idx);
                refs.Add((tag, idx));
            }
            faceTableRefs.Add(refs);
        }

        output = BigEndianIO.OutputBuffer(output, dataCursor, exactSize);

        // Write TTC header
        BigEndianIO.WriteTag(output, 0, "ttcf");
        BigEndianIO.WriteUInt32(output, 4, 0x00010000u);
        BigEndianIO.WriteUInt32(output, 8, (uint)numFonts);
        for (int f = 0; f < numFonts; f++)
        {
            BigEndianIO.WriteUInt32(output, 12 + f * 4, (uint)sfntOffsets[f]);
        }

        // Write each SFNT offset table & directory
        for (int f = 0; f < numFonts; f++)
        {
            int baseOff = sfntOffsets[f];
            var refs = faceTableRefs[f];
            ushort numTables = checked((ushort)refs.Count);
            var (searchRange, entrySelector, rangeShift) = SfntFont.ComputeSearchParams(numTables);

            BigEndianIO.WriteUInt32(output, baseOff, faces[f].SfntVersion);
            BigEndianIO.WriteUInt16(output, baseOff + 4, numTables);
            BigEndianIO.WriteUInt16(output, baseOff + 6, searchRange);
            BigEndianIO.WriteUInt16(output, baseOff + 8, entrySelector);
            BigEndianIO.WriteUInt16(output, baseOff + 10, rangeShift);

            for (int i = 0; i < refs.Count; i++)
            {
                var (tag, uIdx) = refs[i];
                var (bytes, checksum, offset) = uniqueTables[uIdx];
                int recOff = baseOff + 12 + i * 16;
                BigEndianIO.WriteTag(output, recOff, tag);
                BigEndianIO.WriteUInt32(output, recOff + 4, checksum);
                BigEndianIO.WriteUInt32(output, recOff + 8, (uint)offset);
                BigEndianIO.WriteUInt32(output, recOff + 12, (uint)bytes.Length);
            }
        }

        // Write unique table payloads
        foreach (var (bytes, _, offset) in uniqueTables)
        {
            BigEndianIO.CopyPaddedTable(bytes, output, offset);
        }

        return dataCursor;
    }

    public static void BuildToFile(IReadOnlyList<SfntFont> faces, string outputPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
        File.WriteAllBytes(outputPath, Build(faces));
    }
}
