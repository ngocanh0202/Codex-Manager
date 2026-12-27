using System.Text;
using Cxm.Core.Sessions;

namespace Cxm.Tests.Sessions;

public sealed class SessionWatcherTests : IDisposable
{
    private const string Project = @"D:\Dự án\web";
    private readonly TestHome _home = new();
    private int _limits, _turnsEnded;

    public void Dispose() => _home.Dispose();

    private SessionWatcher Watch(string? known = null, Func<string, bool?>? isOurs = null, int intervalMs = 20)
    {
        var watcher = new SessionWatcher(_home.Paths.CodexSessions, Project, known, TimeSpan.FromMilliseconds(intervalMs), isOurs: isOurs);
        watcher.LimitSuspected += () => Interlocked.Increment(ref _limits);
        watcher.TurnEnded += () => Interlocked.Increment(ref _turnsEnded);
        return watcher;
    }

    private static string Meta(string id, string cwd = Project, string originator = "codex-tui", string source = "user") =>
        System.Text.Json.JsonSerializer.Serialize(new { type = "session_meta", payload = new { id, cwd, originator, thread_source = source } }, Relaxed) + "\n";
    private static readonly System.Text.Json.JsonSerializerOptions Relaxed = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private const string Started = """{"type":"event_msg","payload":{"type":"task_started","turn_id":"t"}}""" + "\n";
    private const string Completed = """{"type":"event_msg","payload":{"type":"task_complete","turn_id":"t"}}""" + "\n";
    private static string Context(string model) =>
        System.Text.Json.JsonSerializer.Serialize(new { type = "turn_context", payload = new { model } }) + "\n";
    private static string Usage(string limits) => """{"type":"event_msg","payload":{"type":"token_count","rate_limits":""" + limits + "}}\n";
    private static string RealLimitTurn => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "sessions", "usage-limit-turn.jsonl"));

    private FileStream Open(string id)
    {
        var directory = Directory.CreateDirectory(Path.Combine(_home.Paths.CodexSessions, "2026", "12", "27")).FullName;
        return new FileStream(Path.Combine(directory, $"rollout-2026-12-27T10-00-00-{id}.jsonl"), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
    }

    // The writer stays open, like Codex keeps its file open.
    private static void Write(FileStream file, string text) { file.Write(Encoding.UTF8.GetBytes(text)); file.Flush(); }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 250; i++) { if (condition()) return; await Task.Delay(20); }
        Assert.Fail("condition was not reached");
    }

    private static Task Settle() => Task.Delay(200);

    [Fact]
    public async Task Identifies_new_session_by_folder_ignoring_case()
    {
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var other = Open("other"); Write(other, Meta("other", @"D:\khac"));
        using var mine = Open("mine"); Write(mine, Meta("mine", @"d:\DỰ ÁN\web\"));
        await Until(() => watcher.SessionId == "mine");
    }

    [Fact]
    public async Task Newer_of_two_conversations_found_together_is_the_current_one()
    {
        await using var watcher = Watch(isOurs: _ => true, intervalMs: 600);
        await watcher.StartAsync(default);
        using var first = Open("first"); Write(first, Meta("first") + Started + Completed);
        await Task.Delay(30);
        using var second = Open("second"); Write(second, Meta("second") + RealLimitTurn);
        await Until(() => watcher.SessionId is not null);
        await Until(() => watcher.SessionId == "second" && _limits == 1);
    }

    [Fact]
    public async Task Limit_is_not_lost_when_the_owner_of_a_new_conversation_is_known_late()
    {
        var known = false;
        await using var watcher = Watch(isOurs: path => path.Contains("first") || Volatile.Read(ref known) ? true : null);
        await watcher.StartAsync(default);
        using var first = Open("first"); Write(first, Meta("first") + Started + Completed);
        await Until(() => watcher.SessionId == "first" && _turnsEnded == 1);
        using var second = Open("second"); Write(second, Meta("second") + RealLimitTurn);
        await Settle();
        Assert.Equal(0, _limits);
        Volatile.Write(ref known, true);
        await Until(() => watcher.SessionId == "second" && _limits == 1);
    }

    [Theory]
    [InlineData("codex_vscode", "user")]
    [InlineData("codex_exec", "user")]
    [InlineData("codex-tui", "guardian_review")]
    public async Task Sessions_of_other_apps_and_helper_agents_are_ignored(string originator, string source)
    {
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var other = Open("other"); Write(other, Meta("other", Project, originator, source) + RealLimitTurn);
        await Settle();
        Assert.Null(watcher.SessionId);
        using var mine = Open("mine"); Write(mine, Meta("mine"));
        await Until(() => watcher.SessionId == "mine");
        Assert.Equal(0, _limits);
    }

    [Fact]
    public async Task Two_matching_sessions_leave_SessionId_null_but_still_report_the_limit()
    {
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var one = Open("one"); Write(one, Meta("one"));
        await Until(() => watcher.SessionId == "one");
        using var two = Open("two"); Write(two, Meta("two"));
        await Until(() => watcher.SessionId is null);
        Write(two, RealLimitTurn);
        await Until(() => _limits == 1);
        Assert.True(watcher.SeveralSessions);
    }

    [Fact]
    public async Task Session_picked_from_the_list_is_found_when_it_grows()
    {
        using var old = Open("old"); Write(old, Meta("old") + Context("m1") + RealLimitTurn);
        using var older = Open("older"); Write(older, Meta("older"));
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        await Settle();
        Assert.Null(watcher.SessionId);
        Write(old, Started);
        await Until(() => watcher.SessionId == "old" && watcher.TurnRunning);
        Assert.Equal(0, _limits);
    }

    [Fact]
    public async Task New_session_started_inside_a_resumed_one_makes_the_id_uncertain_and_reports_the_limit()
    {
        using var file = Open("known"); Write(file, Meta("known") + Completed);
        await using var watcher = Watch("known");
        await watcher.StartAsync(default);
        using var fresh = Open("fresh"); Write(fresh, Meta("fresh") + RealLimitTurn);
        await Until(() => _limits == 1);
        Assert.Null(watcher.SessionId);
        Assert.True(watcher.SeveralSessions);
    }

    [Fact]
    public async Task Old_session_cut_off_in_the_middle_of_a_line_does_not_count_as_growing()
    {
        using var old = Open("old"); Write(old, Meta("old") + Started + Completed[..20]);
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var mine = Open("mine"); Write(mine, Meta("mine") + RealLimitTurn);
        await Until(() => _limits == 1);
        Assert.Equal("mine", watcher.SessionId);
    }

    [Fact]
    public async Task Usage_limit_error_in_task_complete_raises_LimitSuspected()
    {
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var file = Open("s"); Write(file, Meta("s") + RealLimitTurn);
        await Until(() => _turnsEnded == 1);
        Assert.Equal(1, _limits);
        Assert.False(watcher.TurnRunning);
        Assert.Equal("gpt-6-luna", watcher.Model);
    }

    [Fact]
    public async Task Reached_type_or_100_percent_raises_LimitSuspected_once_per_turn()
    {
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var file = Open("s");
        Write(file, Meta("s") + Started + Usage("""{"primary":{"used_percent":40.0}}"""));
        await Until(() => watcher.TurnRunning);
        await Settle();
        Assert.Equal(0, _limits);
        Write(file, Usage("""{"primary":{"used_percent":100.0}}""") + Usage("""{"rate_limit_reached_type":"rate_limit_reached"}""") + Completed);
        await Until(() => _turnsEnded == 1);
        Assert.Equal(1, _limits);
        Write(file, Started + Usage("""{"secondary":{"used_percent":100}}""") + Completed);
        await Until(() => _turnsEnded == 2);
        Assert.Equal(2, _limits);
    }

    [Fact]
    public async Task Partial_line_is_processed_once_when_completed()
    {
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var file = Open("s");
        var bytes = Encoding.UTF8.GetBytes(Meta("s"));
        var middle = Encoding.UTF8.GetString(bytes)[..Meta("s").IndexOf('ự')];
        var cut = Encoding.UTF8.GetByteCount(middle) + 1; // inside a multi-byte letter
        file.Write(bytes.AsSpan(0, cut)); file.Flush();
        await Settle();
        file.Write(bytes.AsSpan(cut)); file.Flush();
        await Until(() => watcher.SessionId == "s");
        Write(file, Started + Completed[..30]);
        await Settle();
        Assert.True(watcher.TurnRunning);
        Write(file, Completed[30..]);
        await Until(() => _turnsEnded == 1);
        await Settle();
        Assert.Equal(1, _turnsEnded);
    }

    [Fact]
    public async Task Broken_or_unknown_lines_are_ignored()
    {
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var file = Open("s");
        Write(file, Meta("s") + "{ hỏng\n\n[1]\n5\n{\"type\":\"moi\"}\n{\"type\":\"event_msg\",\"payload\":7}\n" + Started);
        await Until(() => watcher.TurnRunning);
    }

    [Fact]
    public async Task Aborted_turn_ends()
    {
        await using var watcher = Watch();
        await watcher.StartAsync(default);
        using var file = Open("s"); Write(file, Meta("s") + Started + """{"type":"event_msg","payload":{"type":"turn_aborted"}}""" + "\n");
        await Until(() => _turnsEnded == 1);
        Assert.False(watcher.TurnRunning);
    }

    [Fact]
    public async Task Resumed_session_ignores_events_written_before_start_but_knows_its_model()
    {
        using var file = Open("known"); Write(file, Meta("known") + Context("m1") + RealLimitTurn + Context("m2"));
        await using var watcher = Watch("known");
        await watcher.StartAsync(default);
        await Until(() => watcher.Model == "m2");
        Assert.Equal("known", watcher.SessionId);
        await Settle();
        Assert.Equal(0, _limits);
        using var vscode = Open("other"); Write(vscode, Meta("other", originator: "codex_vscode") + Started);
        Write(file, RealLimitTurn);
        await Until(() => _limits == 1);
        Assert.Equal("known", watcher.SessionId);
    }
}
