using System.Collections.Concurrent;
using System.Diagnostics;
using Cxm.Core.Quota;
using Cxm.Core.Sessions;
using Cxm.Core.Storage;
using Cxm.Core.Switching;
using Cxm.Core.Terminal;

namespace Cxm.Tests.Sessions;

public abstract class SessionRunnerTestBase : IDisposable
{
    protected readonly TestHome _home = new();
    protected readonly Fake _fake;
    protected readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(40));
    protected readonly ConcurrentQueue<RunnerNotice> _notices = new();
    protected readonly string _project;

    protected SessionRunnerTestBase()
    {
        _fake = new Fake(_home);
        _project = Directory.CreateDirectory(Path.Combine(_home.Root, "Dự án")).FullName;
        _home.AddAccounts("a", "b", "c");
    }

    public void Dispose() { _stop.Cancel(); _stop.Dispose(); _home.Dispose(); }

    private sealed class NoProcesses(int count) : Cxm.Core.Codex.ICodexProcesses { public int CountOthers(int? ownRootPid) => count; }

    protected SessionRunner Runner(int others = 0)
    {
        var services = CxmServices.Create(_home.Paths, Fake.Locator, () => new ConPtyHost(80, 25), new NoProcesses(others), TimeSpan.FromMilliseconds(50));
        services.Runner.Notice += _notices.Enqueue;
        return services.Runner;
    }

    protected static object Quotas(string a = "plus-available", string b = "plus-available", string c = "plus-available") =>
        new { a = Q(a), b = Q(b), c = Q(c) };
    private static System.Text.Json.Nodes.JsonNode Q(string name) => name.Contains('-') ? Fake.Quota(name) : name;

    /// <summary>Every interactive Codex start, in order.</summary>
    protected List<Fake.Entry> Starts() => [.. _fake.Log().Where(entry => entry.Event == "start" && entry.Args is not ["app-server"])];
    protected int TurnsDone => _fake.Log().Count(entry => entry.Event == "turn-done");

    protected async Task Until(Func<bool> condition)
    {
        while (!condition())
        {
            try { await Task.Delay(25, _stop.Token); }
            catch (OperationCanceledException) { Assert.Fail($"timed out; notices: {string.Join(", ", _notices)}; starts: {string.Join(" | ", Starts().Select(s => s.User + ":" + string.Join(' ', s.Args)))}; log: {string.Join(" | ", _fake.Log())}"); }
        }
    }

    protected string SessionId() => Path.GetFileNameWithoutExtension(Directory.GetFiles(_home.Paths.CodexSessions, "*.jsonl", SearchOption.AllDirectories).Single())[^36..];

    protected async Task Stop(Task run)
    {
        _stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.All(Starts(), entry => Assert.Throws<ArgumentException>(() => Process.GetProcessById(entry.Pid)));
    }

    /// <summary>"a" has quota when Codex opens and runs out during the first turn.</summary>
    protected async Task<Task<int>> StartThenExhaustA(SessionRunner runner, object after, params string[] arguments)
    {
        _fake.Script(new { quotas = Quotas(), limited = new[] { "a" }, turnLengthMs = 900 });
        var run = runner.RunAsync(_project, arguments, _stop.Token);
        await Until(() => Starts().Count == 1);
        _fake.Script(after);
        return run;
    }
}

public sealed class SessionRunnerSwitchTests : SessionRunnerTestBase
{
    [Fact]
    public async Task Exhausted_account_switches_and_resumes_same_session()
    {
        var run = await StartThenExhaustA(Runner(others: 2), new { quotas = Quotas("plus-exhausted", "plus-exhausted") }, "-s", "read-only", "sửa lỗi");
        await Until(() => TurnsDone == 2);
        var starts = Starts();
        Assert.Equal(["a", "c"], starts.Select(start => start.User));
        Assert.Equal(["-s", "read-only", "sửa lỗi", "--no-daemon"], starts[0].Args);
        Assert.Equal(["resume", SessionId(), "-s", "read-only", "--no-daemon"], starts[1].Args);
        Assert.All(starts, start => Assert.Equal(_project, start.Cwd));
        Assert.Equal(new RunnerNotice.Switched("a", "c", null, null, 2), Assert.Single(_notices));
        Assert.Equal("c", _home.State.Load().ActiveAccount);
        await Stop(run);
    }

    [Fact]
    public async Task Unsupported_model_is_replaced_by_default_of_new_account_and_reported()
    {
        var run = await StartThenExhaustA(Runner(), new { quotas = Quotas("plus-exhausted"), models = new { b = new[] { "small", "tiny" } } }, "-m", "big");
        await Until(() => TurnsDone == 2);
        Assert.Equal(["resume", SessionId(), "-m", "small", "--no-daemon"], Starts()[1].Args);
        Assert.Equal(new RunnerNotice.Switched("a", "b", "big", "small", 0), Assert.Single(_notices));
        await Stop(run);
    }

    [Fact]
    public async Task Suspected_but_not_confirmed_or_unknown_does_not_switch()
    {
        var run = await StartThenExhaustA(Runner(), new { quotas = Quotas("network down") });
        await Until(() => TurnsDone == 1);
        await Task.Delay(1500);
        Assert.Single(Starts());
        Assert.Empty(_notices);
        await Stop(run);
    }

    [Fact]
    public async Task All_exhausted_keeps_codex_open_and_notifies_once()
    {
        var run = await StartThenExhaustA(Runner(), new { quotas = Quotas("plus-exhausted", "plus-exhausted", "plus-exhausted") });
        await Until(() => !_notices.IsEmpty);
        await Task.Delay(800);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798382588), Assert.IsType<RunnerNotice.AllExhausted>(Assert.Single(_notices)).At);
        using var codex = Process.GetProcessById(Assert.Single(Starts()).Pid);
        Assert.False(codex.HasExited);
        await Stop(run);
    }

    [Fact]
    public async Task Blocked_switch_keeps_current_codex_running()
    {
        var runner = Runner();
        var run = await StartThenExhaustA(runner, new { quotas = Quotas("plus-exhausted") });
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("stranger"));
        await Until(() => !_notices.IsEmpty);
        Assert.Equal(new RunnerNotice.Blocked(SwitchResult.UnsavedLogin), Assert.Single(_notices));
        using var codex = Process.GetProcessById(Assert.Single(Starts()).Pid);
        Assert.False(codex.HasExited);
        await Stop(run);
    }
}

public sealed class SessionRunnerStartTests : SessionRunnerTestBase
{
    [Fact]
    public async Task Exhausted_at_startup_switches_before_launch()
    {
        _fake.Script(new { quotas = Quotas("plus-exhausted"), exitCode = 5 });
        Assert.Equal(5, await Runner().RunAsync(_project, ["việc"], _stop.Token));
        var start = Assert.Single(Starts());
        Assert.Equal("b", start.User);
        Assert.Equal(["việc", "--no-daemon"], start.Args);
        Assert.Equal(new RunnerNotice.Switched("a", "b", null, null, 0), Assert.Single(_notices));
    }

    [Fact]
    public async Task Everything_exhausted_at_startup_still_opens_codex()
    {
        _fake.Script(new { quotas = Quotas("plus-exhausted", "plus-exhausted", "plus-exhausted"), exitCode = 0 });
        await Runner().RunAsync(_project, [], _stop.Token);
        Assert.Equal("a", Assert.Single(Starts()).User);
        Assert.IsType<RunnerNotice.AllExhausted>(Assert.Single(_notices));
    }

    [Fact]
    public async Task Unsafe_arguments_raise_ManualResumeNeeded_and_keep_codex_open()
    {
        var run = await StartThenExhaustA(Runner(), new { quotas = Quotas("plus-exhausted") }, "--moi-la");
        await Until(() => !_notices.IsEmpty);
        Assert.Equal(new RunnerNotice.ManualResumeNeeded(SessionId()), Assert.Single(_notices));
        Assert.Single(Starts());
        await Stop(run);
    }

    [Fact]
    public async Task User_exit_does_not_restart_codex()
    {
        _fake.Script(new { quotas = Quotas(), exitCode = 3 });
        var runner = Runner();
        Assert.Equal(3, await runner.RunAsync(_project, [], _stop.Token));
        Assert.Single(Starts());
        Assert.False(runner.IsRunning);
    }

    [Fact]
    public async Task Manual_switch_reopens_the_session_with_the_chosen_account()
    {
        _fake.Script(new { quotas = Quotas() });
        var runner = Runner();
        var run = runner.RunAsync(_project, [], _stop.Token);
        await Until(() => TurnsDone == 1);
        await Task.Delay(200);
        Assert.Equal(SwitchResult.Switched, await runner.SwitchToAsync("c", _stop.Token));
        await Until(() => TurnsDone == 2);
        Assert.Equal("c", Starts()[1].User);
        Assert.Equal(["resume", SessionId(), "--no-daemon"], Starts()[1].Args);
        await Stop(run);
    }

    [Fact]
    public async Task Manual_switch_before_any_session_exists_opens_a_new_one()
    {
        _fake.Script(new { quotas = Quotas(), turnDelayMs = 0 });
        Directory.CreateDirectory(_home.Paths.CodexSessions);
        var runner = Runner();
        // Another project's session must not matter.
        var run = runner.RunAsync(_project, ["-C", _home.Root, "-s", "read-only"], _stop.Token);
        await Until(() => TurnsDone == 1);
        Assert.Equal(SwitchResult.Switched, await runner.SwitchToAsync("b", _stop.Token));
        await Until(() => TurnsDone == 2);
        Assert.Equal(["-C", _home.Root, "-s", "read-only", "--no-daemon"], Starts()[1].Args);
        await Stop(run);
    }

    [Fact]
    public async Task Two_runners_switching_together_do_not_switch_twice()
    {
        var other = Directory.CreateDirectory(Path.Combine(_home.Root, "other")).FullName;
        _fake.Script(new { quotas = Quotas(), limited = new[] { "a" }, turnLengthMs = 900 });
        var one = Runner().RunAsync(_project, [], _stop.Token);
        var two = Runner().RunAsync(other, [], _stop.Token);
        await Until(() => Starts().Count == 2);
        _fake.Script(new { quotas = Quotas("plus-exhausted") });
        await Until(() => TurnsDone == 4);
        Assert.Equal(["b", "b"], Starts().Skip(2).Select(start => start.User));
        Assert.Equal("b", _home.State.Load().ActiveAccount);
        _stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll(one, two));
    }
}

public sealed class SessionRunnerUncertainTests : SessionRunnerTestBase
{
    /// <summary>What Codex writes when the user starts another conversation and it hits the limit.</summary>
    private string WriteSession(string originator, bool limitTurn)
    {
        var id = Guid.NewGuid().ToString();
        var folder = Directory.CreateDirectory(Path.Combine(_home.Paths.CodexSessions, "2026", "12", "27")).FullName;
        var meta = System.Text.Json.JsonSerializer.Serialize(new { type = "session_meta", payload = new { id, cwd = _project, originator, thread_source = "user" } }) + "\n";
        var turn = limitTurn ? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sessions", "usage-limit-turn.jsonl")) : "";
        File.WriteAllText(Path.Combine(folder, $"rollout-2026-12-27T10-00-00-{id}.jsonl"), meta + turn);
        return id;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Limit_after_starting_a_new_conversation_inside_codex_tells_the_user(bool resumed)
    {
        _fake.Script(new { quotas = Quotas() });
        string[] arguments = resumed ? ["resume", WriteSession("codex-tui", false)] : [];
        var run = Runner().RunAsync(_project, arguments, _stop.Token);
        await Until(() => TurnsDone == 1);
        _fake.Script(new { quotas = Quotas("plus-exhausted") });
        WriteSession("codex-tui", true);
        await Until(() => !_notices.IsEmpty);
        Assert.Equal(new RunnerNotice.ManualResumeNeeded(null), Assert.Single(_notices));
        Assert.Single(Starts());
        await Stop(run);
    }

    [Fact]
    public async Task Conversation_started_with_new_is_the_one_that_is_reopened()
    {
        _fake.Script(new { quotas = Quotas(), keepsFilesOpen = true, startsNew = true });
        var run = Runner().RunAsync(_project, [], _stop.Token);
        await Until(() => TurnsDone == 1);
        _fake.Script(new { quotas = Quotas("plus-exhausted") });
        await Until(() => Starts().Count == 2);
        var newest = Directory.GetFiles(_home.Paths.CodexSessions, "*.jsonl", SearchOption.AllDirectories).MaxBy(File.GetCreationTimeUtc)!;
        Assert.Equal(["resume", Path.GetFileNameWithoutExtension(newest)[^36..], "--no-daemon"], Starts()[1].Args);
        Assert.Equal(new RunnerNotice.Switched("a", "b", null, null, 0), Assert.Single(_notices));
        await Stop(run);
    }

    [Fact]
    public async Task Another_codex_in_the_same_folder_is_never_mistaken_for_ours()
    {
        // Both hit the limit; each runner must reopen its own conversation.
        _fake.Script(new { quotas = Quotas(), limited = new[] { "a" }, turnLengthMs = 1500, keepsFilesOpen = true });
        var one = Runner().RunAsync(_project, ["-s", "read-only"], _stop.Token);
        var two = Runner().RunAsync(_project, ["-s", "workspace-write"], _stop.Token);
        await Until(() => Starts().Count == 2);
        _fake.Script(new { quotas = Quotas("plus-exhausted"), keepsFilesOpen = true });
        await Until(() => Starts().Count == 4);
        Assert.Equal(2, Starts().Skip(2).Select(start => start.Args[1]).Distinct().Count());
        Assert.All(Starts().Skip(2), start => Assert.Equal("resume", start.Args[0]));
        _stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll(one, two));
    }

    [Fact]
    public async Task Second_switch_asked_during_a_switch_is_carried_out_too()
    {
        _fake.Script(new { quotas = Quotas() });
        var runner = Runner();
        var run = runner.RunAsync(_project, [], _stop.Token);
        await Until(() => TurnsDone == 1);
        await Task.Delay(200);
        var first = runner.SwitchToAsync("b", _stop.Token);
        var second = runner.SwitchToAsync("c", _stop.Token);
        Assert.Equal(SwitchResult.Switched, await first);
        Assert.Equal(SwitchResult.Switched, await second);
        Assert.Equal("c", _home.State.Load().ActiveAccount);
        await Until(() => Starts()[^1].User == "c");
        await Stop(run);
    }

    [Fact]
    public async Task Session_from_another_app_picked_from_the_list_is_followed()
    {
        var id = WriteSession("codex_vscode", false);
        _fake.Script(new { quotas = Quotas(), limited = new[] { "a" }, turnLengthMs = 900, picks = id });
        var run = Runner().RunAsync(_project, ["resume"], _stop.Token);
        await Until(() => Starts().Count == 1);
        _fake.Script(new { quotas = Quotas("plus-exhausted") });
        await Until(() => TurnsDone == 2);
        Assert.Equal(["resume", id, "--no-daemon"], Starts()[1].Args);
        Assert.Equal("b", Starts()[1].User);
        await Stop(run);
    }

    [Fact]
    public async Task Manual_switch_while_the_picked_session_is_unknown_keeps_codex_open()
    {
        _fake.Script(new { quotas = Quotas() });
        var runner = Runner();
        var run = runner.RunAsync(_project, ["resume"], _stop.Token);
        await Until(() => Starts().Count == 1);
        await Assert.ThrowsAsync<CxmException>(() => runner.SwitchToAsync("b", _stop.Token));
        Assert.Single(Starts());
        Assert.Equal("a", _home.State.Load().ActiveAccount);
        await Stop(run);
    }

    [Fact]
    public async Task Login_made_outside_the_tool_is_the_account_that_is_followed()
    {
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("b"));
        _fake.Script(new { quotas = Quotas(), limited = new[] { "b" }, turnLengthMs = 900 });
        var run = Runner().RunAsync(_project, [], _stop.Token);
        await Until(() => Starts().Count == 1);
        _fake.Script(new { quotas = Quotas("plus-exhausted", "plus-exhausted") });
        await Until(() => TurnsDone == 2);
        Assert.Equal(["b", "c"], Starts().Select(start => start.User));
        Assert.Equal(new RunnerNotice.Switched("b", "c", null, null, 0), Assert.Single(_notices));
        await Stop(run);
    }

    [Fact]
    public async Task Unsaved_login_made_outside_the_tool_is_reported_and_kept()
    {
        File.WriteAllText(_home.Paths.CodexAuth, TestHome.Auth("stranger"));
        _fake.Script(new { quotas = Quotas(), exitCode = 0 });
        await Runner().RunAsync(_project, [], _stop.Token);
        Assert.Equal("stranger", Assert.Single(Starts()).User);
        Assert.Equal(new RunnerNotice.Blocked(SwitchResult.UnsavedLogin), Assert.Single(_notices));
    }
}

public sealed class SessionRunnerModelTests : SessionRunnerTestBase
{
    private void Prefer(string account, string model) => _home.State.Update(state => state with
    {
        Models = new Dictionary<string, string>(state.Models ?? new Dictionary<string, string>()) { [account] = model },
    });

    [Fact]
    public async Task Every_account_uses_its_own_model()
    {
        Prefer("a", "model-a");
        Prefer("b", "tiny");
        var run = await StartThenExhaustA(Runner(), new { quotas = Quotas("plus-exhausted"), models = new { b = new[] { "small", "tiny", "big" } } });
        await Until(() => TurnsDone == 2);
        Assert.Equal(["-m", "model-a", "--no-daemon"], Starts()[0].Args);
        Assert.Equal(["resume", SessionId(), "-m", "tiny", "--no-daemon"], Starts()[1].Args);
        Assert.Equal(new RunnerNotice.Switched("a", "b", null, "tiny", 0), Assert.Single(_notices));
        await Stop(run);
    }

    [Fact]
    public async Task Chosen_model_that_is_gone_falls_back_to_the_default_and_is_reported()
    {
        Prefer("b", "gone");
        var run = await StartThenExhaustA(Runner(), new { quotas = Quotas("plus-exhausted"), models = new { b = new[] { "small" } } });
        await Until(() => TurnsDone == 2);
        Assert.Equal(new RunnerNotice.Switched("a", "b", "gone", "small", 0), Assert.Single(_notices));
        await Stop(run);
    }

    [Fact]
    public async Task Going_back_to_an_account_goes_back_to_the_model_it_had()
    {
        _fake.Script(new { quotas = Quotas(), models = new { a = new[] { "other", "big", "small" }, b = new[] { "small" } } });
        var runner = Runner();
        var run = runner.RunAsync(_project, ["-m", "big"], _stop.Token);
        await Until(() => TurnsDone == 1);
        await Task.Delay(300);
        await runner.SwitchToAsync("b", _stop.Token);
        await Until(() => TurnsDone == 2);
        await Task.Delay(300);
        await runner.SwitchToAsync("a", _stop.Token);
        await Until(() => TurnsDone == 3);
        Assert.Equal(["big", "small", "big"], Starts().Select(start => start.Args[Array.IndexOf(start.Args, "-m") + 1]));
        await Stop(run);
    }

    [Fact]
    public async Task Chosen_model_that_is_gone_is_noticed_before_opening_codex()
    {
        Prefer("a", "gone");
        _fake.Script(new { quotas = Quotas(), models = new { a = new[] { "small" } }, exitCode = 0 });
        await Runner().RunAsync(_project, [], _stop.Token);
        Assert.Equal(["-m", "small", "--no-daemon"], Assert.Single(Starts()).Args);
        Assert.Equal(["a không còn dùng được model gone, nên phiên này dùng small."], Cxm.UI.QuotaText.Notice(Assert.Single(_notices), DateTimeOffset.Now));
    }

    [Theory]
    [InlineData("-m", "mine", "việc")]
    [InlineData("-c", "model=\"mine\"")]
    [InlineData("exec", "việc")]
    public async Task Model_given_on_the_command_line_and_other_commands_are_left_alone(params string[] arguments)
    {
        Prefer("a", "big");
        _fake.Script(new { quotas = Quotas(), exitCode = 0 });
        await Runner().RunAsync(_project, arguments, _stop.Token);
        Assert.Equal(arguments, Assert.Single(Starts()).Args.Where(argument => argument != "--no-daemon"));
    }
}
