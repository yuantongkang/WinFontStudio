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
        Directory.CreateDirectory(destinationFolder);

        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        if (!string.IsNullOrWhiteSpace(referer))
        {
            req.Headers.Referrer = new Uri(referer);
        }

        progress?.Report(new OperationProgress(5, "下载字体", $"正在连接 {url} ..."));
        using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        long totalBytes = resp.Content.Headers.ContentLength ?? -1;
        string rawName = Path.GetFileName(new Uri(url).AbsolutePath);
        if (string.IsNullOrWhiteSpace(rawName)) rawName = "downloaded_font.zip";
        string downloadPath = Path.Combine(destinationFolder, rawName);

        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(downloadPath))
        {
            byte[] buffer = new byte[81920];
            long received = 0;
            long lastReportTick = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                received += read;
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

        progress?.Report(new OperationProgress(85, "解析字体包", "正在解析字体与多字重文件..."));
        var bundle = LoadFromPathOrZip(downloadPath, Path.Combine(destinationFolder, "extracted"), preferredPathHint);
        progress?.Report(new OperationProgress(100, "准备就绪",
            $"主字体：{bundle.PrimaryFont.FamilyName}（附带 {bundle.AdditionalWeights.Count} 个同族字重）"));
        return bundle;
    }

    public static FontBundleLoadResult LoadFromPathOrZip(string inputPath, string extractDir, string? preferredPathHint = null)
    {
        if (Directory.Exists(inputPath))
        {
            return LoadFromDirectory(inputPath, preferredPathHint);
        }

        string ext = Path.GetExtension(inputPath).ToLowerInvariant();
        if (ext == ".zip")
        {
            if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
            ZipFile.ExtractToDirectory(inputPath, extractDir, overwriteFiles: true);
            return LoadFromDirectory(extractDir, preferredPathHint);
        }

        var single = FontInspector.InspectFile(inputPath);
        return new FontBundleLoadResult(single, Array.Empty<SourceFontInfo>());
    }

    public static FontBundleLoadResult LoadFromDirectory(string directory, string? preferredPathHint = null)
    {
        var allFontPaths = Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories)
            .Where(f => !f.Contains("__MACOSX", StringComparison.OrdinalIgnoreCase)
                        && !Path.GetFileName(f).StartsWith("._", StringComparison.Ordinal))
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".ttf" or ".otf" or ".ttc")
            .ToList();

        if (allFontPaths.Count == 0)
            throw new InvalidDataException("目录或压缩包中未找到 .ttf / .otf / .ttc 字体文件。");

        // Prefer simplified Chinese / main folder if hint matches (e.g. HarmonyOS_Sans_SC vs TC/Naskh/Condensed)
        var candidates = allFontPaths;
        if (!string.IsNullOrWhiteSpace(preferredPathHint))
        {
            var hinted = allFontPaths
                .Where(p => p.Contains(preferredPathHint, StringComparison.OrdinalIgnoreCase))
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
            try
            {
                var info = FontInspector.InspectFile(path);
                if (info.Coverage.SupportsSimplifiedChinese || mainSet.Count == 1)
                {
                    inspected.Add(info);
                }
            }
            catch
            {
                // skip unreadable font files
            }
        }

        if (inspected.Count == 0)
        {
            inspected.Add(FontInspector.InspectFile(mainSet.OrderByDescending(p => new FileInfo(p).Length).First()));
        }

        // Choose best primary: prefer Variable Font with Chinese coverage, otherwise Regular (weight ~400)
        var primary = inspected
            .OrderByDescending(f => f.IsVariableFont)
            .ThenBy(f => Math.Abs(f.WeightClass - 400))
            .ThenBy(f => f.IsItalic)
            .ThenByDescending(f => f.Coverage.TotalCodepoints)
            .First();

        // Additional static weights from the same family (e.g. HarmonyOS Sans SC Thin/Light/Regular/Medium/Bold/Black)
        var additional = inspected
            .Where(f => !string.Equals(f.FilePath, primary.FilePath, StringComparison.OrdinalIgnoreCase)
                        && !f.IsVariableFont
                        && !f.IsItalic)
            .GroupBy(f => f.WeightClass)
            .Select(g => g.OrderByDescending(x => x.Coverage.TotalCodepoints).First())
            .OrderBy(f => f.WeightClass)
            .ToList();

        return new FontBundleLoadResult(primary, additional);
    }
}
