using System.Text.Json;

namespace Cxm.Core.Storage;

public sealed record CxmState(string? ActiveAccount, IReadOnlyList<string> Accounts, IReadOnlyList<string> RecentProjects, bool RiskAccepted)
{
    public static CxmState Empty { get; } = new(null, [], [], false);
}

public sealed class StateStore(CxmPaths paths)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public CxmState Load()
    {
        string text;
        try { text = File.ReadAllText(paths.StateFile); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return Rebuild(); }
        try
        {
            if (JsonSerializer.Deserialize<CxmState>(text, Options) is { Accounts: not null } state)
                return state with { RecentProjects = state.RecentProjects ?? [] };
        }
        catch (JsonException) { }
        File.Move(paths.StateFile, $"{paths.StateFile}.corrupt-{DateTime.Now:yyyyMMddHHmmssfff}", overwrite: true);
        var rebuilt = Rebuild();
        Save(rebuilt);
        return rebuilt;
    }

    public void Save(CxmState state)
    {
        paths.EnsureHome();
        AtomicFile.WriteText(paths.StateFile, JsonSerializer.Serialize(state, Options));
    }

    // The active account is unknown here; AccountSwitcher.Recover finds it from Codex's own login.
    private CxmState Rebuild() => !Directory.Exists(paths.AccountsDirectory) ? CxmState.Empty : CxmState.Empty with
    {
        Accounts = [.. Directory.GetDirectories(paths.AccountsDirectory).Select(directory => Path.GetFileName(directory)!)
            .Where(name => AccountStore.IsValidName(name) && File.Exists(paths.AccountAuth(name))).Order(StringComparer.OrdinalIgnoreCase)],
    };
}
