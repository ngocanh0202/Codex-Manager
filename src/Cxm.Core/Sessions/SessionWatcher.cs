using System.Text;
using System.Text.Json;

namespace Cxm.Core.Sessions;

/// <summary>
/// Follows the session file Codex writes, to know which session is open, whether a turn is running and when quota runs out.
/// Only these facts are kept; conversation text is never stored.
/// </summary>
/// <param name="workingDirectory">Null accepts sessions of every folder.</param>
/// <param name="picking">The user picks an old session inside Codex. It may have been made by another app, such as VS Code.</param>
public sealed class SessionWatcher(string sessionsDirectory, string? workingDirectory, string? sessionId, TimeSpan? interval = null, bool picking = false) : IAsyncDisposable
{
    private readonly string? _known = sessionId;
    private const int RecentFiles = 300;
    private readonly TimeSpan _interval = interval ?? TimeSpan.FromMilliseconds(500);
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<string, Tail> _files = new(StringComparer.OrdinalIgnoreCase);
    private Task _loop = Task.CompletedTask;
    private bool _limitReported;

    /// <summary>Null while unknown, or when more than one session could be the one we opened.</summary>
    public string? SessionId { get; private set; } = sessionId;
    public bool SeveralSessions { get; private set; }
    public bool TurnRunning { get; private set; }
    public string? Model { get; private set; }

    public event Action? LimitSuspected;
    public event Action? TurnEnded;

    /// <summary>Must complete before Codex starts, so that older sessions are not mistaken for the new one.</summary>
    public async Task StartAsync(CancellationToken ct)
    {
        await Task.Run(() =>
        {
            foreach (var path in Find())
            {
                var tail = _files[path] = new Tail(path) { Existed = true };
                if (!IsCandidate(tail)) continue;
                tail.StartedAt = tail.Length(); // may be in the middle of a line, if Codex was killed
                foreach (var line in tail.ReadLines()) if (tail.SessionId == _known) ReadModel(line);
            }
        }, ct).ConfigureAwait(false);
        _loop = Task.Run(LoopAsync, CancellationToken.None);
    }

    private IEnumerable<string> Find()
    {
        if (!Directory.Exists(sessionsDirectory)) return [];
        var files = new DirectoryInfo(sessionsDirectory).EnumerateFiles("*.jsonl", SearchOption.AllDirectories)
            .OrderByDescending(file => file.LastWriteTimeUtc).Select(file => file.FullName).ToList();
        return files.Where((path, index) => index < RecentFiles || (_known is not null && path.EndsWith(_known + ".jsonl", StringComparison.OrdinalIgnoreCase)));
    }

    private async Task LoopAsync()
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token).ConfigureAwait(false))
            {
                try { Poll(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* try again on the next tick */ }
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Poll()
    {
        foreach (var path in Find()) if (!_files.ContainsKey(path)) _files[path] = new Tail(path);
        // Windows may report an old size for a file that is still open, so the candidates are opened to see if they grew.
        var active = _files.Values.Where(tail => IsCandidate(tail) && (tail.HasGrown() || tail.SessionId == _known)).ToList();
        if (active.Count == 0) return;
        // The user started another conversation inside Codex, or a second Codex runs in this folder. Which one is ours is then
        // unknown, but a limit still has to be noticed.
        if (active.Count > 1) (SessionId, SeveralSessions) = (null, true);
        else SessionId = active[0].SessionId;
        foreach (var tail in active)
            foreach (var line in tail.ReadLines()) Process(line);
    }

    private bool IsCandidate(Tail tail)
    {
        if (tail.Matches is { } known) return known;
        if (tail.FirstLine() is not { } line) return false; // not complete yet
        tail.Matches = false;
        if (Parse(line) is not { } root || Text(root, "type") != "session_meta" || !root.TryGetProperty("payload", out var meta)) return false;
        tail.SessionId = Text(meta, "id");
        if (tail.SessionId is null) return false;
        // VS Code, "codex exec" and Codex's own helper agents write sessions for the same folder too.
        tail.Matches = tail.SessionId == _known
            || ((Text(meta, "originator") is null or "codex-tui" || (picking && tail.Existed)) && Text(meta, "thread_source") is null or "user"
                && (workingDirectory is null || (Text(meta, "cwd") is { } cwd && Normalize(cwd) == Normalize(workingDirectory))));
        return tail.Matches.Value;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(path.Replace('/', '\\').Replace(@"\\?\", "")).ToUpperInvariant();

    private void ReadModel(string line)
    {
        if (line.Contains("\"turn_context\"") && Parse(line) is { } root && Text(root, "type") == "turn_context"
            && root.TryGetProperty("payload", out var payload) && Text(payload, "model") is { } model) Model = model;
    }

    private void Process(string line)
    {
        ReadModel(line);
        if (!line.Contains("\"event_msg\"") || Parse(line) is not { } root || Text(root, "type") != "event_msg"
            || !root.TryGetProperty("payload", out var payload)) return;
        switch (Text(payload, "type"))
        {
            case "task_started":
                TurnRunning = true;
                _limitReported = false;
                break;
            case "token_count":
                if (payload.TryGetProperty("rate_limits", out var limits) && LooksExhausted(limits)) ReportLimit();
                break;
            case "task_complete":
                if (payload.TryGetProperty("error", out var error) && Text(error, "codex_error_info") == "usage_limit_exceeded") ReportLimit();
                EndTurn();
                break;
            case "turn_aborted":
                EndTurn();
                break;
        }
    }

    private void EndTurn()
    {
        TurnRunning = false;
        TurnEnded?.Invoke();
    }

    private void ReportLimit()
    {
        if (_limitReported) return;
        _limitReported = true;
        LimitSuspected?.Invoke();
    }

    private static bool LooksExhausted(JsonElement limits) =>
        Text(limits, "rate_limit_reached_type") is not null || IsFull(limits, "primary") || IsFull(limits, "secondary");

    private static bool IsFull(JsonElement limits, string name) =>
        limits.ValueKind == JsonValueKind.Object && limits.TryGetProperty(name, out var window) && window.ValueKind == JsonValueKind.Object
        && window.TryGetProperty("used_percent", out var used) && used.ValueKind == JsonValueKind.Number && used.GetDouble() >= 100;

    private static string? Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static JsonElement? Parse(string line)
    {
        try { return JsonElement.Parse(line) is { ValueKind: JsonValueKind.Object } root ? root : null; }
        catch (JsonException) { return null; }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        await _loop.ConfigureAwait(false);
    }

    /// <summary>Reads complete lines from a file another process is still writing.</summary>
    private sealed class Tail(string path)
    {
        public bool? Matches { get; set; }
        public string? SessionId { get; set; }
        /// <summary>The file was there before Codex started.</summary>
        public bool Existed { get; init; }
        public long Position { get; private set; }
        public long StartedAt { get; set; }

        private FileStream Open() => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 64 * 1024);

        public bool HasGrown()
        {
            if (Position > StartedAt) return true;
            if (!File.Exists(path)) return false;
            using var stream = Open();
            return stream.Length > StartedAt;
        }

        public long Length()
        {
            using var stream = Open();
            return stream.Length;
        }

        public string? FirstLine()
        {
            using var stream = Open();
            return Lines(stream).Select(line => line.Text).FirstOrDefault();
        }

        public List<string> ReadLines()
        {
            using var stream = Open();
            if (stream.Length <= Position) return [];
            stream.Position = Position;
            var lines = new List<string>();
            foreach (var (text, length) in Lines(stream))
            {
                lines.Add(text);
                Position += length;
            }
            return lines;
        }

        private static IEnumerable<(string Text, int Length)> Lines(Stream stream)
        {
            var line = new MemoryStream();
            var buffer = new byte[64 * 1024];
            int count;
            while ((count = stream.Read(buffer)) > 0)
            {
                var start = 0;
                for (int end; (end = Array.IndexOf(buffer, (byte)'\n', start, count - start)) >= 0; start = end + 1)
                {
                    line.Write(buffer, start, end - start);
                    yield return (Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length), (int)line.Length + 1);
                    line.SetLength(0);
                }
                line.Write(buffer, start, count - start);
            }
        }
    }
}
