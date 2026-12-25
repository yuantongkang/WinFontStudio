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
        Directory.CreateDirectory(outputDirectory);
        string instancesDir = Path.Combine(outputDirectory, "_instances");

        var enabledTargets = targets.Where(t => t.IsEnabled && !t.IsProtected).ToList();
        var activeBuildTargets = enabledTargets.Where(t => t.Action != TargetActionKind.RemoveFile).ToList();
        var removeTargets = enabledTargets.Where(t => t.Action == TargetActionKind.RemoveFile).ToList();

        // Pool of static weight files (if user loaded HarmonyOS Sans / MiSans / folder of static weights)
        var staticPool = additionalWeights.Where(w => !w.IsItalic && !w.IsVariableFont).ToList();
        if (!primarySource.IsVariableFont && !primarySource.IsItalic)
        {
            staticPool.Add(primarySource);
        }

        // Optional exact variable->static instancer via Python fontTools when no static weight pool exists
        string? pythonExe = null;
        if (primarySource.IsVariableFont && options.PreferFontToolsInstancer && staticPool.Count == 0)
        {
            progress?.Report(new OperationProgress(4, "检测引擎", "检测本机 fontTools 可变字体静态化支持..."));
            var probe = await _fontTools.ProbeAsync(ct);
            if (probe.IsAvailable)
            {
                pythonExe = probe.PythonExecutable;
                progress?.Report(new OperationProgress(8, "静态化引擎", $"已启用 fontTools {probe.VersionText} 精确多字重静态化"));
            }
            else
            {
                progress?.Report(new OperationProgress(8, "纯 C# 引擎", "未检测到 fontTools，使用纯 C# 内置 OpenType 重写引擎"));
            }
        }
        else if (staticPool.Count > 1)
        {
            progress?.Report(new OperationProgress(8, "多字重原生匹配", $"检测到 {staticPool.Count} 个原生静态字重，将按目标字重精确匹配"));
        }

        var weightFontCache = new Dictionary<int, SfntFont>();
        bool usedFontTools = false;

        async Task<SfntFont> ResolveWeightFontAsync(int weight, string? customSourcePath)
        {
            if (!string.IsNullOrWhiteSpace(customSourcePath) && File.Exists(customSourcePath))
            {
                return SfntFont.LoadFromFile(customSourcePath);
            }

            if (weightFontCache.TryGetValue(weight, out var cached))
            {
                return cached.Clone();
            }

            // 1) Native multi-weight static pool (e.g. HarmonyOS Sans SC / MiSans static weights)
            if (staticPool.Count > 0)
            {
                var best = staticPool.OrderBy(f => Math.Abs(f.WeightClass - weight)).First();
                var loaded = SfntFont.LoadFromFile(best.FilePath);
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
            }

            // 3) Pure-C# direct clone fallback
            var baseFont = SfntFont.LoadFromFile(primarySource.FilePath);
            weightFontCache[weight] = baseFont;
            return baseFont.Clone();
        }

        if (primarySource.IsVariableFont && pythonExe != null && staticPool.Count == 0)
        {
            var neededWeights = activeBuildTargets
                .Where(t => t.Action is TargetActionKind.ReplaceSingle or TargetActionKind.ReplaceTtc)
                .SelectMany(t => t.Faces.Select(f => f.EffectiveInstanceWeight))
                .Distinct()
                .OrderBy(w => w)
                .ToList();

            for (int i = 0; i < neededWeights.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                int w = neededWeights[i];
                progress?.Report(new OperationProgress(10 + (i * 20.0 / Math.Max(1, neededWeights.Count)), "生成静态字重", $"正在实例化 wght={w}..."));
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

            string outPath = Path.Combine(outputDirectory, target.FileName);

            switch (target.Action)
            {
                case TargetActionKind.ReplaceSingle:
                {
                    var spec = target.Faces[0];
                    var sfnt = await ResolveWeightFontAsync(spec.EffectiveInstanceWeight, target.CustomSourceFilePath);
                    sfnt.ApplyFaceSpec(spec, keepVariableTables: false);
                    sfnt.SaveToFile(outPath);
                    SfntFont.ValidateFontFile(outPath);
                    generatedFiles.Add(MakeRecord(target.FileName, "single", outPath, isAdded: false, target.RegistryValueName));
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
                    TtcBuilder.BuildToFile(faces, outPath);
                    SfntFont.ValidateFontFile(outPath);
                    generatedFiles.Add(MakeRecord(target.FileName, "ttc", outPath, isAdded: false, target.RegistryValueName));
                    break;
                }

                case TargetActionKind.ReplaceVariable:
                case TargetActionKind.AddVariable:
                {
                    var spec = target.Faces[0];
                    var sfnt = SfntFont.LoadFromFile(target.CustomSourceFilePath ?? primarySource.FilePath);
                    sfnt.ApplyFaceSpec(spec, keepVariableTables: sfnt.IsVariable);
                    sfnt.SaveToFile(outPath);
                    SfntFont.ValidateFontFile(outPath);
                    bool isAdded = target.Action == TargetActionKind.AddVariable;
                    generatedFiles.Add(MakeRecord(target.FileName, "variable", outPath, isAdded, target.RegistryValueName));
                    if (isAdded && !string.IsNullOrWhiteSpace(target.RegistryValueName))
                    {
                        regAdd[target.RegistryValueName] = target.FileName;
                    }
                    break;
                }
            }
        }

        // Register unmodified primary source font so apps & FontLink can reference it directly
        string sanitizedFileName = MakeSafeFontFileName(primarySource.FamilyName, Path.GetExtension(primarySource.FilePath));
        string primaryOutPath = Path.Combine(outputDirectory, sanitizedFileName);
        File.Copy(primarySource.FilePath, primaryOutPath, overwrite: true);
        string primaryRegName = $"{primarySource.FamilyName} (TrueType)";
        generatedFiles.Add(MakeRecord(sanitizedFileName, "original-primary", primaryOutPath, isAdded: true, primaryRegName));
        regAdd[primaryRegName] = sanitizedFileName;

        options.PrimaryFontDisplayName = primarySource.FamilyName;
        options.PrimaryFontInstalledFileName = sanitizedFileName;

        var filesToRemove = removeTargets.Select(t => t.FileName).ToList();
        var regRemove = removeTargets
            .Where(t => !string.IsNullOrWhiteSpace(t.RegistryValueName))
            .Select(t => t.RegistryValueName!)
            .ToList();

        try
        {
            if (Directory.Exists(instancesDir)) Directory.Delete(instancesDir, true);
        }
        catch { /* ignore */ }

        var result = new GeneratedPackageResult
        {
            OutputDirectory = outputDirectory,
            ManifestPath = Path.Combine(outputDirectory, "package-manifest.json"),
            UsedFontToolsStaticInstancer = usedFontTools,
            GeneratedFiles = generatedFiles,
            FilesToRemove = filesToRemove,
            RegistryValuesToRemove = regRemove,
            RegistryValuesToAdd = regAdd
        };

        var json = JsonSerializer.Serialize(result, WinFontStudioJsonContext.Default.GeneratedPackageResult);
        await File.WriteAllTextAsync(result.ManifestPath, json, ct);

        // Also emit a WinRE-Apply.cmd script inside the generated font pack for Advanced Startup / Recovery CMD deployment
        const string winreApply = """
            @echo off
            setlocal EnableDelayedExpansion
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
            xcopy "%SRC%*.ttf" "%WIN_DRIVE%\Windows\Fonts\" /Y /H /R
            xcopy "%SRC%*.ttc" "%WIN_DRIVE%\Windows\Fonts\" /Y /H /R
            icacls "%WIN_DRIVE%\Windows\Fonts\*.tt*" /grant "*S-1-5-18:(F)" "*S-1-5-32-544:(F)" "*S-1-5-32-545:(RX)" "*S-1-5-19:(RX)" "*S-1-15-2-1:(RX)" "*S-1-15-2-2:(RX)"
            del /F /Q "%WIN_DRIVE%\Windows\System32\FNTCACHE.DAT" 2>nul
            del /F /Q "%WIN_DRIVE%\Windows\ServiceProfiles\LocalService\AppData\Local\FontCache\*.*" 2>nul
            echo.
            echo [OK] Fonts applied offline. Reboot into Windows 11 now.
            pause
            """;
        await File.WriteAllTextAsync(
            Path.Combine(outputDirectory, "WinRE-Apply.cmd"),
            winreApply.Replace("\n", "\r\n"),
            System.Text.Encoding.ASCII,
            ct);

        progress?.Report(new OperationProgress(100, "打包完成", $"已生成 {generatedFiles.Count} 个字体文件（含 {filesToRemove.Count} 个斜体清理项及 WinRE-Apply.cmd）"));
        return result;
    }

    private static GeneratedFileRecord MakeRecord(string fileName, string kind, string fullPath, bool isAdded, string? regValueName) => new()
    {
        FileName = fileName,
        Kind = kind,
        Sha256 = BigEndianIO.Sha256FileHex(fullPath),
        Size = new FileInfo(fullPath).Length,
        IsAddedFile = isAdded,
        RegistryValueName = regValueName
    };

    public static string MakeSafeFontFileName(string familyName, string ext)
    {
        string clean = new string(familyName.Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrWhiteSpace(clean)) clean = "CustomSystemFont";
        string suffix = string.IsNullOrWhiteSpace(ext) ? ".ttf" : ext.ToLowerInvariant();
        return $"{clean}{suffix}";
    }
}
