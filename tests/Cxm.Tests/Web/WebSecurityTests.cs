using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Cxm.Core.Sessions;
using Cxm.Core.Terminal;
using Cxm.Web;

namespace Cxm.Tests.Web;

public sealed class WebSecurityTests : IAsyncLifetime
{
    private readonly TestHome _home = new();
    private readonly CookieContainer _cookies = new();
    private DateTimeOffset _now = DateTimeOffset.UtcNow;
    private RunningWeb _web = null!;
    private HttpClient _browser = null!;

    public async Task InitializeAsync()
    {
        _home.AddAccounts("acc-a", "acc-b");
        var services = CxmServices.Create(_home.Paths, Fake.Locator, () => new ConPtyHost(80, 25));
        _web = await WebHost.StartAsync(services.Manager, services.Runner, default, () => _now);
        _browser = Client(_cookies);
    }

    public async Task DisposeAsync() { _browser.Dispose(); await _web.DisposeAsync(); _home.Dispose(); }

    private static HttpClient Client(CookieContainer cookies) => new(new SocketsHttpHandler { CookieContainer = cookies, AllowAutoRedirect = false, UseProxy = false });
    private Uri At(string path) => new(_web.CreateOpenUrl(), path);
    private async Task<HttpStatusCode> Get(HttpClient client, Uri uri) => (await client.GetAsync(uri)).StatusCode;

    private async Task SignIn()
    {
        var response = await _browser.GetAsync(_web.CreateOpenUrl());
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location!.OriginalString);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie")).ToLowerInvariant();
        Assert.Contains("httponly", cookie);
        Assert.Contains("samesite=strict", cookie);
    }

    [Fact]
    public void Listens_only_on_127_0_0_1()
    {
        var port = At("/").Port;
        var listener = Assert.Single(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners(), l => l.Port == port);
        Assert.Equal(IPAddress.Loopback, listener.Address);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/_blazor")]
    [InlineData("/_blazor/negotiate")]
    [InlineData("/blazor.web.js")]
    [InlineData("/open")]
    [InlineData("/open?code=sai")]
    public async Task Request_without_session_is_401(string path) => Assert.Equal(HttpStatusCode.Unauthorized, await Get(_browser, At(path)));

    [Fact]
    public async Task One_time_code_works_once_and_expires_after_60_seconds()
    {
        var url = _web.CreateOpenUrl();
        Assert.Equal(HttpStatusCode.Redirect, await Get(_browser, url));
        using var thief = Client(new CookieContainer());
        Assert.Equal(HttpStatusCode.Unauthorized, await Get(thief, url));
        var late = _web.CreateOpenUrl();
        _now += TimeSpan.FromSeconds(61);
        Assert.Equal(HttpStatusCode.Unauthorized, await Get(thief, late));
        Assert.Equal(HttpStatusCode.OK, await Get(_browser, At("/")));
    }

    [Fact]
    public async Task Two_open_pages_do_not_sign_each_other_out()
    {
        await SignIn();
        var services = CxmServices.Create(_home.Paths, Fake.Locator, () => new ConPtyHost(80, 25));
        await using var second = await WebHost.StartAsync(services.Manager, services.Runner, default);
        Assert.Equal(HttpStatusCode.Redirect, await Get(_browser, second.CreateOpenUrl()));
        Assert.Equal(HttpStatusCode.OK, await Get(_browser, At("/")));
        Assert.Equal(HttpStatusCode.OK, await Get(_browser, new Uri(second.CreateOpenUrl(), "/")));
    }

    [Theory]
    [InlineData("Host", "evil.example")]
    [InlineData("Host", "localhost")]
    [InlineData("Origin", "https://evil.example")]
    [InlineData("Origin", "null")]
    public async Task Foreign_Host_or_Origin_is_403(string header, string value)
    {
        await SignIn();
        foreach (var path in new[] { "/", "/_blazor/negotiate?negotiateVersion=1" })
        {
            using var request = new HttpRequestMessage(path == "/" ? HttpMethod.Get : HttpMethod.Post, At(path));
            request.Headers.TryAddWithoutValidation(header, value);
            Assert.Equal(HttpStatusCode.Forbidden, (await _browser.SendAsync(request)).StatusCode);
        }
    }

    [Fact]
    public async Task Page_shows_accounts_but_never_tokens_or_terminal()
    {
        await SignIn();
        var response = await _browser.GetAsync(At("/"));
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("acc-b", html);
        Assert.DoesNotContain("SECRET", html);
        Assert.DoesNotContain("Phiên mới", html);
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("no-store", string.Join(",", response.Headers.GetValues("Cache-Control")));
        Assert.Equal(HttpStatusCode.OK, await Get(_browser, At("/blazor.web.js")));
        Assert.Equal(HttpStatusCode.OK, await Get(_browser, At("/cxm.css")));
    }

    [Fact]
    public async Task Stops_listening_when_disposed()
    {
        var port = At("/").Port;
        await _web.DisposeAsync();
        using var socket = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => socket.ConnectAsync(IPAddress.Loopback, port));
    }
}
