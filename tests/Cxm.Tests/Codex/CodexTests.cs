using System.Diagnostics;
using Cxm.Core.Codex;
using Cxm.Core.Storage;

namespace Cxm.Tests.Codex;

public sealed class CodexTests : IDisposable
{
    private readonly TestHome _home = new();
    private readonly Fake _fake;
    private readonly CodexLogin _login;

    public CodexTests()
    {
        _fake = new Fake(_home);
        _login = new CodexLogin(_home.Paths, _home.Accounts, _home.State, new CxmLock(_home.Paths), Fake.Locator);
    }

    public void Dispose() => _home.Dispose();

    [Fact]
    public async Task Finds_native_exe_behind_npm_shim()
    {
        var npm = Path.Combine(_home.Root, "npm có dấu");
        var bin = Path.Combine(npm, @"node_modules\@openai\codex\node_modules\@openai\codex-win32-x64\vendor\x86_64-pc-windows-msvc\bin");
        CopyFakeCodex(bin);
        File.WriteAllText(Path.Combine(npm, "codex.cmd"), "@echo off");
        var found = await new CodexLocator(null, $@"C:\khong-co;{npm}").FindAsync(default);
        Assert.Equal(new CodexInstall(Path.Combine(bin, "codex.exe"), "0.180.0"), found);
    }

    [Fact]
    public async Task Finds_codex_exe_directly_on_path()
    {
        var bin = Path.Combine(_home.Root, "bin");
        CopyFakeCodex(bin);
        Assert.Equal(Path.Combine(bin, "codex.exe"), (await new CodexLocator(null, bin).FindAsync(default))!.Executable);
    }

    [Fact]
    public async Task Skips_broken_codex_and_returns_null_when_missing()
    {
        var bin = Path.Combine(_home.Root, "bin");
        Directory.CreateDirectory(bin);
        File.WriteAllText(Path.Combine(bin, "codex.exe"), "not a program");
        Assert.Null(await new CodexLocator(null, bin).FindAsync(default));
    }

    [Fact]
    public async Task Login_runs_in_temporary_home_then_moves_into_place()
    {
        _fake.Script(new { loginAuth = TestHome.Auth("u1") });
        await _login.AddAsync("a", default);
        Assert.Equal("u1", _home.Accounts.Identity("a")!.UserId);
        var entry = Assert.Single(_fake.Log());
        Assert.StartsWith(_home.Paths.TempDirectory, entry.Home);
        Assert.Equal(["login"], entry.Args);
        Assert.Empty(Directory.GetFileSystemEntries(_home.Paths.TempDirectory));
        Assert.False(File.Exists(_home.Paths.CodexAuth));
    }

    [Fact]
    public async Task Failed_login_leaves_nothing_behind()
    {
        _fake.Script(new { });
        await Assert.ThrowsAsync<CxmException>(() => _login.AddAsync("a", default));
        AssertNothingSaved();
    }

    [Fact]
    public async Task Cancelled_login_stops_codex_and_leaves_nothing_behind()
    {
        _fake.Script(new { loginHangs = true });
        using var cancel = new CancellationTokenSource();
        var adding = _login.AddAsync("a", cancel.Token);
        while (_fake.Log().Count == 0) await Task.Delay(20);
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adding);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(_fake.Log()[0].Pid));
        AssertNothingSaved();
    }

    [Fact]
    public async Task Invalid_name_is_rejected_before_opening_the_browser()
    {
        _fake.Script(new { loginAuth = TestHome.Auth("u1") });
        await Assert.ThrowsAsync<CxmException>(() => _login.AddAsync("a b", default));
        Assert.Empty(_fake.Log());
    }

    [Fact]
    public async Task Login_with_already_saved_account_is_rejected()
    {
        _home.AddAccounts("a");
        _fake.Script(new { loginAuth = TestHome.Auth("a") });
        await Assert.ThrowsAsync<CxmException>(() => _login.AddAsync("b", default));
        Assert.Equal(["a"], _home.State.Load().Accounts);
    }

    [Fact]
    public async Task ReLogin_with_different_identity_is_rejected_and_keeps_old_login()
    {
        _home.AddAccounts("a");
        _fake.Script(new { loginAuth = TestHome.Auth("other") });
        await Assert.ThrowsAsync<CxmException>(() => _login.ReLoginAsync("a", default));
        Assert.Equal("a", _home.Accounts.Identity("a")!.UserId);
    }

    [Fact]
    public async Task ReLogin_of_active_account_also_updates_codex()
    {
        _home.AddAccounts("a", "b");
        _fake.Script(new { loginAuth = TestHome.Auth("a", refresh: "new") });
        await _login.ReLoginAsync("a", default);
        Assert.Equal("SECRET-new", TestHome.RefreshToken(_home.Paths.AccountAuth("a")));
        Assert.Equal("SECRET-new", TestHome.RefreshToken(_home.Paths.CodexAuth));
    }

    [Fact]
    public async Task AddCurrent_saves_codex_login_as_active()
    {
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("u1"));
        await _login.AddCurrentAsync("a", default);
        Assert.Equal("a", _home.State.Load().ActiveAccount);
        Assert.Equal("u1", _home.Accounts.Identity("a")!.UserId);
    }

    [Theory]
    [InlineData("keyring")]
    [InlineData("auto")]
    public async Task AddCurrent_rejects_keyring_storage_with_instructions(string mode)
    {
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("u1"));
        File.WriteAllText(_home.Paths.CodexConfig, $"model = \"x\"\ncli_auth_credentials_store = '{mode}' # note\n[tui]\n");
        var error = await Assert.ThrowsAsync<CxmException>(() => _login.AddCurrentAsync("a", default));
        Assert.Contains("cli_auth_credentials_store = \"file\"", error.Message);
    }

    private void AssertNothingSaved()
    {
        Assert.Empty(_home.State.Load().Accounts);
        Assert.False(Directory.Exists(_home.Paths.AccountHome("a")));
        Assert.Empty(Directory.GetFileSystemEntries(_home.Paths.TempDirectory));
    }

    private static void CopyFakeCodex(string directory)
    {
        Directory.CreateDirectory(directory);
        foreach (var file in Directory.GetFiles(AppContext.BaseDirectory, "FakeCodex.*")) File.Copy(file, Path.Combine(directory, Path.GetFileName(file)));
        File.Copy(Fake.Executable, Path.Combine(directory, "codex.exe")); // the host still loads FakeCodex.dll beside it
    }
}
