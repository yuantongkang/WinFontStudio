using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;
using WinFontStudio.Core.Services;
using Xunit;

namespace WinFontStudio.Core.Tests;

public sealed class OperationPlanTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("wfs-plan-");
    public void Dispose() => root.Delete(true);

    private BackupManifest Snapshot(int order, string name, string original, string replacement)
    {
        var dir = root.CreateSubdirectory($"snapshot-{order}");
        var source = Path.Combine(dir.CreateSubdirectory("fonts").FullName, name);
        File.WriteAllText(source, original);
        string path = Path.Combine(root.FullName, name);
        File.WriteAllText(path, replacement);
        return new BackupManifest
        {
            Id = dir.Name, BackupDirectory = dir.FullName, Status = "active", CreatedAtUtc = DateTimeOffset.UnixEpoch.AddMinutes(order),
            Originals = [new() { FileName = name, OriginalSize = new FileInfo(source).Length, OriginalSha256 = BigEndianIO.Sha256FileHex(source) }],
            Generated = [new() { FileName = name, Sha256 = BigEndianIO.Sha256FileHex(path) }]
        };
    }

    [Fact]
    public void EarlierRestoreUndoesLaterTargetsExactlyOnceInAnyInputOrder()
    {
        var first = Snapshot(1, "a.ttf", "a0", "a1");
        var second = Snapshot(2, "b.ttc", "b0", "b1");
        var third = Snapshot(3, "b.ttc", "b1", "b2");
        var plan = RestorePlan.Create(first, [third, first, second], root.FullName, null, default);
        Assert.Equal(2, plan.Changed.Count);
        Assert.Equal("b0", File.ReadAllText(plan.Changed.Single(t => t.Record.FileName == "b.ttc").Source));
        foreach (var t in plan.Changed) File.Copy(t.Source, Path.Combine(root.FullName, t.Record.FileName), true);
        Assert.Empty(RestorePlan.Create(first, [first, second, third], root.FullName, null, default).Changed);
        var report = SystemVerifyService.Verify(FontOperation.ForRestore(first, plan) with { Completed = true }, root.FullName, [], "");
        Assert.Equal(2, report.PassedCount);
    }

    [Fact]
    public void CleanupWithoutAStandaloneFontStillParticipatesInRestoreHistory()
    {
        var earlier = Snapshot(1, "arial.ttf", "old", "new");
        var cleanup = Snapshot(2, "ariali.ttf", "italic", "unused");
        cleanup.Generated.Clear();
        cleanup.Originals[0].WasRemoved = true;
        File.Delete(Path.Combine(root.FullName, "ariali.ttf"));
        var later = Snapshot(3, "segoeui.ttf", "old", "new");
        BackupManifest[] history = [earlier, cleanup, later];

        var fromEarlier = RestorePlan.Create(earlier, history, root.FullName, null, default);
        Assert.Contains(fromEarlier.Changed, t => t.Record.FileName == "ariali.ttf");
        var fromCleanup = RestorePlan.Create(cleanup, history, root.FullName, null, default);
        Assert.Contains(fromCleanup.Changed, t => t.Record.FileName == "segoeui.ttf");
        Assert.DoesNotContain(fromCleanup.Changed, t => t.Record.FileName == "arial.ttf");
    }

    [Fact]
    public void LaterSnapshotDoesNotRewindEarlierOrForeignChanges()
    {
        var first = Snapshot(1, "a.ttf", "a0", "a1");
        var second = Snapshot(2, "b.ttf", "b0", "b1");
        var imported = Snapshot(3, "c.ttf", "c0", "c1");
        imported.Id = "imported-foreign";
        var plan = RestorePlan.Create(second, [first, second, imported], root.FullName, null, default);
        Assert.Equal("b.ttf", Assert.Single(plan.Changed).Record.FileName);
        imported.CreatedAtUtc = DateTimeOffset.UnixEpoch;
        var foreign = RestorePlan.Create(imported, [first, second], root.FullName, null, default);
        Assert.Equal("c.ttf", Assert.Single(foreign.Changed).Record.FileName);
    }

    [Fact]
    public void AddedThenReplacedFileIsRemovedOnlyWhileStillOwned()
    {
        var first = Snapshot(1, "new.ttf", "ignored", "one");
        first.Originals.Clear();
        first.Generated[0].IsAddedFile = true;
        var second = Snapshot(2, "new.ttf", "one", "two");
        RestorePlan Plan(string? boot = null) => RestorePlan.Create(first, [second, first], root.FullName, boot, default);
        Assert.Equal("new.ttf", Assert.Single(Plan().Removed));
        Assert.Empty(Plan().Changed);
        Assert.Empty(Plan("NEW.TTF").Removed);
        File.WriteAllText(Path.Combine(root.FullName, "new.ttf"), "outside");
        Assert.Empty(Plan().Removed);
    }

    [Fact]
    public void DeploymentSkipsIdenticalFontsAndAlreadyAbsentCleanupTargets()
    {
        var snapshot = Snapshot(1, "same.ttf", "same", "same");
        snapshot.Originals.Add(new() { FileName = "italic.ttf", WasRemoved = true });
        var package = new GeneratedPackageResult
        {
            GeneratedFiles = [snapshot.Generated[0], new() { FileName = "new.ttf" }],
            FilesToRemove = ["italic.ttf", "missing.ttf"]
        };
        var plan = DeploymentPlan.Create(package, snapshot, []);
        Assert.Equal(1, plan.Skipped);
        Assert.True(Assert.Single(plan.Install).IsAddedFile);
        Assert.Equal("italic.ttf", Assert.Single(plan.Remove));
    }

    [Fact]
    public async Task InterruptedOperationDoesNotReportPreviousSuccessOrLoseRemovedFiles()
    {
        var snapshot = Snapshot(1, "a.ttf", "before", "after");
        snapshot.Originals.Add(new() { FileName = "italic.ttf", WasRemoved = true });
        var operation = FontOperation.ForDeployment(snapshot);
        await operation.SaveAsync(root.FullName, default);
        var pending = FontOperation.Read(root.FullName)!;
        File.WriteAllText(Path.Combine(root.FullName, "italic.ttf"), "old");
        var report = SystemVerifyService.Verify(pending, root.FullName, ["ITALIC.TTF"], "");
        Assert.True(report.OperationIncomplete);
        Assert.Equal(1, report.FailedCount);
        Assert.Equal("待重启", report.Items.Single(i => i.FileName == "italic.ttf").StatusText);
        File.Delete(Path.Combine(root.FullName, "italic.ttf"));
        await operation.CompleteAsync(root.FullName);
        var finished = SystemVerifyService.Verify(FontOperation.Read(root.FullName), root.FullName, [], "");
        Assert.False(finished.OperationIncomplete);
        Assert.Equal(2, finished.PassedCount);
        Assert.Equal(snapshot.Id, File.ReadAllText(Path.Combine(root.FullName, "latest-deployment.txt")));
    }

    [Fact]
    public void MissingSegoeItalicIsReportedEvenWhenTheDeploymentMatches()
    {
        var snapshot = Snapshot(1, "segoeui.ttf", "before", "after");
        snapshot.Originals.Add(new() { FileName = "SEGUILI.TTF", WasRemoved = true });
        var operation = FontOperation.ForDeployment(snapshot) with { Completed = true };
        SystemVerifyReport Verify(FontOperation op) => SystemVerifyService.Verify(op, root.FullName, [], "");

        var report = Verify(operation);
        Assert.Equal(2, report.PassedCount);
        Assert.Equal("SEGUILI.TTF", Assert.Single(report.MissingSegoeUiItalics));
        Assert.Empty(Verify(operation with { Restore = true }).MissingSegoeUiItalics);
        Assert.Empty(Verify(operation with { Absent = ["ariali.ttf"] }).MissingSegoeUiItalics);
        File.WriteAllText(Path.Combine(root.FullName, "SEGUILI.TTF"), "restored");
        Assert.Empty(Verify(operation).MissingSegoeUiItalics);
    }

    [Fact]
    public void LaterDeploymentStillDetectsMissingItalicsFromTheFirstBackup()
    {
        var first = Snapshot(1, "seguili.ttf", "original", "replacement");
        File.Delete(Path.Combine(root.FullName, "seguili.ttf"));
        var later = Snapshot(2, "segoeui.ttf", "before", "after");
        var operation = FontOperation.ForDeployment(later) with { Completed = true };
        SystemVerifyReport Check() => SystemVerifyService.Verify(operation, root.FullName, [], "", ["seguili.ttf"], first.Originals);

        Assert.Equal("seguili.ttf", Assert.Single(Check().MissingSegoeUiItalics));
        File.WriteAllText(Path.Combine(root.FullName, "seguili.ttf"), "original");
        Assert.Empty(Check().MissingSegoeUiItalics);
    }

    [Fact]
    public void MissingItalicCleanupFilesAreReportedAcrossAllFamilies()
    {
        var snapshot = Snapshot(1, "segoeui.ttf", "before", "after");
        string[] removedItalics =
        [
            "segoeuii.ttf", "segoeuiz.ttf", "seguili.ttf", "seguisli.ttf",
            "seguisbi.ttf", "seguibli.ttf", "ariali.ttf", "arialbi.ttf",
            "calibrii.ttf", "calibriz.ttf", "calibrili.ttf", "verdanai.ttf",
            "verdanaz.ttf", "timesi.ttf", "timesbi.ttf"
        ];
        foreach (string name in removedItalics)
            snapshot.Originals.Add(new() { FileName = name, WasRemoved = true });

        var operation = FontOperation.ForDeployment(snapshot) with { Completed = true };
        var report = SystemVerifyService.Verify(operation, root.FullName, [], "");

        Assert.Equal(removedItalics.OrderBy(name => name), report.MissingItalics.OrderBy(name => name));
        Assert.Equal(6, report.MissingSegoeUiItalics.Count);
    }

    [Fact]
    public void RestoredSegoeItalicNeedsARegistrationEvenIfTheFileMatches()
    {
        var snapshot = Snapshot(1, "seguili.ttf", "original", "original");
        var plan = RestorePlan.Create(snapshot, [snapshot], root.FullName, null, default);
        var operation = FontOperation.ForRestore(snapshot, plan) with { Completed = true };
        SystemVerifyReport Verify(params string[] files) => SystemVerifyService.Verify(operation, root.FullName, [], "", files);

        var missing = Verify("segoeui.ttf");
        Assert.Equal(1, missing.PassedCount);
        Assert.Empty(missing.MissingSegoeUiItalics);
        Assert.Equal("seguili.ttf", Assert.Single(missing.UnregisteredSegoeUiItalics));
        Assert.Empty(Verify("SEGUILI.TTF").UnregisteredSegoeUiItalics);
        Assert.Empty(Verify(Path.Combine(root.FullName, "seguili.ttf")).UnregisteredSegoeUiItalics);
    }

    [Fact]
    public void PendingMovesMatchOnlyTheSystemFontDirectory()
    {
        string[] operations = [@"\??\D:\stage\a", @"!\??\D:\Windows\Fonts\new.ttf", @"\??\D:\Windows\Fonts\old.ttf", "",
            @"\??\D:\Windows\Fonts-old\foo.ttf", "", @"\??\C:\other\font.ttf", ""];
        Assert.Equal(["new.ttf", "old.ttf"], RegistryFontService.ParseFontMoves(operations, @"D:\Windows\Fonts"));
    }
}
