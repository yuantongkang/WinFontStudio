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
        string baselineDir = Path.Combine(GetBackupsRoot(dataRoot), GoldenBaselineId);
        string manifestPath = Path.Combine(baselineDir, "manifest.json");

        if (File.Exists(manifestPath))
        {
            var existing = JsonSerializer.Deserialize(await File.ReadAllTextAsync(manifestPath, ct), WinFontStudioJsonContext.Default.BackupManifest);
            if (existing != null) return existing;
        }

        progress?.Report(new OperationProgress(10, "建立出厂基线", "首次运行：正在备份系统原始微软字体（锁定保护，永不覆盖）..."));

        var catalog = SystemFontCatalog.CreateDefaultCatalog();
        var targetFiles = catalog
            .Where(t => !t.IsProtected && t.Action != TargetActionKind.AddVariable && t.Action != TargetActionKind.AddOriginalSource)
            .Select(t => t.FileName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return await CreateSnapshotInternalAsync(
            dataRoot: dataRoot,
            snapshotId: GoldenBaselineId,
            isGoldenBaseline: true,
            sourceFontName: "Windows 原始出厂系统字体（基线）",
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
        string safeName = FontPackageGenerator.MakeSafeFontFileName(newFont.FamilyName, "");
        string id = $"{DateTime.Now:yyyyMMdd-HHmmss}-{safeName}";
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
        string snapshotDir = Path.Combine(GetBackupsRoot(dataRoot), snapshotId);
        string fontsBackupDir = Path.Combine(snapshotDir, "fonts");
        string regBackupDir = Path.Combine(snapshotDir, "reg");
        Directory.CreateDirectory(fontsBackupDir);
        Directory.CreateDirectory(regBackupDir);

        var removedSet = new HashSet<string>(removedFiles, StringComparer.OrdinalIgnoreCase);
        var allNames = filesToBackup.Concat(removedSet).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var records = new List<BackupFileRecord>();
        for (int i = 0; i < allNames.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            string name = allNames[i];
            string src = Path.Combine(AclAndCacheService.WindowsFontsDir, name);
            if (!File.Exists(src)) continue;

            string dst = Path.Combine(fontsBackupDir, name);
            File.Copy(src, dst, overwrite: true);
            string origHash = BigEndianIO.Sha256FileHex(src);
            string bakHash = BigEndianIO.Sha256FileHex(dst);
            if (!string.Equals(origHash, bakHash, StringComparison.OrdinalIgnoreCase))
                throw new IOException($"备份校验失败：{name} SHA-256 不一致。");

            records.Add(new BackupFileRecord
            {
                FileName = name,
                OriginalSha256 = origHash,
                OriginalSize = new FileInfo(dst).Length,
                BackupFilePath = dst,
                WasRemoved = removedSet.Contains(name)
            });
        }

        progress?.Report(new OperationProgress(25, "导出注册表", "正在导出 Fonts / FontSubstitutes / FontLink / WindowMetrics 注册表分支..."));
        var regFiles = _registry.ExportAllFontRegistryBackups(regBackupDir);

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
            BackupDirectory = snapshotDir,
            Originals = records,
            RegistryBackupFiles = regFiles
        };

        await SaveManifestAsync(manifest, ct);
        await WriteEmergencyRestoreScriptAsync(snapshotDir, ct);
        return manifest;
    }

    public async Task SaveManifestAsync(BackupManifest manifest, CancellationToken ct = default)
    {
        Directory.CreateDirectory(manifest.BackupDirectory);
        string path = Path.Combine(manifest.BackupDirectory, "manifest.json");
        string json = JsonSerializer.Serialize(manifest, WinFontStudioJsonContext.Default.BackupManifest);
        await File.WriteAllTextAsync(path, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), ct);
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
                if (m != null)
                {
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

    public BackupIntegrityReport VerifyBackupIntegrity(BackupManifest manifest)
    {
        var issues = new List<string>();
        int verified = 0;

        foreach (var rec in manifest.Originals)
        {
            string filePath = File.Exists(rec.BackupFilePath)
                ? rec.BackupFilePath
                : Path.Combine(manifest.BackupDirectory, "fonts", rec.FileName);

            if (!File.Exists(filePath))
            {
                issues.Add($"缺失备份文件：{rec.FileName}");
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

        string regDir = Path.Combine(manifest.BackupDirectory, "reg");
        int regCount = Directory.Exists(regDir) ? Directory.GetFiles(regDir, "*.reg").Length : 0;
        if (regCount == 0)
        {
            issues.Add("未找到注册表 .reg 备份文件");
        }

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
    /// Schedules a complete, atomic boot-time restore from a backup snapshot (or Golden Baseline):
    /// 1) Verifies backup integrity
    /// 2) Restores all exported registry branches (.reg) and removes added font values
    /// 3) Copies backup files into a staging folder (keeping the backup untouched!) and schedules MoveFileEx to C:\Windows\Fonts
    /// 4) Schedules removal of added font files (e.g. SegUIVarText.ttf / OPPOSans40.ttf)
    /// 5) Clears FontCache so Windows boots cleanly into restored fonts
    /// </summary>
    public async Task ScheduleRestoreAsync(
        BackupManifest manifest,
        string dataRoot,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        progress?.Report(new OperationProgress(5, "校验备份", "正在核验备份文件 SHA-256 完整性..."));
        var integrity = VerifyBackupIntegrity(manifest);
        if (!integrity.IsHealthy)
        {
            throw new InvalidOperationException("备份完整性校验未通过，中止还原：\n" + string.Join("\n", integrity.Issues.Take(10)));
        }

        string restoreStage = Path.Combine(dataRoot, "RestoreStage", $"{DateTime.Now:yyyyMMdd-HHmmss}");
        string removedAddedDir = Path.Combine(dataRoot, "RestoreRemovedAdded", $"{DateTime.Now:yyyyMMdd-HHmmss}");
        Directory.CreateDirectory(restoreStage);
        Directory.CreateDirectory(removedAddedDir);

        // 1. Collect all added font files & added registry values across all snapshots so Golden Baseline cleans everything!
        var allSnapshots = ListBackups(dataRoot);
        var addedFiles = allSnapshots
            .SelectMany(s => s.Generated.Where(g => g.IsAddedFile).Select(g => g.FileName))
            .Concat(manifest.Generated.Where(g => g.IsAddedFile).Select(g => g.FileName))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var addedRegNames = allSnapshots
            .SelectMany(s => s.AddedRegistryValues.Keys)
            .Concat(manifest.AddedRegistryValues.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        progress?.Report(new OperationProgress(25, "还原注册表", "正在恢复 Fonts / FontSubstitutes / FontLink / WindowMetrics 注册表..."));
        _registry.RemoveAddedFontsRegistryValues(addedRegNames, addedFiles);

        string regDir = Path.Combine(manifest.BackupDirectory, "reg");
        if (Directory.Exists(regDir))
        {
            foreach (string regFile in Directory.GetFiles(regDir, "*.reg"))
            {
                ct.ThrowIfCancellationRequested();
                _registry.ImportRegistryBackupFile(regFile);
            }
        }

        // 2. Schedule removal of added font files
        if (OperatingSystem.IsWindows())
        {
            foreach (string added in addedFiles)
            {
                string current = Path.Combine(AclAndCacheService.WindowsFontsDir, added);
                if (!File.Exists(current)) continue;
                _acl.PrepareFileForReplacement(current);
                string dst = Path.Combine(removedAddedDir, added);
                ScheduleBootMove(current, dst, replaceExisting: true);
            }
        }

        // 3. Copy originals into staging (never consume/destroy the backup!) and schedule MoveFileEx
        for (int i = 0; i < manifest.Originals.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var rec = manifest.Originals[i];
            double pct = 35 + (i * 50.0 / Math.Max(1, manifest.Originals.Count));
            progress?.Report(new OperationProgress(pct, "调度文件还原", $"准备还原 {rec.FileName}"));

            string bakSrc = File.Exists(rec.BackupFilePath)
                ? rec.BackupFilePath
                : Path.Combine(manifest.BackupDirectory, "fonts", rec.FileName);
            string staged = Path.Combine(restoreStage, rec.FileName);
            File.Copy(bakSrc, staged, overwrite: true);

            if (OperatingSystem.IsWindows())
            {
                string dst = Path.Combine(AclAndCacheService.WindowsFontsDir, rec.FileName);
                if (File.Exists(dst)) _acl.PrepareFileForReplacement(dst);
                _acl.PrepareStagedFontForBootMove(staged);
                ScheduleBootMove(staged, dst, replaceExisting: true);
            }
        }

        progress?.Report(new OperationProgress(90, "清理缓存", "正在清理系统字体缓存..."));
        _acl.ClearSystemFontCache();
        WindowsInterop.BroadcastSettingsChanged();

        manifest.Status = "restore-scheduled";
        await SaveManifestAsync(manifest, ct);

        progress?.Report(new OperationProgress(100, "还原已就绪", $"已调度 {manifest.Originals.Count} 个原版字体与注册表还原，请重启电脑完成恢复。"));
    }

    public void DeleteBackup(BackupManifest manifest)
    {
        if (manifest.IsGoldenBaseline)
            throw new InvalidOperationException("系统初始出厂基线备份已受锁定保护，禁止删除。");

        if (Directory.Exists(manifest.BackupDirectory))
        {
            Directory.Delete(manifest.BackupDirectory, recursive: true);
        }
    }

    public async Task ExportBackupToZipAsync(BackupManifest manifest, string zipOutputPath, CancellationToken ct = default)
    {
        await Task.Run(() =>
        {
            if (File.Exists(zipOutputPath)) File.Delete(zipOutputPath);
            ZipFile.CreateFromDirectory(manifest.BackupDirectory, zipOutputPath, CompressionLevel.Optimal, includeBaseDirectory: false);
        }, ct);
    }

    public async Task<BackupManifest> ImportBackupFromZipAsync(string zipPath, string dataRoot, CancellationToken ct = default)
    {
        string importId = $"imported-{DateTime.Now:yyyyMMdd-HHmmss}";
        string dstDir = Path.Combine(GetBackupsRoot(dataRoot), importId);
        Directory.CreateDirectory(dstDir);

        await Task.Run(() => ZipFile.ExtractToDirectory(zipPath, dstDir, overwriteFiles: true), ct);

        string mfPath = Path.Combine(dstDir, "manifest.json");
        if (!File.Exists(mfPath))
        {
            Directory.Delete(dstDir, true);
            throw new InvalidDataException("导入的 ZIP 压缩包不是有效的 WinFontStudio 备份（缺少 manifest.json）。");
        }

        var manifest = JsonSerializer.Deserialize(await File.ReadAllTextAsync(mfPath, ct), WinFontStudioJsonContext.Default.BackupManifest)
            ?? throw new InvalidDataException("无法解析备份清单 manifest.json。");

        manifest.Id = importId;
        manifest.IsGoldenBaseline = false;
        manifest.BackupDirectory = dstDir;
        foreach (var rec in manifest.Originals)
        {
            rec.BackupFilePath = Path.Combine(dstDir, "fonts", rec.FileName);
        }
        await SaveManifestAsync(manifest, ct);
        return manifest;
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
            $FontsDir = 'C:\Windows\Fonts'
            $Stage = Join-Path $Here 'emergency-stage'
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

            Write-Host "[1/3] Restoring registry backups..."
            Get-ChildItem -LiteralPath $RegBackup -Filter '*.reg' | ForEach-Object {
                & reg.exe import $_.FullName | Out-Null
                Write-Host "  Imported $($_.Name)"
            }

            Write-Host "[2/3] Scheduling boot-time font file restore..."
            Get-ChildItem -LiteralPath $FontsBackup -File | ForEach-Object {
                $dst = Join-Path $FontsDir $_.Name
                $staged = Join-Path $Stage $_.Name
                Copy-Item -LiteralPath $_.FullName -Destination $staged -Force
                if (Test-Path -LiteralPath $dst) {
                    & takeown.exe /f $dst /a | Out-Null
                    & icacls.exe $dst /grant '*S-1-5-18:(F)' '*S-1-5-32-544:(F)' | Out-Null
                }
                & takeown.exe /f $staged /a | Out-Null
                & icacls.exe $staged /grant '*S-1-5-18:(F)' '*S-1-5-32-544:(F)' '*S-1-5-32-545:(RX)' '*S-1-5-19:(RX)' '*S-1-15-2-1:(RX)' '*S-1-15-2-2:(RX)' | Out-Null
                [void][WfsEmergencyMove]::MoveFileEx($staged, $dst, 5)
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
            setlocal EnableDelayedExpansion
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
            xcopy "%SRC%\*.*" "%WIN_DRIVE%\Windows\Fonts\" /Y /H /R
            del /F /Q "%WIN_DRIVE%\Windows\Fonts\SegUIVarSmall.ttf" "%WIN_DRIVE%\Windows\Fonts\SegUIVarText.ttf" "%WIN_DRIVE%\Windows\Fonts\SegUIVarDisplay.ttf" 2>nul
            icacls "%WIN_DRIVE%\Windows\Fonts\*.tt*" /grant "*S-1-5-18:(F)" "*S-1-5-32-544:(F)" "*S-1-5-32-545:(RX)" "*S-1-5-19:(RX)" "*S-1-15-2-1:(RX)" "*S-1-15-2-2:(RX)"
            del /F /Q "%WIN_DRIVE%\Windows\System32\FNTCACHE.DAT" 2>nul
            del /F /Q "%WIN_DRIVE%\Windows\ServiceProfiles\LocalService\AppData\Local\FontCache\*.*" 2>nul
            echo.
            echo [OK] Restore completed. You may close Command Prompt and reboot Windows.
            pause
            """;
        string winrePath = Path.Combine(snapshotDir, "WinRE-Restore.cmd");
        await File.WriteAllTextAsync(winrePath, winreCmd.Replace("\n", "\r\n"), Encoding.ASCII, ct);
    }
}
