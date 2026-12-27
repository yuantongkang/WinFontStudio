using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed class SystemVerifyService
{
    private readonly RegistryFontService _registry = new();
    private readonly AclAndCacheService _acl = new();

    private static FontOperation? ResolveLatest(string dataRoot)
    {
        if (FontOperation.Read(dataRoot) is { } operation) return operation;

        // v0.1.6 and earlier persisted only a pointer to the snapshot.
        var backups = new BackupRestoreService();
        string path = Path.Combine(dataRoot, "latest-deployment.txt");
        string? id = File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        if (id?.StartsWith("restore:", StringComparison.Ordinal) == true)
        {
            var snapshot = backups.FindBackup(dataRoot, id[8..]) ?? throw new InvalidDataException("找不到上次还原使用的快照。");
            var files = snapshot.Originals.Select(r => new GeneratedFileRecord
            {
                FileName = r.FileName, Kind = "还原", Sha256 = r.OriginalSha256, Size = r.OriginalSize
            }).ToList();
            return new(snapshot.Id, true, files, [], true);
        }
        static bool IsDeployment(BackupManifest item) => BackupRestoreService.IsLocalDeployment(item) &&
            item.Status is "active" or "prepared-pending-reboot";
        var latest = id == null
            ? backups.EnumerateBackups(dataRoot).Where(IsDeployment).MaxBy(m => m.CreatedAtUtc)
            : backups.FindBackup(dataRoot, id);
        if (id != null && (latest == null || !IsDeployment(latest))) throw new InvalidDataException("找不到最近一次部署的快照。");
        return latest == null ? null : FontOperation.ForDeployment(latest) with { Completed = true };
    }

    public SystemVerifyReport RunVerification(string dataRoot)
    {
        var baseline = new BackupRestoreService().FindBackup(dataRoot, BackupRestoreService.GoldenBaselineId);
        return Verify(ResolveLatest(dataRoot), AclAndCacheService.WindowsFontsDir, _registry.PendingFontMoves(),
            _acl.GetFontCacheServiceStatus(), _registry.ReadInstalledFontRegistryValues().Values, baseline?.Originals);
    }

    internal static SystemVerifyReport Verify(FontOperation? operation, string directory, IReadOnlyList<string> pending,
        string cacheStatus, IEnumerable<string>? registeredFiles = null, IEnumerable<BackupFileRecord>? originals = null)
    {
        var items = new List<VerifyItemResult>();
        var queued = pending.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missingItalics = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (operation != null)
        {
            var expected = new VerifyItemResult[operation.Expected.Count];
            FontFiles.Process(expected.Length, default, i =>
            {
                var file = operation.Expected[i];
                expected[i] = Check(file.FileName, file.Kind, file.Sha256);
            });
            items.AddRange(expected);
            foreach (string name in operation.Absent)
            {
                var item = Check(name, "移除", null);
                items.Add(item);
                if (!operation.Restore && item.HashMatchesExpected && FontFiles.NativeItalics.Contains(name))
                    missingItalics.Add(name);
            }
        }

        VerifyItemResult Check(string name, string kind, string? expected)
        {
            var path = Path.Combine(directory, FontFiles.RequireName(name));
            string? actual = null;
            string? error = null;
            try { actual = BigEndianIO.Sha256FileHex(path); }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error = "无法读取：" + ex.Message; }
            bool match = error == null && string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase);
            string status = error ?? (queued.Contains(name) ? "待重启" : expected == null
                ? match ? "已移除" : "仍然存在"
                : match ? "文件一致" : actual == null ? "文件缺失" : "文件已变化");
            return new VerifyItemResult
            {
                FileName = name,
                FamilyLabel = kind switch
                {
                    "single" => "单字体",
                    "ttc" => "字体集",
                    "variable" => "可变字体",
                    "original-primary" => "主字体",
                    _ => kind
                },
                ExistsOnDisk = actual != null, HashMatchesExpected = match,
                StatusText = status, ActualSha256Short = actual?[..12] ?? "-",
                ExpectedSha256Short = expected is { Length: >= 12 } ? expected[..12] : "-"
            };
        }

        // A later replacement may no longer list the files removed by an earlier version.
        foreach (var file in originals ?? [])
        {
            if (FontFiles.NativeItalics.Contains(file.FileName) && !File.Exists(Path.Combine(directory, file.FileName)))
                missingItalics.Add(file.FileName);
        }

        // An older backup can contain the font files without their Fonts registry entries.
        var registered = registeredFiles?.Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unregistered = registered == null ? [] : FontFiles.NativeItalics
            .Where(name => !registered.Contains(name) && File.Exists(Path.Combine(directory, name))).ToArray();
        int pass = items.Count(i => i.HashMatchesExpected);
        return new SystemVerifyReport
        {
            LatestManifestId = operation == null ? "无" : (operation.Restore ? "还原 " : "") + operation.SnapshotId,
            MissingItalics = missingItalics.ToArray(),
            UnregisteredItalics = unregistered,
            MissingSegoeUiItalics = missingItalics.Where(FontFiles.SegoeUiItalics.Contains).ToArray(),
            UnregisteredSegoeUiItalics = unregistered.Where(FontFiles.SegoeUiItalics.Contains).ToArray(),
            OperationIncomplete = operation is { Completed: false }, TotalChecked = items.Count,
            PassedCount = pass, FailedCount = items.Count - pass, PendingRenameCount = pending.Count,
            FontCacheServiceStatus = cacheStatus, Items = items
        };
    }

    public (int FixedCount, List<string> Warnings) FinalizeLatestDeploymentAcls(string dataRoot)
    {
        using var operation = FontFiles.LockOperation(dataRoot);
        _registry.EnsureNoPendingFontMoves();
        var latest = ResolveLatest(dataRoot);
        if (latest == null || latest.Expected.Count == 0) return (0, ["没有可处理的替换或还原记录。"]);
        if (!latest.Completed) return (0, ["最近的操作未完成，请先核验或还原。"]);
        var verified = Verify(latest, AclAndCacheService.WindowsFontsDir, [], "");
        var matches = verified.Items.Where(f => f.ExistsOnDisk && f.HashMatchesExpected).Select(f => f.FileName).ToList();
        var result = _acl.RestoreStandardFontAcls(matches);
        if (matches.Count < latest.Expected.Count) result.Warnings.Add($"跳过 {latest.Expected.Count - matches.Count} 个缺失或有变化的字体。");
        if (result.FixedCount == 0 && result.Warnings.Count == 0) result.Warnings.Add("没有可恢复权限的文件，请检查系统参考字体。");
        return result;
    }
}
