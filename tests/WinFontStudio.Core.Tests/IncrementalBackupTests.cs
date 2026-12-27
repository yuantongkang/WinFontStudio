using WinFontStudio.Core.Models;
using WinFontStudio.Core.Services;
using Xunit;

namespace WinFontStudio.Core.Tests;

public sealed class IncrementalBackupTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("wfs-delta-");
    private string Folder(string name) => root.CreateSubdirectory(name).FullName;
    public void Dispose() => root.Delete(true);

    private BackupManifest Save(string id, params BackupManifest[] previous)
    {
        var storage = new IncrementalBackup(previous);
        string fonts = Folder(Path.Combine(id, "fonts"));
        var files = Directory.EnumerateFiles(Folder("live")).Select(path => storage.Capture(path, fonts, false)).ToList();
        return new BackupManifest { Id = id, Originals = files, BackupDirectory = Folder(id) };
    }

    [Fact]
    public void UnchangedFontsAreReusedAndSnapshotsSurviveDeletion()
    {
        var path = Path.Combine(Folder("live"), "segoeui.ttf");
        File.WriteAllText(path, "original");
        var first = Save("one");
        var second = Save("two", first);
        var record = Assert.Single(second.Originals);
        Assert.Equal(OperatingSystem.IsWindows(), record.Reused);
        File.WriteAllText(path, "modified");
        Assert.Equal("original", File.ReadAllText(record.BackupFilePath));
        Directory.Delete(first.BackupDirectory, true);
        Assert.Equal("original", File.ReadAllText(record.BackupFilePath));
        Assert.False(Assert.Single(Save("three", second).Originals).Reused);
    }

    [Fact]
    public void BatchCapturePreservesOrderAndSkipsMissingFonts()
    {
        string live = Folder("live");
        string staged = Folder("staged");
        string final = Path.Combine(root.FullName, "final");
        string[] names = ["b.ttf", "removed.ttc", "missing.ttf", "a.otf"];
        foreach (string name in names.Where(name => name != "missing.ttf"))
            File.WriteAllText(Path.Combine(live, name), name);

        var backup = new IncrementalBackup([]);
        var records = backup.CaptureFiles(names, live, staged, final, ["removed.ttc"], null, default);
        Assert.Equal(["b.ttf", "removed.ttc", "a.otf"], records.Select(r => r.FileName));
        Assert.Equal("removed.ttc", Assert.Single(records, r => r.WasRemoved).FileName);
        foreach (var record in records)
        {
            Assert.Equal(Path.Combine(final, record.FileName), record.BackupFilePath);
            Assert.True(IncrementalBackup.Matches(Path.Combine(staged, record.FileName), record.OriginalSha256));
        }
        Assert.ThrowsAny<OperationCanceledException>(() => backup.CaptureFiles(names, live, staged, final, [], null, new(true)));
    }

    [Fact]
    public void DamagedPriorCopyCannotPoisonNewSnapshot()
    {
        File.WriteAllText(Path.Combine(Folder("live"), "a.ttf"), "valid");
        var first = Save("one");
        File.WriteAllText(first.Originals[0].BackupFilePath, "wrong");
        var copy = Assert.Single(Save("two", first).Originals);
        Assert.False(copy.Reused);
        Assert.Equal("valid", File.ReadAllText(copy.BackupFilePath));
        Assert.Equal("wrong", File.ReadAllText(first.Originals[0].BackupFilePath));
    }

    [Fact]
    public void RestoreSelectsOnlyMissingOrChangedFilesIncludingEqualLengthEdits()
    {
        string live = Folder("live");
        foreach (var name in new[] { "a.ttf", "b.ttf", "c.ttc", "d.otf" }) File.WriteAllText(Path.Combine(live, name), name);
        var snapshot = Save("one");
        Assert.Empty(IncrementalBackup.ChangedFonts(snapshot, live, default));
        File.Delete(Path.Combine(live, "a.ttf"));
        File.WriteAllText(Path.Combine(live, "b.ttf"), "z.ttf");
        File.AppendAllText(Path.Combine(live, "c.ttc"), "extra");
        var changes = IncrementalBackup.ChangedFonts(snapshot, live, default);
        Assert.Equal(["a.ttf", "b.ttf", "c.ttc"], changes.Select(f => f.FileName).Order());
        foreach (var file in changes) File.Copy(file.BackupFilePath, Path.Combine(live, file.FileName), true);
        Assert.Empty(IncrementalBackup.ChangedFonts(snapshot, live, default));
        Assert.Throws<OperationCanceledException>(() => IncrementalBackup.ChangedFonts(snapshot, live, new CancellationToken(true)));
    }

    [Fact]
    public void ImportedFilesDoNotBecomeLinkSources()
    {
        File.WriteAllText(Path.Combine(Folder("live"), "a.ttf"), "original");
        var imported = Save("imported-one");
        Assert.False(Assert.Single(Save("local", imported).Originals).Reused);
    }
}
