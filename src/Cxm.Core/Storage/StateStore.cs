using System.Text.Json;

namespace Cxm.Core.Storage;

public sealed record CxmState(string? ActiveAccount, IReadOnlyList<string> Accounts, IReadOnlyList<string> RecentProjects, bool RiskAccepted)
{
    /// <summary>The model chosen for an account. Accounts without one use Codex's own setting.</summary>
    public IReadOnlyDictionary<string, string>? Models { get; init; }

    public CxmState WithModel(string account, string? model)
    {
        var models = new Dictionary<string, string>(Models ?? new Dictionary<string, string>());
        if (model is null) models.Remove(account);
        else models[account] = model;
        return this with { Models = models };
    }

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

    /// <summary>Changes the state without losing changes made by another window at the same moment.</summary>
    public void Update(Func<CxmState, CxmState> change)
    {
        paths.EnsureHome();
        Directory.CreateDirectory(paths.LocksDirectory);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                using var held = new FileStream(Path.Combine(paths.LocksDirectory, "state.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                Save(change(Load()));
                return;
            }
            catch (IOException) when (attempt < 500) { Thread.Sleep(10); }
        }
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
