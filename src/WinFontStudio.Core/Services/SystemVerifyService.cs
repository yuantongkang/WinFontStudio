using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed class SystemVerifyService
{
    private readonly BackupRestoreService _backup = new();
    private readonly RegistryFontService _registry = new();
    private readonly AclAndCacheService _acl = new();

    public SystemVerifyReport RunVerification(string dataRoot)
    {
        var backups = _backup.ListBackups(dataRoot);
        var latestDeploy = backups.FirstOrDefault(b => !b.IsGoldenBaseline && b.Generated.Count > 0);
        var pending = _registry.ReadPendingFileRenameOperations();
        string cacheStatus = _acl.GetFontCacheServiceStatus();

        var items = new List<VerifyItemResult>();
        int pass = 0;
        int fail = 0;

        if (latestDeploy != null)
        {
            foreach (var gen in latestDeploy.Generated)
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
                    StatusText = match ? "已生效（SHA-256 一致）" : (exists ? "待重启或文件已变更" : "文件缺失"),
                    ActualSha256Short = actualHash.Length >= 12 ? actualHash[..12] : "-",
                    ExpectedSha256Short = gen.Sha256.Length >= 12 ? gen.Sha256[..12] : "-"
                });
            }
        }

        return new SystemVerifyReport
        {
            CheckedAt = DateTimeOffset.Now,
            LatestManifestId = latestDeploy?.Id ?? "(尚无部署记录)",
            TotalChecked = items.Count,
            PassedCount = pass,
            FailedCount = fail,
            PendingRenameCount = pending.Length / 2,
            FontCacheServiceStatus = cacheStatus,
            Items = items
        };
    }

    public (int FixedCount, List<string> Warnings) FinalizeLatestDeploymentAcls(string dataRoot)
    {
        var backups = _backup.ListBackups(dataRoot);
        var latest = backups.FirstOrDefault(b => !b.IsGoldenBaseline && b.Generated.Count > 0);
        if (latest == null) return (0, new List<string>());

        var fileNames = latest.Generated.Select(g => g.FileName).ToList();
        return _acl.RestoreStandardFontAcls(fileNames);
    }
}
