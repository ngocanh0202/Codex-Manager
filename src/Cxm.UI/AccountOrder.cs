using System.Globalization;
using Cxm.Core;
using Cxm.Core.Quota;

namespace Cxm.UI;

public enum AccountSort { Own, Name, Usable }

/// <summary>What the account list shows. Only changes the view, never the saved order.</summary>
public static class AccountOrder
{
    // acc2 comes before acc10
    private static readonly StringComparer Names = StringComparer.Create(CultureInfo.InvariantCulture, CompareOptions.IgnoreCase | CompareOptions.NumericOrdering);

    /// <param name="filter">Null shows every account.</param>
    public static IReadOnlyList<AccountView> Show(IReadOnlyList<AccountView> accounts, QuotaStatus? filter, AccountSort sort)
    {
        var shown = accounts.Where(account => filter is null || account.Quota?.Status == filter);
        return sort switch
        {
            AccountSort.Name => [.. shown.OrderBy(account => account.Name, Names)],
            // Most quota left first; among the exhausted ones, the first to come back.
            AccountSort.Usable => [.. shown.OrderBy(Rank).ThenByDescending(Left).ThenBy(account => account.Quota?.AvailableAt ?? DateTimeOffset.MaxValue)],
            _ => [.. shown],
        };
    }

    private static int Rank(AccountView account) => account.Quota?.Status switch
    {
        QuotaStatus.Available => 0,
        QuotaStatus.Exhausted => 2,
        QuotaStatus.NeedsLogin => 3,
        _ => 1,
    };

    /// <summary>The window that runs out first decides. Only compared between usable accounts.</summary>
    private static int Left(AccountView account) => account.Quota is not { Status: QuotaStatus.Available } quota ? 0
        : new[] { quota.Primary, quota.Secondary }.OfType<QuotaWindow>().Select(QuotaText.RemainingPercent).DefaultIfEmpty(100).Min();
}
