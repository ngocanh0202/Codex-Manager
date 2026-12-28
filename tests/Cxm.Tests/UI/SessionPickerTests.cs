using Bunit;
using Cxm.Core.Quota;
using Cxm.Core.Sessions;
using Cxm.UI;

namespace Cxm.Tests.UI;

public sealed class SessionPickerTests : BunitContext
{
    private readonly FakeAccounts _accounts = new();
    private readonly List<string> _picked = [];
    private bool _closed;

    private IRenderedComponent<SessionPicker> Picker(Func<CancellationToken, Task<IReadOnlyList<SavedSession>>> load) =>
        Render<SessionPicker>(p => p.Add(c => c.Accounts, _accounts).Add(c => c.Load, load)
            .Add(c => c.OnPicked, (string id) => _picked.Add(id)).Add(c => c.OnClosed, () => _closed = true));

    private IRenderedComponent<SessionPicker> Picker(params SavedSession[] sessions) => Picker(_ => Task.FromResult<IReadOnlyList<SavedSession>>(sessions));

    private static SavedSession Session(string id, string? title, string? account, bool recorded = true) => new(id, title, account, recorded, DateTimeOffset.Now);

    [Fact]
    public void Shows_title_account_and_its_quota()
    {
        _accounts.List.Add(new AccountView("acc1", null, false, new QuotaSnapshot(QuotaStatus.Exhausted, "plus", null, null, null, DateTimeOffset.Now)));
        _accounts.List.Add(new AccountView("acc2", null, true, null));
        var rows = Picker(Session("1", "Sửa giỏ hàng", "acc1"), Session("2", null, "acc2"), Session("3", "x", null), Session("4", "y", null, false))
            .FindAll("[data-session]").Select(row => row.TextContent).ToList();
        Assert.Contains("Sửa giỏ hàng", rows[0]);
        Assert.Contains("acc1 · hết quota", rows[0]);
        Assert.Contains("hôm nay", rows[0]);
        Assert.Contains("Phiên chưa có tên", rows[1]);
        Assert.Contains("acc2 · đang dùng", rows[1]);
        Assert.Contains("tài khoản khác", rows[2]);
        Assert.Contains("không rõ tài khoản", rows[3]);
    }

    [Fact]
    public void Active_account_without_quota_is_shown_as_exhausted()
    {
        _accounts.List.Add(new AccountView("acc1", null, true, new QuotaSnapshot(QuotaStatus.Exhausted, "plus", null, null, null, DateTimeOffset.Now)));
        Assert.Contains("acc1 · hết quota", Picker(Session("1", "x", "acc1")).Find("[data-session]").TextContent);
    }

    [Fact]
    public async Task Renamed_account_is_shown_with_its_new_name()
    {
        _accounts.List.Add(new AccountView("acc1", null, true, null));
        var name = "acc1";
        var picker = Picker(_ => Task.FromResult<IReadOnlyList<SavedSession>>([Session("1", "x", name)]));
        name = "chinh";
        await _accounts.RenameAsync("acc1", "chinh", default);
        picker.WaitForAssertion(() => Assert.Contains("chinh · đang dùng", picker.Markup), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Click_picks_that_session()
    {
        Picker(Session("1", "một", null), Session("2", "hai", null)).Find("[data-session='2']").Click();
        Assert.Equal(["2"], _picked);
    }

    [Fact]
    public void Says_so_while_loading_when_empty_and_when_reading_fails()
    {
        var loading = new TaskCompletionSource<IReadOnlyList<SavedSession>>();
        var picker = Picker(_ => loading.Task);
        Assert.Contains("Đang tìm", picker.Markup);
        loading.SetResult([]);
        picker.WaitForAssertion(() => Assert.Contains("Chưa có phiên nào", picker.Markup));
        Assert.Contains(QuotaText.FileProblem, Picker(_ => throw new IOException()).Find("[role=alert]").TextContent);
    }

    [Fact]
    public void Closing_stops_the_search()
    {
        var token = CancellationToken.None;
        var picker = Picker(ct => { token = ct; return new TaskCompletionSource<IReadOnlyList<SavedSession>>().Task; });
        picker.FindAll("button").Single(button => button.TextContent == "Đóng").Click();
        Assert.True(_closed);
        picker.Instance.Dispose();
        Assert.True(token.IsCancellationRequested);
    }

    [Theory]
    [InlineData("2026-12-28T09:05", "hôm nay 09:05")]
    [InlineData("2026-12-27T16:42", "hôm qua 16:42")]
    [InlineData("2026-12-01T16:42", "01/12 16:42")]
    [InlineData("2025-12-28T16:42", "28/12/2025")]
    public void Past_time_is_short(string at, string expected) =>
        Assert.Equal(expected, QuotaText.PastTime(new DateTimeOffset(DateTime.Parse(at)), new DateTimeOffset(new DateTime(2026, 12, 28, 10, 0, 0))));
}
