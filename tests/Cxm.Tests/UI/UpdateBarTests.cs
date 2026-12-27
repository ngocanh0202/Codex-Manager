using Bunit;
using Cxm.Core.Updates;
using Cxm.UI;

namespace Cxm.Tests.UI;

public sealed class UpdateBarTests : BunitContext
{
    private sealed class FakeUpdater : IAppUpdater
    {
        public string CurrentVersion => "0.1.0";
        public AppUpdate? Next { get; set; }
        public string? Error { get; set; }
        public List<string> Calls { get; } = [];
        public Task<AppUpdate?> CheckAsync(CancellationToken ct) =>
            Error is null ? Task.FromResult(Next) : Task.FromException<AppUpdate?>(new CxmException(Error));
        public Task<string> DownloadAsync(AppUpdate update, Action<int> progress, CancellationToken ct) { Calls.Add("download"); progress(40); return Task.FromResult("setup.exe"); }
    }

    private readonly FakeUpdater _updater = new();
    private readonly List<string> _installed = [];
    private bool _sessionOpen;
    private static readonly AppUpdate Update = new("0.2.0", new Uri("https://github.com/x"), new Uri("https://github.com/y"), new Uri("https://github.com/z"));

    private IRenderedComponent<UpdateBar> Bar() => Render<UpdateBar>(p => p.Add(c => c.Updater, _updater)
        .Add(c => c.SessionOpen, () => _sessionOpen).Add(c => c.Install, file => { _installed.Add(file); return Task.CompletedTask; }));
    private static AngleSharp.Dom.IElement Button(IRenderedComponent<UpdateBar> bar, string text) =>
        bar.FindAll("button").Single(button => button.TextContent.Trim() == text);

    [Fact]
    public void Shows_the_version_and_stays_quiet_when_the_automatic_check_fails()
    {
        _updater.Error = "Không kiểm tra được bản cập nhật.";
        var bar = Bar();
        Assert.Contains("0.1.0", bar.Markup);
        Assert.DoesNotContain("Không kiểm tra", bar.Markup);
        Button(bar, "Kiểm tra cập nhật").Click();
        Assert.Contains("Không kiểm tra", bar.Markup);
    }

    [Fact]
    public void Manual_check_says_when_there_is_nothing_new()
    {
        var bar = Bar();
        Button(bar, "Kiểm tra cập nhật").Click();
        Assert.Contains("mới nhất", bar.Markup);
    }

    [Fact]
    public void Update_is_installed_only_after_the_click()
    {
        _updater.Next = Update;
        var bar = Bar();
        Assert.Contains("0.2.0", bar.Markup);
        Assert.Empty(_updater.Calls);
        Button(bar, "Cập nhật").Click();
        Assert.Equal(["setup.exe"], _installed);
    }

    [Fact]
    public void Open_session_must_be_closed_first()
    {
        _updater.Next = Update;
        _sessionOpen = true;
        var bar = Bar();
        Button(bar, "Cập nhật").Click();
        Assert.Contains("phiên Codex", bar.Markup);
        Assert.Empty(_updater.Calls);
        Assert.Empty(_installed);
    }
}
