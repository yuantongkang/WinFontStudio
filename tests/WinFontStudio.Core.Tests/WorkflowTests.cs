using System.IO.Compression;
using System.Text;
using WinFontStudio.Core.Catalog;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;
using WinFontStudio.Core.Services;
using Xunit;

namespace WinFontStudio.Core.Tests;

public sealed class WorkflowTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("wfs-").FullName;
    private readonly BackupRestoreService backup = new();
    public void Dispose() => Directory.Delete(root, true);

    private string Font(string name, string family = "Example", int weight = 400)
    {
        var font = new SfntFont();
        font.Tables["head"] = new byte[54];
        font.Tables["OS/2"] = new byte[96];
        font.Tables["glyf"] = new byte[1024];
        font.Tables["name"] = NameTableEditor.Serialize([new(3, 1, 0x409, 1, Encoding.BigEndianUnicode.GetBytes(family))]);
        BigEndianIO.WriteUInt16(font.Tables["OS/2"], 4, (ushort)weight);
        var cmap = font.Tables["cmap"] = new byte[40];
        BigEndianIO.WriteUInt16(cmap, 2, 1);
        BigEndianIO.WriteUInt16(cmap, 4, 3);
        BigEndianIO.WriteUInt16(cmap, 6, 10);
        BigEndianIO.WriteUInt32(cmap, 8, 12);
        BigEndianIO.WriteUInt16(cmap, 12, 12);
        BigEndianIO.WriteUInt32(cmap, 16, 28);
        BigEndianIO.WriteUInt32(cmap, 24, 1);
        BigEndianIO.WriteUInt32(cmap, 28, 64);
        BigEndianIO.WriteUInt32(cmap, 32, 90);
        string path = Path.Combine(root, name);
        font.SaveToFile(path);
        return path;
    }

    [Fact]
    public void DirectoryIgnoresOtherFamiliesAndMissingGlyphZero()
    {
        Font("regular.ttf");
        Font("bold.ttf", weight: 700);
        Font("other.ttf", "Other", 300);
        var result = FontDownloadService.LoadFromDirectory(root);
        Assert.Equal(26, result.PrimaryFont.Coverage.TotalCodepoints);
        Assert.Equal(700, Assert.Single(result.AdditionalWeights).WeightClass);
    }

    [Fact]
    public void CollectionChecksSharedGlyphBytesAndDirectoryBounds()
    {
        var face = SfntFont.LoadFromFile(Font("sample.ttf"));
        var data = TtcBuilder.Build([face, face.Clone()]);
        var path = Path.Combine(root, "test.ttc");
        File.WriteAllBytes(path, data);
        SfntFont.ValidateFontFile(path);
        int first = (int)BigEndianIO.ReadUInt32(data, 12);
        int glyph = (int)BigEndianIO.ReadUInt32(data, first + 12 + 2 * 16 + 8);
        data[glyph] ^= 1;
        File.WriteAllBytes(path, data);
        Assert.Throws<InvalidDataException>(() => SfntFont.ValidateFontFile(path));
        BigEndianIO.WriteUInt32(data, 12, uint.MaxValue);
        Assert.Throws<InvalidDataException>(() => SfntFont.LoadFromBytes(data));
        Assert.Throws<InvalidDataException>(() => SfntFont.LoadFromBytes(data[..12]));
    }

    [Fact]
    public async Task PackagePreservesOriginalAndVerifiesAllPresetOutputs()
    {
        var source = FontInspector.InspectFile(Font("source.ttf", "Segoe UI"));
        var targets = SystemFontCatalog.CreateDefaultCatalog();
        var result = await new FontPackageGenerator().GeneratePackageAsync(source, [], targets, new(), Path.Combine(root, "pack"));
        Assert.Equal(targets.Count(t => t.IsEnabled && t.Action != TargetActionKind.RemoveFile) + 1, result.GeneratedFiles.Count);
        var original = Assert.Single(result.GeneratedFiles, f => f.Kind == "original-primary");
        Assert.Equal(source.Sha256, original.Sha256);
        Assert.NotEqual("segoeui.ttf", original.FileName.ToLowerInvariant());
        foreach (var file in result.GeneratedFiles) SfntFont.ValidateFontFile(Path.Combine(result.OutputDirectory, file.FileName));
        Assert.True(SfntFont.ContainsWindowsFamilyName(Path.Combine(result.OutputDirectory, "simsun.ttc"), "新宋体"));
    }

    [Theory]
    [InlineData("../other.ttf")]
    [InlineData("seguiemj.ttf")]
    [InlineData("C:\\test.ttf")]
    public async Task InvalidTargetsAreRejectedBeforeOutput(string name)
    {
        var source = FontInspector.InspectFile(Font("sample.ttf"));
        string output = Path.Combine(root, "out");
        await Assert.ThrowsAsync<InvalidDataException>(() => new FontPackageGenerator().GeneratePackageAsync(source, [],
            [new() { FileName = name, IsEnabled = true }], new(), output));
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void FontArchiveDoesNotReplaceExistingDirectory()
    {
        string original = Font("test.ttf");
        string zip = Path.Combine(root, "bundle.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            archive.CreateEntryFromFile(original, "nested/test.ttf");
            archive.CreateEntryFromFile(original, "nested/readme.txt");
        }
        var result = FontDownloadService.LoadFromPathOrZip(zip, root);
        Assert.True(File.Exists(original));
        Assert.True(File.Exists(result.PrimaryFont.FilePath));
        Assert.Empty(Directory.GetFiles(root, "*.txt", SearchOption.AllDirectories));
    }

    private async Task<BackupManifest> Snapshot(string id = "local")
    {
        string dir = Path.Combine(root, "Backups", id);
        string font = Font(Path.Combine("Backups", id, "fonts", "segoeui.ttf"));
        string reg = Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "reg")).FullName, "Fonts.reg");
        File.WriteAllText(reg, $"Windows Registry Editor Version 5.00\r\n\r\n[HKEY_LOCAL_MACHINE\\{RegistryFontService.FontsKeyPath}]\r\n", Encoding.Unicode);
        var manifest = new BackupManifest
        {
            Id = id, BackupDirectory = dir, Status = "active",
            Originals = [new() { FileName = "segoeui.ttf", BackupFilePath = font, OriginalSize = new FileInfo(font).Length, OriginalSha256 = BigEndianIO.Sha256FileHex(font) }],
            Generated = [new() { FileName = "segoeui.ttf", Sha256 = "expected" }],
            RegistryBackupFiles = [reg], RegistryHashes = { ["Fonts.reg"] = BigEndianIO.Sha256FileHex(reg) }
        };
        await backup.SaveManifestAsync(manifest);
        return manifest;
    }

    [Fact]
    public async Task ImportRebasesPathsAndNeverBecomesLocalDeployment()
    {
        var m = await Snapshot();
        string zip = Path.Combine(root, "snapshot.zip");
        await backup.ExportBackupToZipAsync(m, zip);
        string dest = Path.Combine(root, "other");
        var imported = await backup.ImportBackupFromZipAsync(zip, dest);
        Assert.True(backup.VerifyBackupIntegrity(imported).IsHealthy);
        Assert.StartsWith(dest, imported.RegistryBackupFiles.Single());
        Assert.Equal(0, new SystemVerifyService().RunVerification(dest).TotalChecked);
        File.Delete(imported.Originals[0].BackupFilePath);
        imported.Originals[0].BackupFilePath = m.Originals[0].BackupFilePath;
        Assert.False(backup.VerifyBackupIntegrity(imported).IsHealthy);
    }

    [Fact]
    public async Task DamagedRegistryIsRejectedWithoutPublishingPartialSnapshot()
    {
        var m = await Snapshot();
        File.AppendAllText(m.RegistryBackupFiles[0], "\r\n;changed", Encoding.Unicode);
        Assert.False(backup.VerifyBackupIntegrity(m).IsHealthy);
        string zip = Path.Combine(root, "bad.zip");
        ZipFile.CreateFromDirectory(m.BackupDirectory, zip);
        string dest = Path.Combine(root, "destination");
        await Assert.ThrowsAsync<InvalidDataException>(() => backup.ImportBackupFromZipAsync(zip, dest));
        Assert.Empty(Directory.EnumerateFileSystemEntries(dest));
    }

    [Fact]
    public async Task CancelledManifestWriteLeavesPreviousStateAndPointerSelectsExactSnapshot()
    {
        var m = await Snapshot();
        await Snapshot("later");
        m.Status = "changed";
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => backup.SaveManifestAsync(m, new CancellationToken(true)));
        Assert.Equal("active", backup.ListBackups(root).Single(s => s.Id == m.Id).Status);
        string pointer = Path.Combine(root, "latest-deployment.txt");
        File.WriteAllText(pointer, m.Id);
        var service = new SystemVerifyService();
        Assert.Equal(m.Id, service.RunVerification(root).LatestManifestId);
        File.WriteAllText(pointer, "restore:" + m.Id);
        Assert.Equal(m.Originals[0].OriginalSha256[..12], Assert.Single(service.RunVerification(root).Items).ExpectedSha256Short);
    }

    [Fact]
    public async Task CancelledProbeDoesNotStartPython()
    {
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FontToolsBridge().ProbeAsync(new CancellationToken(true)));
    }
}
