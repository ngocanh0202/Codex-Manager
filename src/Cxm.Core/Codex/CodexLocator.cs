using System.ComponentModel;
using System.Diagnostics;
using Cxm.Core.Terminal;

namespace Cxm.Core.Codex;

public sealed record CodexInstall(string Executable, string Version);

/// <summary>Finds the native codex.exe. Looks again on every call because Codex may have been updated or moved.</summary>
public sealed class CodexLocator(string? overridePath, string searchPath)
{
    public static CodexLocator FromEnvironment() => new(
        Environment.GetEnvironmentVariable("CXM_CODEX"),
        // The desktop app may have started before npm was added to PATH, so also look in the registry and npm's default folder.
        string.Join(';', Environment.GetEnvironmentVariable("PATH"),
            Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm")));

    public async Task<CodexInstall?> FindAsync(CancellationToken ct)
    {
        foreach (var candidate in Candidates().Distinct(StringComparer.OrdinalIgnoreCase))
            if (await ReadVersionAsync(candidate, ct).ConfigureAwait(false) is { } version)
                return new CodexInstall(candidate, version);
        return null;
    }

    public async Task<CodexInstall> RequireAsync(CancellationToken ct) => await FindAsync(ct).ConfigureAwait(false)
        ?? throw new CxmException("Không tìm thấy Codex trên máy. Hãy cài Codex CLI rồi thử lại.");

    private IEnumerable<string> Candidates()
    {
        if (!string.IsNullOrEmpty(overridePath)) { yield return overridePath; yield break; }
        foreach (var entry in searchPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var directory = Environment.ExpandEnvironmentVariables(entry.Trim('"'));
            if (!Path.IsPathFullyQualified(directory)) continue;
            var direct = Path.Combine(directory, "codex.exe");
            if (File.Exists(direct)) yield return direct;
            // npm installs a script; the real program is inside the package. Running it directly avoids cmd.exe quoting.
            var package = Path.Combine(directory, "node_modules", "@openai");
            if (!File.Exists(Path.Combine(directory, "codex.cmd")) || !Directory.Exists(package)) continue;
            foreach (var native in FindNative(package)) yield return native;
        }
    }

    private static string[] FindNative(string package)
    {
        try { return Directory.GetFiles(package, "codex.exe", SearchOption.AllDirectories); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return []; }
    }

    private static async Task<string?> ReadVersionAsync(string executable, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var child = ChildProcess.Start(executable, null, "--version");
            var output = await child.Process.StandardOutput.ReadToEndAsync(timeout.Token).ConfigureAwait(false);
            await child.Process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            const string prefix = "codex-cli ";
            return child.Process.ExitCode == 0 && output.StartsWith(prefix, StringComparison.Ordinal) ? output[prefix.Length..].Trim() : null;
        }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException or IOException) { return null; }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }
}

/// <summary>A hidden helper process that never outlives its owner.</summary>
internal sealed class ChildProcess : IDisposable
{
    public Process Process { get; }
    private readonly KillOnCloseJob _job = new(includeChildren: false); // "codex login" may start the user's browser
    private ChildProcess(Process process) => Process = process;

    public static ChildProcess Start(string executable, string? codexHome, params string[] arguments)
    {
        var info = new ProcessStartInfo(executable, arguments)
        {
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(false),
            StandardOutputEncoding = System.Text.Encoding.UTF8,
        };
        if (codexHome is not null) info.Environment["CODEX_HOME"] = codexHome;
        var process = Process.Start(info) ?? throw new InvalidOperationException("The process did not start.");
        process.ErrorDataReceived += static (_, _) => { }; // drained so it cannot block, never logged: it may hold secrets
        process.BeginErrorReadLine();
        var child = new ChildProcess(process);
        try { child._job.Add(process.Handle); }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException) { /* it has already ended */ }
        return child;
    }

    public void Dispose()
    {
        try
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit(5000);
            }
        }
        catch (Exception error) when (error is InvalidOperationException or Win32Exception) { }
        Process.Dispose();
        _job.Dispose();
    }
}
