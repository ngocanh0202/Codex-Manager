using System.Diagnostics;
using System.Text.Json.Nodes;
using Cxm.Core.Quota;
using Cxm.Core.Storage;

namespace Cxm.Tests.Quota;

public sealed class QuotaServiceTests : IDisposable
{
    private readonly TestHome _home = new();
    private readonly Fake _fake;
    private readonly QuotaService _quota;

    public QuotaServiceTests()
    {
        _fake = new Fake(_home);
        _quota = Service(TimeSpan.FromSeconds(20));
        _home.AddAccounts("a", "b");
    }

    private QuotaService Service(TimeSpan timeout) =>
        new(_home.Paths, _home.State, _home.Accounts, new CxmLock(_home.Paths), Fake.Locator, timeout);

    public void Dispose() => _home.Dispose();

    private void Quotas(JsonNode a, JsonNode b, bool rotate = false) =>
        _fake.Script(new { quotas = new { a, b }, rotateTokens = rotate, models = new { a = new[] { "big", "small" }, b = new[] { "small" } } });

    [Fact]
    public async Task Reads_each_account_using_the_right_home_and_leaves_no_process()
    {
        Quotas(Fake.Quota("plus-exhausted"), Fake.Quota("free-available"));
        Assert.Equal(QuotaStatus.Exhausted, (await _quota.ReadAsync("a", default)).Status);
        Assert.Equal(QuotaStatus.Available, (await _quota.ReadAsync("b", default)).Status);
        Assert.Equal([_home.Paths.CodexHome, _home.Paths.AccountHome("b")], _fake.Log().Select(entry => entry.Home));
        Assert.All(_fake.Log(), entry => Assert.Throws<ArgumentException>(() => Process.GetProcessById(entry.Pid)));
    }

    [Fact]
    public async Task Active_account_is_read_from_its_own_home_after_a_login_outside_the_tool()
    {
        Quotas(Fake.Quota("plus-available"), Fake.Quota("plus-available"));
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("stranger"));
        Assert.Equal(QuotaStatus.Available, (await _quota.ReadAsync("a", default)).Status);
        Assert.Equal(_home.Paths.AccountHome("a"), _fake.Log().Single().Home);
    }

    [Fact]
    public async Task Refreshed_token_stays_with_the_account()
    {
        Quotas(Fake.Quota("plus-available"), Fake.Quota("plus-available"), rotate: true);
        await _quota.ReadAsync("b", default);
        Assert.StartsWith("SECRET-rotated-", TestHome.RefreshToken(_home.Paths.AccountAuth("b")));
    }

    [Theory]
    [InlineData("codex account authentication required to read rate limits")]
    [InlineData("failed to fetch codex rate limits: GET https://chatgpt.com/backend-api/wham/usage failed: 401 Unauthorized; body={}")]
    public async Task Expired_login_returns_NeedsLogin(string message)
    {
        Quotas(message, message);
        Assert.Equal(QuotaStatus.NeedsLogin, (await _quota.ReadAsync("b", default)).Status);
    }

    [Fact]
    public async Task Missing_login_returns_NeedsLogin()
    {
        Quotas(1, 1);
        File.Delete(_home.Paths.AccountAuth("b"));
        Assert.Equal(QuotaStatus.NeedsLogin, (await _quota.ReadAsync("b", default)).Status);
    }

    [Fact]
    public async Task Timeout_or_network_error_returns_Unknown()
    {
        Quotas("hang", "failed to fetch codex rate limits: 503");
        var watch = Stopwatch.StartNew();
        Assert.Equal(QuotaStatus.Unknown, (await Service(TimeSpan.FromSeconds(1)).ReadAsync("a", default)).Status);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0.9, 8);
        Assert.Equal(QuotaStatus.Unknown, (await _quota.ReadAsync("b", default)).Status);
    }

    [Fact]
    public async Task Models_are_listed_per_account_with_the_default_first()
    {
        Quotas(1, 1);
        Assert.Equal(["big", "small"], await _quota.ReadModelsAsync("a", default));
        Assert.Equal(["small"], await _quota.ReadModelsAsync("b", default));
    }
}
