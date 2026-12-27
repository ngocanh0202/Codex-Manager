using Cxm.Core.Sessions;
using Cxm.Core.Terminal;

namespace Cxm.Tests.Terminal;

public sealed class ConPtyArgumentTests : IDisposable
{
    private readonly TestHome _home = new();
    public void Dispose() => _home.Dispose();

    [Fact]
    public async Task Vietnamese_folder_and_awkward_arguments_reach_codex_unchanged()
    {
        var fake = new Fake(_home).Script(new { exitCode = 0 });
        var project = Directory.CreateDirectory(Path.Combine(_home.Root, "Dự án", "web bán hàng")).FullName;
        string[] arguments = ["câu có \"ngoặc\" và \\", "", "a\\\\\"b", @"C:\thư mục\", "%PATH% ^&|"];
        await using var host = new ConPtyHost(80, 25);
        await host.StartAsync(new CodexLaunch(Fake.Executable, arguments, project, new Dictionary<string, string> { ["CODEX_HOME"] = _home.Paths.CodexHome }), default);
        Assert.Equal(0, await host.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(15)).Token));
        var entry = fake.Log()[0];
        Assert.Equal(project, entry.Cwd);
        Assert.Equal(arguments, entry.Args);
    }
}
