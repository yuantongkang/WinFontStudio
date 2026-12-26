using System.IO.Compression;
using WinFontStudio.Core.Models;
using WinFontStudio.Core.OpenType;

namespace WinFontStudio.Core.Services;

public sealed record FontBundleLoadResult(
    SourceFontInfo PrimaryFont,
    IReadOnlyList<SourceFontInfo> AdditionalWeights);

public sealed class FontDownloadService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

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
        string folder = Path.Combine(destinationFolder, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            return await DownloadAsync(url, folder, referer, preferredPathHint, progress, ct).ConfigureAwait(false);
        }
        catch
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { /* 保留原始下载错误。 */ }
            throw;
        }
    }

    private static async Task<FontBundleLoadResult> DownloadAsync(string url, string destinationFolder,
        string? referer, string? preferredPathHint, IProgress<OperationProgress>? progress, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        if (!string.IsNullOrWhiteSpace(referer))
        {
            req.Headers.Referrer = new Uri(referer);
        }

        progress?.Report(new OperationProgress(5, "下载字体", $"正在连接 {req.RequestUri?.Host} ..."));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Http.Timeout);
        ct = timeout.Token;
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();

        long totalBytes = resp.Content.Headers.ContentLength ?? -1;
        const long maxBytes = 1024L * 1024 * 1024;
        if (totalBytes > maxBytes) throw new InvalidDataException("字体下载大小超过 1 GiB。");
        string downloadPath = Path.Combine(destinationFolder, "download.part");

        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(downloadPath))
        {
            byte[] buffer = new byte[81920];
            long received = 0;
            long lastReportTick = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                received += read;
                if (received > maxBytes) throw new InvalidDataException("字体下载大小超过 1 GiB。");
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                long now = Environment.TickCount64;
                if (now - lastReportTick >= 150 || (totalBytes > 0 && received >= totalBytes))
                {
                    lastReportTick = now;
                    double pct = totalBytes > 0 ? 5 + (received * 75.0 / totalBytes) : 45;
                    string sizeText = totalBytes > 0
                        ? $"{received / (1024.0 * 1024.0):F1} / {totalBytes / (1024.0 * 1024.0):F1} MB"
                        : $"{received / (1024.0 * 1024.0):F1} MB";
                    progress?.Report(new OperationProgress(pct, "下载字体", $"已下载 {sizeText}"));
                }
            }
        }

        progress?.Report(new OperationProgress(85, "读取字体", "正在读取字体文件..."));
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
            $"已加载 {bundle.PrimaryFont.FamilyName}（{bundle.AdditionalWeights.Count + 1} 个字重）"));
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
            string dir = Path.Combine(extractDir, Guid.NewGuid().ToString("N"));
            try
            {
                using var archive = ZipFile.OpenRead(inputPath);
                Directory.CreateDirectory(dir);
                long size = 0;
                foreach (var entry in archive.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (Path.GetExtension(entry.Name).ToLowerInvariant() is not (".ttf" or ".ttc" or ".otf")) continue;
                    if (entry.Length > 512L * 1024 * 1024 || (size += entry.Length) > 2L * 1024 * 1024 * 1024)
                        throw new InvalidDataException("字体压缩包展开后过大。");
                    string path = Path.GetFullPath(Path.Combine(dir, entry.FullName));
                    if (!path.StartsWith(Path.GetFullPath(dir) + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        throw new InvalidDataException("压缩包内的字体路径无效。");
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    entry.ExtractToFile(path);
                }
                return LoadFromDirectory(dir, preferredPathHint, ct);
            }
            catch
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                throw;
            }
        }

        var single = FontInspector.InspectFile(inputPath);
        return new FontBundleLoadResult(single, Array.Empty<SourceFontInfo>());
    }

    public static FontBundleLoadResult LoadFromDirectory(string directory, string? preferredPathHint = null, CancellationToken ct = default)
    {
        var allFontPaths = Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase)
                        && !Path.GetFileName(f).StartsWith("._", StringComparison.Ordinal))
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc")
            .Order(StringComparer.Ordinal).ToList();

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

        var inspected = new List<SourceFontInfo>();
        foreach (string path in mainSet)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var info = FontInspector.InspectFile(path);
                inspected.Add(info);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException or OverflowException)
            {
                // skip unreadable font files
            }
        }

        if (inspected.Count == 0)
        {
            throw new InvalidDataException("未找到可读取的字体文件。");
        }

        // Choose best primary: prefer Variable Font with Chinese coverage, otherwise Regular (weight ~400)
        var primary = inspected
            .OrderByDescending(f => f.Coverage.SupportsSimplifiedChinese)
            .ThenBy(f => f.IsItalic)
            .ThenByDescending(f => f.IsVariableFont)
            .ThenBy(f => Math.Abs(f.WeightClass - 400))
            .ThenByDescending(f => f.Coverage.TotalCodepoints)
            .First();

        // Additional static weights from the same family (e.g. HarmonyOS Sans SC Thin/Light/Regular/Medium/Bold/Black)
        var additional = inspected
            .Where(f => !string.Equals(f.FilePath, primary.FilePath, StringComparison.OrdinalIgnoreCase)
                        && string.Equals(f.FamilyName, primary.FamilyName, StringComparison.OrdinalIgnoreCase)
                        && (!primary.Coverage.SupportsSimplifiedChinese || f.Coverage.SupportsSimplifiedChinese)
                        && !f.IsVariableFont
                        && !f.IsItalic)
            .GroupBy(f => f.WeightClass)
            .Select(g => g.OrderByDescending(x => x.Coverage.TotalCodepoints).First())
            .OrderBy(f => f.WeightClass)
            .ToList();

        return new FontBundleLoadResult(primary, additional);
    }
}
