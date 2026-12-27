using System.Diagnostics;
using Cxm.Core.Codex;
using Cxm.Core.Quota;
using Cxm.Core.Storage;
using Cxm.Core.Switching;

namespace Cxm.Tests.Switching;

internal sealed class FakeQuota(Dictionary<string, (QuotaStatus Status, int ResetsAt)> values) : IQuotaService
{
    public List<string> Reads { get; } = [];

    public Task<QuotaSnapshot> ReadAsync(string account, CancellationToken ct)
    {
        Reads.Add(account);
        var (status, resetsAt) = values[account];
        return Task.FromResult(QuotaSnapshot.Without(status) with { AvailableAt = resetsAt > 0 ? DateTimeOffset.FromUnixTimeSeconds(resetsAt) : null });
    }

    public Task<IReadOnlyList<string>?> ReadModelsAsync(string account, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>?>(null);
}

public sealed class SwitchingTests : IDisposable
{
    private const QuotaStatus Ok = QuotaStatus.Available, Full = QuotaStatus.Exhausted;
    private readonly TestHome _home = new();
    private readonly AccountSwitcher _switcher;

    public SwitchingTests() => _switcher = Switcher();
    public void Dispose() => _home.Dispose();

    private AccountSwitcher Switcher() => new(_home.Paths, _home.State, _home.Accounts, new CxmLock(_home.Paths));

    private async Task<(Selection Selection, List<string> Reads)> Next(string? current, params (string, QuotaStatus, int)[] accounts)
    {
        _home.State.Save(CxmState.Empty with { Accounts = [.. accounts.Select(a => a.Item1)] });
        var quota = new FakeQuota(accounts.ToDictionary(a => a.Item1, a => (a.Item2, a.Item3)));
        return (await new AccountSelector(_home.State, quota).NextAsync(current, default), quota.Reads);
    }

    [Fact]
    public async Task Accounts_that_could_not_be_checked_are_mentioned()
    {
        Assert.Equal(new Selection(null, "a", DateTimeOffset.FromUnixTimeSeconds(9), true), (await Next("a", ("a", Full, 9), ("b", QuotaStatus.Unknown, 0))).Selection);
        Assert.False((await Next("a", ("a", Full, 9), ("b", Full, 12))).Selection.SomeUnknown);
    }

    [Fact]
    public async Task Next_wraps_around_in_added_order()
    {
        Assert.Equal("b", (await Next("a", ("a", Ok, 0), ("b", Ok, 0), ("c", Ok, 0))).Selection.Account);
        var (selection, reads) = await Next("c", ("a", Ok, 0), ("b", Ok, 0), ("c", Ok, 0));
        Assert.Equal("a", selection.Account);
        Assert.Equal(["a"], reads);
    }

    [Fact]
    public async Task Next_skips_exhausted_needs_login_and_unknown() =>
        Assert.Equal("e", (await Next("a", ("a", Ok, 0), ("b", Full, 5), ("c", QuotaStatus.NeedsLogin, 0), ("d", QuotaStatus.Unknown, 0), ("e", Ok, 0))).Selection.Account);

    [Fact]
    public async Task All_exhausted_returns_earliest_reset_including_the_current_account()
    {
        Assert.Equal(new Selection(null, "b", DateTimeOffset.FromUnixTimeSeconds(50)), (await Next("a", ("a", Full, 90), ("b", Full, 50), ("c", Full, 70))).Selection);
        Assert.Equal("a", (await Next("a", ("a", Full, 10), ("b", Full, 50))).Selection.EarliestAccount);
        Assert.Equal(new Selection(null, null, null), (await Next("a", ("a", QuotaStatus.Unknown, 0))).Selection);
    }

    [Fact]
    public async Task Switch_saves_refreshed_token_of_old_account()
    {
        _home.AddAccounts("a", "b");
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("a", refresh: "newest"));
        Assert.Equal(SwitchResult.Switched, await _switcher.SwitchAsync("b", default));
        Assert.Equal("SECRET-newest", TestHome.RefreshToken(_home.Paths.AccountAuth("a")));
        AssertActive("b");
    }

    [Fact]
    public async Task Switch_changes_only_auth_json_in_codex_home()
    {
        _home.AddAccounts("a", "b");
        File.WriteAllText(_home.Paths.CodexConfig, "model = \"x\"");
        Directory.CreateDirectory(_home.Paths.CodexSessions);
        File.WriteAllText(Path.Combine(_home.Paths.CodexSessions, "s.jsonl"), "{}");
        string[] Files() => [.. Directory.GetFiles(_home.Paths.CodexHome, "*", SearchOption.AllDirectories).Where(f => f != _home.Paths.CodexAuth)
            .Order().Select(f => f + File.ReadAllText(f) + File.GetLastWriteTimeUtc(f).Ticks)];
        var before = Files();
        await _switcher.SwitchAsync("b", default);
        Assert.Equal(before, Files());
    }

    [Fact]
    public async Task Already_active_and_missing_login_are_reported()
    {
        _home.AddAccounts("a", "b");
        Assert.Equal(SwitchResult.AlreadyActive, await _switcher.SwitchAsync("a", default));
        File.WriteAllText(_home.Paths.AccountAuth("b"), "{}");
        Assert.Equal(SwitchResult.NeedsLogin, await _switcher.SwitchAsync("b", default));
        AssertActive("a");
        await Assert.ThrowsAsync<CxmException>(() => _switcher.SwitchAsync("nobody", default));
    }

    [Theory]
    [InlineData(null, SwitchResult.UnsavedLogin)]
    [InlineData("""{"auth_mode":"apikey","OPENAI_API_KEY":"SECRET-KEY"}""", SwitchResult.UnsupportedLogin)]
    public async Task Manual_login_outside_tool_is_reported_and_changes_nothing(string? content, SwitchResult expected)
    {
        _home.AddAccounts("a", "b");
        content ??= TestHome.Auth("stranger");
        File.WriteAllText(_home.Paths.CodexAuth, content);
        Assert.Equal(expected, await _switcher.SwitchAsync("b", default));
        await _switcher.RecoverAsync(default);
        Assert.Equal(content, File.ReadAllText(_home.Paths.CodexAuth));
        Assert.Equal("SECRET-refresh", TestHome.RefreshToken(_home.Paths.AccountAuth("a")));
    }

    [Fact]
    public async Task First_switch_works_when_codex_was_never_logged_in()
    {
        _home.Accounts.Import("a", _home.WriteAuth("a"));
        Assert.Equal(SwitchResult.Switched, await _switcher.SwitchAsync("a", default));
        AssertActive("a");
    }

    [Fact]
    public async Task Late_token_refresh_by_old_codex_process_is_reconciled()
    {
        _home.AddAccounts("a", "b", "c");
        await _switcher.SwitchAsync("b", default);
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("a", refresh: "late"));
        Assert.Equal(SwitchResult.Switched, await _switcher.SwitchAsync("c", default));
        Assert.Equal("SECRET-late", TestHome.RefreshToken(_home.Paths.AccountAuth("a")));
        AssertActive("c");
    }

    [Fact]
    public async Task Quota_refresh_during_switch_keeps_newest_token()
    {
        _home.AddAccounts("a", "b");
        var fake = new Fake(_home).Script(new { quotas = new { b = Fake.Quota("plus-available") }, rotateTokens = true, quotaDelayMs = 700 });
        var quota = new QuotaService(_home.Paths, _home.State, _home.Accounts, new CxmLock(_home.Paths), Fake.Locator);
        var reading = quota.ReadAsync("b", default);
        while (fake.Log().Count == 0) await Task.Delay(10);
        Assert.Equal(SwitchResult.Switched, await _switcher.SwitchAsync("b", default));
        await reading;
        Assert.StartsWith("SECRET-rotated-", TestHome.RefreshToken(_home.Paths.CodexAuth));
    }

    [Theory]
    [InlineData("old-saved", "a")]
    [InlineData("login-replaced", "b")]
    [InlineData("state-saved", "b")]
    public async Task Crash_after_each_step_then_Recover_loses_no_login(string step, string expectedActive)
    {
        _home.AddAccounts("a", "b");
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("a", refresh: "newest"));
        _switcher.Checkpoint = reached => { if (reached == step) throw new InvalidOperationException("crash"); };
        await Assert.ThrowsAsync<InvalidOperationException>(() => _switcher.SwitchAsync("b", default));
        await Switcher().RecoverAsync(default);
        AssertActive(expectedActive);
        Assert.Equal("SECRET-newest", TestHome.RefreshToken(_home.Paths.AccountAuth("a")));
        Assert.Equal("SECRET-refresh", TestHome.RefreshToken(_home.Paths.AccountAuth("b")));
    }

    [Fact]
    public async Task Missing_codex_auth_restores_from_active_account()
    {
        _home.AddAccounts("a", "b");
        File.Delete(_home.Paths.CodexAuth);
        await _switcher.RecoverAsync(default);
        AssertActive("a");
    }

    [Fact]
    public async Task Keyring_storage_is_refused()
    {
        _home.AddAccounts("a", "b");
        File.WriteAllText(_home.Paths.CodexConfig, "cli_auth_credentials_store = \"keyring\"");
        await Assert.ThrowsAsync<CxmException>(() => _switcher.SwitchAsync("b", default));
    }

    [Fact]
    public void Own_process_tree_is_not_counted_as_other_codex()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_home.Root, "bin")).FullName;
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), Path.Combine(folder, "cxmprobe.exe"));
        var processes = new CodexProcesses("cxmprobe");
        using var other = Process.Start(new ProcessStartInfo(Path.Combine(folder, "cxmprobe.exe"), "-t 127.0.0.1") { CreateNoWindow = true })!;
        try
        {
            Assert.Equal(1, processes.CountOthers(null));
            Assert.Equal(0, processes.CountOthers(other.Id));
            Assert.Equal(0, processes.CountOthers(Environment.ProcessId));
        }
        finally { other.Kill(); other.WaitForExit(); }
    }

    private void AssertActive(string name)
    {
        Assert.Equal(name, _home.State.Load().ActiveAccount);
        Assert.Equal(name, AuthIdentity.TryRead(_home.Paths.CodexAuth)!.UserId);
    }
}
