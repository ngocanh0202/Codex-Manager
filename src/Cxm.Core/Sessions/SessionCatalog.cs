using System.Text.Json;
using Cxm.Core.Storage;

namespace Cxm.Core.Sessions;

/// <param name="Title">Null when Codex gave it no name and nothing was asked yet.</param>
/// <param name="Account">The saved account that created it. Null when that account is not saved here, or not recorded.</param>
/// <param name="CreatorRecorded">False for sessions of Codex versions that do not write down who created them.</param>
public sealed record SavedSession(string Id, string? Title, string? Account, bool CreatorRecorded, DateTimeOffset LastUsed);

/// <summary>
/// Finds old sessions of every account. Codex's own list only offers those of the account that is logged in.
/// Files are only read, and nothing from them is stored.
/// </summary>
public sealed class SessionCatalog(CxmPaths paths, StateStore state, AccountStore accounts)
{
    /// <summary>The sessions of this folder, most recently used first. Files that cannot be read are left out.</summary>
    public IReadOnlyList<SavedSession> List(string projectDirectory, CancellationToken ct)
    {
        if (!Directory.Exists(paths.CodexSessions)) return [];
        var project = SessionWatcher.Normalize(projectDirectory);
        var owners = state.Load().Accounts.Select(name => (Name: name, Identity: accounts.Identity(name))).ToList();
        var names = Names();
        var result = new List<SavedSession>();
        foreach (var file in new DirectoryInfo(paths.CodexSessions).EnumerateFiles("*.jsonl", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (Meta(file.FullName) is not { } meta || SessionWatcher.Text(meta, "id") is not { } id) continue;
                // Codex's helper agents and "codex exec" write sessions too, but nobody talks to those.
                if (SessionWatcher.Text(meta, "thread_source") is not (null or "user") || SessionWatcher.Text(meta, "originator") == "codex_exec") continue;
                if (SessionWatcher.Text(meta, "cwd") is not { } cwd || SessionWatcher.Normalize(cwd) != project) continue;
                var creator = SessionWatcher.Text(meta, "creator_account_id") is { } account && SessionWatcher.Text(meta, "creator_user_id") is { } user
                    ? new AuthIdentity(account, user, null, null) : null;
                result.Add(new SavedSession(id, names.GetValueOrDefault(id) ?? FirstQuestion(file.FullName),
                    creator is null ? null : owners.FirstOrDefault(owner => creator.SameAs(owner.Identity)).Name, creator is not null, file.LastWriteTimeUtc));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* the others are still useful */ }
        }
        return [.. result.OrderByDescending(session => session.LastUsed).DistinctBy(session => session.Id)];
    }

    /// <summary>The OpenAI model the session used last. Null when unknown or from another provider.</summary>
    public string? LastModel(string sessionId)
    {
        if (!Directory.Exists(paths.CodexSessions)) return null;
        try
        {
            var file = Directory.EnumerateFiles(paths.CodexSessions, $"*{sessionId}.jsonl", SearchOption.AllDirectories).FirstOrDefault();
            if (file is null || Meta(file) is not { } meta || SessionWatcher.Text(meta, "model_provider") is not (null or "openai")) return null;
            return Lines(file).Where(line => line.Contains("\"turn_context\"")).Select(line => Payload(line, "turn_context"))
                .Select(payload => payload is { } turn ? SessionWatcher.Text(turn, "model") : null).LastOrDefault(model => model is not null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Codex adds a line each time a session is named, so the last one counts.</summary>
    private Dictionary<string, string> Names()
    {
        var names = new Dictionary<string, string>();
        try
        {
            foreach (var line in Lines(Path.Combine(paths.CodexHome, "session_index.jsonl")))
                if (SessionWatcher.Parse(line) is { } entry && SessionWatcher.Text(entry, "id") is { } id && Short(SessionWatcher.Text(entry, "thread_name")) is { } name)
                    names[id] = name;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* first questions are used instead */ }
        return names;
    }

    private static string? FirstQuestion(string file) =>
        Lines(file).Where(line => line.Contains("\"user_message\"") || line.Contains("\"user.text\"")).Select(Question).FirstOrDefault(text => text is not null);

    private static string? Question(string line)
    {
        if (Payload(line, "event_msg") is { } happened)
            return SessionWatcher.Text(happened, "type") == "user_message" ? Short(SessionWatcher.Text(happened, "message")) : null;
        // Codex also adds instructions in the user's name; only parts marked as typed by the user count.
        if (Payload(line, "response_item") is not { } message || SessionWatcher.Text(message, "role") != "user"
            || !message.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array
            || !message.TryGetProperty("internal_chat_message_metadata_passthrough", out var metadata) || metadata.ValueKind != JsonValueKind.Object
            || !metadata.TryGetProperty("content_item_kinds", out var kinds) || kinds.ValueKind != JsonValueKind.Array) return null;
        return content.EnumerateArray().Zip(kinds.EnumerateArray())
            .Where(part => part.Second.ValueKind == JsonValueKind.String && part.Second.GetString() == "user.text")
            .Select(part => Short(SessionWatcher.Text(part.First, "text"))).FirstOrDefault(text => text is not null);
    }

    /// <summary>One line, short enough for a list.</summary>
    private static string? Short(string? text)
    {
        var line = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length == 0 ? null : line.Length <= 200 ? line : line[..200] + "…";
    }

    private static JsonElement? Meta(string file) => Lines(file).FirstOrDefault() is { } line ? Payload(line, "session_meta") : null;

    private static JsonElement? Payload(string line, string type) =>
        SessionWatcher.Parse(line) is { } root && SessionWatcher.Text(root, "type") == type
        && root.TryGetProperty("payload", out var payload) && payload.ValueKind == JsonValueKind.Object ? payload : null;

    private static IEnumerable<string> Lines(string file)
    {
        // Codex may be writing to it.
        using var reader = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        while (reader.ReadLine() is { } line) yield return line;
    }
}
