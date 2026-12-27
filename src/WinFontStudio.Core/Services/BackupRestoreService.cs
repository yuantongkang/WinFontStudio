using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using WinFontStudio.Core.Catalog;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed record BackupIntegrityReport(
    string BackupId,
    int TotalFiles,
    int VerifiedFiles,
    int CorruptedOrMissingFiles,
    int RegistryBackupsPresent,
    bool IsHealthy,
    List<string> Issues);

/// <summary>
/// Full-featured backup and rollback manager:
/// - Automatically captures a locked "Golden Baseline" of original Microsoft system fonts on first deployment.
/// - Creates timestamped snapshots before every deployment (fonts + SHA-256 + 5 registry .reg exports + EmergencyRestore.ps1).
/// - Supports one-click rollback to Golden Baseline or any snapshot, ZIP export/import, and integrity verification.
/// </summary>
public sealed class BackupRestoreService
{
    public const string GoldenBaselineId = "baseline-original";
    private readonly RegistryFontService _registry = new();
    private readonly AclAndCacheService _acl = new();

    public string GetBackupsRoot(string dataRoot) => Path.Combine(dataRoot, "Backups");

    public bool HasGoldenBaseline(string dataRoot)
    {
        string path = Path.Combine(GetBackupsRoot(dataRoot), GoldenBaselineId, "manifest.json");
        return File.Exists(path);
    }

    /// <summary>
    /// Creates a protected Golden Baseline backup of all untouched Microsoft system fonts in the catalog
    /// plus registry branches. Never overwritten once created!
    /// </summary>
    public async Task<BackupManifest> EnsureGoldenBaselineAsync(
        string dataRoot,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        using var operation = FontFiles.LockOperation(dataRoot);
        _registry.EnsureNoPendingFontMoves();
        return await EnsureBaselineLockedAsync(dataRoot, progress, ct);
    }

    internal async Task<BackupManifest> EnsureBaselineLockedAsync(string dataRoot, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        string baselineDir = Path.Combine(GetBackupsRoot(dataRoot), GoldenBaselineId);
        string manifestPath = Path.Combine(baselineDir, "manifest.json");

        if (File.Exists(manifestPath))
        {
            var existing = JsonSerializer.Deserialize(await File.ReadAllTextAsync(manifestPath, ct), WinFontStudioJsonContext.Default.BackupManifest);
            if (existing is not { IsGoldenBaseline: true, Id: GoldenBaselineId })
                throw new InvalidDataException("首次备份的清单无效，已停止操作。");
            existing.BackupDirectory = baselineDir;
            progress?.Report(new(5, "校验首次备份", "正在核对字体文件和注册表…"));
            RequireHealthy(existing);
            return existing;
        }

        progress?.Report(new OperationProgress(5, "建立首次备份", "正在读取当前系统字体…"));

        var catalog = SystemFontCatalog.CreateDefaultCatalog();
        var targetFiles = catalog
            .Where(t => !t.IsProtected && t.Action != TargetActionKind.AddOriginalSource)
            .Select(t => t.FileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return await CreateSnapshotInternalAsync(
            dataRoot: dataRoot,
            snapshotId: GoldenBaselineId,
            isGoldenBaseline: true,
            sourceFontName: "首次备份",
            sourceFontPath: AclAndCacheService.WindowsFontsDir,
            sourceFontSha256: string.Empty,
            presetName: "GoldenBaseline",
            filesToBackup: targetFiles,
            removedFiles: Array.Empty<string>(),
            progress: progress,
            ct: ct);
    }

    public async Task<BackupManifest> CreatePreDeploySnapshotAsync(
        string dataRoot,
        SourceFontInfo newFont,
        string presetName,
        IEnumerable<string> filesToReplace,
        IEnumerable<string> filesToRemove,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        string safeName = Path.GetFileNameWithoutExtension(FontPackageGenerator.MakeSafeFontFileName(newFont.FamilyName, ""));
        string id = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}-{safeName}";
        return await CreateSnapshotInternalAsync(
            dataRoot: dataRoot,
            snapshotId: id,
            isGoldenBaseline: false,
            sourceFontName: newFont.FamilyName,
            sourceFontPath: newFont.FilePath,
            sourceFontSha256: newFont.Sha256,
            presetName: presetName,
            filesToBackup: filesToReplace,
            removedFiles: filesToRemove,
            progress: progress,
            ct: ct);
    }

    private async Task<BackupManifest> CreateSnapshotInternalAsync(
        string dataRoot,
        string snapshotId,
        bool isGoldenBaseline,
        string sourceFontName,
        string sourceFontPath,
        string sourceFontSha256,
        string presetName,
        IEnumerable<string> filesToBackup,
        IEnumerable<string> removedFiles,
        IProgress<OperationProgress>? progress,
        CancellationToken ct)
    {
        using var work = new WorkingDirectory(dataRoot);
        string destination = Path.Combine(GetBackupsRoot(dataRoot), snapshotId);
        string snapshotDir = work.DirectoryPath;
        string fontsBackupDir = Path.Combine(snapshotDir, "fonts");
        string regBackupDir = Path.Combine(snapshotDir, "reg");
        Directory.CreateDirectory(fontsBackupDir);
        Directory.CreateDirectory(regBackupDir);

        var removedSet = new HashSet<string>(removedFiles, StringComparer.OrdinalIgnoreCase);
        var allNames = filesToBackup.Concat(removedSet).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var storage = new IncrementalBackup(isGoldenBaseline ? [] : ListBackups(dataRoot));
        var records = new List<BackupFileRecord>();
        for (int i = 0; i < allNames.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            string name = FontFiles.RequireName(allNames[i]);
            string src = Path.Combine(AclAndCacheService.WindowsFontsDir, name);
            if (!File.Exists(src)) continue;

            progress?.Report(new(10 + 70.0 * i / allNames.Count, "备份字体", name));
            var record = storage.Capture(src, fontsBackupDir, removedSet.Contains(name));
            record.BackupFilePath = Path.Combine(destination, "fonts", name);
            records.Add(record);
        }

        int reused = records.Count(r => r.Reused);
        progress?.Report(new OperationProgress(85, "备份注册表", $"新存 {records.Count - reused} 个字体文件，复用 {reused} 个。"));
        var regFiles = _registry.ExportAllFontRegistryBackups(regBackupDir);
        foreach (var file in regFiles) ValidateRegistryExport(file);

        var manifest = new BackupManifest
        {
            Id = snapshotId,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            SourceFontName = sourceFontName,
            SourceFontPath = sourceFontPath,
            SourceFontSha256 = sourceFontSha256,
            PresetName = presetName,
            Status = isGoldenBaseline ? "baseline" : "prepared",
            IsGoldenBaseline = isGoldenBaseline,
            BackupDirectory = destination,
            Originals = records,
            RegistryBackupFiles = regFiles.Select(p => Path.Combine(destination, "reg", Path.GetFileName(p))).ToList(),
            RegistryHashes = regFiles.ToDictionary(p => Path.GetFileName(p), BigEndianIO.Sha256FileHex)
        };

        if (records.Count == 0 && isGoldenBaseline) throw new InvalidDataException("未找到可备份的系统字体。");
        await WriteEmergencyRestoreScriptAsync(snapshotDir, ct);
        await WriteAtomicAsync(Path.Combine(snapshotDir, "manifest.json"),
            JsonSerializer.Serialize(manifest, WinFontStudioJsonContext.Default.BackupManifest), ct);
        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(GetBackupsRoot(dataRoot));
        if (Directory.Exists(destination))
            throw new IOException("目标备份目录已存在但清单未通过识别。请保留并检查原目录，避免覆盖已有备份。");
        work.Publish(destination);
        progress?.Report(new(100, "备份完成", $"已备份 {records.Count} 个字体文件和 {regFiles.Count} 组注册表。"));
        return manifest;
    }

    public async Task SaveManifestAsync(BackupManifest manifest, CancellationToken ct = default)
    {
        Directory.CreateDirectory(manifest.BackupDirectory);
        string path = Path.Combine(manifest.BackupDirectory, "manifest.json");
        string json = JsonSerializer.Serialize(manifest, WinFontStudioJsonContext.Default.BackupManifest);
        await WriteAtomicAsync(path, json, ct);
    }

    internal static async Task WriteAtomicAsync(string path, string content, CancellationToken ct = default)
    {
        string temp = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temp, content, Encoding.UTF8, ct);
            ct.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    public List<BackupManifest> ListBackups(string dataRoot)
    {
        string root = GetBackupsRoot(dataRoot);
        if (!Directory.Exists(root)) return new List<BackupManifest>();

        var result = new List<BackupManifest>();
        foreach (string dir in Directory.EnumerateDirectories(root))
        {
            string mf = Path.Combine(dir, "manifest.json");
            if (!File.Exists(mf)) continue;
            try
            {
                var m = JsonSerializer.Deserialize(File.ReadAllText(mf), WinFontStudioJsonContext.Default.BackupManifest);
                if (m != null && m.Id == Path.GetFileName(dir) && m.IsGoldenBaseline == (m.Id == GoldenBaselineId))
                {
                    foreach (var file in m.Originals) FontFiles.RequireName(file.FileName);
                    foreach (var file in m.Generated) FontFiles.RequireName(file.FileName);
                    m.BackupDirectory = dir;
                    result.Add(m);
                }
            }
            catch { /* ignore malformed entry */ }
        }

        return result
            .OrderByDescending(m => m.IsGoldenBaseline)
            .ThenByDescending(m => m.CreatedAtUtc)
            .ToList();
    }

    private void RequireHealthy(BackupManifest manifest)
    {
        var report = VerifyBackupIntegrity(manifest);
        if (!report.IsHealthy)
            throw new InvalidDataException("备份完整性校验未通过：\n" + string.Join("\n", report.Issues.Take(10)));
    }

    private static string RegistryPath(string directory, string original)
    {
        string name = original.Replace('\\', '/').Split('/')[^1];
        if (!RegistryFontService.BackupKeys.Any(k => name.Equals(k.Name + ".reg", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidDataException($"未知的注册表备份：{name}");
        return Path.Combine(directory, "reg", name);
    }

    public BackupIntegrityReport VerifyBackupIntegrity(BackupManifest manifest)
    {
        var issues = new List<string>();
        int verified = 0;

        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (manifest.Originals.Count == 0 && (manifest.IsGoldenBaseline || manifest.Generated.Count == 0))
            issues.Add("备份中没有字体记录。");
        foreach (var rec in manifest.Originals)
        {
            string filePath;
            try { filePath = Path.Combine(manifest.BackupDirectory, "fonts", FontFiles.RequireName(rec.FileName)); }
            catch (InvalidDataException ex) { issues.Add(ex.Message); continue; }
            if (!names.Add(rec.FileName)) { issues.Add($"重复的备份文件：{rec.FileName}"); continue; }

            if (!File.Exists(filePath))
            {
                issues.Add($"缺失备份文件：{rec.FileName}");
                continue;
            }

            if (rec.OriginalSize <= 0 || new FileInfo(filePath).Length != rec.OriginalSize)
            {
                issues.Add($"备份文件大小不符：{rec.FileName}");
                continue;
            }
            string actual = BigEndianIO.Sha256FileHex(filePath);
            if (!string.Equals(actual, rec.OriginalSha256, StringComparison.OrdinalIgnoreCase))
            {
                issues.Add($"SHA-256 校验失败：{rec.FileName}");
                continue;
            }

            verified++;
        }

        int regCount = 0;
        foreach (var path in manifest.RegistryBackupFiles)
        {
            try
            {
                var file = new FileInfo(RegistryPath(manifest.BackupDirectory, path));
                if (!file.Exists || file.Length == 0 || !names.Add(file.Name)) issues.Add($"注册表备份缺失、为空或重复：{file.Name}");
                else if (manifest.RegistryHashes.Count > 0 && (!manifest.RegistryHashes.TryGetValue(file.Name, out var hash) ||
                    !string.Equals(hash, BigEndianIO.Sha256FileHex(file.FullName), StringComparison.OrdinalIgnoreCase)))
                    issues.Add($"注册表备份校验失败：{file.Name}");
                else regCount++;
            }
            catch (InvalidDataException ex) { issues.Add(ex.Message); }
        }
        if (!names.Contains("Fonts.reg")) issues.Add("缺少 Fonts.reg 注册表备份。");
        if (manifest.RegistryHashes.Count > 0 && manifest.RegistryHashes.Count != manifest.RegistryBackupFiles.Count)
            issues.Add("注册表备份文件列表与校验记录数量不一致。");

        return new BackupIntegrityReport(
            BackupId: manifest.Id,
            TotalFiles: manifest.Originals.Count,
            VerifiedFiles: verified,
            CorruptedOrMissingFiles: manifest.Originals.Count - verified,
            RegistryBackupsPresent: regCount,
            IsHealthy: issues.Count == 0,
            Issues: issues);
    }

    /// <summary>
    /// Verify and stage the entire backup before importing registry data and queuing individual boot moves.
    /// Windows does not provide a transaction across these operations.
    /// </summary>
    public Task ScheduleRestoreAsync(
        BackupManifest manifest,
        string dataRoot,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default) => RestoreChangesAsync(manifest, dataRoot, progress, ct);

    public async Task<RestoreSummary> RestoreChangesAsync(BackupManifest manifest, string dataRoot,
        IProgress<OperationProgress>? progress = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("系统字体还原需要 Windows。");
        using var operation = FontFiles.LockOperation(dataRoot);
        _registry.EnsureNoPendingFontMoves();
        progress?.Report(new OperationProgress(5, "校验备份", "正在核对文件校验值…"));
        RequireHealthy(manifest);
        var (assocFile, assocFamily) = _registry.ReadKernelFontAssoc();
        var plan = RestorePlan.Create(manifest, ListBackups(dataRoot), AclAndCacheService.WindowsFontsDir, assocFile, ct);
        var changed = plan.Changed;
        using var stage = new WorkingDirectory(Path.Combine(dataRoot, "RestoreStage"));
        string restoreStage = stage.DirectoryPath;
        string removedAddedDir = Path.Combine(restoreStage, "removed");

        // Finish all fallible copying, validation and staging before changing Windows.
        var registryFiles = new List<string>();
        using var registryWork = new WorkingDirectory(dataRoot);
        string currentReg = Path.Combine(registryWork.DirectoryPath, "current-reg");
        _registry.ExportAllFontRegistryBackups(currentReg);
        foreach (string path in manifest.RegistryBackupFiles)
        {
            string src = RegistryPath(manifest.BackupDirectory, path);
            ct.ThrowIfCancellationRequested();
            string staged = Path.Combine(registryWork.DirectoryPath, Path.GetFileName(src));
            File.Copy(src, staged);
            if (manifest.RegistryHashes.TryGetValue(Path.GetFileName(src), out var expected) &&
                !string.Equals(BigEndianIO.Sha256FileHex(staged), expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"暂存注册表校验失败：{Path.GetFileName(src)}");
            ValidateRegistryExport(staged);
            string live = Path.Combine(currentReg, Path.GetFileName(src));
            if (File.Exists(live) && IncrementalBackup.Matches(live, BigEndianIO.Sha256FileHex(staged))) continue;
            registryFiles.Add(staged);
        }
        for (int i = 0; i < changed.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var rec = changed[i].Record;
            progress?.Report(new OperationProgress(10 + 55.0 * i / changed.Count, "准备还原", rec.FileName));
            string staged = Path.Combine(restoreStage, rec.FileName);
            File.Copy(changed[i].Source, staged);
            if (!string.Equals(BigEndianIO.Sha256FileHex(staged), rec.OriginalSha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"还原暂存文件校验失败：{rec.FileName}");
            if (string.Equals(assocFile, rec.FileName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(assocFamily)
                && !SfntFont.ContainsWindowsFamilyName(staged, assocFamily))
                throw new InvalidDataException($"还原字体 {rec.FileName} 缺少系统必需的族名「{assocFamily}」。");
            _acl.PrepareStagedFontForBootMove(staged);
        }

        var addedFiles = plan.Removed;
        ct.ThrowIfCancellationRequested();
        var summary = new RestoreSummary(changed.Count, addedFiles.Count, plan.Targets.Count - changed.Count, registryFiles.Count);
        if (!summary.HasChanges)
        {
            progress?.Report(new OperationProgress(100, "无需还原", "字体及注册表与备份一致。"));
            return summary;
        }
        if (addedFiles.Count > 0) Directory.CreateDirectory(removedAddedDir);
        var receipt = FontOperation.ForRestore(manifest, plan);
        _registry.EnsureNoPendingFontMoves();
        await receipt.SaveAsync(dataRoot, ct);
        progress?.Report(new OperationProgress(70, "还原系统设置", $"需还原 {registryFiles.Count} 组注册表。") { CanCancel = false });
        if (addedFiles.Count > 0)
        {
            if (registryFiles.Any(p => Path.GetFileName(p).Equals("Fonts.reg", StringComparison.OrdinalIgnoreCase)))
                _registry.RemoveAddedFontsRegistryValues([], addedFiles);
        }
        foreach (string file in registryFiles) _registry.ImportRegistryBackupFile(file);
        foreach (var entry in changed)
        {
            var rec = entry.Record;
            string dst = Path.Combine(AclAndCacheService.WindowsFontsDir, rec.FileName);
            if (File.Exists(dst)) _acl.PrepareFileForReplacement(dst);
            ScheduleBootMove(Path.Combine(restoreStage, rec.FileName), dst, replaceExisting: true);
            stage.Retain();
        }
        foreach (var name in addedFiles)
        {
            string current = Path.Combine(AclAndCacheService.WindowsFontsDir, name);
            _acl.PrepareFileForReplacement(current);
            ScheduleBootMove(current, Path.Combine(removedAddedDir, name), replaceExisting: true);
            stage.Retain();
        }

        manifest.Status = summary.RebootRequired ? "restore-scheduled" : "restored";
        await SaveManifestAsync(manifest);
        await receipt.CompleteAsync(dataRoot);
        if (summary.RebootRequired)
        {
            progress?.Report(new OperationProgress(90, "清理缓存", "正在清理系统字体缓存…") { CanCancel = false });
            summary = summary with { Warning = _acl.ClearAfterFontChange() };
        }
        WindowsInterop.BroadcastSettingsChanged();

        progress?.Report(new OperationProgress(100, summary.RebootRequired ? "等待重启" : "还原完成",
            $"跳过 {summary.Skipped} 个相同文件。") { CanCancel = false });
        return summary;
    }

    public void DeleteBackup(BackupManifest manifest)
    {
        if (manifest.IsGoldenBaseline || string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(manifest.BackupDirectory)), GoldenBaselineId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("首次备份已锁定，无法删除。");

        if (Directory.Exists(manifest.BackupDirectory))
        {
            var dir = new DirectoryInfo(manifest.BackupDirectory);
            if (dir.Name != manifest.Id || dir.Parent?.Name != "Backups" || dir.Parent.Parent == null)
                throw new InvalidDataException("备份目录与清单不匹配。");
            using var operation = FontFiles.LockOperation(dir.Parent.Parent.FullName);
            var latest = FontOperation.Read(dir.Parent.Parent.FullName);
            if (latest?.SnapshotId == manifest.Id && (!latest.Completed || _registry.PendingFontMoves().Count != 0))
                throw new InvalidOperationException("此快照仍用于未完成的操作，请先核验系统状态或完成还原。");
            Directory.Delete(manifest.BackupDirectory, recursive: true);
        }
    }

    public async Task ExportBackupToZipAsync(BackupManifest manifest, string zipOutputPath, CancellationToken ct = default)
    {
        await Task.Run(async () =>
        {
            RequireHealthy(manifest);
            string root = Path.GetFullPath(manifest.BackupDirectory);
            var sources = new List<string> { "manifest.json" };
            sources.AddRange(manifest.Originals.Select(r => $"fonts/{FontFiles.RequireName(r.FileName)}"));
            sources.AddRange(manifest.RegistryBackupFiles.Select(p => "reg/" + Path.GetFileName(RegistryPath(root, p))));
            foreach (var script in new[] { "EmergencyRestore.ps1", "WinRE-Restore.cmd" })
                if (File.Exists(Path.Combine(root, script))) sources.Add(script);
            if (Path.GetFullPath(zipOutputPath).StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("请将 ZIP 保存到备份目录以外的位置。");
            string temp = $"{zipOutputPath}.{Guid.NewGuid():N}.tmp";
            try
            {
                using (var archive = ZipFile.Open(temp, ZipArchiveMode.Create))
                {
                    foreach (var relative in sources)
                    {
                        ct.ThrowIfCancellationRequested();
                        await using var source = File.OpenRead(Path.Combine(root, relative));
                        await using var destination = archive.CreateEntry(relative, CompressionLevel.Optimal).Open();
                        await source.CopyToAsync(destination, ct);
                    }
                }
                ct.ThrowIfCancellationRequested();
                File.Move(temp, zipOutputPath, overwrite: true);
            }
            finally { File.Delete(temp); }
        }, ct);
    }

    internal static bool IsLocalDeployment(BackupManifest m) => !m.IsGoldenBaseline && m.Generated.Count > 0 &&
        !m.Id.StartsWith("imported-", StringComparison.OrdinalIgnoreCase) &&
        m.Status is "active" or "prepared-pending-reboot" or "deploying" or "restore-scheduled" or "restored";

    private static void ValidateRegistryExport(string path)
    {
        string hive = RegistryFontService.BackupKeys.Single(k => k.Name.Equals(Path.GetFileNameWithoutExtension(path), StringComparison.OrdinalIgnoreCase)).HiveKey;
        string root = hive.Replace("HKLM\\", "HKEY_LOCAL_MACHINE\\").Replace("HKCU\\", "HKEY_CURRENT_USER\\");
        using var reader = File.OpenText(path);
        if (reader.ReadLine() != "Windows Registry Editor Version 5.00") throw new InvalidDataException("注册表备份格式错误。");
        bool found = false;
        while (reader.ReadLine() is { } raw)
        {
            string line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('['))
            {
                if (!line.EndsWith(']') || !(line[1..^1].Equals(root, StringComparison.OrdinalIgnoreCase) ||
                    line[1..^1].StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidDataException($"注册表分支与 {Path.GetFileName(path)} 不符。");
                found = true;
            }
            else if (!found || line.Contains('\0')) throw new InvalidDataException("注册表备份内容无效。");
        }
        if (!found) throw new InvalidDataException("注册表备份中没有分支。");
    }

    public async Task<BackupManifest> ImportBackupFromZipAsync(string zipPath, string dataRoot, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        string importId = $"imported-{Guid.NewGuid():N}";
        string dstDir = Path.Combine(GetBackupsRoot(dataRoot), importId);
        string temp = Path.Combine(dataRoot, importId);
        Directory.CreateDirectory(temp);
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            if (zip.Entries.Count > 4096 || zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
                throw new InvalidDataException("备份条目过多或存在重名文件。");
            var entry = zip.GetEntry("manifest.json") ?? throw new InvalidDataException("备份缺少 manifest.json。");
            if (entry.Length > 4 * 1024 * 1024) throw new InvalidDataException("备份清单过大。");
            BackupManifest manifest;
            using (var reader = new StreamReader(entry.Open()))
                manifest = JsonSerializer.Deserialize(await reader.ReadToEndAsync(ct).ConfigureAwait(false), WinFontStudioJsonContext.Default.BackupManifest)
                    ?? throw new InvalidDataException("无法解析备份清单。");
            if (manifest.Originals == null || manifest.Generated == null || manifest.RegistryBackupFiles == null ||
                manifest.RegistryHashes == null || manifest.Originals.Any(r => r == null) || manifest.Generated.Any(g => g == null) ||
                manifest.RegistryBackupFiles.Any(string.IsNullOrWhiteSpace))
                throw new InvalidDataException("备份清单中的文件记录不完整。");
            manifest.Id = importId;
            manifest.IsGoldenBaseline = false;
            manifest.Status = "imported";
            manifest.BackupDirectory = temp;
            Directory.CreateDirectory(Path.Combine(temp, "fonts"));
            Directory.CreateDirectory(Path.Combine(temp, "reg"));
            long total = 0;
            async Task Extract(string folder, string name)
            {
                string relative = $"{folder}/{name}";
                var file = zip.GetEntry(relative) ?? throw new InvalidDataException($"备份缺少 {relative}。");
                if (file.Length > 512L * 1024 * 1024 || (total += file.Length) > 4L * 1024 * 1024 * 1024)
                    throw new InvalidDataException("备份展开后过大。");
                await file.ExtractToFileAsync(Path.Combine(temp, folder, name), ct).ConfigureAwait(false);
            }
            foreach (var file in manifest.Generated) FontFiles.RequireName(file.FileName);
            foreach (var rec in manifest.Originals)
            {
                await Extract("fonts", FontFiles.RequireName(rec.FileName)).ConfigureAwait(false);
                var bytes = await File.ReadAllBytesAsync(Path.Combine(temp, "fonts", rec.FileName), ct).ConfigureAwait(false);
                SfntFont.ReadFace(bytes, 0, static _ => false);
                rec.BackupFilePath = Path.Combine(dstDir, "fonts", rec.FileName);
                rec.Reused = false;
            }
            manifest.RegistryBackupFiles = manifest.RegistryBackupFiles.Select(p => RegistryPath(dstDir, p)).ToList();
            foreach (string file in manifest.RegistryBackupFiles)
            {
                await Extract("reg", Path.GetFileName(file)).ConfigureAwait(false);
                ValidateRegistryExport(RegistryPath(temp, file));
            }
            RequireHealthy(manifest);
            await WriteEmergencyRestoreScriptAsync(temp, ct);
            manifest.BackupDirectory = dstDir;
            await WriteAtomicAsync(Path.Combine(temp, "manifest.json"),
                JsonSerializer.Serialize(manifest, WinFontStudioJsonContext.Default.BackupManifest), ct);
            ct.ThrowIfCancellationRequested();
            Directory.CreateDirectory(GetBackupsRoot(dataRoot));
            Directory.Move(temp, dstDir);
            return manifest;
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    internal static void ScheduleBootMove(string sourcePath, string destinationPath, bool replaceExisting)
    {
        int flags = WindowsInterop.MOVEFILE_DELAY_UNTIL_REBOOT;
        if (replaceExisting) flags |= WindowsInterop.MOVEFILE_REPLACE_EXISTING;

        if (!WindowsInterop.MoveFileExW(sourcePath, destinationPath, flags))
        {
            int err = Marshal.GetLastWin32Error();
            throw new InvalidOperationException($"MoveFileExW 失败 (Win32={err}): {sourcePath} -> {destinationPath}");
        }
    }

    /// <summary>
    /// Writes a standalone EmergencyRestore.ps1 (UTF-8 with BOM) into every backup folder so
    /// the user can recover fonts from Safe Mode / Terminal even without launching WinFontStudio.
    /// </summary>
    private static async Task WriteEmergencyRestoreScriptAsync(string snapshotDir, CancellationToken ct)
    {
        const string script = """
            # WinFontStudio Emergency Restore Script (Run as Administrator)
            $ErrorActionPreference = 'Stop'
            $ProgressPreference = 'SilentlyContinue'
            [Console]::OutputEncoding = [System.Text.Encoding]::UTF8

            $Here = Split-Path -Parent $MyInvocation.MyCommand.Path
            $FontsBackup = Join-Path $Here 'fonts'
            $RegBackup = Join-Path $Here 'reg'
            $FontsDir = Join-Path $env:SystemRoot 'Fonts'
            $Stage = Join-Path $Here ('emergency-stage-' + [guid]::NewGuid().ToString('N'))
            New-Item -ItemType Directory -Force -Path $Stage | Out-Null

            Add-Type -TypeDefinition @'
            using System;
            using System.Runtime.InteropServices;
            public static class WfsEmergencyMove {
                [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
                [return: MarshalAs(UnmanagedType.Bool)]
                public static extern bool MoveFileEx(string src, string dst, int flags);
            }
            '@

            $manifest = Get-Content -LiteralPath (Join-Path $Here 'manifest.json') -Raw -Encoding UTF8 | ConvertFrom-Json
            foreach ($record in $manifest.Originals) {
                $name = [IO.Path]::GetFileName($record.FileName)
                $live = Join-Path $FontsDir $name
                if ((Test-Path -LiteralPath $live) -and (Get-FileHash -LiteralPath $live -Algorithm SHA256).Hash -eq $record.OriginalSha256) { continue }
                $staged = Join-Path $Stage $name
                Copy-Item -LiteralPath (Join-Path $FontsBackup $name) -Destination $staged
                if ((Get-FileHash -LiteralPath $staged -Algorithm SHA256).Hash -ne $record.OriginalSha256) { throw "字体校验失败：$name" }
                & icacls.exe $staged /grant '*S-1-5-18:(F)' '*S-1-5-32-544:(F)' '*S-1-5-32-545:(RX)' '*S-1-5-19:(RX)' '*S-1-15-2-1:(RX)' '*S-1-15-2-2:(RX)' | Out-Null
                if ($LASTEXITCODE) { throw "暂存字体授权失败：$name" }
            }
            $registry = foreach ($file in $manifest.RegistryBackupFiles) {
                $name = [IO.Path]::GetFileName($file)
                $path = Join-Path $RegBackup $name
                $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash
                if ($manifest.RegistryHashes.$name -and $hash -ne $manifest.RegistryHashes.$name) { throw "注册表校验失败：$name" }
                $path
            }
            Write-Host "[1/3] 还原注册表备份..."
            foreach ($file in $registry) {
                & reg.exe import $file | Out-Null
                if ($LASTEXITCODE) { throw "注册表导入失败：$file" }
            }

            Write-Host "[2/3] 安排重启时还原字体..."
            Get-ChildItem -LiteralPath $Stage -File | ForEach-Object {
                $dst = Join-Path $FontsDir $_.Name
                $staged = $_.FullName
                if (Test-Path -LiteralPath $dst) {
                    & takeown.exe /f $dst /a | Out-Null
                    & icacls.exe $dst /grant '*S-1-5-18:(F)' '*S-1-5-32-544:(F)' | Out-Null
                    if ($LASTEXITCODE) { throw "目标字体授权失败：$dst" }
                }
                if (![WfsEmergencyMove]::MoveFileEx($staged, $dst, 5)) { throw "安排字体还原失败：$dst" }
            }

            Write-Host "[3/3] Clearing FontCache..."
            & sc.exe stop FontCache | Out-Null
            Remove-Item -Force -ErrorAction SilentlyContinue "$env:SystemRoot\System32\FNTCACHE.DAT"
            Remove-Item -Force -ErrorAction SilentlyContinue "$env:SystemRoot\ServiceProfiles\LocalService\AppData\Local\FontCache\*"
            Write-Host "DONE! Please reboot Windows now: shutdown /r /t 5"
            """;

        string scriptPath = Path.Combine(snapshotDir, "EmergencyRestore.ps1");
        await File.WriteAllTextAsync(scriptPath, script, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);

        // Also generate a pure-CMD WinRE recovery script that auto-detects the real Windows partition letter in WinRE
        const string winreCmd = """
            @echo off
            setlocal DisableDelayedExpansion
            echo ============================================================
            echo  WinFont Studio - WinRE / Safe Mode Emergency Font Restore
            echo ============================================================
            set "SRC=%~dp0fonts"
            set "WIN_DRIVE="
            for %%D in (C D E F G H I J K L M N O P Q R S T U V W X Y Z) do (
                if exist "%%D:\Windows\Fonts\seguisym.ttf" (
                    if /I not "%%D:"=="X:" (
                        set "WIN_DRIVE=%%D:"
                        goto :found
                    )
                )
            )
            echo [ERROR] Could not locate Windows\Fonts partition automatically.
            pause
            exit /b 1
            :found
            echo Detected Windows partition: %WIN_DRIVE%\Windows\Fonts
            echo Restoring backup fonts from: %SRC%
            for %%F in ("%SRC%\*.ttf" "%SRC%\*.ttc" "%SRC%\*.otf") do if exist "%%~fF" (
                fc /b "%%~fF" "%WIN_DRIVE%\Windows\Fonts\%%~nxF" >nul 2>nul
                if errorlevel 1 (
                    xcopy "%%~fF" "%WIN_DRIVE%\Windows\Fonts\" /Y /H /R
                    if errorlevel 1 exit /b 1
                    icacls "%WIN_DRIVE%\Windows\Fonts\%%~nxF" /grant "*S-1-5-18:(F)" "*S-1-5-32-544:(F)" "*S-1-5-32-545:(RX)" "*S-1-5-19:(RX)" "*S-1-15-2-1:(RX)" "*S-1-15-2-2:(RX)"
                    if errorlevel 1 exit /b 1
                )
            )
            del /F /Q "%WIN_DRIVE%\Windows\System32\FNTCACHE.DAT" 2>nul
            del /F /Q "%WIN_DRIVE%\Windows\ServiceProfiles\LocalService\AppData\Local\FontCache\*.*" 2>nul
            echo.
            echo [OK] Restore completed. You may close Command Prompt and reboot Windows.
            pause
            """;
        string winrePath = Path.Combine(snapshotDir, "WinRE-Restore.cmd");
        await File.WriteAllTextAsync(winrePath, winreCmd.ReplaceLineEndings("\r\n"), Encoding.ASCII, ct);
    }
}
