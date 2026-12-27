namespace Cxm.Core.Quota;

public enum QuotaStatus { Available, Exhausted, NeedsLogin, Unknown }

public sealed record QuotaWindow(int UsedPercent, long? DurationMinutes, DateTimeOffset? ResetsAt);

/// <param name="AvailableAt">When an exhausted account can be used again, if known.</param>
public sealed record QuotaSnapshot(QuotaStatus Status, string? PlanType, QuotaWindow? Primary, QuotaWindow? Secondary,
    DateTimeOffset? AvailableAt, DateTimeOffset FetchedAt)
{
    public static QuotaSnapshot Without(QuotaStatus status) => new(status, null, null, null, null, DateTimeOffset.Now);
}

public interface IQuotaService
{
    Task<QuotaSnapshot> ReadAsync(string account, CancellationToken ct);

    /// <summary>Models the account may use, its default first; null when they cannot be read.</summary>
    Task<IReadOnlyList<string>?> ReadModelsAsync(string account, CancellationToken ct);
}
