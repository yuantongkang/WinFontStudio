using System.Diagnostics;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed record DeploymentOutcome(
    BackupManifest Snapshot,
    GeneratedPackageResult Package,
    int BootScheduledCount,
    int HotSwappedCount,
    int FontLinkChainsUpdated,
    bool RebootRequired,
    string Summary);

internal sealed record DeploymentPlan(List<GeneratedFileRecord> Install, List<string> Remove, int Skipped)
{
    internal static DeploymentPlan Create(GeneratedPackageResult package, BackupManifest snapshot, IEnumerable<BackupManifest> history)
    {
        var originals = snapshot.Originals.ToDictionary(r => r.FileName, StringComparer.OrdinalIgnoreCase);
        var install = new List<GeneratedFileRecord>();
        foreach (var file in package.GeneratedFiles)
        {
            file.IsAddedFile = !originals.TryGetValue(file.FileName, out var previous);
            if (previous != null)
            {
                if (string.Equals(previous.OriginalSha256, file.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
                if (file.Kind == "original-primary" && !history.Where(BackupRestoreService.IsLocalDeployment)
                    .SelectMany(m => m.Generated).Any(g => g.Kind == file.Kind && g.Sha256 == previous.OriginalSha256 &&
                        string.Equals(g.FileName, file.FileName, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"系统已存在同名字体 {file.FileName}，已停止覆盖。");
            }
            install.Add(file);
        }
        var remove = package.FilesToRemove.Where(originals.ContainsKey).ToList();
        return new(install, remove, package.GeneratedFiles.Count - install.Count);
    }
}

public sealed class DeploymentEngine
{
    private readonly BackupRestoreService _backup = new();
    private readonly FontPackageGenerator _generator = new();
    private readonly RegistryFontService _registry = new();
    private readonly AclAndCacheService _acl = new();
    private readonly WindowMetricsService _metrics = new();

    // Forward synchronously: only the outer UI progress instance should queue callbacks.
    private sealed class StageProgress(IProgress<OperationProgress>? target, double start, double span) : IProgress<OperationProgress>
    {
        public void Report(OperationProgress value) => target?.Report(value with { Percent = start + value.Percent * span / 100 });
    }

    public async Task<DeploymentOutcome> DeployAsync(
        SourceFontInfo primarySource,
        IReadOnlyList<SourceFontInfo> additionalWeights,
        IReadOnlyList<FontTargetEntry> targets,
        ReplacementOptions options,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("系统字体替换需要 Windows。");
        var settings = options.Copy();
        string root = settings.OutputDataRoot;
        using var operation = FontFiles.LockOperation(root);
        _registry.EnsureNoPendingFontMoves();
        await _backup.EnsureBaselineLockedAsync(root, new StageProgress(progress, 0, 12), ct);
        using var work = new WorkingDirectory(Path.Combine(root, "Staging"));
        var package = await _generator.GeneratePackageAsync(primarySource, additionalWeights.ToArray(), targets,
            settings, Path.Combine(work.DirectoryPath, "fonts"), new StageProgress(progress, 12, 48), ct);
        progress?.Report(new(61, "检查字体", "正在核对替换包和系统启动字体…"));
        ValidatePackage(package, ct);

        progress?.Report(new(62, "创建快照", "正在保存替换前的字体和注册表…"));
        var snapshot = await _backup.CreatePreDeploySnapshotAsync(root, primarySource, settings.Preset.ToString(),
            package.GeneratedFiles.Select(g => g.FileName), package.FilesToRemove, new StageProgress(progress, 62, 12), ct);
        var plan = DeploymentPlan.Create(package, snapshot, _backup.EnumerateBackups(root, ct));
        string holding = Path.Combine(snapshot.BackupDirectory, "removed-live");
        if (plan.Remove.Count > 0) Directory.CreateDirectory(holding);
        progress?.Report(new(75, "准备文件", $"需写入 {plan.Install.Count} 个字体，跳过 {plan.Skipped} 个相同文件。"));
        var changedNames = plan.Install.Select(f => f.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in package.GeneratedFiles)
        {
            ct.ThrowIfCancellationRequested();
            string staged = Path.Combine(package.OutputDirectory, file.FileName);
            if (changedNames.Contains(file.FileName)) _acl.PrepareStagedFontForBootMove(staged);
            else File.Delete(staged);
        }

        // A cancellation is safe up to the first system write. After that keep all recovery data,
        // including staged inputs for any MoveFileEx calls Windows has already accepted.
        _registry.EnsureNoPendingFontMoves();
        snapshot.Generated = package.GeneratedFiles;
        snapshot.AddedRegistryValues = package.RegistryValuesToAdd;
        snapshot.Status = "deploying";
        var receipt = FontOperation.ForDeployment(snapshot);
        ct.ThrowIfCancellationRequested();
        progress?.Report(new(76, "保存替换记录", "正在保存本次替换的文件清单。") { CanCancel = false });
        await _backup.SaveManifestAsync(snapshot);
        await receipt.SaveAsync(root, CancellationToken.None);
        int updated = ApplySettings(package, snapshot, settings, progress);
        var (queued, hot) = DeployFiles(plan, settings, package.OutputDirectory, holding, work, progress);

        progress?.Report(new(94, "保存替换结果", "正在记录已处理的字体文件。") { CanCancel = false });
        snapshot.Status = queued > 0 ? "prepared-pending-reboot" : "active";
        await _backup.SaveManifestAsync(snapshot);
        await receipt.CompleteAsync(root);
        options.PrimaryFontDisplayName = settings.PrimaryFontDisplayName;
        options.PrimaryFontInstalledFileName = settings.PrimaryFontInstalledFileName;

        if (settings.ClearFontCache && queued + hot > 0)
        {
            progress?.Report(new(95, "清理字体缓存", "正在清理 Windows 字体缓存…") { CanCancel = false });
            if (_acl.ClearAfterFontChange() is { } warning) snapshot.Note += warning;
        }
        string summary = (queued > 0 ? $"待重启处理 {queued} 项。" : "") +
                         (hot > 0 ? $"已立即处理 {hot} 项。" : "") +
                         (plan.Skipped > 0 ? $"已跳过 {plan.Skipped} 个相同文件。" : "") +
                         package.DescribeSkippedOriginals() + snapshot.Note;
        progress?.Report(new(100, queued > 0 ? "等待重启" : "替换完成", summary) { CanCancel = false });
        return new(snapshot, package, queued, hot, updated, queued > 0, summary);
    }

    private void ValidatePackage(GeneratedPackageResult package, CancellationToken ct)
    {
        var (bootFile, bootFamily) = _registry.ReadKernelFontAssoc();
        if (bootFile != null && package.FilesToRemove.Contains(bootFile, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"不能移除系统启动字体 {bootFile}。");
        FontFiles.Process(package.GeneratedFiles.Count, ct, i =>
        {
            var file = package.GeneratedFiles[i];
            string path = Path.Combine(package.OutputDirectory, file.FileName);
            if (file.Kind == "original-primary") SfntFont.ValidateFontFile(path);
            if (!IncrementalBackup.Matches(path, file.Sha256)) throw new InvalidDataException($"暂存字体已变化：{file.FileName}");
            if (string.Equals(file.FileName, bootFile, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(bootFamily)
                && !SfntFont.ContainsWindowsFamilyName(path, bootFamily))
                throw new InvalidOperationException($"{file.FileName} 缺少系统启动所需的字体族「{bootFamily}」。");
        });
    }

    private int ApplySettings(GeneratedPackageResult package, BackupManifest snapshot, ReplacementOptions options,
        IProgress<OperationProgress>? progress)
    {
        if (package.RegistryValuesToAdd.Count == 0 && package.RegistryValuesToRemove.Count == 0 && package.FilesToRemove.Count == 0)
            return 0;
        progress?.Report(new(77, "更新注册表", "正在更新 Windows 字体映射。") { CanCancel = false });
        snapshot.RemovedRegistryValues = _registry.ApplyFontsRegistryChanges(package.RegistryValuesToRemove,
            package.FilesToRemove, package.RegistryValuesToAdd);
        string family = options.PrimaryFontDisplayName;
        int updated = options.UpdateFontLink ? _registry.PrependToFontLinkSystemLink(options.PrimaryFontInstalledFileName, family) : 0;
        if (options.UpdateFontSubstitutes) _registry.UpdateFontSubstitutes(family);
        if (options.SyncWindowMetrics)
        {
            progress?.Report(new(78, "同步界面字体", $"正在将 6 项界面字体设为 {family}，9 pt 常规。") { CanCancel = false });
            try { _metrics.ApplyUniformFont(family, sizePt: 9, weight: 400); }
            catch (Exception ex) { snapshot.Note = $"界面字体同步失败：{ex.Message}"; }
        }
        return updated;
    }

    private (int Queued, int Hot) DeployFiles(DeploymentPlan plan, ReplacementOptions settings,
        string staging, string holding, WorkingDirectory work, IProgress<OperationProgress>? progress)
    {
        int queued = 0, hot = 0, total = plan.Install.Count + plan.Remove.Count;
        bool immediate = settings.ExecutionMode == ExecutionMode.HotSwapWithBootFallback;
        bool restartExplorer = false;
        void Move(string name, string source, string destination)
        {
            int done = queued + hot;
            progress?.Report(new(79 + 14.0 * done / total, "处理字体文件", $"{name}（{done + 1}/{total}）") { CanCancel = false });
            string live = Path.Combine(AclAndCacheService.WindowsFontsDir, name);
            if (File.Exists(live)) _acl.PrepareFileForReplacement(live);
            if (immediate)
            {
                try { File.Move(source, destination, overwrite: true); hot++; return; }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    if (!File.Exists(source)) throw;
                }
            }
            BackupRestoreService.ScheduleBootMove(source, destination, replaceExisting: true);
            if (Path.GetDirectoryName(source) == staging) work.Retain();
            queued++;
        }

        try
        {
            if (total > 0 && immediate && settings.KillExplorerOnHotSwap)
            {
                using var current = Process.GetCurrentProcess();
                foreach (var process in Process.GetProcessesByName("explorer"))
                {
                    using (process)
                    {
                        if (process.SessionId != current.SessionId) continue;
                        try { process.Kill(); restartExplorer = true; }
                        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
                    }
                }
            }
            foreach (var file in plan.Install)
                Move(file.FileName, Path.Combine(staging, file.FileName), Path.Combine(AclAndCacheService.WindowsFontsDir, file.FileName));
            foreach (var name in plan.Remove)
                Move(name, Path.Combine(AclAndCacheService.WindowsFontsDir, name), Path.Combine(holding, name));
        }
        finally
        {
            if (restartExplorer) Process.Start("explorer.exe")?.Dispose();
        }
        return (queued, hot);
    }
}
