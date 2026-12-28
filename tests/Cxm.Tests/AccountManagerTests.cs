using Cxm.Core.Quota;
using Cxm.Core.Switching;
using Cxm.Core.Terminal;

namespace Cxm.Tests;

public sealed class AccountManagerTests : IDisposable
{
    private readonly TestHome _home = new();
    private readonly Fake _fake;
    private readonly AccountManager _manager;
    private int _changes;

    public AccountManagerTests()
    {
        _fake = new Fake(_home);
        _manager = CxmServices.Create(_home.Paths, Fake.Locator, () => new ConPtyHost(80, 25)).Manager;
        _manager.Changed += () => Interlocked.Increment(ref _changes);
    }

    public void Dispose() => _home.Dispose();

    [Fact]
    public async Task Refresh_runs_at_most_one_read_per_account()
    {
        _home.AddAccounts("a", "b", "c", "d", "e");
        _fake.Script(new { quotas = new { a = Fake.Quota("plus-available") }, quotaDelayMs = 300 });
        await Task.WhenAll(_manager.RefreshAsync(default), _manager.RefreshAsync(default));
        Assert.Equal(5, _fake.Log().Count);
        Assert.Equal(QuotaStatus.Available, _manager.Accounts[0].Quota!.Status);
        Assert.True(_changes > 0);
    }

    [Fact]
    public async Task Accounts_show_order_email_and_active()
    {
        _home.AddAccounts("a", "b");
        await _manager.InitializeAsync(default);
        Assert.Equal([new AccountView("a", "a@example.com", true, null), new AccountView("b", "b@example.com", false, null)], _manager.Accounts);
    }

    [Fact]
    public async Task First_added_account_becomes_active()
    {
        _fake.Script(new { loginAuth = TestHome.Auth("u1"), quotas = new { u1 = Fake.Quota("plus-available") } });
        await _manager.AddAsync("a", useCurrent: false, default);
        Assert.True(Assert.Single(_manager.Accounts).IsActive);
        Assert.Equal(QuotaStatus.Available, _manager.Accounts[0].Quota!.Status);
    }

    [Fact]
    public async Task Adding_an_account_never_replaces_an_unsaved_codex_login()
    {
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("stranger"));
        _fake.Script(new { loginAuth = TestHome.Auth("u1") });
        await _manager.AddAsync("a", useCurrent: false, default);
        Assert.False(_manager.Accounts[0].IsActive);
        Assert.Equal(TestHome.Auth("stranger"), File.ReadAllText(_home.Paths.CodexAuth));
        Assert.True(await _manager.HasUnsavedLoginAsync());
    }

    [Fact]
    public async Task Startup_deletes_login_folders_left_by_a_crash_but_not_one_in_use()
    {
        var stale = Directory.CreateDirectory(Path.Combine(_home.Paths.TempDirectory, Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(stale, "auth.json"), TestHome.Auth("left"));
        _fake.Script(new { loginHangs = true });
        using var stop = new CancellationTokenSource();
        var adding = _manager.AddAsync("moi", false, stop.Token);
        while (!_fake.Log().Any(entry => entry.Args is ["login"])) await Task.Delay(20);
        var used = _fake.Log().Single(entry => entry.Args is ["login"]).Home;
        try
        {
            await _manager.InitializeAsync(default);
            Assert.Equal([used], Directory.GetDirectories(_home.Paths.TempDirectory));
        }
        finally
        {
            stop.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adding);
        }
    }

    [Fact]
    public async Task Model_is_saved_per_account_and_forgotten_with_it()
    {
        _home.AddAccounts("a", "b");
        _fake.Script(new { models = new { b = new[] { "small", "tiny" } } });
        Assert.Equal(["small", "tiny"], await _manager.ReadModelsAsync("b", default));
        await Assert.ThrowsAsync<CxmException>(() => _manager.SetModelAsync("b", "sai", default));
        await _manager.SetModelAsync("b", "tiny", default);
        Assert.Equal([null, "tiny"], _manager.Accounts.Select(account => account.Model));
        await _manager.SetModelAsync("b", null, default);
        Assert.Null(_manager.Accounts[1].Model);
        await _manager.SetModelAsync("b", "tiny", default);
        await _manager.RemoveAsync("b", default);
        Assert.Empty(_home.State.Load().Models!);
    }

    [Fact]
    public async Task Account_stays_when_its_login_cannot_be_deleted()
    {
        _home.AddAccounts("a", "b");
        using (File.Open(_home.Paths.AccountAuth("b"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("đang được dùng", (await Assert.ThrowsAsync<CxmException>(() => _manager.RemoveAsync("b", default))).Message);
        Assert.Equal(["a", "b"], _home.State.Load().Accounts);
        await _manager.RemoveAsync("b", default);
        Assert.False(Directory.Exists(_home.Paths.AccountHome("b")));
    }

    [Fact]
    public async Task Rename_keeps_login_model_place_and_quota()
    {
        _home.AddAccounts("a", "b", "c");
        _fake.Script(new { quotas = new { b = Fake.Quota("plus-available") }, models = new { b = new[] { "small" } } });
        await _manager.RefreshAsync(default);
        await _manager.SetModelAsync("b", "small", default);
        await _manager.RenameAsync("b", "congty", default);
        Assert.Equal(["a", "congty", "c"], _manager.Accounts.Select(account => account.Name));
        var renamed = _manager.Accounts[1];
        Assert.Equal(("b@example.com", "small", QuotaStatus.Available), (renamed.Email, renamed.Model, renamed.Quota!.Status));
        Assert.False(Directory.Exists(_home.Paths.AccountHome("b")));
        Assert.Equal(["congty"], _home.State.Load().Models!.Keys);
    }

    [Fact]
    public async Task Renamed_active_account_stays_active_and_can_be_switched_back_to()
    {
        _home.AddAccounts("a", "b");
        await _manager.RenameAsync("a", "chinh", default);
        Assert.Equal("chinh", _home.State.Load().ActiveAccount);
        await _manager.UseAsync("b", default);
        Assert.Equal(SwitchResult.Switched, await _manager.UseAsync("chinh", default));
    }

    [Fact]
    public async Task Changing_only_the_case_of_a_name_never_loses_the_login()
    {
        _home.AddAccounts("a", "b");
        await _manager.RenameAsync("b", "B", default);
        Assert.Equal(["a", "B"], _manager.Accounts.Select(account => account.Name));
        Assert.Equal("b@example.com", _manager.Accounts[1].Email);
    }

    [Theory]
    [InlineData("b", "A", "Đã có")]
    [InlineData("b", "có dấu", "không dấu")]
    [InlineData("x", "y", "Không có")]
    public async Task Impossible_rename_changes_nothing(string name, string newName, string problem)
    {
        _home.AddAccounts("a", "b");
        Assert.Contains(problem, (await Assert.ThrowsAsync<CxmException>(() => _manager.RenameAsync(name, newName, default))).Message);
        Assert.Equal(["a@example.com", "b@example.com"], _manager.Accounts.Select(account => account.Email));
    }

    [Theory]
    [InlineData("a", "c", "b c a d")]
    [InlineData("d", "b", "a d b c")]
    [InlineData("a", "a", "a b c d")]
    [InlineData("a", "gone", "a b c d")]
    public async Task Moved_account_takes_the_place_of_the_other(string name, string target, string expected)
    {
        _home.AddAccounts("a", "b", "c", "d");
        await _manager.MoveAsync(name, target, default);
        Assert.Equal(expected, string.Join(' ', _home.State.Load().Accounts));
        Assert.Equal("a", _home.State.Load().ActiveAccount);
    }

    [Fact]
    public async Task Api_key_login_explains_how_to_continue()
    {
        _home.AddAccounts("a", "b");
        File.WriteAllText(_home.Paths.CodexAuth, """{"auth_mode":"apikey","OPENAI_API_KEY":"SECRET"}""");
        Assert.Contains("codex logout", Cxm.UI.QuotaText.Problem(await _manager.UseAsync("b", default)));
        Assert.Contains("SECRET", File.ReadAllText(_home.Paths.CodexAuth));
    }

    [Fact]
    public async Task Use_and_remove()
    {
        _home.AddAccounts("a", "b");
        _fake.Script(new { });
        Assert.Equal(SwitchResult.Switched, await _manager.UseAsync("b", default));
        await _manager.RemoveAsync("a", default);
        Assert.Equal("b", Assert.Single(_manager.Accounts).Name);
    }
}
