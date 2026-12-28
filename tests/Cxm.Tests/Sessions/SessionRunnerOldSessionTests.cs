using System.Text.Json;
using Cxm.Core.Sessions;

namespace Cxm.Tests.Sessions;

/// <summary>Opening a session that another account created.</summary>
public sealed class SessionRunnerOldSessionTests : SessionRunnerTestBase
{
    private string WriteSession(string model)
    {
        var id = Guid.NewGuid().ToString();
        var folder = Directory.CreateDirectory(Path.Combine(_home.Paths.CodexSessions, "2026", "12", "27")).FullName;
        object[] lines =
        [
            new { type = "session_meta", payload = new { id, cwd = _project, originator = "codex-tui", thread_source = "user", creator_user_id = "a", creator_account_id = "acct" } },
            new { type = "turn_context", payload = new { model } },
        ];
        File.WriteAllText(Path.Combine(folder, $"rollout-2026-12-27T10-00-00-{id}.jsonl"), string.Concat(lines.Select(line => JsonSerializer.Serialize(line) + "\n")));
        return id;
    }

    [Fact]
    public async Task Session_of_an_exhausted_account_opens_with_the_next_one_and_a_model_it_has()
    {
        var id = WriteSession("big");
        _fake.Script(new { quotas = Quotas("plus-exhausted"), models = new { b = new[] { "small", "tiny" } }, exitCode = 0 });
        await Runner().RunAsync(_project, ["resume", id], _stop.Token);
        var start = Assert.Single(Starts());
        Assert.Equal("b", start.User);
        Assert.Equal(["resume", id, "-m", "small", "--no-daemon"], start.Args);
        Assert.Equal([new RunnerNotice.Switched("a", "b", null, null, 0), new RunnerNotice.ModelReplaced("b", "big", "small")], _notices);
    }

    [Fact]
    public async Task Session_keeps_its_model_when_the_account_has_it()
    {
        var id = WriteSession("big");
        _fake.Script(new { quotas = Quotas(), models = new { a = new[] { "small", "big" } }, exitCode = 0 });
        await Runner().RunAsync(_project, ["resume", id], _stop.Token);
        Assert.Equal(["resume", id, "--no-daemon"], Assert.Single(Starts()).Args);
        Assert.Empty(_notices);
    }

    [Fact]
    public async Task Account_renamed_while_its_session_is_open_still_moves_on()
    {
        var services = Cxm.Core.CxmServices.Create(_home.Paths, Fake.Locator, () => new Cxm.Core.Terminal.ConPtyHost(80, 25), null, TimeSpan.FromMilliseconds(50));
        services.Runner.Notice += _notices.Enqueue;
        _fake.Script(new { quotas = Quotas(), limited = new[] { "a" }, turnLengthMs = 2500 });
        var run = services.Runner.RunAsync(_project, [], _stop.Token);
        await Until(() => Starts().Count == 1);
        await services.Manager.RenameAsync("a", "chinh", _stop.Token);
        _fake.Script(new { quotas = Quotas("plus-exhausted") });
        await Until(() => TurnsDone == 2);
        Assert.Equal(["a", "b"], Starts().Select(start => start.User));
        Assert.Equal("chinh", Assert.IsType<RunnerNotice.Switched>(Assert.Single(_notices)).From);
        await Stop(run);
    }

    [Fact]
    public async Task Old_session_moves_on_when_the_quota_runs_out_again()
    {
        var id = WriteSession("model-a");
        var run = await StartThenExhaustA(Runner(), new { quotas = Quotas("plus-exhausted") }, "resume", id);
        await Until(() => TurnsDone == 2);
        Assert.Equal(["a", "b"], Starts().Select(start => start.User));
        Assert.Equal(["resume", id, "--no-daemon"], Starts()[1].Args);
        await Stop(run);
    }
}
