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

/// <summary>
/// End-to-end orchestrator for thorough Windows system font replacement:
/// Golden Baseline -> Pre-Deploy Snapshot -> OpenType/TTC Package Generation ->
/// ACL Preparation -> Registry (Fonts + FontLink + FontSubstitutes + WindowMetrics) ->
/// Boot-Time Atomic MoveFileEx (or Hot Swap with automatic fallback) -> FontCache Cleanup.
/// </summary>
public sealed class DeploymentEngine
{
    private readonly BackupRestoreService _backup = new();
    private readonly FontPackageGenerator _generator = new();
    private readonly RegistryFontService _registry = new();
    private readonly AclAndCacheService _acl = new();
    private readonly WindowMetricsService _metrics = new();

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
        using var operation = FontFiles.LockOperation(options.OutputDataRoot);
        _registry.EnsureNoPendingFontMoves();
        await _backup.EnsureBaselineLockedAsync(options.OutputDataRoot, progress, ct);

        var enabled = targets.Where(t => t.IsEnabled && !t.IsProtected).ToList();
        var replaceNames = enabled
            .Where(t => t.Action != TargetActionKind.RemoveFile)
            .Select(t => t.FileName)
            .Append(FontFiles.PrimaryName(primarySource))
            .ToList();
        var removeNames = enabled
            .Where(t => t.Action == TargetActionKind.RemoveFile)
            .Select(t => t.FileName)
            .ToList();

        // Step 2: Create pre-deploy incremental snapshot
        progress?.Report(new OperationProgress(12, "备份当前状态", "正在备份待替换系统字体与 5 组注册表分支..."));
        var snapshot = await _backup.CreatePreDeploySnapshotAsync(
            options.OutputDataRoot,
            primarySource,
            options.Preset.ToString(),
            replaceNames,
            removeNames,
            progress,
            ct);

        // Step 3: Generate rewritten TTF / TTC / Variable font package
        string stageDir = Path.Combine(options.OutputDataRoot, "Staging", snapshot.Id);
        var genProgress = new Progress<OperationProgress>(p =>
            progress?.Report(new OperationProgress(20 + p.Percent * 0.45, p.Stage, p.Message, p.IsError)));

        var package = await _generator.GeneratePackageAsync(
            primarySource,
            additionalWeights,
            targets,
            options,
            stageDir,
            genProgress,
            ct);

        snapshot.Generated = package.GeneratedFiles;
        snapshot.AddedRegistryValues = package.RegistryValuesToAdd;
        var originals = snapshot.Originals.ToDictionary(r => r.FileName, StringComparer.OrdinalIgnoreCase);
        foreach (var gen in package.GeneratedFiles)
        {
            gen.IsAddedFile = !originals.TryGetValue(gen.FileName, out var original);
            if (original == null || gen.Kind != "original-primary") continue;
            bool managed = _backup.ListBackups(options.OutputDataRoot).Where(BackupRestoreService.IsLocalDeployment)
                .SelectMany(b => b.Generated).Any(g => g.Kind == gen.Kind && g.Sha256 == original.OriginalSha256 &&
                    string.Equals(g.FileName, gen.FileName, StringComparison.OrdinalIgnoreCase));
            if (!managed)
                throw new InvalidOperationException($"系统已存在同名字体 {gen.FileName}，已停止覆盖。");
        }

        // Step 3.5: Fail-closed pre-flight validation (OpenType integrity + kernel FontAssoc BSOD guard + boot-safe ACLs)
        progress?.Report(new OperationProgress(66, "检查字体与权限", "正在检查字体结构、中文族名和文件权限..."));
        var (assocFontFile, assocFontPackage) = _registry.ReadKernelFontAssoc();
        foreach (var gen in package.GeneratedFiles)
        {
            ct.ThrowIfCancellationRequested();
            string src = Path.Combine(stageDir, gen.FileName);
            if (gen.Kind == "original-primary") SfntFont.ValidateFontFile(src);
            if (BigEndianIO.Sha256FileHex(src) != gen.Sha256)
                throw new InvalidDataException($"暂存字体与生成记录不一致：{gen.FileName}");

            // Prevent win32kfull!vInitializeFontAssocStatus+0x23E NULL-deref BSOD (0x3B):
            // If replacing AssocSystemFont (e.g. simsun.ttc on zh-CN), it MUST expose FontPackage (e.g. "新宋体") in nameID=1.
            if (!string.IsNullOrWhiteSpace(assocFontFile) && !string.IsNullOrWhiteSpace(assocFontPackage) &&
                string.Equals(gen.FileName, assocFontFile, StringComparison.OrdinalIgnoreCase) &&
                !WinFontStudio.Core.OpenType.SfntFont.ContainsWindowsFamilyName(src, assocFontPackage))
            {
                throw new InvalidOperationException(
                    $"安全检查未通过：{gen.FileName} 缺少系统必需的族名「{assocFontPackage}」。继续替换可能导致开机蓝屏，已中止。");
            }

            if (OperatingSystem.IsWindows())
            {
                _acl.PrepareStagedFontForBootMove(src);
            }
        }

        // Cancellation ends here: Windows cannot undo a partially queued series of boot moves.
        string removedHoldingDir = Path.Combine(snapshot.BackupDirectory, "removed-live");
        Directory.CreateDirectory(removedHoldingDir);
        snapshot.Status = "deploying";
        await _backup.SaveManifestAsync(snapshot, ct);
        // Step 4: Update Registry (Fonts, FontLink, FontSubstitutes, WindowMetrics)
        progress?.Report(new OperationProgress(68, "更新注册表", "正在更新 HKLM\\...\\Fonts 注册表项...") { CanCancel = false });
        var removedReg = _registry.ApplyFontsRegistryChanges(
            package.RegistryValuesToRemove,
            package.FilesToRemove,
            package.RegistryValuesToAdd);
        snapshot.RemovedRegistryValues = removedReg;

        int fontLinkUpdated = 0;
        if (options.UpdateFontLink)
        {
            progress?.Report(new OperationProgress(72, "更新 FontLink", "正在将新字体置顶至 SystemLink 回退链..."));
            fontLinkUpdated = _registry.PrependToFontLinkSystemLink(
                options.PrimaryFontInstalledFileName,
                options.PrimaryFontDisplayName);
        }

        if (options.UpdateFontSubstitutes)
        {
            progress?.Report(new OperationProgress(75, "更新 FontSubstitutes", "正在更新 MS Shell Dlg / MS Shell Dlg 2 映射..."));
            _registry.UpdateFontSubstitutes(options.PrimaryFontDisplayName);
        }

        if (options.SyncWindowMetrics)
        {
            progress?.Report(new OperationProgress(78, "同步界面字体", "正在同步 6 项 WindowMetrics（noMeiryoUI 样式）..."));
            try
            {
                _metrics.ApplyUniformFont(options.PrimaryFontDisplayName, sizePt: 9, weight: 400);
            }
            catch (Exception ex)
            {
                snapshot.Note = $"界面字体同步失败：{ex.Message}";
            }
        }

        // Step 5: Deploy font files (Boot-Atomic MoveFileEx or HotSwap with automatic fallback)
        int bootScheduled = 0;
        int hotSwapped = 0;

        bool killExplorer = options.ExecutionMode == ExecutionMode.HotSwapWithBootFallback && options.KillExplorerOnHotSwap;
        if (killExplorer && OperatingSystem.IsWindows())
        {
            using var current = Process.GetCurrentProcess();
            foreach (var p in Process.GetProcessesByName("explorer"))
            {
                using (p)
                {
                    try { if (p.SessionId == current.SessionId) p.Kill(); }
                    catch (InvalidOperationException) { /* 进程已退出。 */ }
                    catch (System.ComponentModel.Win32Exception) { /* 文件仍占用时转为重启替换。 */ }
                }
            }
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                for (int i = 0; i < package.GeneratedFiles.Count; i++)
                {
                    var gen = package.GeneratedFiles[i];
                    double pct = 80 + (i * 12.0 / Math.Max(1, package.GeneratedFiles.Count));
                    progress?.Report(new OperationProgress(pct, "部署字体文件", $"处理 {gen.FileName}..."));

                    string src = Path.Combine(stageDir, gen.FileName);
                    string dst = Path.Combine(AclAndCacheService.WindowsFontsDir, gen.FileName);

                    if (File.Exists(dst)) _acl.PrepareFileForReplacement(dst);
                    // Staged file ACL was already prepared & verified fail-closed in Step 3.5!

                    if (options.ExecutionMode == ExecutionMode.HotSwapWithBootFallback && TryHotMove(src, dst))
                    {
                        hotSwapped++;
                    }
                    else
                    {
                        BackupRestoreService.ScheduleBootMove(src, dst, replaceExisting: true);
                        bootScheduled++;
                    }
                }

                foreach (string rem in package.FilesToRemove)
                {
                    string cur = Path.Combine(AclAndCacheService.WindowsFontsDir, rem);
                    if (!File.Exists(cur)) continue;
                    _acl.PrepareFileForReplacement(cur);
                    string dst = Path.Combine(removedHoldingDir, rem);

                    if (options.ExecutionMode == ExecutionMode.HotSwapWithBootFallback && TryHotMove(cur, dst))
                    {
                        hotSwapped++;
                    }
                    else
                    {
                        BackupRestoreService.ScheduleBootMove(cur, dst, replaceExisting: true);
                        bootScheduled++;
                    }
                }
            }
        }
        finally
        {
            if (killExplorer && OperatingSystem.IsWindows())
            {
                try { Process.Start("explorer.exe"); } catch { /* ignore */ }
            }
        }

        snapshot.Status = bootScheduled > 0 ? "prepared-pending-reboot" : "active";
        await _backup.SaveManifestAsync(snapshot);
        string latestPath = Path.Combine(options.OutputDataRoot, "latest-deployment.txt");
        await BackupRestoreService.WriteAtomicAsync(latestPath, snapshot.Id);

        // Step 6: Clear FontCache
        if (options.ClearFontCache)
        {
            progress?.Report(new OperationProgress(95, "清理字体缓存", "正在清理 Windows FontCache 缓存文件..."));
            _acl.ClearSystemFontCache();
        }

        string summary = $"已生成 {package.GeneratedFiles.Count} 个字体文件（重启前替换 {bootScheduled} 项，热替换 {hotSwapped} 项），" +
                         $"清理斜体 {snapshot.Originals.Count(r => r.WasRemoved)} 项。" + snapshot.Note;
        progress?.Report(new OperationProgress(100, "部署完成", summary));

        return new DeploymentOutcome(
            Snapshot: snapshot,
            Package: package,
            BootScheduledCount: bootScheduled,
            HotSwappedCount: hotSwapped,
            FontLinkChainsUpdated: fontLinkUpdated,
            RebootRequired: true,
            Summary: summary);
    }

    private static bool TryHotMove(string src, string dst)
    {
        try
        {
            File.Move(src, dst, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
