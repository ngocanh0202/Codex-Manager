using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using Cxm.Core.Storage;

namespace Cxm.Tests.Storage;

public sealed class StorageTests : IDisposable
{
    private readonly TestHome _home = new();
    public void Dispose() => _home.Dispose();

    [Fact]
    public void TryRead_reads_account_and_user_from_id_token()
    {
        var identity = AuthIdentity.TryRead(_home.WriteAuth("u1", "a1"));
        Assert.Equal(new AuthIdentity("a1", "u1", "u1@example.com", "plus"), identity);
    }

    [Theory]
    [InlineData("""{"auth_mode":"apikey","OPENAI_API_KEY":"SECRET-KEY","tokens":null}""")]
    [InlineData("{\"tokens\":{\"id_token\":\"abc\"}}")]
    [InlineData("{ half")]
    [InlineData("")]
    public void TryRead_returns_null_for_api_key_or_corrupt_file(string content)
    {
        var file = Path.Combine(_home.Root, "x.json");
        File.WriteAllText(file, content);
        Assert.Null(AuthIdentity.TryRead(file));
        Assert.Null(AuthIdentity.TryRead(Path.Combine(_home.Root, "missing.json")));
    }

    [Fact]
    public void Same_workspace_different_users_are_different_identities()
    {
        var first = AuthIdentity.TryRead(_home.WriteAuth("u1", "team"))!;
        Assert.False(first.SameAs(AuthIdentity.TryRead(_home.WriteAuth("u2", "team"))!));
        Assert.True(first.SameAs(AuthIdentity.TryRead(_home.WriteAuth("u1", "team", "other"))!));
    }

    [Fact]
    public void Exception_text_never_contains_token()
    {
        var file = Path.Combine(_home.Root, "bad.json");
        File.WriteAllText(file, "{\"tokens\":{\"refresh_token\":\"SECRET-REFRESH\"");
        var error = Assert.Throws<CxmException>(() => _home.Accounts.Import("a", file));
        Assert.DoesNotContain("SECRET", error.ToString());
    }

    [Fact]
    public void Save_is_atomic_and_leaves_no_temp_file()
    {
        var state = new CxmState("a", ["a", "b"], [@"D:\Dự án"], true);
        _home.State.Save(state);
        _home.State.Save(state with { ActiveAccount = "b" });
        var loaded = _home.State.Load();
        Assert.Equal("b", loaded.ActiveAccount);
        Assert.Equal(["a", "b"], loaded.Accounts);
        Assert.Equal([@"D:\Dự án"], loaded.RecentProjects);
        Assert.True(loaded.RiskAccepted);
        Assert.Equal(["state.json"], Directory.GetFiles(_home.Paths.CxmHome).Select(Path.GetFileName));
    }

    [Fact]
    public void Concurrent_updates_do_not_lose_each_other()
    {
        StateStore[] stores = [new(_home.Paths), new(_home.Paths)];
        Parallel.For(0, 60, i => stores[i % 2].Update(state => state with { RecentProjects = [.. state.RecentProjects, $"p{i}"] }));
        Assert.Equal(60, _home.State.Load().RecentProjects.Count);
    }

    [Fact]
    public void Corrupt_state_is_backed_up_and_rebuilt_from_account_folders()
    {
        _home.AddAccounts("a", "b");
        File.WriteAllText(_home.Paths.StateFile, "{ broken");
        var state = _home.State.Load();
        Assert.Equal(["a", "b"], state.Accounts.Order());
        Assert.Null(state.ActiveAccount);
        Assert.Single(Directory.GetFiles(_home.Paths.CxmHome, "state.json.corrupt-*"));
    }

    [Fact]
    public async Task Second_owner_waits_then_times_out()
    {
        var first = await new CxmLock(_home.Paths).AcquireAsync("switch", TimeSpan.FromSeconds(1), default);
        var second = new CxmLock(_home.Paths);
        await Assert.ThrowsAsync<CxmException>(() => second.AcquireAsync("switch", TimeSpan.FromMilliseconds(200), default));
        using (await second.AcquireAsync("account-a", TimeSpan.FromMilliseconds(200), default)) { }
        var waiting = second.AcquireAsync("switch", TimeSpan.FromSeconds(5), default);
        first.Dispose();
        (await waiting).Dispose();
    }

    [Fact]
    public async Task Lock_is_released_when_owner_process_dies()
    {
        Directory.CreateDirectory(_home.Paths.LocksDirectory);
        var file = Path.Combine(_home.Paths.LocksDirectory, "switch.lock");
        var script = $"$f=[IO.File]::Open('{file}','OpenOrCreate','ReadWrite','None'); 'locked'; Start-Sleep 60";
        using var owner = Process.Start(new ProcessStartInfo("powershell.exe", ["-NoProfile", "-Command", script])
        { RedirectStandardOutput = true, CreateNoWindow = true })!;
        try
        {
            Assert.Equal("locked", await owner.StandardOutput.ReadLineAsync());
            var ours = new CxmLock(_home.Paths);
            await Assert.ThrowsAsync<CxmException>(() => ours.AcquireAsync("switch", TimeSpan.FromMilliseconds(100), default));
            owner.Kill();
            using (await ours.AcquireAsync("switch", TimeSpan.FromSeconds(5), default)) { }
        }
        finally { if (!owner.HasExited) owner.Kill(); }
    }

    [Theory]
    [InlineData("acc-1", true)]
    [InlineData("A_b", true)]
    [InlineData("12345678901234567890123456789012", true)]
    [InlineData("123456789012345678901234567890123", false)]
    [InlineData("", false)]
    [InlineData("a b", false)]
    [InlineData("../x", false)]
    [InlineData("tài", false)]
    [InlineData("acc\n", false)]
    [InlineData("List", false)]
    [InlineData("web", false)]
    public void IsValidName(string name, bool expected) => Assert.Equal(expected, AccountStore.IsValidName(name));

    [Fact]
    public void Import_stores_login_and_forces_file_storage()
    {
        _home.Accounts.Import("a", _home.WriteAuth("u1"));
        Assert.Equal("u1", _home.Accounts.Identity("a")!.UserId);
        Assert.Contains("cli_auth_credentials_store = \"file\"", File.ReadAllText(Path.Combine(_home.Paths.AccountHome("a"), "config.toml")));
        Assert.Equal(["a"], _home.State.Load().Accounts);
    }

    [Fact]
    public void Import_rejects_duplicate_identity_even_with_new_name()
    {
        _home.Accounts.Import("a", _home.WriteAuth("u1"));
        var error = Assert.Throws<CxmException>(() => _home.Accounts.Import("b", _home.WriteAuth("u1", refresh: "new")));
        Assert.Contains("a", error.Message);
        Assert.Throws<CxmException>(() => _home.Accounts.Import("A", _home.WriteAuth("u2")));
        Assert.Equal(["a"], _home.State.Load().Accounts);
    }

    [Fact]
    public void Remove_rejects_active_account()
    {
        _home.AddAccounts("a", "b");
        Assert.Throws<CxmException>(() => _home.Accounts.Remove("a"));
        _home.Accounts.Remove("b");
        Assert.Equal(["a"], _home.State.Load().Accounts);
        Assert.False(Directory.Exists(_home.Paths.AccountHome("b")));
    }

    [Fact]
    public void Home_is_readable_only_by_current_user_and_system()
    {
        _home.State.Save(CxmState.Empty);
        var security = new DirectoryInfo(_home.Paths.CxmHome).GetAccessControl();
        var allowed = security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
            .Select(rule => rule.IdentityReference.Value).Distinct().Order();
        Assert.True(security.AreAccessRulesProtected);
        Assert.Equal(new[] { "S-1-5-18", WindowsIdentity.GetCurrent().User!.Value }.Order(), allowed);
    }
}
