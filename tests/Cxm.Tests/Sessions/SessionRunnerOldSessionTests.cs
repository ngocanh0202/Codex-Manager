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
