using Cxm.Cli;
using Cxm.Core.Sessions;
using Cxm.Core.Storage;

namespace Cxm.Tests.Cli;

public sealed class CliTests : IDisposable
{
    private readonly TestHome _home = new();
    private readonly Fake _fake;
    private readonly StringWriter _out = new(), _error = new();

    public CliTests()
    {
        _fake = new Fake(_home).Script(new { });
        _home.State.Save(CxmState.Empty with { RiskAccepted = true });
    }

    public void Dispose() => _home.Dispose();

    private Task<int> Run(string input, params string[] args)
    {
        var services = CxmServices.Create(_home.Paths, Fake.Locator, () => new ConsoleHost(), watchInterval: TimeSpan.FromMilliseconds(50));
        return new CliApp(services, new StringReader(input), _out, _error, _home.Root).RunAsync(args, new CancellationTokenSource(TimeSpan.FromSeconds(30)).Token);
    }

    private List<Fake.Entry> Starts() => [.. _fake.Log().Where(entry => entry.Event == "start" && entry.Args is not (["app-server"] or ["login"]))];

    [Fact]
    public async Task List_matches_spec_columns()
    {
        _home.AddAccounts("acc1", "acc2");
        _fake.Script(new { quotas = new { acc1 = Fake.Quota("plus-exhausted"), acc2 = Fake.Quota("free-available") } });
        Assert.Equal(0, await Run("", "list"));
        var lines = _out.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Matches(@"^\s+TÊN\s+GÓI\s+HẠN MỨC\s+TRẠNG THÁI$", lines[0]);
        Assert.Matches(@"^\* acc1\s+plus\s+5 giờ còn 0% \(hồi .+\), Tuần còn 76% \(hồi .+\)\s+hết quota$", lines[1]);
        Assert.Matches(@"^  acc2\s+free\s+30 ngày còn 100% \(hồi .+\)\s+sẵn sàng$", lines[2]);
    }

    [Fact]
    public async Task Add_use_remove_round_trip()
    {
        foreach (var name in new[] { "u1", "u2" })
        {
            _fake.Script(new { loginAuth = TestHome.Auth(name) });
            Assert.Equal(0, await Run("", "add", name));
        }
        Assert.Equal("u1", _home.State.Load().ActiveAccount);
        Assert.Equal(0, await Run("", "use", "u2"));
        Assert.Equal("u2", _home.State.Load().ActiveAccount);
        Assert.Equal(1, await Run("k\n", "remove", "u1"));
        Assert.Equal(["u1", "u2"], _home.State.Load().Accounts);
        Assert.Equal(0, await Run("c\n", "remove", "u1"));
        Assert.Equal(["u2"], _home.State.Load().Accounts);
    }

    [Fact]
    public async Task Model_can_be_listed_chosen_and_reset()
    {
        _home.AddAccounts("u1");
        _fake.Script(new { models = new { u1 = new[] { "small", "tiny" } } });
        Assert.Equal(0, await Run("", "model", "u1", "tiny"));
        Assert.Equal("tiny", _home.State.Load().Models!["u1"]);
        Assert.Equal(0, await Run("", "model", "u1"));
        Assert.Contains("* tiny", _out.ToString());
        Assert.Equal(1, await Run("", "model", "u1", "sai"));
        Assert.Equal(0, await Run("", "model", "u1", "--default"));
        Assert.Empty(_home.State.Load().Models!);
    }

    [Fact]
    public async Task Errors_go_to_stderr_with_exit_code_1()
    {
        Assert.Equal(1, await Run("", "use", "nobody"));
        Assert.Contains("Không có tài khoản tên 'nobody'", _error.ToString());
        Assert.Equal(2, await Run("", "add"));
        Assert.Contains("cxm add <tên>", _error.ToString());
    }

    [Fact]
    public async Task Unknown_words_are_passed_to_codex_and_its_exit_code_is_returned()
    {
        _fake.Script(new { exitCode = 9 });
        Assert.Equal(9, await Run("", "sửa lỗi"));
        var start = Assert.Single(Starts());
        Assert.Equal(["sửa lỗi", "--no-daemon"], start.Args);
        Assert.Equal(_home.Root, start.Cwd);
    }

    [Fact]
    public async Task Other_codex_commands_are_passed_unchanged()
    {
        _fake.Script(new { exitCode = 0 });
        await Run("", "exec", "việc");
        Assert.Equal(["exec", "việc"], Assert.Single(Starts()).Args);
    }

    [Fact]
    public async Task Risk_must_be_accepted_once()
    {
        _home.State.Save(CxmState.Empty);
        _fake.Script(new { exitCode = 0 });
        Assert.Equal(1, await Run("k\n"));
        Assert.Empty(Starts());
        Assert.Contains("Điều khoản của OpenAI", _error.ToString());
        Assert.Equal(0, await Run("c\n"));
        Assert.True(_home.State.Load().RiskAccepted);
        Assert.Equal(0, await Run(""));
    }

    [Fact]
    public async Task Ending_cxm_during_a_login_ends_the_login_too()
    {
        _fake.Script(new { loginHangs = true });
        var info = new System.Diagnostics.ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "cxm.exe"), ["add", "u1"]) { CreateNoWindow = true };
        (info.Environment["CXM_HOME"], info.Environment["CODEX_HOME"], info.Environment["CXM_CODEX"]) = (_home.Paths.CxmHome, _home.Paths.CodexHome, Fake.Executable);
        using var cxm = System.Diagnostics.Process.Start(info)!;
        Fake.Entry? login = null;
        for (var i = 0; i < 500 && login is null; i++) { await Task.Delay(20); login = _fake.Log().FirstOrDefault(entry => entry.Args is ["login"]); }
        using var process = System.Diagnostics.Process.GetProcessById(login!.Pid);
        cxm.Kill();
        try { Assert.True(process.WaitForExit(3000)); }
        finally { if (!process.HasExited) process.Kill(); }
    }

    [Fact]
    public async Task Add_without_codex_does_not_ask_to_sign_in()
    {
        var services = CxmServices.Create(_home.Paths, new Cxm.Core.Codex.CodexLocator(Path.Combine(_home.Root, "none.exe"), ""), () => new ConsoleHost());
        Assert.Equal(1, await new CliApp(services, new StringReader(""), _out, _error, _home.Root).RunAsync(["add", "u1"], default));
        Assert.Contains("Không tìm thấy Codex", _error.ToString());
        Assert.DoesNotContain("trình duyệt", _error.ToString());
    }

    [Fact]
    public async Task Notices_wait_until_codex_has_left_the_screen()
    {
        _home.AddAccounts("a", "b");
        var full = Fake.Quota("plus-exhausted");
        var good = Fake.Quota("plus-available");
        _fake.Script(new { quotas = new { a = good, b = full }, limited = new[] { "a" }, turnLengthMs = 900, closesAfterMs = 5000 });
        var run = Run("");
        while (Starts().Count == 0) await Task.Delay(20);
        _fake.Script(new { quotas = new { a = full, b = full } });
        while (!_fake.Log().Any(entry => entry.Event == "turn-done")) await Task.Delay(20);
        await Task.Delay(3000);
        Assert.Equal("", _error.ToString());
        await run;
        Assert.Contains("Mọi tài khoản đều hết quota", _error.ToString());
    }

    [Fact]
    public async Task Auto_switch_resumes_in_same_console()
    {
        _home.AddAccounts("a", "b");
        var good = Fake.Quota("plus-available");
        _fake.Script(new { quotas = new { a = good, b = good }, limited = new[] { "a" }, turnLengthMs = 900, exitCode = 0 });
        var run = Run("");
        while (Starts().Count == 0) await Task.Delay(20);
        _fake.Script(new { quotas = new { a = Fake.Quota("plus-exhausted"), b = good }, exitCode = 0 });
        Assert.Equal(0, await run);
        Assert.Equal(["a", "b"], Starts().Select(start => start.User));
        Assert.Contains("Đã chuyển từ a sang b", _error.ToString());
    }
}
