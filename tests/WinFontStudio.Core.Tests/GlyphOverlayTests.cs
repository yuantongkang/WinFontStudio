using System.Text;
using WinFontStudio.Core.Catalog;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;
using WinFontStudio.Core.Services;
using Xunit;
using static WinFontStudio.Core.OpenType.BigEndianIO;

namespace WinFontStudio.Core.Tests;

public sealed class GlyphOverlayTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("wfs-overlay-");
    public void Dispose() => root.Delete(true);

    private static byte[] Triangle(ushort size)
    {
        var data = new byte[24];
        WriteUInt16(data, 0, 1);
        WriteUInt16(data, 6, size);
        WriteUInt16(data, 8, size);
        WriteUInt16(data, 10, 2);
        data[14] = 0x31;
        data[15] = 0x21;
        data[16] = 0x01;
        WriteUInt16(data, 17, size);
        WriteUInt16(data, 19, (ushort)-size);
        WriteUInt16(data, 21, size);
        return data;
    }

    private static byte[] Composite(ushort child)
    {
        var data = new byte[18];
        WriteUInt16(data, 0, 0xFFFF);
        WriteUInt16(data, 10, 3);
        WriteUInt16(data, 12, child);
        WriteUInt16(data, 14, 20);
        return data;
    }

    private static SfntFont Face(string family, ushort units, params (int Code, byte[] Glyph)[] items)
    {
        var font = new SfntFont();
        font.Tables["name"] = NameTableEditor.Serialize([new(3, 1, 0x409, 1, Encoding.BigEndianUnicode.GetBytes(family))]);
        font.Tables["OS/2"] = new byte[96];
        var head = font.Tables["head"] = new byte[54];
        WriteUInt16(head, 18, units);
        var maxp = font.Tables["maxp"] = new byte[32];
        WriteUInt32(maxp, 0, 0x10000);
        WriteUInt16(maxp, 4, (ushort)(items.Length + 1));
        var hhea = font.Tables["hhea"] = new byte[36];
        WriteUInt16(hhea, 34, 1);
        var hmtx = font.Tables["hmtx"] = new byte[4 + items.Length * 2];
        WriteUInt16(hmtx, 0, units);
        var loca = font.Tables["loca"] = new byte[(items.Length + 2) * 2];
        var cmap = font.Tables["cmap"] = new byte[28 + items.Length * 12];
        WriteUInt16(cmap, 2, 1);
        WriteUInt16(cmap, 4, 3);
        WriteUInt16(cmap, 6, 10);
        WriteUInt32(cmap, 8, 12);
        WriteUInt16(cmap, 12, 12);
        WriteUInt32(cmap, 16, (uint)cmap.Length - 12);
        WriteUInt32(cmap, 24, (uint)items.Length);
        using var glyphs = new MemoryStream();
        glyphs.Write(Triangle(25));
        WriteUInt16(loca, 2, (ushort)(glyphs.Length / 2));
        for (int index = 0; index < items.Length; index++)
        {
            int offset = 28 + index * 12;
            WriteUInt32(cmap, offset, (uint)items[index].Code);
            WriteUInt32(cmap, offset + 4, (uint)items[index].Code);
            WriteUInt32(cmap, offset + 8, (uint)index + 1);
            glyphs.Write(items[index].Glyph);
            WriteUInt16(loca, 4 + index * 2, (ushort)(glyphs.Length / 2));
        }
        font.Tables["glyf"] = glyphs.ToArray();
        return font;
    }

    [Fact]
    public async Task DefaultPackageOverlaysOnlyExistingOriginalsWithoutInstallingTheDonor()
    {
        string live = Path.Combine(root.FullName, "segoeui.ttf");
        var original = Face("Segoe UI", 2000, ('A', Triangle(100)), ('B', Triangle(200)));
        original.SaveToFile(live);
        string originalHash = Sha256FileHex(live);
        string path = Path.Combine(root.FullName, "source.ttf");
        Face("New", 1000, ('A', Triangle(350)), ('C', Triangle(400))).SaveToFile(path);
        var targets = SystemFontCatalog.CreateDefaultCatalog().Where(t => t.FileName is "segoeui.ttf" or "arial.ttf").ToArray();
        var options = new ReplacementOptions { OutputDataRoot = root.FullName };
        var package = await new FontPackageGenerator(root.FullName).GeneratePackageAsync(
            FontInspector.InspectFile(path), [], targets, options, Path.Combine(root.FullName, "out"));

        string output = Path.Combine(package.OutputDirectory, "segoeui.ttf");
        var merged = new TrueTypeFace(SfntFont.LoadFromFile(output));
        Assert.True(SfntFont.ContainsWindowsFamilyName(output, "Segoe UI"));
        Assert.Equal(700, ReadInt16(merged.Glyph(merged.Characters['A']), 6));
        Assert.Equal(2000, merged.Advance(merged.Characters['A']));
        Assert.Equal(Triangle(200), merged.Glyph(merged.Characters['B']).ToArray());
        Assert.False(merged.Characters.ContainsKey('C'));
        Assert.Equal(originalHash, Sha256FileHex(live));
        Assert.Equal(["segoeui.ttf"], package.GeneratedFiles.Select(f => f.FileName));
        Assert.Equal(output, Assert.Single(Directory.GetFiles(package.OutputDirectory, "*.ttf")));
        Assert.Empty(package.RegistryValuesToAdd);
        Assert.Empty(package.RegistryValuesToRemove);
        Assert.Empty(options.PrimaryFontInstalledFileName);
        var manifest = System.Text.Json.JsonSerializer.Deserialize(File.ReadAllText(package.ManifestPath),
            WinFontStudioJsonContext.Default.GeneratedPackageResult)!;
        Assert.Equal(["arial.ttf"], manifest.SkippedMissingOriginals);
        Assert.Equal("segoeui.ttf", Assert.Single(manifest.GeneratedFiles).FileName);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(true, true, true)]
    public async Task SettingsThatReferenceTheDonorInstallItOnceAlongsideTheOverlay(bool link, bool substitute, bool metrics)
    {
        Face("Segoe UI", 1000, ('A', Triangle(100))).SaveToFile(Path.Combine(root.FullName, "segoeui.ttf"));
        string path = Path.Combine(root.FullName, "source.ttf");
        Face("New", 1000, ('A', Triangle(350))).SaveToFile(path);
        var source = FontInspector.InspectFile(path);
        var options = new ReplacementOptions
        {
            OutputDataRoot = root.FullName, UpdateFontLink = link, UpdateFontSubstitutes = substitute, SyncWindowMetrics = metrics
        };
        var target = SystemFontCatalog.CreateDefaultCatalog().Single(t => t.FileName == "segoeui.ttf");
        var package = await new FontPackageGenerator(root.FullName).GeneratePackageAsync(source, [], [target], options,
            Path.Combine(root.FullName, "out"));
        Assert.Equal(["segoeui.ttf", "New.ttf"], package.GeneratedFiles.Select(f => f.FileName));
        Assert.Equal("New.ttf", options.PrimaryFontInstalledFileName);
        Assert.Equal("New.ttf", package.RegistryValuesToAdd["New (TrueType)"]);
        Assert.Equal(source.Sha256, Sha256FileHex(Path.Combine(package.OutputDirectory, "New.ttf")));
        Assert.True(SfntFont.ContainsWindowsFamilyName(Path.Combine(package.OutputDirectory, "segoeui.ttf"), "Segoe UI"));
    }

    [Fact]
    public async Task MissingOriginalAloneCannotPublishARenamedDonor()
    {
        string path = Path.Combine(root.FullName, "source.ttf");
        Face("New", 1000, ('A', Triangle(350))).SaveToFile(path);
        var target = SystemFontCatalog.CreateDefaultCatalog().Single(t => t.FileName == "segoeui.ttf");
        string output = Path.Combine(root.FullName, "out");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new FontPackageGenerator(root.FullName).GeneratePackageAsync(
            FontInspector.InspectFile(path), [], [target], new() { OutputDataRoot = root.FullName }, output));
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void OverlayUsesUnicodeAndKeepsOriginalIdentitySpacingAndFallback()
    {
        var original = Face("Original", 2048, ('A', Triangle(150)), ('B', Composite(1)), (0x20000, Triangle(60)));
        var donor = Face("New", 1000, ('0', Triangle(500)), ('A', Composite(1)));
        var bytes = original.ToBytes();
        var overlay = GlyphOverlay.Apply(original, new TrueTypeFace(donor), default);
        var result = new TrueTypeFace(overlay);
        Assert.Equal(bytes, original.ToBytes());
        foreach (string tag in new[] { "name", "cmap", "OS/2" }) Assert.Equal(original.Tables[tag], overlay.Tables[tag]);
        Assert.Equal(2048, result.Advance(1));
        Assert.Equal(41, result.Bearing(1));
        Assert.Equal(1065, ReadInt16(result.Glyph(1), 6));
        Assert.Equal(170, ReadInt16(result.Glyph(2), 6));
        Assert.Equal(Triangle(25), result.Glyph(0).ToArray());
        Assert.Equal(Triangle(60), result.Glyph(result.Characters[0x20000]).ToArray());
        SfntFont.Validate(overlay.ToBytes(), "original.ttf");
    }

    [Fact]
    public void IdeographsUseOneScaleAndBaselineWithoutResizingLatinOrStretchingSymbols()
    {
        var codes = "A─●中文系统设置文件管理显示网络字体大小菜单".Distinct().Order().ToArray();
        var original = Face("Original", 1000, codes.Select(c => ((int)c, Triangle(800))).ToArray());
        WriteUInt16(original.Tables["OS/2"], 74, 850);
        WriteUInt16(original.Tables["OS/2"], 76, 100);
        var donor = Face("New", 1000, codes.Select(c => ((int)c, Triangle(c switch
        {
            '●' => 420, '─' => 750, '大' => 570, '小' => 980, _ => (ushort)760
        }))).ToArray());
        var merged = new TrueTypeFace(GlyphOverlay.Apply(original, new TrueTypeFace(donor), default));
        int Top(char c) => ReadInt16(merged.Glyph(merged.Characters[c]), 8);
        Assert.Equal(800, Top('设'));
        Assert.Equal(600, Top('大'));
        Assert.Equal(850, Top('小'));
        Assert.Equal(-100, ReadInt16(merged.Glyph(merged.Characters['小']), 4));
        Assert.Equal(760, Top('A'));
        Assert.Equal(800, Top('●'));
        Assert.Equal(800, Top('─'));
        Assert.Equal(1000, merged.Advance(merged.Characters['中']));
    }

    [Fact]
    public async Task FolderWeightsReachTheMatchingSystemFacesEvenWithSeparateLegacyFamilyNames()
    {
        void Save(string name, string family, ushort weight, ushort size, bool oblique = false)
        {
            var face = Face(family, 1000, ('A', Triangle(size)));
            WriteUInt16(face.Tables["OS/2"], 4, weight);
            if (oblique) WriteUInt16(face.Tables["OS/2"], 62, 0x200);
            face.SaveToFile(Path.Combine(root.FullName, name));
        }
        Save("normal.ttf", "Example SC", 400, 400);
        Save("light.ttf", "Example SC Light", 300, 300);
        Save("bold.ttf", "Example SC Bold", 700, 700);
        Save("oblique.ttf", "Example SC", 600, 550, oblique: true);
        Save("medium.ttf", "Example TC Medium", 500, 500);
        Save("unrelated.ttf", "Example SC Black", 600, 600);
        var bundle = FontDownloadService.LoadFromDirectory(root.FullName);
        Assert.Equal("Example SC", bundle.PrimaryFont.FamilyName);
        Assert.Equal([300, 700], bundle.AdditionalWeights.Select(w => w.WeightClass));
        var targets = SystemFontCatalog.CreateDefaultCatalog().Where(t => t.FileName is "segoeuil.ttf" or "segoeuib.ttf").ToArray();
        foreach (var target in targets) Save(target.FileName, target.Faces[0].FamilyEn, 400, 100);
        var package = await new FontPackageGenerator(root.FullName).GeneratePackageAsync(bundle.PrimaryFont,
            bundle.AdditionalWeights, targets, new() { OutputDataRoot = root.FullName }, Path.Combine(root.FullName, "out"));
        foreach (var target in targets)
        {
            var merged = new TrueTypeFace(SfntFont.LoadFromFile(Path.Combine(package.OutputDirectory, target.FileName)));
            Assert.Equal(target.Faces[0].TargetWeight, ReadInt16(merged.Glyph(1), 6));
        }
    }

    [Fact]
    public async Task MixedBundleUsesTheVariableDefaultForRegularAndTheStaticBoldForBold()
    {
        var variable = Face("Example", 1000, ('A', Triangle(410)));
        var axes = variable.Tables["fvar"] = new byte[36];
        WriteUInt32(axes, 0, 0x10000);
        WriteUInt16(axes, 4, 16);
        WriteUInt16(axes, 8, 1);
        WriteUInt16(axes, 10, 20);
        WriteTag(axes, 16, "wght");
        WriteUInt32(axes, 20, 100 << 16);
        WriteUInt32(axes, 24, 400 << 16);
        WriteUInt32(axes, 28, 700 << 16);
        variable.SaveToFile(Path.Combine(root.FullName, "variable.ttf"));
        var bold = Face("Example Bold", 1000, ('A', Triangle(710)));
        WriteUInt16(bold.Tables["OS/2"], 4, 700);
        bold.SaveToFile(Path.Combine(root.FullName, "bold.ttf"));
        var bundle = FontDownloadService.LoadFromDirectory(root.FullName);
        Assert.True(bundle.PrimaryFont.IsVariableFont);
        var targets = SystemFontCatalog.CreateDefaultCatalog().Where(t => t.FileName is "segoeui.ttf" or "segoeuib.ttf").ToArray();
        foreach (var target in targets)
            Face("Segoe UI", 1000, ('A', Triangle(100))).SaveToFile(Path.Combine(root.FullName, target.FileName));
        var package = await new FontPackageGenerator(root.FullName).GeneratePackageAsync(bundle.PrimaryFont,
            bundle.AdditionalWeights, targets, new() { OutputDataRoot = root.FullName }, Path.Combine(root.FullName, "out"));
        Assert.False(package.UsedFontToolsStaticInstancer);
        foreach (var target in targets)
        {
            var face = new TrueTypeFace(SfntFont.LoadFromFile(Path.Combine(package.OutputDirectory, target.FileName)));
            Assert.Equal(target.Faces[0].IsBold ? 710 : 410, ReadInt16(face.Glyph(1), 6));
        }
    }

    [Fact]
    public async Task CollectionPreservesOrderAndExtraFacesAndUsesTheFirstBackupOnEveryRun()
    {
        var target = SystemFontCatalog.CreateDefaultCatalog().Single(entry => entry.FileName == "msyh.ttc");
        string donorPath = Path.Combine(root.FullName, "new.ttf");
        Face("New", 1000, ('A', Triangle(350))).SaveToFile(donorPath);
        var donor = FontInspector.InspectFile(donorPath);
        string baseline = root.CreateSubdirectory("Backups").CreateSubdirectory(BackupRestoreService.GoldenBaselineId).FullName;
        string originalPath = Path.Combine(baseline, "fonts", target.FileName);
        SfntFont Original(string family, ushort size) => Face(family, 1000, ('A', Triangle(80)), ('B', Triangle(size)));
        TtcBuilder.BuildToFile([Original("Microsoft YaHei UI", 130), Original("Other", 140), Original("Microsoft YaHei", 150)], originalPath);
        await new BackupRestoreService().SaveManifestAsync(new BackupManifest
        {
            IsGoldenBaseline = true, Id = BackupRestoreService.GoldenBaselineId, BackupDirectory = baseline,
            Originals = [new() { FileName = target.FileName, OriginalSha256 = Sha256FileHex(originalPath), OriginalSize = new FileInfo(originalPath).Length }]
        });
        var generator = new FontPackageGenerator(root.FullName);
        var options = new ReplacementOptions { OutputDataRoot = root.FullName };
        Task<GeneratedPackageResult> Export(string name) => generator.GeneratePackageAsync(donor, [], [target], options, Path.Combine(root.FullName, name));
        var first = await Export("first");
        string file = Path.Combine(first.OutputDirectory, target.FileName);
        SfntFont.ValidateFontFile(file);
        for (int index = 0; index < 3; index++)
        {
            var face = new TrueTypeFace(SfntFont.LoadFromFile(file, index));
            Assert.Equal(index == 1 ? 80 : 350, ReadInt16(face.Glyph(1), 6));
            Assert.Equal(130 + index * 10, ReadInt16(face.Glyph(2), 6));
        }
        File.Copy(file, Path.Combine(root.FullName, target.FileName));
        Face("New", 1000, ('B', Triangle(440))).SaveToFile(donorPath);
        donor = FontInspector.InspectFile(donorPath);
        var second = await Export("second");
        var replaced = new TrueTypeFace(SfntFont.LoadFromFile(Path.Combine(second.OutputDirectory, target.FileName)));
        Assert.Equal(80, ReadInt16(replaced.Glyph(1), 6));
        Assert.Equal(440, ReadInt16(replaced.Glyph(2), 6));
        File.AppendAllText(originalPath, "corrupt");
        await Assert.ThrowsAsync<InvalidDataException>(() => Export("corrupt"));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "corrupt")));
    }

    [Fact]
    public void LegacySemilightRetainsItsStyleAndUsesLegalSelectionFlags()
    {
        var original = Face("Segoe UI Semilight", 2048, ('A', Triangle(150)));
        WriteUInt16(original.Tables["OS/2"], 0, 3);
        WriteUInt16(original.Tables["OS/2"], 4, 350);
        WriteUInt16(original.Tables["OS/2"], 62, 0x0100);
        var donor = Face("New", 1000, ('A', Triangle(480)));
        var result = GlyphOverlay.Apply(original, new TrueTypeFace(donor), default);
        SfntFont.Validate(result.ToBytes(), "segoeuisl.ttf");
        Assert.Equal(3, ReadUInt16(original.Tables["OS/2"], 0));
        Assert.Equal(4, ReadUInt16(result.Tables["OS/2"], 0));
        Assert.Equal(original.Tables["OS/2"][2..], result.Tables["OS/2"][2..]);
    }

    [Fact]
    public void OpticalSizeAliasElidesOnlyTheOpticalSizeSuffix()
    {
        var original = Face("Segoe UI Variable", 2048, ('A', Triangle(150)));
        var stat = original.Tables["STAT"] = new byte[64];
        WriteUInt32(stat, 0, 0x10000);
        WriteUInt16(stat, 4, 8);
        WriteUInt16(stat, 6, 2);
        WriteUInt32(stat, 8, 20);
        WriteUInt16(stat, 12, 2);
        WriteUInt32(stat, 14, 36);
        WriteTag(stat, 20, "opsz");
        WriteTag(stat, 28, "wght");
        WriteUInt16(stat, 36, 4);
        WriteUInt16(stat, 38, 16);
        WriteUInt16(stat, 40, 1);
        WriteUInt16(stat, 52, 1);
        WriteUInt16(stat, 54, 1);
        var alias = original.Clone();
        alias.NameOpticalSizeAlias(new FaceSpec(400, "Segoe UI Variable Text"));
        Assert.Equal(0, ReadUInt16(stat, 44));
        Assert.Equal(2, ReadUInt16(alias.Tables["STAT"], 44));
        Assert.Equal(0, ReadUInt16(alias.Tables["STAT"], 56));
    }

    [Fact]
    public async Task VariableAliasUsesTheOriginalAxesAndTransfersComponentWeightDeltas()
    {
        static void AddWeightAxis(SfntFont font, int glyphCount, byte[] firstGlyphDeltas)
        {
            var axes = font.Tables["fvar"] = new byte[36];
            WriteUInt32(axes, 0, 0x10000);
            WriteUInt16(axes, 4, 16);
            WriteUInt16(axes, 8, 1);
            WriteUInt16(axes, 10, 20);
            WriteTag(axes, 16, "wght");
            WriteUInt32(axes, 20, 100 << 16);
            WriteUInt32(axes, 24, 400 << 16);
            WriteUInt32(axes, 28, 700 << 16);
            int start = 20 + (glyphCount + 1) * 4;
            var data = font.Tables["gvar"] = new byte[start + firstGlyphDeltas.Length];
            WriteUInt32(data, 0, 0x10000);
            WriteUInt16(data, 4, 1);
            WriteUInt16(data, 12, (ushort)glyphCount);
            WriteUInt16(data, 14, 1);
            WriteUInt32(data, 16, (uint)start);
            for (int glyph = 2; glyph <= glyphCount; glyph++) WriteUInt32(data, 20 + glyph * 4, (uint)firstGlyphDeltas.Length);
            firstGlyphDeltas.CopyTo(data, start);
        }

        var original = Face("Segoe UI Variable", 2000, ('A', Triangle(600)), ('B', Triangle(100)));
        AddWeightAxis(original, 3, []);
        original.SaveToFile(Path.Combine(root.FullName, "SegUIVar.ttf"));
        var donor = Face("Donor", 1000, ('0', Triangle(200)), ('A', Composite(1)));
        AddWeightAxis(donor, 3, [0, 1, 0, 10, 0, 4, 0x80, 0, 0x40, 0, 0, 10, 0x85, 0x86]);
        string path = Path.Combine(root.FullName, "donor.ttf");
        donor.SaveToFile(path);
        var target = SystemFontCatalog.CreateDefaultCatalog().Single(entry => entry.FileName == "SegUIVarText.ttf");
        target.IsEnabled = true;
        var package = await new FontPackageGenerator(root.FullName).GeneratePackageAsync(FontInspector.InspectFile(path), [],
            [target], new() { OutputDataRoot = root.FullName, PreferFontToolsInstancer = false }, Path.Combine(root.FullName, "out"));
        Assert.Equal(target.FileName, package.RegistryValuesToAdd["Segoe UI Variable Text (TrueType)"]);
        string result = Path.Combine(package.OutputDirectory, target.FileName);
        Assert.True(SfntFont.ContainsWindowsFamilyName(result, "Segoe UI Variable Text"));
        var face = SfntFont.LoadFromFile(result);
        Assert.Equal(original.Tables["fvar"], face.Tables["fvar"]);
        Assert.Equal(original.Tables["cmap"], face.Tables["cmap"]);
        var variations = face.Tables["gvar"];
        int block = (int)ReadUInt32(variations, 16) + (int)ReadUInt32(variations, 24);
        Assert.Equal(1, ReadUInt16(variations, block));
        Assert.Equal(0x4000, ReadUInt16(variations, block + 8));
        int payload = block + ReadUInt16(variations, block + 2);
        Assert.Equal(3, variations[payload]);
        Assert.Equal(20, variations[payload + 6]);
    }

    [Fact]
    public async Task InvalidCompositeDoesNotPublishOrTouchLiveFile()
    {
        string live = Path.Combine(root.FullName, "segoeui.ttf");
        Face("Segoe UI", 1000, ('A', Triangle(100))).SaveToFile(live);
        string hash = Sha256FileHex(live);
        string donor = Path.Combine(root.FullName, "donor.ttf");
        Face("New", 1000, ('A', Composite(1))).SaveToFile(donor);
        var target = SystemFontCatalog.CreateDefaultCatalog().Single(entry => entry.FileName == "segoeui.ttf");
        string destination = Path.Combine(root.FullName, "out");
        await Assert.ThrowsAsync<InvalidDataException>(() => new FontPackageGenerator(root.FullName).GeneratePackageAsync(
            FontInspector.InspectFile(donor), [], [target], new() { OutputDataRoot = root.FullName }, destination));
        Assert.False(Directory.Exists(destination));
        Assert.Equal(hash, Sha256FileHex(live));
    }
}
