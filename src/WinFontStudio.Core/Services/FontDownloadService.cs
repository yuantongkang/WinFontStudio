using System.IO.Compression;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed record FontBundleLoadResult(
    SourceFontInfo PrimaryFont,
    IReadOnlyList<SourceFontInfo> AdditionalWeights);

public sealed class FontDownloadService
{
    private static readonly HttpClient Shared = new()
    {
        Timeout = TimeSpan.FromMinutes(10)
    };
    private readonly HttpClient _http;

    public FontDownloadService() : this(Shared) { }
    internal FontDownloadService(HttpClient client) => _http = client;

    public async Task<FontBundleLoadResult> DownloadPresetAsync(
        OnlineFontPreset preset,
        string cacheRoot,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        string targetDir = Path.Combine(cacheRoot, preset.Id);
        return await DownloadAndLoadBundleAsync(preset.DownloadUrl, targetDir, preset.RefererUrl, preset.PreferredPathHint, progress, ct);
    }

    public async Task<FontBundleLoadResult> DownloadAndLoadBundleAsync(
        string url,
        string destinationFolder,
        string? referer = null,
        string? preferredPathHint = null,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new ArgumentException("请选择 HTTP 或 HTTPS 字体链接。", nameof(url));
        using var work = new WorkingDirectory(destinationFolder);
        var bundle = await DownloadAsync(url, work.DirectoryPath, referer, preferredPathHint, progress, ct).ConfigureAwait(false);
        work.Retain();
        return bundle;
    }

    private async Task<FontBundleLoadResult> DownloadAsync(string url, string destinationFolder,
        string? referer, string? preferredPathHint, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        if (!string.IsNullOrWhiteSpace(referer))
        {
            req.Headers.Referrer = new Uri(referer);
        }

        progress?.Report(new OperationProgress(0, "下载字体", $"正在连接 {req.RequestUri?.Host}…"));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        ct = timeout.Token;
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        long totalBytes = resp.Content.Headers.ContentLength ?? -1;
        const long maxBytes = 1024L * 1024 * 1024;
        if (totalBytes > maxBytes) throw new InvalidDataException("字体下载大小超过 1 GiB。");
        if (totalBytes == 0 || resp.Content.Headers.ContentType?.MediaType == "text/html")
            throw new InvalidDataException("链接返回了空文件或网页，请使用字体下载直链。");
        string downloadPath = Path.Combine(destinationFolder, "download.part");

        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = new FileStream(downloadPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
        {
            byte[] buffer = new byte[81920];
            long received = 0;
            long lastReportTick = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                received += read;
                if (received > maxBytes) throw new InvalidDataException("字体下载大小超过 1 GiB。");
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                long now = Environment.TickCount64;
                if (now - lastReportTick >= 150 || (totalBytes > 0 && received >= totalBytes))
                {
                    lastReportTick = now;
                    double pct = totalBytes > 0 ? 5 + (received * 75.0 / totalBytes) : 0;
                    string sizeText = totalBytes > 0
                        ? $"{received / (1024.0 * 1024.0):F1} / {totalBytes / (1024.0 * 1024.0):F1} MB"
                        : $"{received / (1024.0 * 1024.0):F1} MB";
                    progress?.Report(new OperationProgress(pct, "下载字体", $"已下载 {sizeText}"));
                }
            }
            if (received < 4 || totalBytes >= 0 && received != totalBytes)
                throw new InvalidDataException("字体下载不完整，请重新下载。");
        }

        timeout.CancelAfter(Timeout.InfiniteTimeSpan);
        progress?.Report(new OperationProgress(85, "读取字体", "正在检查文件格式…"));
        byte[] header = new byte[4];
        using (var file = File.OpenRead(downloadPath)) file.ReadExactly(header);
        string extension = BigEndianIO.ReadTag(header, 0) switch
        {
            "PK\u0003\u0004" => ".zip",
            "ttcf" => ".ttc",
            "OTTO" => ".otf",
            "\0\u0001\0\0" or "true" or "typ1" => ".ttf",
            _ => throw new InvalidDataException("下载内容不是支持的字体或 ZIP 压缩包。")
        };
        string path = Path.ChangeExtension(downloadPath, extension);
        File.Move(downloadPath, path);
        var bundle = await Task.Run(() => LoadFromPathOrZip(path, Path.Combine(destinationFolder, "extracted"), preferredPathHint, ct), ct);
        if (extension == ".zip") File.Delete(path);
        progress?.Report(new OperationProgress(100, "加载完成",
            $"已加载 {bundle.PrimaryFont.FamilyName}"));
        return bundle;
    }

    public static FontBundleLoadResult LoadFromPathOrZip(string inputPath, string extractDir, string? preferredPathHint = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (Directory.Exists(inputPath))
        {
            return LoadFromDirectory(inputPath, preferredPathHint, ct);
        }

        string ext = Path.GetExtension(inputPath).ToLowerInvariant();
        if (ext == ".zip")
        {
            using var extracted = new WorkingDirectory(extractDir);
            string dir = extracted.DirectoryPath;
            using (var archive = ZipFile.OpenRead(inputPath))
            {
                long size = 0;
                int count = 0;
                byte[] buffer = new byte[65536];
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (Path.GetExtension(entry.Name).ToLowerInvariant() is not (".ttf" or ".ttc" or ".otf")) continue;
                    if (++count > 2048 || entry.Length > 512L * 1024 * 1024 || (size += entry.Length) > 2L * 1024 * 1024 * 1024)
                        throw new InvalidDataException("字体压缩包展开后过大。");
                    string path = Path.GetFullPath(Path.Combine(dir, entry.FullName));
                    if (!path.StartsWith(Path.GetFullPath(dir) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        throw new InvalidDataException("压缩包内的字体路径无效。");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    using var source = entry.Open();
                    using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    int read;
                    while ((read = source.Read(buffer)) != 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (output.Position + read > entry.Length) throw new InvalidDataException("字体文件与压缩包目录大小不符。");
                        output.Write(buffer, 0, read);
                    }
                    if (output.Length != entry.Length) throw new InvalidDataException("字体文件解压不完整。");
                }
            }
            var result = LoadFromDirectory(dir, preferredPathHint, ct);
            extracted.Retain();
            return result;
        }

        var single = FontInspector.InspectFile(inputPath);
        return new FontBundleLoadResult(single, Array.Empty<SourceFontInfo>());
    }

    public static FontBundleLoadResult LoadFromDirectory(string directory, string? preferredPathHint = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var allFontPaths = new List<string>();
        var options = new EnumerationOptions
            { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
        foreach (string file in Directory.EnumerateFiles(directory, "*", options))
        {
            ct.ThrowIfCancellationRequested();
            if (file.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(file).StartsWith("._", StringComparison.Ordinal)) continue;
            if (Path.GetExtension(file).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc") allFontPaths.Add(file);
        }

        if (allFontPaths.Count == 0)
            throw new InvalidDataException("目录或压缩包中未找到 .ttf / .otf / .ttc 字体文件。");

        // Prefer simplified Chinese / main folder if hint matches (e.g. HarmonyOS_Sans_SC vs TC/Naskh/Condensed)
        var candidates = allFontPaths;
        if (!string.IsNullOrWhiteSpace(preferredPathHint))
        {
            var hinted = allFontPaths
                .Where(p => Path.GetRelativePath(directory, p).Contains(preferredPathHint, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (hinted.Count > 0) candidates = hinted;
        }

        return LoadFromFiles(candidates, ct);
    }

    public static FontBundleLoadResult LoadFromFiles(IEnumerable<string> paths, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var candidates = paths.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        if (candidates.Any(p => Path.GetExtension(p).ToLowerInvariant() is not (".ttf" or ".ttc" or ".otf")))
            throw new InvalidDataException("同时拖入多个文件时，请只选择字体文件。文件夹或 ZIP 请单独拖入。");
        // Filter out Condensed / Narrow / L3 / TC / Arabic / Latin-only when SC/main exists
        var mainSet = candidates
            .Where(p =>
            {
                string name = Path.GetFileName(p);
                return !name.Contains("Condensed", StringComparison.OrdinalIgnoreCase)
                       && !name.Contains("Narrow", StringComparison.OrdinalIgnoreCase)
                       && !name.Contains("Naskh", StringComparison.OrdinalIgnoreCase)
                       && !name.Contains("_TC", StringComparison.OrdinalIgnoreCase)
                       && !name.Contains("-TC", StringComparison.OrdinalIgnoreCase)
                       && !name.Contains("L3", StringComparison.OrdinalIgnoreCase);
            })
            .ToList();

        if (mainSet.Count == 0) mainSet = candidates;

        var candidatesByIndex = new SourceFontInfo?[mainSet.Count];
        FontFiles.Process(mainSet.Count, ct, i =>
        {
            try
            {
                candidatesByIndex[i] = FontInspector.InspectFile(mainSet[i], computeHash: mainSet.Count == 1);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
            {
                // skip unreadable font files
            }
        });

        var inspected = candidatesByIndex.OfType<SourceFontInfo>().ToList();
        if (inspected.Count == 0)
        {
            throw new InvalidDataException("未找到可读取的字体文件。");
        }

        // A slanted face can be used on its own, but should not win over an upright face in a bundle.
        var primary = inspected
            .OrderBy(f => f.IsItalic)
            .ThenByDescending(f => f.Coverage.SupportsSimplifiedChinese)
            .ThenByDescending(f => f.IsVariableFont)
            .ThenBy(f => Math.Abs(f.WeightClass - 400))
            .ThenByDescending(f => f.Coverage.TotalCodepoints)
            .First();

        // Additional static weights from the same family (e.g. HarmonyOS Sans SC Thin/Light/Regular/Medium/Bold/Black)
        var additional = inspected
            .Where(f => !string.Equals(f.FilePath, primary.FilePath, StringComparison.OrdinalIgnoreCase)
                        && (primary.IsVariableFont || f.WeightClass != primary.WeightClass)
                        && primary.MatchesFamily(f)
                        && (!primary.Coverage.SupportsSimplifiedChinese || f.Coverage.SupportsSimplifiedChinese)
                        && !f.IsVariableFont
                        && !f.IsItalic)
            .GroupBy(f => f.WeightClass)
            .Select(g => g.OrderByDescending(x => x.FamilyName.Equals(primary.FamilyName, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(x => x.Coverage.TotalCodepoints).First())
            .OrderBy(f => f.WeightClass)
            .ToList();

        // Reopen only the selected files. Metadata and hash must describe the same open file.
        SourceFontInfo Complete(SourceFontInfo candidate)
        {
            ct.ThrowIfCancellationRequested();
            if (candidate.Sha256.Length != 0) return candidate;
            var font = FontInspector.InspectFile(candidate.FilePath);
            if (font.FamilyName != candidate.FamilyName || font.WeightClass != candidate.WeightClass ||
                font.IsItalic != candidate.IsItalic || font.IsVariableFont != candidate.IsVariableFont ||
                font.Coverage != candidate.Coverage || font.FileSizeBytes != candidate.FileSizeBytes)
                throw new InvalidDataException($"字体 {candidate.FileName} 在读取过程中发生变化，请重新选择。");
            return font;
        }

        var selected = new SourceFontInfo[additional.Count + 1];
        FontFiles.Process(selected.Length, ct, i => selected[i] = Complete(i == 0 ? primary : additional[i - 1]));
        return new FontBundleLoadResult(selected[0], selected[1..]);
    }
}
