using System.Text.Json;

namespace Cxm.Core.Codex;

internal sealed class AppServerException(string message) : Exception(message);

/// <summary>Short-lived "codex app-server" that answers questions about one login.</summary>
internal sealed class AppServerClient : IDisposable
{
    private readonly ChildProcess _child;
    private int _lastId;

    private AppServerClient(ChildProcess child) => _child = child;

    public static async Task<AppServerClient> StartAsync(string executable, string codexHome, CancellationToken ct)
    {
        var client = new AppServerClient(ChildProcess.Start(executable, codexHome, "app-server"));
        try
        {
            await client.CallAsync("initialize", new { clientInfo = new { name = "codex-manager", version = "0.1.0" } }, ct).ConfigureAwait(false);
            await client.SendAsync(new { method = "initialized" }, ct).ConfigureAwait(false);
            return client;
        }
        catch { client.Dispose(); throw; }
    }

    /// <summary>Calls are made one at a time; notifications and requests from the server are skipped.</summary>
    public async Task<JsonElement> CallAsync(string method, object? parameters, CancellationToken ct)
    {
        var id = ++_lastId;
        await SendAsync(new { id, method, @params = parameters }, ct).ConfigureAwait(false);
        while (await _child.Process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false) is { } line)
        {
            JsonElement message;
            try { message = JsonElement.Parse(line); }
            catch (JsonException) { continue; }
            if (message.ValueKind != JsonValueKind.Object || message.TryGetProperty("method", out _)) continue;
            if (!message.TryGetProperty("id", out var answered) || answered.ValueKind != JsonValueKind.Number || answered.GetInt32() != id) continue;
            if (message.TryGetProperty("result", out var result)) return result;
            throw new AppServerException(message.TryGetProperty("error", out var error) && error.TryGetProperty("message", out var text) ? text.ToString() : "");
        }
        throw new IOException("codex app-server ended early.");
    }

    private async Task SendAsync(object message, CancellationToken ct)
    {
        var input = _child.Process.StandardInput;
        await input.WriteAsync((JsonSerializer.Serialize(message) + "\n").AsMemory(), ct).ConfigureAwait(false);
        await input.FlushAsync(ct).ConfigureAwait(false);
    }

    public void Dispose() => _child.Dispose();
}
