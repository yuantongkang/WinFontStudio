using System.Text.Json;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed class GeneratedPackageResult
{
    public string OutputDirectory { get; init; } = string.Empty;
    public string ManifestPath { get; init; } = string.Empty;
    public bool UsedFontToolsStaticInstancer { get; init; }
    public List<GeneratedFileRecord> GeneratedFiles { get; init; } = new();
    public List<string> FilesToRemove { get; init; } = new();
    public List<string> RegistryValuesToRemove { get; init; } = new();
    public Dictionary<string, string> RegistryValuesToAdd { get; init; } = new();
}

/// <summary>
/// Generates a complete Windows replacement font package from a source font (or multi-weight family).
/// Works 100% natively in pure C#, automatically maps multi-weight static folders (like HarmonyOS Sans / MiSans),
/// and optionally uses local Python+fontTools for exact VF->static weight instancing when given a single VF.
/// </summary>
public sealed class FontPackageGenerator
{
    private readonly FontToolsBridge _fontTools = new();

    public async Task<GeneratedPackageResult> GeneratePackageAsync(
        SourceFontInfo primarySource,
        IReadOnlyList<SourceFontInfo> additionalWeights,
        IReadOnlyList<FontTargetEntry> targets,
        ReplacementOptions options,
        string outputDirectory,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var enabledTargets = targets.Where(t => t.IsEnabled && !t.IsProtected).Select(t => t.Copy()).ToList();
        if (enabledTargets.Count == 0) throw new InvalidOperationException("请先在系统字体清单中选择要处理的字体。");
        string sanitizedFileName = FontFiles.PrimaryName(primarySource);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { sanitizedFileName };
        foreach (var target in enabledTargets)
        {
            if (!names.Add(FontFiles.RequireName(target.FileName)))
                throw new InvalidDataException($"替换包文件名冲突：{target.FileName}");
            bool valid = target.Action switch
            {
                TargetActionKind.RemoveFile => true,
                TargetActionKind.ReplaceTtc => target.Faces.Count > 0,
                TargetActionKind.ReplaceSingle or TargetActionKind.ReplaceVariable or TargetActionKind.AddVariable => target.Faces.Count == 1,
                _ => false
            };
            if (!valid) throw new InvalidDataException($"{target.FileName} 的字面数量或替换方式不正确。");
            if (string.IsNullOrWhiteSpace(target.CustomSourceFilePath)) target.CustomSourceFilePath = null;
            else if (!File.Exists(target.CustomSourceFilePath))
                throw new FileNotFoundException($"{target.FileName} 指定的字体已不存在。", target.CustomSourceFilePath);
        }
        var destination = new DirectoryInfo(outputDirectory);
        if (destination.Parent == null || destination.Exists && destination.EnumerateFileSystemInfos().Any())
            throw new IOException("导出目录已有内容，请选择空目录。");
        using var work = new WorkingDirectory(destination.Parent.FullName);
        var result = await BuildAsync(primarySource, additionalWeights, enabledTargets, options, work.DirectoryPath,
            outputDirectory, sanitizedFileName, progress, ct);
        ct.ThrowIfCancellationRequested();
        work.Publish(destination.FullName);
        options.PrimaryFontDisplayName = primarySource.FamilyName;
        options.PrimaryFontInstalledFileName = sanitizedFileName;
        progress?.Report(new OperationProgress(100, "打包完成", $"已生成 {result.GeneratedFiles.Count} 个字体和 WinRE-Apply.cmd。"));
        return result;
    }

    private async Task<GeneratedPackageResult> BuildAsync(SourceFontInfo primarySource,
        IReadOnlyList<SourceFontInfo> additionalWeights, List<FontTargetEntry> enabledTargets, ReplacementOptions options,
        string outputDirectory, string finalDirectory, string sanitizedFileName, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        string instancesDir = Path.Combine(outputDirectory, "_instances");
        var activeBuildTargets = enabledTargets.Where(t => t.Action != TargetActionKind.RemoveFile).ToList();
        var removeTargets = enabledTargets.Where(t => t.Action == TargetActionKind.RemoveFile).ToList();

        // Pool of static weight files (if user loaded HarmonyOS Sans / MiSans / folder of static weights)
        var staticPool = new List<SourceFontInfo>();
        if (!primarySource.IsVariableFont && !primarySource.IsItalic)
        {
            staticPool.Add(primarySource);
        }
        staticPool.AddRange(additionalWeights.Where(w => !w.IsItalic && !w.IsVariableFont &&
            string.Equals(w.FamilyName, primarySource.FamilyName, StringComparison.OrdinalIgnoreCase)));
        var expected = staticPool.Append(primarySource).DistinctBy(s => Path.GetFullPath(s.FilePath))
            .ToDictionary(s => Path.GetFullPath(s.FilePath), s => s.Sha256);

        // Optional exact variable->static instancer via Python fontTools when no static weight pool exists
        string? pythonExe = null;
        if (primarySource.IsVariableFont && options.PreferFontToolsInstancer && staticPool.Count == 0)
        {
            progress?.Report(new OperationProgress(4, "准备字体", "正在检测 fontTools…"));
            var probe = await _fontTools.ProbeAsync(ct);
            if (probe.IsAvailable)
            {
                pythonExe = probe.PythonExecutable;
                progress?.Report(new OperationProgress(8, "生成静态字重", $"使用 fontTools {probe.VersionText} 生成静态字重"));
            }
            else
            {
                progress?.Report(new OperationProgress(8, "生成字体", "未检测到 fontTools，使用内置方式处理"));
            }
        }
        else if (staticPool.Count > 1)
        {
            progress?.Report(new OperationProgress(8, "匹配字重", $"找到 {staticPool.Count} 个原生字重，将按目标字重匹配"));
        }

        var weightFontCache = new Dictionary<int, SfntFont>();
        var sources = new Dictionary<string, SfntFont>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        SfntFont Source(string path)
        {
            path = Path.GetFullPath(path);
            if (sources.TryGetValue(path, out var font)) return font;
            byte[] data = File.ReadAllBytes(path);
            if (expected.TryGetValue(path, out var sha) && sha.Length > 0 && !sha.Equals(BigEndianIO.Sha256Hex(data), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"字体 {Path.GetFileName(path)} 在加载后发生变化，请重新选择字体。");
            sources[path] = font = SfntFont.LoadFromBytes(data);
            return font;
        }
        bool usedFontTools = false;

        async Task<SfntFont> ResolveWeightFontAsync(int weight, string? customSourcePath)
        {
            if (!string.IsNullOrWhiteSpace(customSourcePath))
            {
                return Source(customSourcePath).Clone();
            }

            if (weightFontCache.TryGetValue(weight, out var cached))
            {
                return cached.Clone();
            }

            // 1) Native multi-weight static pool (e.g. HarmonyOS Sans SC / MiSans static weights)
            if (staticPool.Count > 0)
            {
                var best = staticPool.MinBy(f => Math.Abs(f.WeightClass - weight))!;
                var loaded = Source(best.FilePath);
                weightFontCache[weight] = loaded;
                return loaded.Clone();
            }

            // 2) Single Variable Font + local python fontTools
            if (primarySource.IsVariableFont && pythonExe != null)
            {
                string instPath = Path.Combine(instancesDir, $"static_wght_{weight}.ttf");
                string? created = await _fontTools.TryInstantiateStaticWeightAsync(pythonExe, primarySource.FilePath, weight, instPath, ct);
                if (created != null)
                {
                    usedFontTools = true;
                    var loaded = SfntFont.LoadFromFile(created);
                    weightFontCache[weight] = loaded;
                    return loaded.Clone();
                }
                progress?.Report(new(28, "生成静态字重", $"无法生成字重 {weight}，改用默认字形。"));
            }

            // 3) Pure-C# direct clone fallback
            var baseFont = Source(primarySource.FilePath);
            weightFontCache[weight] = baseFont;
            return baseFont.Clone();
        }

        if (primarySource.IsVariableFont && pythonExe != null && staticPool.Count == 0)
        {
            var neededWeights = activeBuildTargets
                .Where(t => string.IsNullOrWhiteSpace(t.CustomSourceFilePath))
                .Where(t => t.Action is TargetActionKind.ReplaceSingle or TargetActionKind.ReplaceTtc)
                .SelectMany(t => t.Faces.Select(f => f.EffectiveInstanceWeight))
                .Distinct()
                .OrderBy(w => w)
                .ToList();

            for (int i = 0; i < neededWeights.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                int w = neededWeights[i];
                progress?.Report(new OperationProgress(10 + (i * 20.0 / Math.Max(1, neededWeights.Count)), "生成静态字重", $"字重 {w}"));
                await ResolveWeightFontAsync(w, null);
            }
        }

        var generatedFiles = new List<GeneratedFileRecord>();
        var regAdd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < activeBuildTargets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var target = activeBuildTargets[i];
            double pct = 30 + (i * 62.0 / Math.Max(1, activeBuildTargets.Count));
            progress?.Report(new OperationProgress(pct, "生成替换字体", $"正在生成 {target.FileName} ({target.DisplayTitle})"));

            void WriteFace(byte[] bytes, string kind, bool added = false)
            {
                SfntFont.Validate(bytes, target.FileName);
                string path = Path.Combine(outputDirectory, target.FileName);
                File.WriteAllBytes(path, bytes);
                generatedFiles.Add(new GeneratedFileRecord
                {
                    FileName = target.FileName, Kind = kind, Size = bytes.Length,
                    Sha256 = BigEndianIO.Sha256Hex(bytes), IsAddedFile = added, RegistryValueName = target.RegistryValueName
                });
            }

            switch (target.Action)
            {
                case TargetActionKind.ReplaceSingle:
                {
                    var spec = target.Faces[0];
                    var sfnt = await ResolveWeightFontAsync(spec.EffectiveInstanceWeight, target.CustomSourceFilePath);
                    sfnt.ApplyFaceSpec(spec, keepVariableTables: false);
                    WriteFace(sfnt.ToBytes(), "single");
                    break;
                }

                case TargetActionKind.ReplaceTtc:
                {
                    var faces = new List<SfntFont>(target.Faces.Count);
                    foreach (var spec in target.Faces)
                    {
                        var sfnt = await ResolveWeightFontAsync(spec.EffectiveInstanceWeight, target.CustomSourceFilePath);
                        sfnt.ApplyFaceSpec(spec, keepVariableTables: false);
                        faces.Add(sfnt);
                    }
                    WriteFace(TtcBuilder.Build(faces), "ttc");
                    break;
                }

                case TargetActionKind.ReplaceVariable:
                case TargetActionKind.AddVariable:
                {
                    var spec = target.Faces[0];
                    var sfnt = Source(target.CustomSourceFilePath ?? primarySource.FilePath).Clone();
                    sfnt.ApplyFaceSpec(spec, keepVariableTables: sfnt.IsVariable);
                    bool isAdded = target.Action == TargetActionKind.AddVariable;
                    WriteFace(sfnt.ToBytes(), "variable", isAdded);
                    if (isAdded && !string.IsNullOrWhiteSpace(target.RegistryValueName))
                    {
                        regAdd[target.RegistryValueName] = target.FileName;
                    }
                    break;
                }
            }
        }

        // Register unmodified primary source font so apps & FontLink can reference it directly
        ct.ThrowIfCancellationRequested();
        string primaryOutPath = Path.Combine(outputDirectory, sanitizedFileName);
        File.Copy(primarySource.FilePath, primaryOutPath, overwrite: true);
        string primaryRegName = $"{primarySource.FamilyName} (TrueType)";
        string hash = BigEndianIO.Sha256FileHex(primaryOutPath);
        if (primarySource.Sha256.Length > 0 && !string.Equals(primarySource.Sha256, hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("源字体在加载后发生变化，请重新选择字体。");
        generatedFiles.Add(new GeneratedFileRecord
        {
            FileName = sanitizedFileName, Kind = "original-primary", Sha256 = hash, Size = new FileInfo(primaryOutPath).Length,
            IsAddedFile = true, RegistryValueName = primaryRegName
        });
        regAdd[primaryRegName] = sanitizedFileName;

        if (Directory.Exists(instancesDir)) Directory.Delete(instancesDir, recursive: true);

        var filesToRemove = removeTargets.Select(t => t.FileName).ToList();
        var regRemove = removeTargets
            .Where(t => !string.IsNullOrWhiteSpace(t.RegistryValueName))
            .Select(t => t.RegistryValueName!)
            .ToList();

        var result = new GeneratedPackageResult
        {
            OutputDirectory = finalDirectory,
            ManifestPath = Path.Combine(finalDirectory, "package-manifest.json"),
            UsedFontToolsStaticInstancer = usedFontTools,
            GeneratedFiles = generatedFiles,
            FilesToRemove = filesToRemove,
            RegistryValuesToRemove = regRemove,
            RegistryValuesToAdd = regAdd
        };

        var json = JsonSerializer.Serialize(result, WinFontStudioJsonContext.Default.GeneratedPackageResult);
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "package-manifest.json"), json, ct);

        // Also emit a WinRE-Apply.cmd script inside the generated font pack for Advanced Startup / Recovery CMD deployment
        const string winreApply = """
            @echo off
            setlocal DisableDelayedExpansion
            echo ============================================================
            echo  WinFont Studio - WinRE / Safe Mode Offline Font Apply
            echo ============================================================
            set "SRC=%~dp0"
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
            set "COPIED="
            for %%F in ("%SRC%*.ttf" "%SRC%*.ttc" "%SRC%*.otf") do if exist "%%~fF" (
                xcopy "%%~fF" "%WIN_DRIVE%\Windows\Fonts\" /Y /H /R
                if errorlevel 1 exit /b 1
                icacls "%WIN_DRIVE%\Windows\Fonts\%%~nxF" /grant "*S-1-5-18:(F)" "*S-1-5-32-544:(F)" "*S-1-5-32-545:(RX)" "*S-1-5-19:(RX)" "*S-1-15-2-1:(RX)" "*S-1-15-2-2:(RX)"
                if errorlevel 1 exit /b 1
                set "COPIED=1"
            )
            if not defined COPIED exit /b 1
            del /F /Q "%WIN_DRIVE%\Windows\System32\FNTCACHE.DAT" 2>nul
            del /F /Q "%WIN_DRIVE%\Windows\ServiceProfiles\LocalService\AppData\Local\FontCache\*.*" 2>nul
            echo.
            echo [OK] Fonts applied offline. Reboot into Windows 11 now.
            pause
            """;
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "WinRE-Apply.cmd"),
            winreApply.ReplaceLineEndings("\r\n"),
            System.Text.Encoding.ASCII,
            ct);

        return result;
    }

    public static string MakeSafeFontFileName(string familyName, string ext)
    {
        string clean = new string(familyName.Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrWhiteSpace(clean)) clean = "CustomSystemFont";
        string suffix = string.IsNullOrWhiteSpace(ext) ? ".ttf" : ext.ToLowerInvariant();
        return $"{clean}{suffix}";
    }
}
