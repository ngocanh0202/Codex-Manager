using Cxm.Core.Quota;
using Cxm.Core.Storage;

namespace Cxm.Core.Switching;

/// <param name="Account">The next usable account, or null when there is none.</param>
/// <param name="EarliestAccount">Without a usable account: the one whose quota comes back first.</param>
/// <param name="SomeUnknown">Without a usable account: some could not be read or need a new login, so they may still have quota.</param>
public sealed record Selection(string? Account, string? EarliestAccount, DateTimeOffset? EarliestAt, bool SomeUnknown = false);

public sealed class AccountSelector(StateStore state, IQuotaService quota)
{
    public async Task<Selection> NextAsync(string? current, CancellationToken ct)
    {
        var accounts = state.Load().Accounts;
        var start = accounts.ToList().IndexOf(current!) + 1; // 0 when there is no current account
        var none = new Selection(null, null, null);
        foreach (var account in accounts.Skip(start).Concat(accounts.Take(start)))
        {
            var snapshot = await quota.ReadAsync(account, ct).ConfigureAwait(false);
            if (snapshot.Status == QuotaStatus.Available && account != current) return new Selection(account, null, null);
            if (snapshot.Status is QuotaStatus.Unknown or QuotaStatus.NeedsLogin && account != current) none = none with { SomeUnknown = true };
            if (snapshot.Status == QuotaStatus.Exhausted && snapshot.AvailableAt is { } at && !(none.EarliestAt <= at)) none = none with { EarliestAccount = account, EarliestAt = at };
        }
        return none;
    }
}
