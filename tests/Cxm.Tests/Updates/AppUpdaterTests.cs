using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cxm.Core.Updates;

namespace Cxm.Tests.Updates;

public sealed class AppUpdaterTests : IDisposable
{
    private const string Release = "https://github.com/ngocanh0202/Codex-Manager/releases/download/v0.2.0/";
    private const string Setup = "CodexManager-Setup-0.2.0-x64.exe";
    private static readonly byte[] Installer = Encoding.UTF8.GetBytes("installer 0.2.0");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cxm-tests", Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, byte[]> _web = [];
    private readonly List<HttpRequestMessage> _requests = [];

    public AppUpdaterTests()
    {
        Publish("v0.2.0", Release);
        _web[Release + Setup] = Installer;
        _web[Release + "SHA256SUMS.txt"] = Encoding.UTF8.GetBytes($"{Convert.ToHexStringLower(SHA256.HashData(Installer))}  {Setup}\n");
    }

    public void Dispose() { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }

    private void Publish(string tag, string from) => _web[AppUpdater.LatestRelease] = JsonSerializer.SerializeToUtf8Bytes(new
    {
        tag_name = tag,
        html_url = "https://github.com/ngocanh0202/Codex-Manager/releases/tag/" + tag,
        assets = new[] { Setup, "SHA256SUMS.txt" }.Select(name => new { name, browser_download_url = from + name }),
    });

    private sealed class Web(AppUpdaterTests test) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            test._requests.Add(request);
            return Task.FromResult(test._web.TryGetValue(request.RequestUri!.AbsoluteUri, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private AppUpdater Updater(string current = "0.1.0") => new(current, _folder, new Web(this));

    [Theory]
    [InlineData("0.1.0", true)]
    [InlineData("0.1.9+abc", true)]
    [InlineData("0.2.0-beta.1", true)]
    [InlineData("0.2.0", false)]
    [InlineData("0.2.0+abc", false)]
    [InlineData("0.10.0", false)]
    public async Task Only_a_newer_version_is_offered(string current, bool offered) =>
        Assert.Equal(offered ? "0.2.0" : null, (await Updater(current).CheckAsync(default))?.Version);

    [Fact]
    public async Task Nothing_is_offered_before_the_first_release()
    {
        _web.Clear();
        Assert.Null(await Updater().CheckAsync(default));
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("http://github.com/ngocanh0202/Codex-Manager/releases/download/v0.2.0/")]
    [InlineData("https://github.com/someone/else/releases/download/v0.2.0/")]
    public async Task Downloads_come_only_from_this_projects_releases(string from)
    {
        Publish("v0.2.0", from);
        await Assert.ThrowsAsync<CxmException>(() => Updater().CheckAsync(default));
    }

    [Fact]
    public async Task Verified_installer_is_saved_and_progress_reported()
    {
        var updater = Updater();
        var progress = new List<int>();
        var file = await updater.DownloadAsync((await updater.CheckAsync(default))!, progress.Add, default);
        Assert.Equal(Path.Combine(_folder, Setup), file);
        Assert.Equal(Installer, File.ReadAllBytes(file));
        Assert.Equal(100, progress[^1]);
        Assert.All(_requests, request => Assert.Equal("CodexManager", request.Headers.UserAgent.ToString()));
    }

    [Theory]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000  " + Setup)]
    [InlineData("")]
    public async Task Installer_that_does_not_match_its_checksum_is_deleted(string sums)
    {
        _web[Release + "SHA256SUMS.txt"] = Encoding.UTF8.GetBytes(sums);
        var updater = Updater();
        var update = (await updater.CheckAsync(default))!;
        await Assert.ThrowsAsync<CxmException>(() => updater.DownloadAsync(update, _ => { }, default));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task Old_downloads_are_removed()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "CodexManager-Setup-0.1.0-x64.exe"), "old");
        Assert.Null(await Updater("0.2.0").CheckAsync(default));
        Assert.Empty(Directory.GetFiles(_folder));
    }

    [Fact]
    public async Task Failed_connection_is_a_readable_error()
    {
        _web[AppUpdater.LatestRelease] = Encoding.UTF8.GetBytes("<html>");
        Assert.Contains("cập nhật", (await Assert.ThrowsAsync<CxmException>(() => Updater().CheckAsync(default))).Message);
    }
}
