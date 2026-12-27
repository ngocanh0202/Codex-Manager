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
    Task RemoveAsync(string name, CancellationToken ct);
    Task<bool> HasUnsavedLoginAsync();
}
