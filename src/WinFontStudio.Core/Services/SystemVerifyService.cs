using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed class SystemVerifyService
{
    private readonly BackupRestoreService _backup = new();
    private readonly RegistryFontService _registry = new();
    private readonly AclAndCacheService _acl = new();

    private (string Id, List<GeneratedFileRecord> Files) ResolveLatest(string dataRoot)
    {
        var backups = _backup.ListBackups(dataRoot);
        string path = Path.Combine(dataRoot, "latest-deployment.txt");
        string? id = File.Exists(path) ? File.ReadAllText(path).Trim() : null;
        if (id?.StartsWith("restore:", StringComparison.Ordinal) == true)
        {
            var restored = backups.FirstOrDefault(b => b.Id == id[8..]);
            if (restored == null) return ("还原记录缺失", []);
            return ($"还原 {restored.Id}", restored.Originals.Select(r => new GeneratedFileRecord
            {
                FileName = FontFiles.RequireName(r.FileName), Kind = "还原", Sha256 = r.OriginalSha256
            }).ToList());
        }
        var latest = backups.FirstOrDefault(b => BackupRestoreService.IsLocalDeployment(b) &&
            b.Status is "active" or "prepared-pending-reboot" && (id == null || b.Id == id));
        return latest == null ? (id == null ? "无" : "部署记录缺失", []) : (latest.Id, latest.Generated);
    }

    public SystemVerifyReport RunVerification(string dataRoot)
    {
        var latestDeploy = ResolveLatest(dataRoot);
        int pending = _registry.PendingFontMoveCount();
        string cacheStatus = _acl.GetFontCacheServiceStatus();

        var items = new List<VerifyItemResult>();
        int pass = 0;
        int fail = 0;

        if (latestDeploy.Files.Count > 0)
        {
            foreach (var gen in latestDeploy.Files)
            {
                string fullPath = Path.Combine(AclAndCacheService.WindowsFontsDir, gen.FileName);
                bool exists = File.Exists(fullPath);
                string actualHash = exists ? BigEndianIO.Sha256FileHex(fullPath) : string.Empty;
                bool match = exists && string.Equals(actualHash, gen.Sha256, StringComparison.OrdinalIgnoreCase);

                if (match) pass++; else fail++;

                items.Add(new VerifyItemResult
                {
                    FileName = gen.FileName,
                    FamilyLabel = gen.Kind,
                    ExistsOnDisk = exists,
                    HashMatchesExpected = match,
                    StatusText = match ? "已生效" : (exists ? "待重启或文件已变化" : "文件缺失"),
                    ActualSha256Short = actualHash.Length >= 12 ? actualHash[..12] : "-",
                    ExpectedSha256Short = gen.Sha256.Length >= 12 ? gen.Sha256[..12] : "-"
                });
            }
        }

        return new SystemVerifyReport
        {
            CheckedAt = DateTimeOffset.Now,
            LatestManifestId = latestDeploy.Id,
            TotalChecked = items.Count,
            PassedCount = pass,
            FailedCount = fail,
            PendingRenameCount = pending,
            FontCacheServiceStatus = cacheStatus,
            Items = items
        };
    }

    public (int FixedCount, List<string> Warnings) FinalizeLatestDeploymentAcls(string dataRoot)
    {
        using var operation = FontFiles.LockOperation(dataRoot);
        var latest = ResolveLatest(dataRoot);
        if (latest.Files.Count == 0) return (0, ["没有可处理的替换或还原记录。"]);
        var fileNames = latest.Files.Select(g => g.FileName).ToList();
        return _acl.RestoreStandardFontAcls(fileNames);
    }
}
