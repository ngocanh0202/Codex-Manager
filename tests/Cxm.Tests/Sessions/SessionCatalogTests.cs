using System.Text.Json;
using Cxm.Core.Sessions;

namespace Cxm.Tests.Sessions;

public sealed class SessionCatalogTests : IDisposable
{
    private const string Project = @"D:\Dự án";
    private readonly TestHome _home = new();
    private readonly SessionCatalog _catalog;
    private DateTime _time = new(2026, 12, 27, 3, 0, 0, DateTimeKind.Utc);

    public SessionCatalogTests()
    {
        _home.AddAccounts("a", "b");
        _catalog = new SessionCatalog(_home.Paths, _home.State, _home.Accounts);
    }

    public void Dispose() => _home.Dispose();

    private IReadOnlyList<SavedSession> List() => _catalog.List(Project, default);

    /// <summary>Every new session is an hour later than the one before.</summary>
    private string Write(string? user = "a", string cwd = Project, string originator = "codex-tui", string source = "user", string provider = "openai", params object[] lines)
    {
        var id = Guid.NewGuid().ToString();
        var meta = new Dictionary<string, object> { ["id"] = id, ["cwd"] = cwd, ["originator"] = originator, ["thread_source"] = source, ["model_provider"] = provider };
        if (user is not null) (meta["creator_user_id"], meta["creator_account_id"]) = (user, "acct");
        WriteRaw(id, string.Concat(lines.Prepend(new { type = "session_meta", payload = meta }).Select(line => JsonSerializer.Serialize(line) + "\n")));
        return id;
    }

    private void WriteRaw(string id, string text)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_home.Paths.CodexSessions, "2026", "12", "27")).FullName;
        var file = Path.Combine(folder, $"rollout-2026-12-27T10-00-00-{id}.jsonl");
        File.WriteAllText(file, text);
        File.SetLastWriteTimeUtc(file, _time = _time.AddHours(1));
    }

    private static object Turn(string model) => new { type = "turn_context", payload = new { model } };
    private static object Injected(string text) => Message("agents_md.instructions", text);
    private static object Prompt(string text) => Message("user.text", text);
    private static object Message(string kind, string text) => new
    {
        type = "response_item",
        payload = new { type = "message", role = "user", content = new[] { new { type = "input_text", text } }, internal_chat_message_metadata_passthrough = new { content_item_kinds = new[] { kind } } },
    };

    [Fact]
    public void Sessions_of_every_account_are_listed_newest_first_with_their_account()
    {
        var first = Write("a");
        var second = Write("b");
        Assert.Equal([(second, "b"), (first, "a")], List().Select(session => (session.Id, session.Account!)));
        Assert.Equal(new DateTimeOffset(_time), List()[0].LastUsed);
    }

    [Fact]
    public void Session_of_an_account_that_is_not_saved_is_still_listed()
    {
        Write("stranger");
        Write(null);
        Assert.Equal([(null, false), (null, true)], List().Select(session => (session.Account, session.CreatorRecorded)));
    }

    [Fact]
    public void Only_sessions_the_user_can_continue_in_this_folder_are_listed()
    {
        var code = Write(originator: "codex_vscode", cwd: @"\\?\d:/Dự án\");
        Write(cwd: @"D:\Khác");
        Write(source: "guardian_review");
        Write(originator: "codex_exec");
        Assert.Equal(code, Assert.Single(List()).Id);
    }

    [Fact]
    public void Broken_files_are_skipped()
    {
        WriteRaw("empty", "");
        WriteRaw("half", "{\"type\":\"session_me");
        WriteRaw("other", "[1]\n");
        var good = Write();
        Assert.Equal(good, Assert.Single(List()).Id);
    }

    [Fact]
    public void No_sessions_folder_gives_an_empty_list() => Assert.Empty(List());

    [Fact]
    public void File_codex_is_still_writing_can_be_read()
    {
        var id = Write();
        using var open = new FileStream(Directory.GetFiles(_home.Paths.CodexSessions, "*.jsonl", SearchOption.AllDirectories).Single(), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        Assert.Equal(id, Assert.Single(List()).Id);
    }

    [Fact]
    public void Title_is_the_latest_name_codex_gave()
    {
        var id = Write(lines: Prompt("câu hỏi"));
        File.WriteAllText(Path.Combine(_home.Paths.CodexHome, "session_index.jsonl"),
            $$"""
            {"id":"{{id}}","thread_name":"Tên cũ"}
            hỏng
            {"id":"{{id}}","thread_name":"Tên mới"}

            """);
        Assert.Equal("Tên mới", Assert.Single(List()).Title);
    }

    [Fact]
    public void Without_a_name_the_title_is_the_first_thing_the_user_asked()
    {
        Write(lines: [Injected("# AGENTS.md"), Prompt("sửa lỗi\n  giỏ hàng"), Prompt("câu sau")]);
        Assert.Equal("sửa lỗi giỏ hàng", Assert.Single(List()).Title);
    }

    [Fact]
    public void Older_files_record_the_question_as_an_event()
    {
        Write(lines: new { type = "event_msg", payload = new { type = "user_message", message = "việc cũ" } });
        Assert.Equal("việc cũ", Assert.Single(List()).Title);
    }

    [Fact]
    public void Session_without_any_question_has_no_title()
    {
        Write(lines: Injected("# AGENTS.md"));
        Assert.Null(Assert.Single(List()).Title);
    }

    [Fact]
    public void Last_model_is_the_one_used_most_recently()
    {
        var id = Write(lines: [Turn("big"), Turn("small")]);
        Assert.Equal("small", _catalog.LastModel(id));
        Assert.Null(_catalog.LastModel(Guid.NewGuid().ToString()));
    }

    [Fact]
    public void Model_of_another_provider_is_not_compared_with_the_models_of_an_account() =>
        Assert.Null(_catalog.LastModel(Write(provider: "ollama", lines: Turn("local"))));
}
