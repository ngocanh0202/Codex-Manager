using Bunit;
using Cxm.Core.Quota;
using Cxm.Core.Switching;
using Cxm.UI;

namespace Cxm.Tests.UI;

internal sealed class FakeAccounts : IAccounts
{
    public event Action? Changed;
    public List<AccountView> List { get; } = [];
    public IReadOnlyList<AccountView> Accounts => List;
    public List<string> Calls { get; } = [];
    public SwitchResult UseResult { get; set; } = SwitchResult.Switched;
    public bool UnsavedLogin { get; set; }
    public TaskCompletionSource? Login { get; set; }

    public Task RefreshAsync(CancellationToken ct) { Calls.Add("refresh"); return Task.CompletedTask; }
    public async Task AddAsync(string name, bool useCurrent, CancellationToken ct)
    {
        Calls.Add($"add {name} {useCurrent}");
        if (Login is not null) await Login.Task.WaitAsync(ct);
        if (name == "trung") throw new CxmException("Đã có tài khoản tên 'trung'.");
        List.Add(new AccountView(name, null, false, null));
        Changed?.Invoke();
    }
    public Task ReLoginAsync(string name, CancellationToken ct) { Calls.Add($"relogin {name}"); return Task.CompletedTask; }
    public Task<SwitchResult> UseAsync(string name, CancellationToken ct) { Calls.Add($"use {name}"); return Task.FromResult(UseResult); }
    public Task RenameAsync(string name, string newName, CancellationToken ct)
    {
        Calls.Add($"rename {name} {newName}");
        if (newName == "trung") throw new CxmException("Đã có tài khoản tên 'trung'.");
        List[List.FindIndex(account => account.Name == name)] = List.Single(account => account.Name == name) with { Name = newName };
        Changed?.Invoke();
        return Task.CompletedTask;
    }
    public Task MoveAsync(string name, string target, CancellationToken ct) { Calls.Add($"move {name} {target}"); return Task.CompletedTask; }
    public Task RemoveAsync(string name, CancellationToken ct) { Calls.Add($"remove {name}"); return Task.CompletedTask; }
    public IReadOnlyList<string>? Models { get; set; } = ["small", "tiny"];
    public Task<IReadOnlyList<string>?> ReadModelsAsync(string name, CancellationToken ct) => Task.FromResult(Models);
    public Task SetModelAsync(string name, string? model, CancellationToken ct) { Calls.Add($"model {name} {model ?? "-"}"); return Task.CompletedTask; }
    public Task<bool> HasUnsavedLoginAsync() => Task.FromResult(UnsavedLogin);
}

public sealed class AccountsPanelTests : BunitContext
{
    private readonly FakeAccounts _accounts = new();
    private bool _sessionOpen;

    private static QuotaSnapshot Quota(QuotaStatus status, int used) =>
        new(status, "plus", new QuotaWindow(used, 300, DateTimeOffset.Now.AddHours(1)), new QuotaWindow(14, 10080, null), null, DateTimeOffset.Now);

    private IRenderedComponent<AccountsPanel> Panel(bool sessionOpen = false)
    {
        _accounts.List.Add(new AccountView("acc1", "one@example.com", true, Quota(QuotaStatus.Exhausted, 100)));
        _accounts.List.Add(new AccountView("acc2", null, false, Quota(QuotaStatus.Available, 40)));
        return Render<AccountsPanel>(p => p.Add(c => c.Accounts, _accounts).Add(c => c.SessionOpen, () => _sessionOpen || sessionOpen));
    }

    private static AngleSharp.Dom.IElement Card(IRenderedComponent<AccountsPanel> panel, string name) => panel.Find($"[data-account='{name}']");
    private static AngleSharp.Dom.IElement Button(AngleSharp.Dom.IParentNode parent, string text) =>
        parent.QuerySelectorAll("button").Single(button => button.TextContent.Trim() == text);

    [Fact]
    public void Shows_quota_status_and_active_account()
    {
        var panel = Panel();
        Assert.Contains("đang dùng", Card(panel, "acc1").TextContent);
        Assert.Contains("hết quota", Card(panel, "acc1").TextContent);
        var second = Card(panel, "acc2").TextContent;
        Assert.Contains("còn 60%", second);
        Assert.Contains("5 giờ", second);
        Assert.Contains("Tuần", second);
        Assert.Contains("sẵn sàng", second);
        Assert.Equal("60", Card(panel, "acc2").QuerySelector("[role=meter]")!.GetAttribute("aria-valuenow"));
    }

    [Fact]
    public void Active_account_has_no_use_or_remove_button() =>
        Assert.DoesNotContain(Card(Panel(), "acc1").QuerySelectorAll("button"), button => button.TextContent.Trim() is "Dùng" or "Xóa");

    [Fact]
    public void Session_opened_after_the_page_was_shown_still_needs_confirmation()
    {
        var panel = Panel();
        _sessionOpen = true;
        Button(Card(panel, "acc2"), "Dùng").Click();
        Assert.Empty(_accounts.Calls);
        Assert.Contains("Việc đang chạy sẽ dừng", Card(panel, "acc2").TextContent);
    }

    [Theory]
    [InlineData("tiny", "model acc2 tiny")]
    [InlineData("", "model acc2 -")]
    public void Model_is_chosen_from_the_models_of_that_account(string value, string call)
    {
        var panel = Panel();
        Assert.Contains("mặc định", Card(panel, "acc2").TextContent);
        Button(Card(panel, "acc2"), "Đổi model").Click();
        Assert.Equal(["Mặc định của Codex", "small", "tiny"], Card(panel, "acc2").QuerySelectorAll("option").Select(option => option.TextContent));
        panel.Find("[data-account='acc2'] select").Change(value);
        Assert.Equal([call], _accounts.Calls);
        Assert.Empty(Card(panel, "acc2").QuerySelectorAll("select"));
    }

    [Fact]
    public void Unreadable_model_list_is_reported()
    {
        _accounts.Models = null;
        var panel = Panel();
        Button(Card(panel, "acc2"), "Đổi model").Click();
        Assert.Contains("model", panel.Find("[role=alert]").TextContent);
    }

    [Fact]
    public void Remove_asks_for_confirmation()
    {
        var panel = Panel();
        Button(Card(panel, "acc2"), "Xóa").Click();
        Assert.Empty(_accounts.Calls);
        Button(Card(panel, "acc2"), "Hủy").Click();
        Button(Card(panel, "acc2"), "Xóa").Click();
        Button(Card(panel, "acc2"), "Xóa hẳn").Click();
        Assert.Equal(["remove acc2"], _accounts.Calls);
    }

    [Fact]
    public void Use_switches_at_once_unless_a_session_is_open()
    {
        var panel = Panel();
        Button(Card(panel, "acc2"), "Dùng").Click();
        Assert.Equal(["use acc2"], _accounts.Calls);
    }

    [Fact]
    public void Use_asks_first_when_a_session_is_open()
    {
        var panel = Panel(sessionOpen: true);
        Button(Card(panel, "acc2"), "Dùng").Click();
        Assert.Empty(_accounts.Calls);
        Assert.Contains("mở lại", Card(panel, "acc2").TextContent);
        Button(Card(panel, "acc2"), "Chuyển").Click();
        Assert.Equal(["use acc2"], _accounts.Calls);
    }

    [Theory]
    [InlineData(SwitchResult.UnsavedLogin, "chưa được lưu")]
    [InlineData(SwitchResult.NeedsLogin, "đăng nhập lại")]
    public void Blocked_switch_shows_reason(SwitchResult result, string expected)
    {
        _accounts.UseResult = result;
        var panel = Panel();
        Button(Card(panel, "acc2"), "Dùng").Click();
        Assert.Contains(expected, panel.Find("[role=alert]").TextContent);
    }

    [Fact]
    public void Expired_login_offers_login_again()
    {
        _accounts.List.Add(new AccountView("old", null, false, QuotaSnapshot.Without(QuotaStatus.NeedsLogin)));
        var panel = Panel();
        Button(Card(panel, "old"), "Đăng nhập lại").Click();
        Assert.Equal(["relogin old"], _accounts.Calls);
    }

    [Fact]
    public void Add_shows_progress_can_be_cancelled_and_reports_errors()
    {
        var panel = Panel();
        Button(panel.Find(".accounts-actions"), "Thêm tài khoản").Click();
        _accounts.Login = new TaskCompletionSource();
        panel.Find("#account-name").Input("moi");
        panel.Find("form").Submit();
        Assert.Contains("trình duyệt", panel.Markup);
        Button(panel.Find("form"), "Hủy").Click();
        panel.WaitForAssertion(() => Assert.Empty(panel.FindAll("form")), TimeSpan.FromSeconds(10));
        Assert.DoesNotContain(_accounts.List, account => account.Name == "moi");

        _accounts.Login = null;
        Button(panel.Find(".accounts-actions"), "Thêm tài khoản").Click();
        panel.Find("#account-name").Input("trung");
        panel.Find("form").Submit();
        panel.WaitForAssertion(() => Assert.Contains("Đã có tài khoản", panel.Find("[role=alert]").TextContent), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Invalid_name_shows_message_and_does_not_login()
    {
        var panel = Panel();
        Button(panel.Find(".accounts-actions"), "Thêm tài khoản").Click();
        panel.Find("#account-name").Input("có dấu");
        panel.Find("form").Submit();
        Assert.Contains("chữ không dấu", panel.Find("[role=alert]").TextContent);
        Assert.Empty(_accounts.Calls);
    }

    [Fact]
    public void Unsaved_codex_login_can_be_saved()
    {
        _accounts.UnsavedLogin = true;
        var panel = Panel();
        panel.WaitForAssertion(() => Assert.Contains("chưa được lưu", panel.Markup), TimeSpan.FromSeconds(10));
        Button(panel.Find(".unsaved-login"), "Lưu tài khoản này").Click();
        panel.Find("#account-name").Input("hientai");
        panel.Find("form").Submit();
        Assert.Equal(["add hientai True"], _accounts.Calls);
    }

    [Fact]
    public async Task Panel_updates_when_accounts_change()
    {
        var panel = Panel();
        await _accounts.AddAsync("moi", false, default);
        panel.WaitForAssertion(() => Assert.NotNull(Card(panel, "moi")), TimeSpan.FromSeconds(10));
        Button(panel.Find(".accounts-actions"), "Làm mới").Click();
        Assert.Contains("refresh", _accounts.Calls);
    }
}
