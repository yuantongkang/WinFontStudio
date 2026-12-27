using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

internal sealed record RestoreSource(BackupFileRecord Record, string DirectoryPath)
{
    public string Source => Path.Combine(DirectoryPath, "fonts", FontFiles.RequireName(Record.FileName));
}

/// <summary>Undo all local changes since the selected snapshot, using the first pre-change copy of each file.</summary>
internal sealed record RestorePlan(List<RestoreSource> Targets, List<RestoreSource> Changed, List<string> Removed)
{
    internal static RestorePlan Create(BackupManifest selected, IEnumerable<BackupManifest> history,
        string liveDirectory, string? bootFont, CancellationToken ct)
    {
        var targets = new Dictionary<string, RestoreSource>(StringComparer.OrdinalIgnoreCase);
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var owned = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var original in selected.Originals)
            targets.Add(FontFiles.RequireName(original.FileName), new(original, selected.BackupDirectory));

        // An imported archive cannot claim ownership of files on this PC, even if its clock predates a local deploy.
        if (selected.IsGoldenBaseline || BackupRestoreService.IsLocalDeployment(selected))
        {
            var timeline = history.Where(BackupRestoreService.IsLocalDeployment)
                .Where(s => selected.IsGoldenBaseline || s.CreatedAtUtc >= selected.CreatedAtUtc)
                .OrderBy(s => s.CreatedAtUtc).ThenBy(s => s.Id == selected.Id ? 0 : 1);
            foreach (var snapshot in timeline)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var record in snapshot.Originals)
                {
                    string name = FontFiles.RequireName(record.FileName);
                    if (!added.Contains(name)) targets.TryAdd(name, new(record, snapshot.BackupDirectory));
                }
                foreach (var output in snapshot.Generated)
                {
                    string name = FontFiles.RequireName(output.FileName);
                    if (!owned.TryGetValue(name, out var hashes))
                    {
                        owned.Add(name, hashes = new(StringComparer.OrdinalIgnoreCase));
                        if (output.IsAddedFile && !targets.ContainsKey(name)) added.Add(name);
                    }
                    hashes.Add(output.Sha256);
                }
            }
        }

        var removed = new List<string>();
        foreach (string name in added)
        {
            ct.ThrowIfCancellationRequested();
            if (string.Equals(bootFont, name, StringComparison.OrdinalIgnoreCase)) continue;
            string path = Path.Combine(liveDirectory, name);
            if (File.Exists(path) && owned[name].Contains(BigEndianIO.Sha256FileHex(path))) removed.Add(name);
        }

        var changed = new List<RestoreSource>();
        foreach (var target in targets.Values)
        {
            ct.ThrowIfCancellationRequested();
            if (IncrementalBackup.NeedsRestore(target.Record, liveDirectory)) changed.Add(target);
        }
        return new(targets.Values.ToList(), changed, removed);
    }
}
