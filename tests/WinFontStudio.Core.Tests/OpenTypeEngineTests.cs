using System.Text;
using WinFontStudio.Core.Catalog;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;
using WinFontStudio.Core.Services;
using Xunit;

namespace WinFontStudio.Core.Tests;

public sealed class OpenTypeEngineTests
{
    [Fact]
    public void FamilyLookupSkipsInvalidRecordsAndMatchesOnlyWindowsFamilyNames()
    {
        byte[] table = NameTableEditor.Serialize([
            new(1, 0, 0, 1, Encoding.Latin1.GetBytes("Mac Only")),
            new(3, 1, 0x409, 1, Encoding.BigEndianUnicode.GetBytes("English")),
            new(3, 1, 0x409, 4, Encoding.BigEndianUnicode.GetBytes("Full Name")),
            new(3, 1, 0x804, 1, Encoding.BigEndianUnicode.GetBytes("示例 Abc"))
        ]);
        Assert.False(NameTableEditor.ContainsWindowsFamilyName(table, "Mac Only"));
        Assert.False(NameTableEditor.ContainsWindowsFamilyName(table, "Full Name"));
        Assert.True(NameTableEditor.ContainsWindowsFamilyName(table, "ENGLISH"));
        BigEndianIO.WriteUInt16(table, 6 + 12 + 10, ushort.MaxValue);
        Assert.False(NameTableEditor.ContainsWindowsFamilyName(table, "English"));
        Assert.True(NameTableEditor.ContainsWindowsFamilyName(table, "示例 abc"));
        Assert.False(NameTableEditor.ContainsWindowsFamilyName(table.AsSpan(0, 20), "English"));
    }

    [Fact]
    public void ChecksumMatchesBigEndianWordsForEveryTailAndUnalignedStart()
    {
        var bytes = new byte[521];
        new Random(1234).NextBytes(bytes);
        for (int start = 0; start < 4; start++)
        {
            uint expected = 0;
            for (int length = 0; length < 512; length++)
            {
                Assert.Equal(expected, BigEndianIO.ComputeTableChecksum(bytes.AsSpan(start, length)));
                expected = unchecked(expected + ((uint)bytes[start + length] << (24 - 8 * (length % 4))));
            }
        }
    }

    [Fact]
    public void ReusedBuffersClearPaddingAndKeepDistinctTablesWithEqualChecksums()
    {
        var first = new SfntFont();
        first.Tables["glyf"] = [0, 0, 0, 1, 0, 0, 0, 2];
        first.Tables["name"] = [1, 2, 3];
        var second = first.Clone();
        second.Tables["glyf"] = [0, 0, 0, 2, 0, 0, 0, 1];
        Assert.Equal(BigEndianIO.ComputeTableChecksum(first.Tables["glyf"]), BigEndianIO.ComputeTableChecksum(second.Tables["glyf"]));

        byte[] buffer = new byte[4096];
        Array.Fill(buffer, (byte)0xFF);
        int length = TtcBuilder.WriteTo([first, second], ref buffer);
        var ttc = buffer[..length];
        Assert.Equal(TtcBuilder.Build([first, second]), ttc);
        Assert.Equal(first.Tables["glyf"], SfntFont.LoadFromBytes(ttc, 0).Tables["glyf"]);
        Assert.Equal(second.Tables["glyf"], SfntFont.LoadFromBytes(ttc, 1).Tables["glyf"]);
        int faceOffset = (int)BigEndianIO.ReadUInt32(ttc, 12);
        int nameEntry = faceOffset + 12 + 16; // Directory order: glyf, name.
        int nameOffset = (int)BigEndianIO.ReadUInt32(ttc, nameEntry + 8);
        Assert.Equal(0, ttc[nameOffset + first.Tables["name"].Length]);
        length = first.WriteTo(ref buffer);
        Assert.Equal(first.ToBytes(), buffer[..length]);
        Assert.Equal(0, buffer[length - 1]);
    }

    [Fact]
    public void DefaultsKeepWindowsFontMappingsAndMetrics()
    {
        var options = new ReplacementOptions();
        Assert.False(options.UpdateFontLink);
        Assert.False(options.UpdateFontSubstitutes);
        Assert.False(options.SyncWindowMetrics);
    }

    [Theory]
    [InlineData(ReplacementPreset.AggressiveFull)]
    [InlineData(ReplacementPreset.CoreSystemUi)]
    public void PresetsOverlaySegoeVariableWithoutAddingSeparateAliases(ReplacementPreset preset)
    {
        var catalog = SystemFontCatalog.CreateDefaultCatalog();
        SystemFontCatalog.ApplyPreset(catalog, preset, includeMonospace: false, cleanNativeItalics: false);
        Assert.Contains(catalog, t => t.IsEnabled && t.FileName == "SegUIVar.ttf");
        Assert.DoesNotContain(catalog, t => t.IsEnabled && t.Action == TargetActionKind.AddVariable);
    }

    [Fact]
    public void PresetsKeepNativeItalicsUnlessRemovalIsRequested()
    {
        var options = new ReplacementOptions();
        var catalog = SystemFontCatalog.CreateDefaultCatalog();
        Assert.False(options.CleanNativeItalics);
        Assert.DoesNotContain(catalog, t => t.IsEnabled && t.Action == TargetActionKind.RemoveFile);

        foreach (var preset in new[] { ReplacementPreset.CoreSystemUi, ReplacementPreset.AggressiveFull })
        {
            SystemFontCatalog.ApplyPreset(catalog, preset, includeMonospace: false, cleanNativeItalics: true);
            Assert.Contains(catalog, t => t.IsEnabled && t.FileName == "seguili.ttf");
            SystemFontCatalog.ApplyPreset(catalog, preset, includeMonospace: true, cleanNativeItalics: options.CleanNativeItalics);
            Assert.Contains(catalog, t => t.IsEnabled && t.FileName == "segoeui.ttf");
            Assert.DoesNotContain(catalog, t => t.IsEnabled && t.Action == TargetActionKind.RemoveFile);
        }
    }

    [Fact]
    public void Catalog_ProtectsSystemIconFontsAcrossAllPresets()
    {
        var catalog = SystemFontCatalog.CreateDefaultCatalog();
        string[] mustProtect = { "SegoeIcons.ttf", "segmdl2.ttf", "seguiemj.ttf", "seguisym.ttf", "marlett.ttf" };

        foreach (var preset in new[] { ReplacementPreset.CoreSystemUi, ReplacementPreset.AggressiveFull })
        {
            SystemFontCatalog.ApplyPreset(catalog, preset, includeMonospace: true, cleanNativeItalics: true);
            foreach (string iconFile in mustProtect)
            {
                var item = catalog.Single(c => c.FileName.Equals(iconFile, StringComparison.OrdinalIgnoreCase));
                Assert.True(item.IsProtected);
                Assert.False(item.IsEnabled);
            }
        }
    }

    [Fact]
    public void Catalog_OnlinePresetsContainVerifiedMajorChineseFonts()
    {
        var ids = SystemFontCatalog.OnlinePresets.Select(p => p.Id).ToHashSet();
        Assert.Contains("oppo-sans-4", ids);
        Assert.Contains("harmonyos-sans", ids);
        Assert.Contains("misans", ids);
        Assert.Contains("lxgw-wenkai-screen", ids);
        Assert.All(SystemFontCatalog.OnlinePresets, p => Assert.StartsWith("https://", p.DownloadUrl));
    }

    [Fact]
    public void NameTableAndTtcBuilder_RewriteEnAndZhNamesAndShareTables()
    {
        // Construct a minimal synthetic valid SFNT with head, OS/2, post, name, and a fake 64KB glyf table
        var dummyGlyf = new byte[65536];
        for (int i = 0; i < dummyGlyf.Length; i++) dummyGlyf[i] = (byte)(i & 0xFF);

        var origName = NameTableEditor.Serialize(new[]
        {
            new NameRecordEntry(3, 1, 0x0409, 0, Encoding.BigEndianUnicode.GetBytes("Copyright Test")),
            new NameRecordEntry(3, 1, 0x0409, 1, Encoding.BigEndianUnicode.GetBytes("Source Font")),
            new NameRecordEntry(3, 1, 0x0409, 2, Encoding.BigEndianUnicode.GetBytes("Regular")),
            new NameRecordEntry(3, 1, 0x0409, 5, Encoding.BigEndianUnicode.GetBytes("Version 1.000"))
        });

        var baseSfnt = new SfntFont();
        var head = new byte[54];
        BigEndianIO.WriteUInt16(head, 18, 1000); // unitsPerEm
        var os2 = new byte[96];
        BigEndianIO.WriteUInt16(os2, 0, 4);   // version 4
        BigEndianIO.WriteUInt16(os2, 4, 400); // weight
        var post = new byte[32];

        baseSfnt.Tables["head"] = head;
        baseSfnt.Tables["OS/2"] = os2;
        baseSfnt.Tables["post"] = post;
        baseSfnt.Tables["name"] = origName;
        baseSfnt.Tables["glyf"] = dummyGlyf;
        baseSfnt.Tables["DSIG"] = new byte[16];

        var face1 = baseSfnt.Clone();
        face1.ApplyFaceSpec(new FaceSpec(400, "Microsoft YaHei", "Regular", "Microsoft YaHei", "MicrosoftYaHei",
            FamilyZhCn: "微软雅黑", FullNameZhCn: "微软雅黑"), keepVariableTables: false);

        var face2 = baseSfnt.Clone();
        face2.ApplyFaceSpec(new FaceSpec(400, "Microsoft YaHei UI", "Regular", "Microsoft YaHei UI", "MicrosoftYaHeiUI",
            FamilyZhCn: "Microsoft YaHei UI", FullNameZhCn: "Microsoft YaHei UI"), keepVariableTables: false);

        // Verify DSIG stripped
        Assert.False(face1.Tables.ContainsKey("DSIG"));

        // Build single TTF and verify round-trip checksum + names
        byte[] singleBytes = face1.ToBytes();
        Assert.Equal(0xB1B0AFBAu, BigEndianIO.ComputeTableChecksum(singleBytes));

        var parsedSingle = SfntFont.LoadFromBytes(singleBytes);
        var parsedNames = NameTableEditor.Parse(parsedSingle.Tables["name"]);
        Assert.Equal("Microsoft YaHei", NameTableEditor.GetBestName(parsedNames, 1));
        Assert.Contains(parsedNames, r => r.LanguageId == 0x0804 && r.NameId == 1 && r.DecodeString() == "微软雅黑");
        Assert.Contains(parsedNames, r => r.NameId == 0 && r.DecodeString() == "Copyright Test");

        // Build dual-face TTC and verify table sharing keeps size near 1x glyf (not 2x!)
        byte[] ttcBytes = TtcBuilder.Build(new[] { face1, face2 });
        Assert.Equal("ttcf", BigEndianIO.ReadTag(ttcBytes, 0));
        Assert.Equal(2u, BigEndianIO.ReadUInt32(ttcBytes, 8));
        Assert.True(ttcBytes.Length < dummyGlyf.Length + 8192, $"Expected shared glyf table, got {ttcBytes.Length} bytes");

        var ttcFace0 = SfntFont.LoadFromBytes(ttcBytes, 0);
        var ttcFace1 = SfntFont.LoadFromBytes(ttcBytes, 1);
        Assert.Equal("Microsoft YaHei", NameTableEditor.GetBestName(NameTableEditor.Parse(ttcFace0.Tables["name"]), 1));
        Assert.Equal("Microsoft YaHei UI", NameTableEditor.GetBestName(NameTableEditor.Parse(ttcFace1.Tables["name"]), 1));

        // Verify ContainsWindowsFamilyName matches localized zh-CN FontAssoc name
        string tmpTtc = Path.Combine(Path.GetTempPath(), $"wfs_assoc_{Guid.NewGuid():N}.ttc");
        try
        {
            File.WriteAllBytes(tmpTtc, ttcBytes);
            Assert.True(SfntFont.ContainsWindowsFamilyName(tmpTtc, "微软雅黑"));
            Assert.True(SfntFont.ContainsWindowsFamilyName(tmpTtc, "Microsoft YaHei UI"));
            Assert.False(SfntFont.ContainsWindowsFamilyName(tmpTtc, "新宋体"));
        }
        finally
        {
            if (File.Exists(tmpTtc)) File.Delete(tmpTtc);
        }
    }

    [Fact]
    public void BackupService_RefusesToDeleteGoldenBaselineAndVerifiesIntegrity()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"wfs_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string snapDir = Path.Combine(tempRoot, "Backups", BackupRestoreService.GoldenBaselineId);
            string fontsDir = Path.Combine(snapDir, "fonts");
            string regDir = Path.Combine(snapDir, "reg");
            Directory.CreateDirectory(fontsDir);
            Directory.CreateDirectory(regDir);

            string sampleFont = Path.Combine(fontsDir, "segoeui.ttf");
            File.WriteAllBytes(sampleFont, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
            File.WriteAllText(Path.Combine(regDir, "Fonts.reg"), "Windows Registry Editor Version 5.00");

            var manifest = new BackupManifest
            {
                Id = BackupRestoreService.GoldenBaselineId,
                IsGoldenBaseline = true,
                BackupDirectory = snapDir,
                Originals = new List<BackupFileRecord>
                {
                    new()
                    {
                        FileName = "segoeui.ttf",
                        OriginalSha256 = BigEndianIO.Sha256FileHex(sampleFont),
                        OriginalSize = 8,
                        BackupFilePath = sampleFont
                    }
                },
                RegistryBackupFiles = new List<string> { Path.Combine(regDir, "Fonts.reg") }
            };

            var svc = new BackupRestoreService();
            var report = svc.VerifyBackupIntegrity(manifest);
            Assert.True(report.IsHealthy);
            Assert.Equal(1, report.VerifiedFiles);

            // Corrupt the file and re-verify
            File.WriteAllBytes(sampleFont, new byte[] { 9, 9, 9, 9 });
            var badReport = svc.VerifyBackupIntegrity(manifest);
            Assert.False(badReport.IsHealthy);
            Assert.Equal(1, badReport.CorruptedOrMissingFiles);

            // Golden baseline cannot be deleted
            Assert.Throws<InvalidOperationException>(() => svc.DeleteBackup(manifest));
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact]
    public void BootAclPolicy_IncludesAllWin11UmfdAndFontCacheSids()
    {
        var grants = AclAndCacheService.RequiredBootGrantArgs;
        Assert.Contains("*S-1-5-18:(F)", grants);      // SYSTEM
        Assert.Contains("*S-1-5-32-544:(F)", grants);  // Administrators
        Assert.Contains("*S-1-5-32-545:(RX)", grants); // Users
        Assert.Contains("*S-1-5-19:(RX)", grants);     // LOCAL SERVICE (FontCache)
        Assert.Contains("*S-1-15-2-1:(RX)", grants);   // ALL APPLICATION PACKAGES (fontdrvhost UMFD)
        Assert.Contains("*S-1-15-2-2:(RX)", grants);   // ALL RESTRICTED APPLICATION PACKAGES
    }

    [Fact]
    public void StaticFaceConversion_StripsAllVariationTablesAndMasksOs2V3Bits()
    {
        var origName = NameTableEditor.Serialize(new[]
        {
            new NameRecordEntry(3, 1, 0x0409, 1, Encoding.BigEndianUnicode.GetBytes("VarSource")),
            new NameRecordEntry(3, 1, 0x0409, 2, Encoding.BigEndianUnicode.GetBytes("Regular"))
        });

        var sfnt = new SfntFont();
        var head = new byte[54];
        BigEndianIO.WriteUInt16(head, 18, 1000);
        var os2 = new byte[96];
        BigEndianIO.WriteUInt16(os2, 0, 3);   // OS/2 version 3
        BigEndianIO.WriteUInt16(os2, 4, 400);
        var cmap = new byte[16];
        var post = new byte[32];

        sfnt.Tables["head"] = head;
        sfnt.Tables["OS/2"] = os2;
        sfnt.Tables["cmap"] = cmap;
        sfnt.Tables["post"] = post;
        sfnt.Tables["name"] = origName;
        sfnt.Tables["glyf"] = new byte[64];
        sfnt.Tables["fvar"] = new byte[32];
        sfnt.Tables["gvar"] = new byte[32];
        sfnt.Tables["STAT"] = new byte[32];
        sfnt.Tables["HVAR"] = new byte[32];

        // Request OS/2 v4-only bit 0x100 on an OS/2 v3 font + static conversion (keepVariableTables: false)
        var spec = new FaceSpec(300, "Segoe UI Semilight", "Regular", FsSelectionOverride: 0x0100);
        sfnt.ApplyFaceSpec(spec, keepVariableTables: false);

        Assert.False(sfnt.Tables.ContainsKey("fvar"));
        Assert.False(sfnt.Tables.ContainsKey("gvar"));
        Assert.False(sfnt.Tables.ContainsKey("STAT"));
        Assert.False(sfnt.Tables.ContainsKey("HVAR"));

        ushort maskedFsSel = BigEndianIO.ReadUInt16(sfnt.Tables["OS/2"], 62);
        Assert.Equal(0, maskedFsSel & 0x0380);

        string tempTtf = Path.Combine(Path.GetTempPath(), $"wfs_static_check_{Guid.NewGuid():N}.ttf");
        try
        {
            sfnt.SaveToFile(tempTtf);
            SfntFont.ValidateFontFile(tempTtf);

            // Now corrupt OS/2 v3 with illegal 0x100 bit and verify ValidateFontFile rejects it
            BigEndianIO.WriteUInt16(sfnt.Tables["OS/2"], 62, 0x0100);
            sfnt.SaveToFile(tempTtf);
            Assert.Throws<InvalidDataException>(() => SfntFont.ValidateFontFile(tempTtf));
        }
        finally
        {
            if (File.Exists(tempTtf)) File.Delete(tempTtf);
        }
    }

    [Fact]
    public void RealOppoSansFont_InspectAndRewriteIfPresent()
    {
        string oppoPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".agents", "skills", "cross-platform-1.0.0", "runs", "20261225-sonic-font",
            "extracted", "OPPO_Sans_4.0", "OPPO Sans 4.0.ttf");

        if (!File.Exists(oppoPath)) return;

        var info = FontInspector.InspectFile(oppoPath);
        Assert.Equal("OPPO Sans 4.0", info.FamilyName);
        Assert.True(info.IsVariableFont);
        Assert.True(info.Coverage.SupportsSimplifiedChinese);
        Assert.True(info.Coverage.SupportsTraditionalChinese);
        Assert.True(info.Coverage.TotalCodepoints > 25000);

        // Rewrite into dual-face msyh.ttc in temp dir
        string outTtc = Path.Combine(Path.GetTempPath(), $"wfs_oppo_msyh_{Guid.NewGuid():N}.ttc");
        try
        {
            var f0 = SfntFont.LoadFromFile(oppoPath);
            f0.ApplyFaceSpec(new FaceSpec(400, "Microsoft YaHei", "Regular", "Microsoft YaHei", "MicrosoftYaHei",
                FamilyZhCn: "微软雅黑", FullNameZhCn: "微软雅黑"), keepVariableTables: true);

            var f1 = SfntFont.LoadFromFile(oppoPath);
            f1.ApplyFaceSpec(new FaceSpec(400, "Microsoft YaHei UI", "Regular", "Microsoft YaHei UI", "MicrosoftYaHeiUI",
                FamilyZhCn: "Microsoft YaHei UI", FullNameZhCn: "Microsoft YaHei UI"), keepVariableTables: true);

            TtcBuilder.BuildToFile(new[] { f0, f1 }, outTtc);

            // Shared tables => size should stay ~1x OPPO Sans (22.7 MB), NOT 45 MB!
            long origSize = new FileInfo(oppoPath).Length;
            long ttcSize = new FileInfo(outTtc).Length;
            Assert.True(ttcSize < origSize + 1024 * 1024, $"Expected shared TTC near {origSize} bytes, got {ttcSize}");

            var r0 = SfntFont.LoadFromFile(outTtc, 0);
            var r1 = SfntFont.LoadFromFile(outTtc, 1);
            Assert.Equal("Microsoft YaHei", NameTableEditor.GetBestName(NameTableEditor.Parse(r0.Tables["name"]), 1));
            Assert.Equal("Microsoft YaHei UI", NameTableEditor.GetBestName(NameTableEditor.Parse(r1.Tables["name"]), 1));
        }
        finally
        {
            if (File.Exists(outTtc)) File.Delete(outTtc);
        }
    }
}
