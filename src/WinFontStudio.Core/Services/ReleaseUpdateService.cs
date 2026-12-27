using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace WinFontStudio.Core.Services;

public sealed record StudioRelease(Version Version, string AssetName, string? Digest)
{
    public string Tag => $"v{Version}";
    public string Page => $"{ReleaseUpdateService.Releases}/tag/{Tag}";
}

public sealed class ReleaseUpdateService(HttpClient? client = null)
{
    private const string Repo = "yuantongkang/WinFontStudio";
    public const string Releases = $"https://github.com/{Repo}/releases";
    private static readonly HttpClient Shared = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromSeconds(8), UseCookies = false
    }) { Timeout = TimeSpan.FromMinutes(10), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
    private readonly HttpClient http = client ?? Shared;

    private static HttpRequestMessage Request(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("WinFontStudio", "1.0"));
        return request;
    }

    private static Version ParseTag(string? tag)
    {
        if (tag is not { Length: > 1 } || !Version.TryParse(tag[1..], out var version) || version.Build < 0 ||
            !string.Equals($"v{version}", tag, StringComparison.Ordinal))
            throw new InvalidDataException("GitHub 未返回可识别的正式版本号。");
        return version;
    }

    public async Task<StudioRelease> CheckAsync(Architecture architecture, CancellationToken ct = default)
    {
        string asset = architecture switch
        {
            Architecture.X64 => "WinFontStudio-win-x64.exe",
            Architecture.Arm64 => "WinFontStudio-win-arm64.exe",
            _ => throw new PlatformNotSupportedException("当前仅提供 x64 和 ARM64 版本。")
        };
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(7));
            using var request = Request(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases/latest");
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("draft", out var draft) ||
                !root.TryGetProperty("prerelease", out var prerelease) || !root.TryGetProperty("assets", out var assets) ||
                assets.ValueKind != JsonValueKind.Array || !root.TryGetProperty("tag_name", out var tag))
                throw new JsonException("GitHub 的发布信息不完整。");
            if (draft.ValueKind != JsonValueKind.False || prerelease.ValueKind != JsonValueKind.False)
                throw new InvalidDataException("当前发布不是正式版。");
            var version = ParseTag(tag.GetString());
            foreach (var item in assets.EnumerateArray())
            {
                if (item.GetProperty("name").GetString() != asset) continue;
                string? digest = item.TryGetProperty("digest", out var value) ? value.GetString() : null;
                return new(version, asset, digest?.StartsWith("sha256:", StringComparison.Ordinal) == true ? digest[7..] : null);
            }
            throw new InvalidDataException($"正式版 v{version} 缺少 {asset}。");
        }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            // GitHub's public release page still works when the anonymous API quota is exhausted.
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            using var request = Request(HttpMethod.Head, $"{Releases}/latest");
            using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            string prefix = $"{Releases}/tag/";
            string final = response.RequestMessage?.RequestUri?.AbsoluteUri ?? "";
            if (!final.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException("无法确认 GitHub 最新正式版地址。");
            return new(ParseTag(final[prefix.Length..]), asset, null);
        }
    }

    private async Task<string> ExpectedHashAsync(StudioRelease release, CancellationToken ct)
    {
        if (release.Digest is { Length: 64 } digest && digest.All(char.IsAsciiHexDigit)) return digest;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        using var request = Request(HttpMethod.Get, $"{Releases}/download/{release.Tag}/SHA256SUMS.txt");
        using var response = await http.SendAsync(request, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        string sums = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        foreach (string line in sums.TrimStart('\uFEFF').Split('\n'))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[1].TrimStart('*') == release.AssetName && parts[0].Length == 64 && parts[0].All(char.IsAsciiHexDigit))
                return parts[0];
        }
        throw new InvalidDataException("GitHub 官方校验清单中没有对应的 SHA-256，已停止下载。");
    }

    public async Task<string> DownloadAsync(StudioRelease release, string folder, bool accelerated,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (release.AssetName is not ("WinFontStudio-win-x64.exe" or "WinFontStudio-win-arm64.exe"))
            throw new InvalidDataException("未知的更新包。");
        progress?.Report("获取官方校验值…");
        string expected = await ExpectedHashAsync(release, ct).ConfigureAwait(false);
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(release.AssetName)}-{release.Tag}.exe");
        if (File.Exists(target))
        {
            await using var previous = File.OpenRead(target);
            string actual = Convert.ToHexString(await SHA256.HashDataAsync(previous, ct).ConfigureAwait(false));
            if (actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) return target;
        }
        string url = $"{Releases}/download/{release.Tag}/{release.AssetName}";
        string[] routes = accelerated ? ["https://gh-proxy.com/", "https://ghproxy.net/", ""] : [""];
        foreach (string route in routes)
        {
            ct.ThrowIfCancellationRequested();
            string temp = $"{target}.{Guid.NewGuid():N}.part";
            try
            {
                string host = route.Length == 0 ? "GitHub" : new Uri(route).Host;
                progress?.Report($"连接 {host}…");
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(15));
                using var request = Request(HttpMethod.Get, route + url);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                long? size = response.Content.Headers.ContentLength;
                const long limit = 512L * 1024 * 1024;
                if (size is 0 or > limit || response.Content.Headers.ContentType?.MediaType == "text/html")
                    throw new InvalidDataException("下载内容不是有效的更新包。");
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, true))
                {
                    byte[] buffer = new byte[65536];
                    long last = 0;
                    while (true)
                    {
                        timeout.CancelAfter(TimeSpan.FromSeconds(20));
                        int count = await input.ReadAsync(buffer, timeout.Token).ConfigureAwait(false);
                        if (count == 0) break;
                        if (output.Position + count > limit) throw new InvalidDataException("更新包超过大小限制。");
                        hash.AppendData(buffer, 0, count);
                        await output.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                        if (Environment.TickCount64 - last < 200) continue;
                        last = Environment.TickCount64;
                        progress?.Report(size > 0 ? $"{host} · {output.Position * 100 / size}%" : $"{host} · {output.Position / 1048576.0:F1} MB");
                    }
                }
                if (!string.Equals(expected, Convert.ToHexString(hash.GetHashAndReset()), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新包 SHA-256 与 GitHub 官方记录不符。");
                ct.ThrowIfCancellationRequested();
                File.Move(temp, target, overwrite: true);
                return target;
            }
            catch (Exception ex) when (route.Length > 0 && !ct.IsCancellationRequested &&
                ex is HttpRequestException or InvalidDataException or OperationCanceledException or HttpIOException)
            {
                progress?.Report("正在切换下载线路…");
            }
            finally { File.Delete(temp); }
        }
        throw new IOException("更新下载失败。");
    }
}
