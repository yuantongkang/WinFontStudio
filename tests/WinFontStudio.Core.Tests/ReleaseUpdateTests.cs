using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using WinFontStudio.Core.Services;
using Xunit;

namespace WinFontStudio.Core.Tests;

public sealed class ReleaseUpdateTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("wfs-release-");
    private static readonly byte[] Payload = "verified-release"u8.ToArray();
    private static readonly string Hash = Convert.ToHexString(SHA256.HashData(Payload)).ToLowerInvariant();
    private static readonly StudioRelease Release = new(new Version(1, 2, 3), "WinFontStudio-win-x64.exe", Hash);
    public void Dispose() => folder.Delete(true);

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            Assert.NotEmpty(request.Headers.UserAgent);
            return Task.FromResult(reply(request));
        }
    }

    [Theory]
    [InlineData(Architecture.X64, "win-x64")]
    [InlineData(Architecture.Arm64, "win-arm64")]
    public async Task OfficialReleaseSelectsArchitectureAndComparesNumerically(Architecture arch, string rid)
    {
        using var http = new HttpClient(new Handler(req =>
        {
            Assert.Equal("api.github.com", req.RequestUri!.Host);
            return new HttpResponseMessage { Content = new StringContent($$"""
                {"tag_name":"v0.10.0","draft":false,"prerelease":false,"assets":[
                  {"name":"WinFontStudio-win-arm64.exe","digest":"sha256:{{Hash}}"},
                  {"name":"WinFontStudio-win-x64.exe","digest":"sha256:{{Hash}}"}]}
                """) };
        }));
        var result = await new ReleaseUpdateService(http).CheckAsync(arch);
        Assert.Equal($"WinFontStudio-{rid}.exe", result.AssetName);
        Assert.Equal(Hash, result.Digest);
        Assert.True(result.Version > new Version(0, 9, 9));
        Assert.False(result.Version > new Version(0, 10, 0));
    }

    [Fact]
    public async Task RateLimitFallsBackToOfficialRedirectAndChecksums()
    {
        using var http = new HttpClient(new Handler(req =>
        {
            Assert.Contains(req.RequestUri!.Host, new[] { "api.github.com", "github.com" });
            if (req.RequestUri.Host == "api.github.com") return new(HttpStatusCode.Forbidden);
            if (req.Method == HttpMethod.Head) return new() { RequestMessage = new(HttpMethod.Head, Release.Page) };
            if (req.RequestUri.AbsolutePath.EndsWith("SHA256SUMS.txt"))
                return new() { Content = new StringContent($"{Hash}  {Release.AssetName}\r\n") };
            return new() { Content = new ByteArrayContent(Payload) };
        }));
        var service = new ReleaseUpdateService(http);
        var release = await service.CheckAsync(Architecture.X64);
        Assert.Equal(Release.Version, release.Version);
        var path = await service.DownloadAsync(release, folder.FullName, false);
        Assert.Equal(Payload, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task CorruptMirrorAndUnavailableMirrorFallThroughToGitHub()
    {
        var hosts = new List<string>();
        using var http = new HttpClient(new Handler(req =>
        {
            hosts.Add(req.RequestUri!.Host);
            return hosts.Count switch
            {
                1 => new() { Content = new ByteArrayContent([0, 1]) },
                2 => new(HttpStatusCode.BadGateway),
                _ => new() { Content = new ByteArrayContent(Payload) }
            };
        }));
        string path = await new ReleaseUpdateService(http).DownloadAsync(Release, folder.FullName, true);
        Assert.Equal(["gh-proxy.com", "ghproxy.net", "github.com"], hosts);
        Assert.Equal(Payload, await File.ReadAllBytesAsync(path));
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public async Task InvalidOfficialDownloadDoesNotReplaceAnExistingFile()
    {
        string path = Path.Combine(folder.FullName, "WinFontStudio-win-x64-v1.2.3.exe");
        await File.WriteAllTextAsync(path, "existing");
        using var http = new HttpClient(new Handler(_ => new() { Content = new ByteArrayContent([0, 1]) }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseUpdateService(http).DownloadAsync(Release, folder.FullName, true));
        Assert.Equal("existing", await File.ReadAllTextAsync(path));
        Assert.Single(folder.GetFiles());
    }

    [Fact]
    public async Task UserCancellationStopsFallbackAndDiscardsPartialFile()
    {
        int calls = 0;
        using var cancel = new CancellationTokenSource();
        using var http = new HttpClient(new Handler(_ =>
        {
            calls++;
            cancel.Cancel();
            throw new OperationCanceledException(cancel.Token);
        }));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ReleaseUpdateService(http)
            .DownloadAsync(Release, folder.FullName, true, ct: cancel.Token));
        Assert.Equal(1, calls);
        Assert.Empty(folder.GetFiles());
    }

    [Fact]
    public async Task MissingOfficialChecksumNeverContactsMirrors()
    {
        using var http = new HttpClient(new Handler(req =>
        {
            Assert.Equal("github.com", req.RequestUri!.Host);
            return new() { Content = new StringContent($"{Hash}  WinFontStudio-win-arm64.exe") };
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new ReleaseUpdateService(http)
            .DownloadAsync(Release with { Digest = null }, folder.FullName, true));
        Assert.Empty(folder.GetFiles());
    }

    [Fact]
    public async Task VerifiedDownloadIsReusedWithoutAnotherNetworkRequest()
    {
        int calls = 0;
        using var http = new HttpClient(new Handler(_ =>
        {
            calls++;
            return new() { Content = new ByteArrayContent(Payload) };
        }));
        var updates = new ReleaseUpdateService(http);
        string first = await updates.DownloadAsync(Release, folder.FullName, true);
        Assert.Equal(first, await updates.DownloadAsync(Release, folder.FullName, true));
        Assert.Equal(1, calls);
        File.WriteAllBytes(first, [0]);
        await updates.DownloadAsync(Release, folder.FullName, false);
        Assert.Equal(2, calls);
        Assert.Equal(Payload, File.ReadAllBytes(first));
    }

    [Fact]
    public async Task IncompleteApiReplyFallsBackWithoutTrustingThirdPartyMetadata()
    {
        using var http = new HttpClient(new Handler(req => req.Method == HttpMethod.Get
            ? new() { Content = new StringContent("{}") }
            : new() { RequestMessage = new(HttpMethod.Head, Release.Page) }));
        var result = await new ReleaseUpdateService(http).CheckAsync(Architecture.X64);
        Assert.Equal(Release.Page, result.Page);
        Assert.Null(result.Digest);
    }
}
