using Bunit;
using Cxm.Core.Sessions;
using Cxm.UI;

namespace Cxm.Tests.UI;

public sealed class FirstRunTests : BunitContext
{
    [Fact]
    public void Risk_warning_blocks_until_accepted()
    {
        var accepted = 0;
        var view = Render<FirstRun>(p => p.Add(c => c.RiskAccepted, false).Add(c => c.OnRiskAccepted, () => accepted++)
            .Add(c => c.FindCodex, () => Task.FromResult(true)).AddChildContent("<main>app</main>"));
        Assert.Contains("Điều khoản của OpenAI cấm lách giới hạn sử dụng. Luân phiên nhiều tài khoản để có thêm quota có thể khiến các tài khoản này bị khóa. Bạn tự chịu trách nhiệm khi dùng tính năng này.", view.Markup);
        Assert.Empty(view.FindAll("main"));
        view.Find("button").Click();
        Assert.Equal(1, accepted);
        view.WaitForAssertion(() => Assert.NotNull(view.Find("main")), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Missing_codex_shows_install_help_and_recheck()
    {
        var installed = false;
        var view = Render<FirstRun>(p => p.Add(c => c.RiskAccepted, true).Add(c => c.FindCodex, () => Task.FromResult(installed)).AddChildContent("<main>app</main>"));
        view.WaitForAssertion(() => Assert.Contains("npm install -g @openai/codex", view.Markup), TimeSpan.FromSeconds(10));
        Assert.Empty(view.FindAll("main"));
        installed = true;
        view.Find("button").Click();
        view.WaitForAssertion(() => Assert.NotNull(view.Find("main")), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Notice_bar_shows_all_lines_and_can_be_closed()
    {
        var closed = false;
        var bar = Render<NoticeBar>(p => p.Add(c => c.Notice, new RunnerNotice.Switched("a", "b", "x", "y", 1)).Add(c => c.OnClose, () => closed = true));
        Assert.Equal(3, bar.FindAll("p").Count);
        Assert.Equal("status", bar.Find(".notice").GetAttribute("role"));
        bar.Find("button").Click();
        Assert.True(closed);
        Assert.Empty(Render<NoticeBar>().Markup.Trim());
    }
}
