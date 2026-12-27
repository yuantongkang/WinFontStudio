using System.Text.Json;
using WinFontStudio.Core.Models;

namespace WinFontStudio.Core.Services;

// Persist the expected end state before touching Windows. The snapshot itself remains a record of the past.
internal sealed record FontOperation(string SnapshotId, bool Restore, List<GeneratedFileRecord> Expected,
    List<string> Absent, bool Completed = false)
{
    private const string FileName = "latest-operation.json";

    internal static FontOperation ForRestore(BackupManifest snapshot, RestorePlan plan) => new(snapshot.Id, true,
        plan.Targets.Select(t => new GeneratedFileRecord
        {
            FileName = t.Record.FileName, Kind = "还原", Sha256 = t.Record.OriginalSha256, Size = t.Record.OriginalSize
        }).ToList(), plan.Removed);

    internal static FontOperation ForDeployment(BackupManifest snapshot) => new(snapshot.Id, false, snapshot.Generated,
        snapshot.Originals.Where(r => r.WasRemoved).Select(r => r.FileName).ToList());

    internal static FontOperation? Read(string root)
    {
        string path = Path.Combine(root, FileName);
        if (!File.Exists(path)) return null;
        var result = JsonSerializer.Deserialize(File.ReadAllText(path), OperationJsonContext.Default.FontOperation);
        if (result is not { Expected: not null, Absent: not null } || string.IsNullOrWhiteSpace(result.SnapshotId))
            throw new InvalidDataException("最近的字体操作记录不完整。");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in result.Expected)
        {
            if (file?.Sha256 is not { Length: 64 } || !file.Sha256.All(char.IsAsciiHexDigit) || !names.Add(FontFiles.RequireName(file.FileName)))
                throw new InvalidDataException("最近的字体操作记录包含无效或重复的文件信息。");
        }
        foreach (string name in result.Absent)
            if (!names.Add(FontFiles.RequireName(name))) throw new InvalidDataException("同一字体存在冲突的操作记录。");
        return result;
    }

    internal Task SaveAsync(string root, CancellationToken ct) => BackupRestoreService.WriteAtomicAsync(
        Path.Combine(root, FileName), JsonSerializer.Serialize(this, OperationJsonContext.Default.FontOperation), ct);

    internal async Task CompleteAsync(string root)
    {
        await BackupRestoreService.WriteAtomicAsync(Path.Combine(root, "latest-deployment.txt"), (Restore ? "restore:" : "") + SnapshotId);
        await (this with { Completed = true }).SaveAsync(root, CancellationToken.None);
    }
}
