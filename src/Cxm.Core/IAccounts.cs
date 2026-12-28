using Cxm.Core.Switching;

namespace Cxm.Core;

/// <summary>Account actions as a user interface sees them.</summary>
public interface IAccounts
{
    /// <summary>May be raised on any thread.</summary>
    event Action? Changed;
    IReadOnlyList<AccountView> Accounts { get; }
    Task RefreshAsync(CancellationToken ct);
    Task AddAsync(string name, bool useCurrent, CancellationToken ct);
    Task ReLoginAsync(string name, CancellationToken ct);
    Task<SwitchResult> UseAsync(string name, CancellationToken ct);
    /// <summary>The login, model and place in the list stay the same. An open session keeps running.</summary>
    Task RenameAsync(string name, string newName, CancellationToken ct);
    /// <summary>Puts an account in the place of another one. The next account after a limit is chosen in this order.</summary>
    Task MoveAsync(string name, string target, CancellationToken ct);
    Task RemoveAsync(string name, CancellationToken ct);
    /// <summary>The models this account may use, its default first. Null when they could not be read.</summary>
    Task<IReadOnlyList<string>?> ReadModelsAsync(string name, CancellationToken ct);
    /// <summary>Null goes back to Codex's own setting. Used from the next time a session is opened or switched.</summary>
    Task SetModelAsync(string name, string? model, CancellationToken ct);
    Task<bool> HasUnsavedLoginAsync();
}
