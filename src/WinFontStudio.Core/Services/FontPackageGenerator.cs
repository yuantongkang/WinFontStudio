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
    public List<string> SkippedMissingOriginals { get; init; } = new();
    public List<string> FilesToRemove { get; init; } = new();
    public List<string> RegistryValuesToRemove { get; init; } = new();
    public Dictionary<string, string> RegistryValuesToAdd { get; init; } = new();

    public string DescribeSkippedOriginals() => SkippedMissingOriginals.Count == 0 ? string.Empty
        : $"找不到原件，已跳过 {SkippedMissingOriginals.Count} 项：{string.Join("、", SkippedMissingOriginals)}。";
}

/// <summary>
/// Generates a complete Windows replacement font package from a source font (or multi-weight family).
/// Works 100% natively in pure C#, automatically maps multi-weight static folders (like HarmonyOS Sans / MiSans),
/// and optionally uses local Python+fontTools for exact VF->static weight instancing when given a single VF.
/// </summary>
public sealed class FontPackageGenerator
{
    private readonly FontToolsBridge _fontTools = new();
    private readonly string? systemDirectory;

    public FontPackageGenerator() : this(OperatingSystem.IsWindows() ? AclAndCacheService.WindowsFontsDir : null) { }

    internal FontPackageGenerator(string? systemDirectory) => this.systemDirectory = systemDirectory;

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
        string? primaryFileName = options.RequiresPrimaryInstallation ? FontFiles.PrimaryName(primarySource) : null;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (primaryFileName != null) names.Add(primaryFileName);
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
            outputDirectory, primaryFileName, progress, ct);
        ct.ThrowIfCancellationRequested();
        work.Publish(destination.FullName);
        options.PrimaryFontDisplayName = primarySource.FamilyName;
        options.PrimaryFontInstalledFileName = primaryFileName ?? string.Empty;
        progress?.Report(new OperationProgress(100, "打包完成", $"已生成 {result.GeneratedFiles.Count} 个字体和 WinRE-Apply.cmd。"));
        return result;
    }

    private async Task<GeneratedPackageResult> BuildAsync(SourceFontInfo primarySource,
        IReadOnlyList<SourceFontInfo> additionalWeights, List<FontTargetEntry> enabledTargets, ReplacementOptions options,
        string outputDirectory, string finalDirectory, string? primaryFileName, IProgress<OperationProgress>? progress, CancellationToken ct)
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
        staticPool.AddRange(additionalWeights.Where(w => !w.IsItalic && !w.IsVariableFont && primarySource.MatchesFamily(w)));
        var defaultWeight = primarySource.Axes.FirstOrDefault(axis => axis.Tag == "wght")?.DefaultValue;
        var expected = staticPool.Append(primarySource).DistinctBy(s => Path.GetFullPath(s.FilePath))
            .ToDictionary(s => Path.GetFullPath(s.FilePath), s => s.Sha256);

        // Optional exact variable->static instancer via Python fontTools when no static weight pool exists
        string? pythonExe = null;
        if (defaultWeight.HasValue && options.PreferFontToolsInstancer && staticPool.Count == 0 &&
            activeBuildTargets.Any(t => t.CustomSourceFilePath == null &&
                t.Action is TargetActionKind.ReplaceSingle or TargetActionKind.ReplaceTtc))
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
        var donors = new Dictionary<SfntFont, Lazy<TrueTypeFace>>();
        SfntFont Source(string path)
        {
            path = Path.GetFullPath(path);
            if (sources.TryGetValue(path, out var font)) return font;
            byte[] data = File.ReadAllBytes(path);
            if (expected.TryGetValue(path, out var sha) && sha.Length > 0 && !sha.Equals(BigEndianIO.Sha256Hex(data), StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"字体 {Path.GetFileName(path)} 在加载后发生变化，请重新选择字体。");
            sources[path] = font = SfntFont.LoadFromBytes(data);
            if (font.Tables.ContainsKey("CFF ") || font.Tables.ContainsKey("CFF2"))
            {
                string fingerprint = BigEndianIO.Sha256Hex(data);
                donors[font] = new(() => DirectWriteFontProbeService.ReadCff(font, path, fingerprint, ct));
            }
            else donors[font] = new(() => new TrueTypeFace(font));
            return font;
        }
        bool usedFontTools = false;

        async Task<SfntFont> ResolveWeightFontAsync(int weight, string? customSourcePath)
        {
            if (!string.IsNullOrWhiteSpace(customSourcePath))
            {
                return Source(customSourcePath);
            }

            if (weightFontCache.TryGetValue(weight, out var cached))
            {
                return cached;
            }

            // 1) Native multi-weight static pool (e.g. HarmonyOS Sans SC / MiSans static weights)
            if (staticPool.Count > 0)
            {
                var best = staticPool.MinBy(f => Math.Abs(f.WeightClass - weight))!;
                // A variable font packaged with just a Bold file still supplies its regular outlines.
                if (!primarySource.IsItalic && defaultWeight is float normal &&
                    Math.Abs(normal - weight) < Math.Abs(best.WeightClass - weight))
                    best = primarySource;
                var loaded = Source(best.FilePath);
                weightFontCache[weight] = loaded;
                return loaded;
            }

            // 2) Single Variable Font + local python fontTools
            if (primarySource.IsVariableFont && pythonExe != null)
            {
                string instPath = Path.Combine(instancesDir, $"static_wght_{weight}.ttf");
                string? created = await _fontTools.TryInstantiateStaticWeightAsync(pythonExe, primarySource.FilePath, weight, instPath, ct);
                if (created != null)
                {
                    usedFontTools = true;
                    var loaded = Source(created);
                    weightFontCache[weight] = loaded;
                    return loaded;
                }
                progress?.Report(new(28, "生成静态字重", $"无法生成字重 {weight}，改用默认字形。"));
            }

            // 3) Pure-C# direct clone fallback
            var baseFont = Source(primarySource.FilePath);
            weightFontCache[weight] = baseFont;
            return baseFont;
        }

        if (pythonExe != null)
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
                progress?.Report(new OperationProgress(10 + i * 20.0 / neededWeights.Count, "生成静态字重",
                    $"正在生成字重 {w}（{i + 1}/{neededWeights.Count}）"));
                await ResolveWeightFontAsync(w, null);
            }
        }

        // Resolve files and optional fontTools instances once, before concurrent reads of the templates.
        var templates = new SfntFont[activeBuildTargets.Count][];
        var regAdd = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < activeBuildTargets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var target = activeBuildTargets[i];
            if (target.Action is TargetActionKind.ReplaceVariable or TargetActionKind.AddVariable)
            {
                templates[i] = [Source(target.CustomSourceFilePath ?? primarySource.FilePath)];
                if (target.Action == TargetActionKind.AddVariable && !string.IsNullOrWhiteSpace(target.RegistryValueName))
                    regAdd[target.RegistryValueName] = target.FileName;
                continue;
            }
            templates[i] = new SfntFont[target.Faces.Count];
            for (int j = 0; j < target.Faces.Count; j++)
                templates[i][j] = await ResolveWeightFontAsync(target.Faces[j].EffectiveInstanceWeight, target.CustomSourceFilePath);
        }
        var originals = new OriginalFontStore(options.OutputDataRoot, systemDirectory, ct);
        var (generatedFiles, missing) = WriteTargets(activeBuildTargets, templates, originals, donors,
            options.CreateMissingTargets, outputDirectory, progress, ct);
        ct.ThrowIfCancellationRequested();
        if (generatedFiles.Count == 0 && missing.Count > 0)
            throw new InvalidOperationException($"找不到所选字体的原件，已停止替换：{string.Join("、", missing)}。");

        string primaryPath = primarySource.FilePath;
        if (primaryFileName != null)
        {
            primaryPath = Path.Combine(outputDirectory, primaryFileName);
            File.Copy(primarySource.FilePath, primaryPath);
        }
        string hash = BigEndianIO.Sha256FileHex(primaryPath);
        if (primarySource.Sha256.Length > 0 && !string.Equals(primarySource.Sha256, hash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("源字体在加载后发生变化，请重新选择字体。");
        if (primaryFileName != null)
        {
            string primaryRegName = $"{primarySource.FamilyName} (TrueType)";
            generatedFiles.Add(new GeneratedFileRecord
            {
                FileName = primaryFileName, Kind = "original-primary", Sha256 = hash, Size = new FileInfo(primaryPath).Length,
                IsAddedFile = true, RegistryValueName = primaryRegName
            });
            regAdd[primaryRegName] = primaryFileName;
        }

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
            SkippedMissingOriginals = missing,
            FilesToRemove = filesToRemove,
            RegistryValuesToRemove = regRemove,
            RegistryValuesToAdd = regAdd
        };

        var json = JsonSerializer.Serialize(result, WinFontStudioJsonContext.Default.GeneratedPackageResult);
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "package-manifest.json"), json, ct);

        await WinReFontScript.WriteAsync(outputDirectory, restore: false, ct);
        return result;
    }

    private static (List<GeneratedFileRecord> Files, List<string> Missing) WriteTargets(IReadOnlyList<FontTargetEntry> targets,
        SfntFont[][] templates, OriginalFontStore originals, IReadOnlyDictionary<SfntFont, Lazy<TrueTypeFace>> donors,
        bool createMissingTargets, string directory, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        if (targets.Count == 0) return ([], []);
        // TTC faces built from the same template share their large glyph tables on disk.
        long largest = templates.Max(faces => faces.Distinct().Sum(face => face.Tables.Values.Sum(table => table.LongLength)));
        long budget = Math.Min(256L << 20, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 8);
        int limit = Math.Min(targets.Count, Math.Min(FontFiles.WorkerLimit, Math.Max(4, Environment.ProcessorCount / 2)));
        int workers = (int)Math.Clamp(budget / Math.Max(32L << 20, largest * 3), 1, limit);
        var results = new GeneratedFileRecord?[targets.Count];
        int next = 0;
        object gate = new();
        FontFiles.Process(workers, ct, _ =>
        {
            byte[] buffer = [];
            while (true)
            {
                int i;
                lock (gate)
                {
                    ct.ThrowIfCancellationRequested();
                    if (next == targets.Count) return;
                    i = next++;
                    var target = targets[i];
                    progress?.Report(new(30 + i * 62.0 / targets.Count, "合并字形", $"正在生成 {target.FileName} ({target.DisplayTitle})"));
                }
                ct.ThrowIfCancellationRequested();
                var entry = targets[i];
                try
                {
                    var faces = OverlayOriginal(entry, originals, templates[i], donors, ct);
                    if (faces == null)
                    {
                        if (!createMissingTargets && entry.Action != TargetActionKind.AddVariable) continue;
                        faces = CreateFaces(entry, templates[i]);
                    }
                    results[i] = WriteTarget(entry, faces, directory, ref buffer, ct);
                }
                catch (Exception ex) when (ex is InvalidDataException or OverflowException or ArgumentOutOfRangeException or IndexOutOfRangeException)
                {
                    throw new InvalidDataException($"无法生成 {entry.FileName}。{ex.Message}", ex);
                }
            }
        });
        var missing = targets.Where((_, i) => results[i] == null).Select(t => t.FileName).ToList();
        return (results.OfType<GeneratedFileRecord>().ToList(), missing);
    }

    private static SfntFont[] CreateFaces(FontTargetEntry target, SfntFont[] templates)
    {
        bool variable = target.Action is TargetActionKind.ReplaceVariable or TargetActionKind.AddVariable;
        var faces = new SfntFont[templates.Length];
        for (int i = 0; i < faces.Length; i++)
        {
            faces[i] = templates[i].Clone();
            faces[i].ApplyFaceSpec(target.Faces[i], keepVariableTables: variable);
        }
        return faces;
    }

    private static SfntFont[]? OverlayOriginal(FontTargetEntry target, OriginalFontStore originals, SfntFont[] templates,
        IReadOnlyDictionary<SfntFont, Lazy<TrueTypeFace>> donors, CancellationToken ct)
    {
        using var original = originals.Open(target.FileName);
        using var variableBase = original == null && target.Action == TargetActionKind.AddVariable && target.Category == TargetCategory.Win11Variable
            ? originals.Open("SegUIVar.ttf") : null;
        if (original == null && variableBase == null) return null;
        var reader = new SfntFont.Reader(original ?? variableBase!);
        if (reader.IsCollection != (target.Action == TargetActionKind.ReplaceTtc) || reader.FaceCount > 256)
            throw new InvalidDataException("原件的字体集格式与目标不符。");
        var faces = new SfntFont[reader.FaceCount];
        int matched = 0;
        for (int index = 0; index < faces.Length; index++)
        {
            ct.ThrowIfCancellationRequested();
            var face = SfntFont.ReadFace(reader, index);
            faces[index] = face;
            if (!face.Tables.TryGetValue("name", out var names)) throw new InvalidDataException("原件缺少字体名称。");
            if (variableBase != null)
            {
                if (!NameTableEditor.ContainsWindowsFamilyName(names, "Segoe UI Variable"))
                    throw new InvalidDataException("找不到 Segoe UI Variable 主字体。");
                var alias = GlyphOverlay.Apply(face, donors[templates[0]].Value, ct);
                alias.NameOpticalSizeAlias(target.Faces[0]);
                return [alias];
            }
            for (int slot = 0; slot < target.Faces.Count; slot++)
            {
                var spec = target.Faces[slot];
                if (!NameTableEditor.ContainsWindowsFamilyName(names, spec.FamilyEn) &&
                    !(spec.FamilyZhCn != null && NameTableEditor.ContainsWindowsFamilyName(names, spec.FamilyZhCn)) &&
                    !(spec.FamilyZhTw != null && NameTableEditor.ContainsWindowsFamilyName(names, spec.FamilyZhTw))) continue;
                faces[index] = GlyphOverlay.Apply(face, donors[templates[slot]].Value, ct);
                matched++;
                break;
            }
        }
        if (matched == 0) throw new InvalidDataException("原件中找不到对应的字体族，请检查本机备份。");
        return faces;
    }

    private static GeneratedFileRecord WriteTarget(FontTargetEntry target, SfntFont[] faces, string directory,
        ref byte[] buffer, CancellationToken ct)
    {
        bool variable = target.Action is TargetActionKind.ReplaceVariable or TargetActionKind.AddVariable;
        bool collection = target.Action == TargetActionKind.ReplaceTtc;
        int length = collection ? TtcBuilder.WriteTo(faces, ref buffer) : faces[0].WriteTo(ref buffer);
        ReadOnlySpan<byte> bytes = buffer.AsSpan(0, length);
        SfntFont.Validate(bytes, target.FileName);
        ct.ThrowIfCancellationRequested();
        File.WriteAllBytes(Path.Combine(directory, target.FileName), bytes);
        return new GeneratedFileRecord
        {
            FileName = target.FileName, Kind = collection ? "ttc" : variable ? "variable" : "single",
            Size = length, Sha256 = BigEndianIO.Sha256Hex(bytes), IsAddedFile = target.Action == TargetActionKind.AddVariable,
            RegistryValueName = target.RegistryValueName
        };
    }

    public static string MakeSafeFontFileName(string familyName, string ext)
    {
        string clean = new string(familyName.Where(char.IsLetterOrDigit).ToArray());
        if (string.IsNullOrWhiteSpace(clean)) clean = "CustomSystemFont";
        string suffix = string.IsNullOrWhiteSpace(ext) ? ".ttf" : ext.ToLowerInvariant();
        return $"{clean}{suffix}";
    }
}
