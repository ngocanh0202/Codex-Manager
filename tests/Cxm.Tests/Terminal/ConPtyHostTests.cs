using System.Diagnostics;
using System.Text;
using Cxm.Core.Codex;
using Cxm.Core.Sessions;
using Cxm.Core.Terminal;

namespace Cxm.Tests.Terminal;

public sealed class ConPtyHostTests : IDisposable
{
    private static readonly string System32 = Environment.SystemDirectory;
    private static readonly string Cmd = Path.Combine(System32, "cmd.exe");
    private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(20));
    private readonly StringBuilder _output = new();

    public void Dispose() => _timeout.Dispose();

    private ConPtyHost CreateHost()
    {
        var host = new ConPtyHost(120, 30);
        host.Output += data => { lock (_output) _output.Append(Encoding.UTF8.GetString(data.Span)); };
        return host;
    }

    private string Text { get { lock (_output) return _output.ToString(); } }

    private async Task WaitForText(string expected)
    {
        while (!Text.Contains(expected))
        {
            try { await Task.Delay(25, _timeout.Token); }
            catch (OperationCanceledException) { Assert.Fail($"'{expected}' not found in: {Text}"); }
        }
    }

    private static CodexLaunch Launch(params string[] args) => new(Cmd, args, System32);

    [Fact]
    public async Task Output_from_child_is_received()
    {
        await using var host = CreateHost();
        await host.StartAsync(Launch("/c", "echo xin-chao"), _timeout.Token);
        Assert.Equal(0, await host.WaitForExitAsync(_timeout.Token));
        Assert.Contains("xin-chao", Text);
    }

    [Fact]
    public async Task Exit_code_is_returned()
    {
        await using var host = CreateHost();
        await host.StartAsync(Launch("/c", "exit 7"), _timeout.Token);
        Assert.Equal(7, await host.WaitForExitAsync(_timeout.Token));
    }

    [Fact]
    public async Task Input_reaches_child()
    {
        await using var host = CreateHost();
        await host.StartAsync(Launch("/q", "/k", "prompt $g"), _timeout.Token);
        await host.WriteAsync("echo a^b\r"u8.ToArray(), _timeout.Token);
        await WaitForText("ab");
    }

    // cmd may still have the file open.
    private static string ReadShared(string file)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd();
        }
        catch (IOException) { return ""; } // not there yet, or in use
    }

    [Fact]
    public async Task Fast_input_arrives_in_order()
    {
        var file = Path.Combine(Path.GetTempPath(), $"cxm-order-{Guid.NewGuid():N}.txt");
        var sent = string.Concat(Enumerable.Range(0, 1500).Select(i => (char)('a' + i * 7 % 26)));
        await using var host = CreateHost();
        await host.StartAsync(Launch("/q", "/k", "prompt $g"), _timeout.Token);
        // Like a Vietnamese keyboard app: many keys at once, nobody waits for the previous one.
        var writes = $">\"{file}\" echo {sent}\r".Select(key => host.WriteAsync(Encoding.UTF8.GetBytes([key]), _timeout.Token).AsTask()).ToList();
        await Task.WhenAll(writes);
        try
        {
            string received;
            while (!(received = ReadShared(file)).EndsWith('\n')) await Task.Delay(25, _timeout.Token);
            Assert.Equal(sent, received.TrimEnd());
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public async Task Resize_is_visible_to_child()
    {
        await using var host = CreateHost();
        await host.StartAsync(Launch("/q", "/k", "prompt $g"), _timeout.Token);
        host.Resize(77, 21);
        await host.WriteAsync("mode con\r"u8.ToArray(), _timeout.Token);
        await WaitForText("77");
    }

    [Fact]
    public async Task Environment_is_added_to_the_inherited_one()
    {
        await using var host = CreateHost();
        var launch = Launch("/c", "echo [%CXM_TEST%][%OS%]") with
        {
            Environment = new Dictionary<string, string> { ["CXM_TEST"] = "giá trị" },
        };
        await host.StartAsync(launch, _timeout.Token);
        await host.WaitForExitAsync(_timeout.Token);
        Assert.Contains("[giá trị][Windows_NT]", Text);
    }

    [Fact]
    public async Task Stop_kills_child_and_grandchild()
    {
        await using var host = CreateHost();
        await host.StartAsync(Launch("/c", "ping -t 127.0.0.1"), _timeout.Token);
        await WaitForText("127.0.0.1");
        using var child = Process.GetProcessById(host.ProcessId!.Value);
        using var grandchild = FindChild(host.ProcessId.Value);
        _ = (child.SafeHandle, grandchild.SafeHandle); // opened now, because they cannot be opened once they have ended

        await host.StopAsync(_timeout.Token);

        await child.WaitForExitAsync(_timeout.Token);
        await grandchild.WaitForExitAsync(_timeout.Token);
    }

    [Fact]
    public async Task Stop_leaves_unrelated_process_alive()
    {
        using var other = Process.Start(new ProcessStartInfo(Path.Combine(System32, "PING.EXE"), "-t 127.0.0.1")
        { CreateNoWindow = true, UseShellExecute = false })!;
        try
        {
            await using var host = CreateHost();
            await host.StartAsync(Launch("/c", "ping -t 127.0.0.1"), _timeout.Token);
            await WaitForText("127.0.0.1");
            await host.StopAsync(_timeout.Token);
            Assert.False(other.HasExited);
        }
        finally { other.Kill(); }
    }

    [Fact]
    public async Task Missing_executable_reports_a_clear_error()
    {
        await using var host = CreateHost();
        var launch = new CodexLaunch(@"C:\khong-co\codex.exe", [], System32);
        await Assert.ThrowsAsync<System.ComponentModel.Win32Exception>(() => host.StartAsync(launch, _timeout.Token));
    }

    private static Process FindChild(int parentId)
    {
        foreach (var ping in Process.GetProcessesByName("PING"))
        {
            if (ParentProcess.IdOf(ping) == parentId) return ping;
            ping.Dispose();
        }
        throw new InvalidOperationException("ping was not started");
    }
}
