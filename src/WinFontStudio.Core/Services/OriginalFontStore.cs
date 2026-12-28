using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

internal sealed class OriginalFontStore
{
    private readonly Dictionary<string, RestoreSource> originals = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> added = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? systemDirectory;

    public OriginalFontStore(string dataRoot, string? systemDirectory, CancellationToken ct)
    {
        this.systemDirectory = systemDirectory;
        var backups = new BackupRestoreService();
        var history = backups.EnumerateBackups(dataRoot, ct)
            .Where(item => item.IsGoldenBaseline || BackupRestoreService.IsLocalDeployment(item))
            .OrderBy(item => item.CreatedAtUtc).ThenByDescending(item => item.IsGoldenBaseline).ToArray();
        if (backups.HasGoldenBaseline(dataRoot) && !history.Any(item => item.IsGoldenBaseline))
            throw new InvalidDataException("无法读取首次备份清单，请先校验备份。");
        foreach (var snapshot in history)
        {
            foreach (var record in snapshot.Originals)
                if (!added.Contains(record.FileName)) originals.TryAdd(record.FileName, new(record, snapshot.BackupDirectory));
            foreach (var file in snapshot.Generated)
                if (file.IsAddedFile && !originals.ContainsKey(file.FileName)) added.Add(file.FileName);
        }
    }

    public FileStream? Open(string fileName)
    {
        if (originals.TryGetValue(fileName, out var original))
        {
            var stream = File.OpenRead(original.Source);
            try
            {
                var record = original.Record;
                if (stream.Length != record.OriginalSize ||
                    !BigEndianIO.HashOpenFile(stream).Equals(record.OriginalSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"{fileName} 的原件校验失败，请先检查备份。");
                stream.Position = 0;
                return stream;
            }
            catch
            {
                stream.Dispose();
                throw;
            }
        }
        if (systemDirectory == null || added.Contains(fileName)) return null;
        try { return File.OpenRead(Path.Combine(systemDirectory, FontFiles.RequireName(fileName))); }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
