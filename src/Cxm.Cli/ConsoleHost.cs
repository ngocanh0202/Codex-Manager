using System.Diagnostics;
using System.Runtime.InteropServices;
using Cxm.Core.Sessions;
using Cxm.Core.Terminal;

namespace Cxm.Cli;

/// <summary>Lets Codex use the current console directly.</summary>
public sealed partial class ConsoleHost : ICodexHost
{
    // Leaves the alternate screen and turns off mouse, paste and focus reporting, keyboard extensions and colours.
    private const string ResetTerminal = "\x1b[?1049l\x1b[?1000l\x1b[?1002l\x1b[?1003l\x1b[?1006l\x1b[?2004l\x1b[?1004l\x1b[<u\x1b[?25h\x1b[0m";

    private readonly KillOnCloseJob _job = new();
    private readonly (nint Handle, uint Mode)[] _modes = [.. new[] { -10, -11 }.Select(GetStdHandle)
        .Select(handle => GetConsoleMode(handle, out var mode) ? (handle, mode) : (0, 0u)).Where(saved => saved.Item1 != 0)];
    private Process? _process;

    public int? ProcessId { get; private set; }

    public Task StartAsync(CodexLaunch launch, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(launch.Executable, launch.Arguments) { WorkingDirectory = launch.WorkingDirectory, UseShellExecute = false };
        foreach (var (name, value) in launch.Environment ?? new Dictionary<string, string>()) info.Environment[name] = value;
        _process = Process.Start(info)!;
        _job.Add(_process.Handle);
        ProcessId = _process.Id;
        Console.CancelKeyPress += LeaveToCodex;
        return Task.CompletedTask;
    }

    private static void LeaveToCodex(object? sender, ConsoleCancelEventArgs args) => args.Cancel = true;

    public async Task<int> WaitForExitAsync(CancellationToken ct)
    {
        await _process!.WaitForExitAsync(ct).ConfigureAwait(false);
        return _process.ExitCode;
    }

    public async Task StopAsync(CancellationToken ct)
    {
        if (_process is null || _process.HasExited) return;
        _job.Terminate();
        await _process.WaitForExitAsync(ct).ConfigureAwait(false);
        foreach (var (handle, mode) in _modes) SetConsoleMode(handle, mode);
        if (!Console.IsOutputRedirected) Console.Out.Write(ResetTerminal);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync(CancellationToken.None).ConfigureAwait(false);
        Console.CancelKeyPress -= LeaveToCodex;
        _job.Dispose();
        _process?.Dispose();
    }

    [LibraryImport("kernel32.dll")] private static partial nint GetStdHandle(int id);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool GetConsoleMode(nint handle, out uint mode);
    [LibraryImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static partial bool SetConsoleMode(nint handle, uint mode);
}
