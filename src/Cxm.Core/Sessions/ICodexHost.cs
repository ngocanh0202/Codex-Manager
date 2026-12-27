namespace Cxm.Core.Sessions;

public sealed record CodexLaunch(
    string Executable,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string>? Environment = null);

/// <summary>Runs one Codex process. Stopping only ever affects processes this host started.</summary>
public interface ICodexHost : IAsyncDisposable
{
    int? ProcessId { get; }
    Task StartAsync(CodexLaunch launch, CancellationToken ct);
    Task<int> WaitForExitAsync(CancellationToken ct);
    Task StopAsync(CancellationToken ct);
}
