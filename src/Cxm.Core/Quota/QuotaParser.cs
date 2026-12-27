using System.Text.Json;

namespace Cxm.Core.Quota;

/// <summary>Reads the result of Codex's account/rateLimits/read.</summary>
public static class QuotaParser
{
    public static QuotaSnapshot Parse(JsonElement result, DateTimeOffset now)
    {
        if (!(Object(result, "rateLimitsByLimitId") is { } all && Object(all, "codex") is { } limits))
        {
            if (Object(result, "rateLimits") is not { } single) return QuotaSnapshot.Without(QuotaStatus.Unknown) with { FetchedAt = now };
            limits = single;
        }
        var primary = Window(limits, "primary");
        var secondary = Window(limits, "secondary");
        QuotaWindow[] full = [.. new[] { primary, secondary }.OfType<QuotaWindow>().Where(window => window.UsedPercent >= 100)];
        var status = Status(limits, Bool(result, "ordinaryUsageAllowed"), full.Length > 0);
        var availableAt = status == QuotaStatus.Exhausted && full.Length > 0 && full.All(window => window.ResetsAt is not null)
            ? full.Max(window => window.ResetsAt) : null;
        return new QuotaSnapshot(status, Text(limits, "planType"), primary, secondary, availableAt, now);
    }

    private static QuotaStatus Status(JsonElement limits, bool? allowed, bool anyFull)
    {
        var reached = Text(limits, "rateLimitReachedType");
        if (Bool(limits, "spendControlReached") == true || reached is not (null or "rate_limit_reached")) return QuotaStatus.Exhausted;
        var credits = Object(limits, "credits");
        if (credits is { } c && (Bool(c, "hasCredits") == true || Bool(c, "unlimited") == true)) return QuotaStatus.Available;
        if (reached is not null) return QuotaStatus.Exhausted;
        if (allowed is not null) return allowed.Value ? QuotaStatus.Available : QuotaStatus.Exhausted;
        if (!anyFull) return QuotaStatus.Available;
        return credits is null ? QuotaStatus.Unknown : QuotaStatus.Exhausted;
    }

    private static QuotaWindow? Window(JsonElement limits, string name) =>
        Object(limits, name) is { } window && Number(window, "usedPercent") is { } used
            ? new QuotaWindow((int)used, Number(window, "windowDurationMins"),
                Number(window, "resetsAt") is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null)
            : null;

    private static JsonElement? Object(JsonElement parent, string name) => Get(parent, name, JsonValueKind.Object);
    private static string? Text(JsonElement parent, string name) => Get(parent, name, JsonValueKind.String)?.GetString();
    private static long? Number(JsonElement parent, string name) =>
        Get(parent, name, JsonValueKind.Number) is { } value && value.TryGetDouble(out var number) ? (long)number : null;

    private static bool? Bool(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : null;

    private static JsonElement? Get(JsonElement parent, string name, JsonValueKind kind) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == kind ? value : null;
}
