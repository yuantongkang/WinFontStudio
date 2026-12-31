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
    public void SelectiveReadsStillRejectInvalidUnrequestedTables()
    {
        string path = Font("bad-offset.ttf");
        byte[] data = File.ReadAllBytes(path);
        int count = BigEndianIO.ReadUInt16(data, 4);
        int glyph = Enumerable.Range(0, count).Select(i => 12 + i * 16)
            .Single(offset => BigEndianIO.ReadTag(data, offset) == "glyf");
        BigEndianIO.WriteUInt32(data, glyph + 8, uint.MaxValue);
        File.WriteAllBytes(path, data);
        Assert.Throws<InvalidDataException>(() => SfntFont.ContainsWindowsFamilyName(path, "Example"));
        Assert.Throws<InvalidDataException>(() => FontInspector.InspectFile(path));
        File.WriteAllBytes(path, data[..10]);
        Assert.False(SfntFont.ContainsWindowsFamilyName(path, "Example"));
        Assert.Throws<InvalidDataException>(() => FontInspector.InspectFile(path));
    }

    [Fact]
    public void FormatFourCoverageExcludesMissingAndWrappedGlyphs()
    {
        string path = Font("coverage.ttf");
        var font = SfntFont.LoadFromFile(path);
        var cmap = font.Tables["cmap"] = new byte[60];
        BigEndianIO.WriteUInt16(cmap, 2, 1);
        BigEndianIO.WriteUInt16(cmap, 4, 3);
        BigEndianIO.WriteUInt16(cmap, 6, 1);
        BigEndianIO.WriteUInt32(cmap, 8, 12);
        // A..C maps directly with B wrapping to zero. The second segment uses a glyph array.
        ushort[] words = [4, 48, 0, 6, 0, 0, 0, 67, 0x4E03, 0xFFFF, 0, 65, 0x4E00, 0xFFFF,
            unchecked((ushort)-66), 0xFFFF, 1, 0, 4, 0, 2, 0, 1, 3];
        for (int i = 0; i < words.Length; i++) BigEndianIO.WriteUInt16(cmap, 12 + 2 * i, words[i]);
        font.SaveToFile(path);
        var info = FontInspector.InspectFile(path);
        Assert.Equal(new FontCoverageInfo(4, 2, 0, 2, 0, false, false, false), info.Coverage);
        Assert.Throws<InvalidDataException>(() => FontInspector.GlyphMap(cmap, 65535));
        BigEndianIO.WriteUInt16(cmap, 40, unchecked((ushort)-65));
        var glyphs = FontInspector.GlyphMap(cmap, 3);
        Assert.Equal(4, glyphs.Count);
        Assert.False(glyphs.ContainsKey('A'));
        Assert.Equal(2, glyphs['C']);
        Assert.Equal(1, glyphs[0x4E00]);
        Assert.Equal(2, glyphs[0x4E03]);
    }

    [Fact]
    public void FormatTwelveCountsRangesAndChecksAllSampleCharacters()
    {
        string path = Font("large-cmap.ttf");
        var font = SfntFont.LoadFromFile(path);
        var cmap = font.Tables["cmap"];
        BigEndianIO.WriteUInt32(cmap, 28, 0);
        BigEndianIO.WriteUInt32(cmap, 32, 0xFFFF);
        font.SaveToFile(path);
        Assert.Equal(new FontCoverageInfo(65535, 0x5200, 0x19C0, 0x24F, 0x130, true, true, true),
            FontInspector.InspectFile(path).Coverage);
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
    public async Task OfflinePackageCanExplicitlyCreateMissingTargetsAndInstallTheSource()
    {
        var source = FontInspector.InspectFile(Font("source.ttf", "Segoe UI"));
        var targets = SystemFontCatalog.CreateDefaultCatalog();
        var result = await new FontPackageGenerator(root).GeneratePackageAsync(source, [], targets,
            new() { OutputDataRoot = root, CreateMissingTargets = true, UpdateFontLink = true }, Path.Combine(root, "pack"));
        Assert.Empty(result.SkippedMissingOriginals);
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
    [InlineData("CON.ttf")]
    [InlineData("lpt1.otf")]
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
    public async Task OfflineScriptsCheckTheTargetAndInputBeforeReportingSuccess()
    {
        var source = FontInspector.InspectFile(Font("source.ttf"));
        var package = await new FontPackageGenerator(root).GeneratePackageAsync(source, [],
            SystemFontCatalog.CreateDefaultCatalog(), new() { OutputDataRoot = root, CreateMissingTargets = true }, Path.Combine(root, "pack"));
        var zip = Path.Combine(root, "backup.zip");
        await backup.ExportBackupToZipAsync(await Snapshot(), zip);
        var imported = await backup.ImportBackupFromZipAsync(zip, Path.Combine(root, "imported"));

        string apply = await File.ReadAllTextAsync(Path.Combine(package.OutputDirectory, "WinRE-Apply.cmd"));
        string restore = await File.ReadAllTextAsync(Path.Combine(imported.BackupDirectory, "WinRE-Restore.cmd"));
        Assert.Contains("set \"SRC=%~dp0\"", apply);
        Assert.Contains("set \"SRC=%~dp0fonts\\\"", restore);
        foreach (string script in new[] { apply, restore })
        {
            int guard = script.IndexOf("if defined WIN_DRIVE goto :multiple", StringComparison.Ordinal);
            int copy = script.IndexOf("xcopy ", StringComparison.Ordinal);
            int empty = script.IndexOf("if not defined FOUND", StringComparison.Ordinal);
            int clearCache = script.IndexOf("del /F", StringComparison.Ordinal);
            Assert.True(guard >= 0 && guard < copy && copy < empty && empty < clearCache);
            Assert.Contains("\r\n:multiple\r\n", script);
            Assert.DoesNotContain("goto :found", script);
        }
    }

    [Fact]
    public void RegisteredFontNeedsAResolvedFileToCountAsALocalMapping()
    {
        var entry = new DirectWriteProbeEntry("Example", true, "-", "-", 0, 400, "");
        Assert.False(entry.HasLocalFile);
        Assert.True((entry with { ResolvedFileName = "a.ttf", ResolvedFullPath = @"C:\Windows\Fonts\a.ttf" }).HasLocalFile);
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

    [Fact]
    public async Task FailedPackageDoesNotPublishPartiallyGeneratedFonts()
    {
        var source = FontInspector.InspectFile(Font("source.ttf"));
        File.AppendAllText(source.FilePath, "changed");
        string output = Path.Combine(root, "output");
        await Assert.ThrowsAsync<InvalidDataException>(() => new FontPackageGenerator().GeneratePackageAsync(
            source, [], SystemFontCatalog.CreateDefaultCatalog(), new(), output));
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public async Task BackupZipContainsOnlyTheSnapshotAndRecoveryFiles()
    {
        var m = await Snapshot();
        var holding = Directory.CreateDirectory(Path.Combine(m.BackupDirectory, "removed-live"));
        File.WriteAllText(Path.Combine(holding.FullName, "old.ttf"), "redundant");
        File.WriteAllText(Path.Combine(m.BackupDirectory, "reg", "extra.reg"), "untracked");
        File.WriteAllText(Path.Combine(m.BackupDirectory, "fonts", "extra.ttf"), "untracked");
        string zip = Path.Combine(root, "out.zip");
        await backup.ExportBackupToZipAsync(m, zip);
        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(["fonts/segoeui.ttf", "manifest.json", "reg/Fonts.reg"], archive.Entries.Select(e => e.FullName).Order());
    }

    [Fact]
    public async Task CleanupWithNoExistingFilesCannotPublishAnEmptySnapshot()
    {
        var source = FontInspector.InspectFile(Font("source.ttf"));
        await Assert.ThrowsAsync<InvalidDataException>(() => backup.CreatePreDeploySnapshotAsync(
            root, source, "Custom", [], [$"wfs-absent-{Guid.NewGuid():N}.ttf"]));
        Assert.Empty(backup.ListBackups(root));
    }

    [Fact]
    public async Task VerificationIncludesRemovedFilesOnLegacySnapshot()
    {
        var m = await Snapshot();
        m.Originals.Add(new BackupFileRecord { FileName = "wfs-absent-italic.ttf", WasRemoved = true });
        await backup.SaveManifestAsync(m);
        var report = new SystemVerifyService().RunVerification(root);
        Assert.Contains(report.Items, i => i.FileName == "wfs-absent-italic.ttf" && i.HashMatchesExpected && !i.ExistsOnDisk);
    }

    [Fact]
    public async Task RejectsInvalidTargetBeforeGeneratingAnyFont()
    {
        var source = FontInspector.InspectFile(Font("source.ttf"));
        string output = Path.Combine(root, "pack");
        var malformed = new FontTargetEntry { FileName = "regular.ttf", IsEnabled = true, Action = TargetActionKind.ReplaceSingle };
        await Assert.ThrowsAsync<InvalidDataException>(() => new FontPackageGenerator().GeneratePackageAsync(source, [], [malformed], new(), output));
        Assert.False(Directory.Exists(output));
    }

    [Fact]
    public void DraggedFontSetIsDeterministicAndExcludesDuplicateWeights()
    {
        string a = Font("a.ttf");
        string b = Font("b.ttf");
        string c = Font("c.ttf", weight: 700);
        var bundle = FontDownloadService.LoadFromFiles([c, b, a, c]);
        Assert.Equal(a, bundle.PrimaryFont.FilePath);
        Assert.Equal(c, Assert.Single(bundle.AdditionalWeights).FilePath);
        Assert.Equal(BigEndianIO.Sha256FileHex(a), bundle.PrimaryFont.Sha256);
        Assert.Equal(BigEndianIO.Sha256FileHex(c), bundle.AdditionalWeights[0].Sha256);
        Assert.Throws<InvalidDataException>(() => FontDownloadService.LoadFromFiles([a, "something.zip"]));
    }

    private sealed class DownloadHandler(HttpContent content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage { Content = content });
    }

    [Fact]
    public async Task DownloadDetectsFontByContentAndRejectsPartialResponses()
    {
        var bytes = File.ReadAllBytes(Font("download.ttf"));
        string cache = Path.Combine(root, "cache");
        const string url = "https://example.invalid/download";
        using var valid = new HttpClient(new DownloadHandler(new ByteArrayContent(bytes)));
        var bundle = await new FontDownloadService(valid).DownloadAndLoadBundleAsync(url, cache);
        Assert.Equal("Example", bundle.PrimaryFont.FamilyName);
        Assert.Equal(bytes, File.ReadAllBytes(bundle.PrimaryFont.FilePath));
        var truncated = new ByteArrayContent(bytes);
        truncated.Headers.ContentLength = bytes.Length + 1;
        using var invalid = new HttpClient(new DownloadHandler(truncated));
        await Assert.ThrowsAsync<InvalidDataException>(() => new FontDownloadService(invalid).DownloadAndLoadBundleAsync(url, cache));
        Assert.Single(Directory.GetDirectories(cache));
        Assert.Empty(Directory.GetFiles(cache, "*.part", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task LateCancellationNeverPublishesTheExportOrChangesOptions()
    {
        using var source = new CancellationTokenSource();
        var progress = new CancelOnBuild(source);
        var font = FontInspector.InspectFile(Font("source.ttf"));
        var options = new ReplacementOptions { PrimaryFontDisplayName = "old", OutputDataRoot = root };
        string output = Path.Combine(root, "pack");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FontPackageGenerator(root).GeneratePackageAsync(
            font, [], SystemFontCatalog.CreateDefaultCatalog(), options, output, progress, source.Token));
        Assert.False(Directory.Exists(output));
        Assert.Empty(Directory.GetDirectories(root));
        Assert.Equal("old", options.PrimaryFontDisplayName);
    }

    private sealed class CancelOnBuild(CancellationTokenSource source) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) { if (value.Percent > 40) source.Cancel(); }
    }

    [Fact]
    public async Task ParallelVerificationPreservesIssueOrderAndDuplicateChecks()
    {
        var manifest = await Snapshot();
        var original = manifest.Originals[0];
        original.OriginalSha256 = new string('0', 64);
        manifest.Originals.Add(new BackupFileRecord { FileName = "missing.ttf" });
        manifest.Originals.Add(new BackupFileRecord { FileName = "SEGOEUI.TTF" });
        var report = backup.VerifyBackupIntegrity(manifest);
        Assert.False(report.IsHealthy);
        Assert.Equal(0, report.VerifiedFiles);
        Assert.Equal(3, report.CorruptedOrMissingFiles);
        Assert.Collection(report.Issues,
            issue => Assert.Contains("SHA-256", issue),
            issue => Assert.Contains("missing.ttf", issue),
            issue => Assert.Contains("重复", issue));
    }

    [Fact]
    public async Task LegacyPointerNeverFallsBackToAnUnrelatedSnapshot()
    {
        await Snapshot("other");
        var latest = await Snapshot("chosen");
        string pointer = Path.Combine(root, "latest-deployment.txt");
        var service = new SystemVerifyService();
        foreach (string value in new[] { "missing", "../Backups/chosen", "restore:../Backups/chosen", "restore:missing" })
        {
            File.WriteAllText(pointer, value);
            Assert.Throws<InvalidDataException>(() => service.RunVerification(root));
        }
        latest.Status = "deploying";
        await backup.SaveManifestAsync(latest);
        File.WriteAllText(pointer, latest.Id);
        Assert.Throws<InvalidDataException>(() => service.RunVerification(root));
        File.Delete(pointer);
        Assert.Equal("other", service.RunVerification(root).LatestManifestId);
    }

    [Fact]
    public async Task ChangedSecondaryWeightIsNotUsedSilently()
    {
        var regular = FontInspector.InspectFile(Font("regular.ttf"));
        var bold = FontInspector.InspectFile(Font("bold.ttf", weight: 700));
        File.AppendAllText(bold.FilePath, "changed");
        await Assert.ThrowsAsync<InvalidDataException>(() => new FontPackageGenerator().GeneratePackageAsync(
            regular, [bold], SystemFontCatalog.CreateDefaultCatalog(), new(), Path.Combine(root, "pack")));
        Assert.Empty(Directory.GetDirectories(root));
    }

    [Fact]
    public async Task ExistingExportFolderContentsArePreserved()
    {
        var font = FontInspector.InspectFile(Font("source.ttf"));
        var file = Font("segoeui.ttf", "old");
        var original = File.ReadAllBytes(file);
        await Assert.ThrowsAsync<IOException>(() => new FontPackageGenerator().GeneratePackageAsync(
            font, [], SystemFontCatalog.CreateDefaultCatalog(), new(), root));
        Assert.Equal(original, File.ReadAllBytes(file));
        Assert.Equal(2, Directory.GetFiles(root).Length);
    }

    [Fact]
    public async Task EmptySelectionCannotInstallThePrimaryFontAsASideEffect()
    {
        var font = FontInspector.InspectFile(Font("source.ttf"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => new FontPackageGenerator().GeneratePackageAsync(
            font, [], [], new(), Path.Combine(root, "empty")));
        Assert.Empty(Directory.GetDirectories(root));
    }

    [Fact]
    public void FontLinkKeepsSimilarFamilyNamesAndRenderingUsesExistingDisplays()
    {
        const string entry = "A.TTF,Example";
        var chain = RegistryFontService.PrependChain(["A.TTF,Example SC", "a.ttf,example", "B.TTF,Other"], entry);
        Assert.Equal([entry, "A.TTF,Example SC", "B.TTF,Other"], chain);
        Assert.Equal(chain, RegistryFontService.PrependChain(chain, entry));
        Assert.Equal(["DISPLAY1", "DISPLAY5"], RenderingTuningService.DisplayKeys(["display1", "DISPLAY5", "Other", "DISPLAY2wrong"]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345678901234567890123456789012")]
    public void WindowMetricsRejectsInvalidNamesBeforeAnySystemWrite(string name)
    {
        var settings = WindowMetricsService.CreateWindows11Defaults();
        settings.Items[^1].FontFamily = name;
        Assert.Throws<ArgumentException>(() => new WindowMetricsService().Apply(settings));
    }
}
