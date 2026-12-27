using System.Runtime.InteropServices;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed record RestoreSummary(int Replaced, int Removed, int Skipped, int RegistryBranches)
{
    public bool RebootRequired => Replaced + Removed > 0;
    public bool HasChanges => RebootRequired || RegistryBranches > 0;
    public string? Warning { get; init; }
}

// The index only lives for one capture. Each snapshot retains its own directory entries,
// so deleting a snapshot never requires reference counting or walking a parent chain.
internal sealed class IncrementalBackup
{
    private readonly Dictionary<string, string> candidates = new(StringComparer.OrdinalIgnoreCase);

    public IncrementalBackup(IEnumerable<BackupManifest> snapshots)
    {
        foreach (var snapshot in snapshots)
        {
            if (snapshot.Id.StartsWith("imported-", StringComparison.OrdinalIgnoreCase)) continue;
            var directory = new DirectoryInfo(snapshot.BackupDirectory);
            var fonts = new DirectoryInfo(Path.Combine(directory.FullName, "fonts"));
            if (!directory.Exists || !fonts.Exists || directory.LinkTarget != null || fonts.LinkTarget != null) continue;
            foreach (var record in snapshot.Originals)
            {
                if (string.IsNullOrEmpty(record.OriginalSha256) || candidates.ContainsKey(record.OriginalSha256)) continue;
                var candidate = new FileInfo(Path.Combine(fonts.FullName, FontFiles.RequireName(record.FileName)));
                if (candidate.Exists && candidate.Length == record.OriginalSize && candidate.LinkTarget == null)
                    candidates.TryAdd(record.OriginalSha256, candidate.FullName);
            }
        }
    }

    internal List<BackupFileRecord> CaptureFiles(IReadOnlyList<string> names, string liveDirectory, string stagedDirectory,
        string finalDirectory, HashSet<string> removed, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        var records = new BackupFileRecord?[names.Count];
        int completed = 0;
        FontFiles.Process(names.Count, ct, i =>
        {
            string name = FontFiles.RequireName(names[i]);
            string source = Path.Combine(liveDirectory, name);
            if (File.Exists(source))
            {
                var record = Capture(source, stagedDirectory, removed.Contains(name));
                record.BackupFilePath = Path.Combine(finalDirectory, name);
                records[i] = record;
            }
            if (progress == null) return;
            lock (records)
            {
                completed++;
                if (records[i] != null) progress.Report(new(10 + 70.0 * completed / names.Count, "备份字体", name));
            }
        });
        return records.OfType<BackupFileRecord>().ToList();
    }

    public BackupFileRecord Capture(string source, string directory, bool removed)
    {
        string name = FontFiles.RequireName(Path.GetFileName(source));
        string destination = Path.Combine(directory, name);
        string hash = BigEndianIO.Sha256FileHex(source);
        // Never link to a live system file. Validate the linked bytes, even on a cache hit.
        bool reused = candidates.TryGetValue(hash, out var previous) && OperatingSystem.IsWindows() &&
            CreateHardLinkW(destination, previous, IntPtr.Zero);
        if (reused && !Matches(destination, hash))
        {
            File.Delete(destination);
            reused = false;
        }
        if (!reused)
        {
            // Copy to a new inode before replacing a stale file from an interrupted capture.
            // Opening an existing hard link for writing would also modify older backups.
            string temp = destination + $".{Guid.NewGuid():N}.tmp";
            try
            {
                File.Copy(source, temp);
                if (!Matches(temp, hash)) throw new IOException($"备份校验失败：{name} SHA-256 不一致。");
                File.Move(temp, destination, overwrite: true);
            }
            finally { File.Delete(temp); }
        }
        return new BackupFileRecord
        {
            FileName = name, OriginalSha256 = hash, OriginalSize = new FileInfo(destination).Length,
            BackupFilePath = destination, WasRemoved = removed, Reused = reused
        };
    }

    internal static List<BackupFileRecord> ChangedFonts(BackupManifest snapshot, string fontsDirectory, CancellationToken ct)
    {
        var changes = new List<BackupFileRecord>();
        foreach (var record in snapshot.Originals)
        {
            ct.ThrowIfCancellationRequested();
            if (NeedsRestore(record, fontsDirectory)) changes.Add(record);
        }
        return changes;
    }

    internal static bool NeedsRestore(BackupFileRecord record, string fontsDirectory)
    {
        var file = new FileInfo(Path.Combine(fontsDirectory, FontFiles.RequireName(record.FileName)));
        return !file.Exists || file.Length != record.OriginalSize || !Matches(file.FullName, record.OriginalSha256);
    }

    internal static bool Matches(string path, string expected) =>
        string.Equals(BigEndianIO.Sha256FileHex(path), expected, StringComparison.OrdinalIgnoreCase);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLinkW(string newFileName, string existingFileName, IntPtr securityAttributes);
}
