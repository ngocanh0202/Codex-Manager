using Bunit;
using Cxm.Core.Quota;
using Cxm.UI;
using Microsoft.AspNetCore.Components.Web;

namespace Cxm.Tests.UI;

/// <summary>Filtering, sorting, dragging and renaming in the account list.</summary>
public sealed class AccountListTests : BunitContext
{
    private readonly FakeAccounts _accounts = new();

    private static QuotaSnapshot Quota(QuotaStatus status, int used, int hours = 1) =>
        new(status, "plus", new QuotaWindow(used, 300, null), null, DateTimeOffset.Now.AddHours(hours), DateTimeOffset.Now);

    private IRenderedComponent<AccountsPanel> Panel()
    {
        _accounts.List.AddRange([
            new AccountView("acc10", null, true, Quota(QuotaStatus.Exhausted, 100, 5)),
            new AccountView("acc2", null, false, Quota(QuotaStatus.Available, 80)),
            new AccountView("Acc1", null, false, QuotaSnapshot.Without(QuotaStatus.NeedsLogin)),
            new AccountView("acc3", null, false, Quota(QuotaStatus.Available, 10)),
            new AccountView("acc4", null, false, Quota(QuotaStatus.Exhausted, 100, 2)),
            new AccountView("acc5", null, false, null),
        ]);
        return Render<AccountsPanel>(p => p.Add(c => c.Accounts, _accounts));
    }

    private static string Names(IRenderedComponent<AccountsPanel> panel) =>
        string.Join(' ', panel.FindAll("[data-account]").Select(card => card.GetAttribute("data-account")));

    private const string Original = "acc10 acc2 Acc1 acc3 acc4 acc5";

    [Fact]
    public void Sorts_by_name_or_usable_first_and_back_to_the_original_order()
    {
        var panel = Panel();
        Assert.Equal(Original, Names(panel));
        panel.Find("#account-sort").Change("Name");
        Assert.Equal("Acc1 acc2 acc3 acc4 acc5 acc10", Names(panel));
        panel.Find("#account-sort").Change("Usable");
        Assert.Equal("acc3 acc2 acc5 acc4 acc10 Acc1", Names(panel));
        panel.Find("#account-sort").Change("Own");
        Assert.Equal(Original, Names(panel));
        Assert.Empty(_accounts.Calls);
    }

    [Theory]
    [InlineData("Available", "acc2 acc3")]
    [InlineData("Exhausted", "acc10 acc4")]
    [InlineData("NeedsLogin", "Acc1")]
    [InlineData("", Original)]
    public void Filters_by_status(string status, string expected)
    {
        var panel = Panel();
        panel.Find("#account-filter").Change(status);
        Assert.Equal(expected, Names(panel));
    }

    [Fact]
    public void Says_so_when_nothing_matches()
    {
        var panel = Panel();
        _accounts.List.RemoveAll(account => account.Name == "Acc1");
        panel.Find("#account-filter").Change("NeedsLogin");
        Assert.Contains("Không có tài khoản nào khớp", panel.Markup);
    }

    private static AngleSharp.Dom.IElement Handle(IRenderedComponent<AccountsPanel> panel, string name) => panel.Find($"[data-account='{name}'] .drag-handle");

    [Fact]
    public void Dragging_a_card_onto_another_moves_it_there()
    {
        var panel = Panel();
        Handle(panel, "acc3").PointerDown(new PointerEventArgs { Buttons = 1 });
        panel.Find("[data-account='acc2']").PointerOver(new PointerEventArgs { Buttons = 1 });
        Assert.Contains("drop-before", panel.Find("[data-account='acc2']").ClassList);
        panel.Find("[data-account='acc4']").PointerOver(new PointerEventArgs { Buttons = 1 });
        Assert.Contains("drop-after", panel.Find("[data-account='acc4']").ClassList);
        panel.Find("[data-account='acc4']").PointerUp();
        Assert.Equal(["move acc3 acc4"], _accounts.Calls);
        Assert.Empty(panel.FindAll(".drop-before, .drop-after, .dragged"));
    }

    [Fact]
    public void Drag_that_ended_outside_the_list_moves_nothing()
    {
        var panel = Panel();
        Handle(panel, "acc3").PointerDown(new PointerEventArgs { Buttons = 1 });
        panel.Find("[data-account='acc2']").PointerOver(new PointerEventArgs { Buttons = 0 });
        panel.Find("[data-account='acc2']").PointerUp();
        Assert.Empty(_accounts.Calls);
    }

    [Fact]
    public void Arrow_keys_move_past_the_visible_neighbour()
    {
        var panel = Panel();
        panel.Find("#account-filter").Change("Available");
        Handle(panel, "acc3").KeyDown("ArrowUp");
        Handle(panel, "acc3").KeyDown("ArrowDown");
        Assert.Equal(["move acc3 acc2"], _accounts.Calls);
    }

    [Fact]
    public void Sorted_list_cannot_be_dragged()
    {
        var panel = Panel();
        panel.Find("#account-sort").Change("Name");
        Assert.Empty(panel.FindAll(".drag-handle"));
    }

    [Fact]
    public void Rename_asks_for_the_new_name_and_keeps_asking_after_a_problem()
    {
        var panel = Panel();
        void Submit(string name)
        {
            panel.Find("form.rename input").Input(name);
            panel.Find("form.rename").Submit();
        }
        panel.FindAll("[data-account='acc10'] button").Single(button => button.TextContent.Trim() == "Đổi tên").Click();
        Assert.Equal("acc10", panel.Find("form.rename input").GetAttribute("value"));
        Submit("trung");
        Assert.Contains("Đã có tài khoản", panel.Find("[role=alert]").TextContent);
        Submit(" chinh ");
        Assert.Equal(["rename acc10 trung", "rename acc10 chinh"], _accounts.Calls);
        Assert.Empty(panel.FindAll("form.rename"));
        Assert.StartsWith("chinh acc2", Names(panel));
    }
}
