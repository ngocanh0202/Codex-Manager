using System.Text.Json;
using System.Text.Json.Nodes;
using Cxm.Core.Quota;

namespace Cxm.Tests.Quota;

public sealed class QuotaParserTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeSeconds(1798370000);

    private static QuotaSnapshot Parse(JsonNode node) => QuotaParser.Parse(JsonSerializer.SerializeToElement(node), Now);

    private static QuotaSnapshot Parse(string snapshot, string allowed = "null") =>
        Parse(JsonNode.Parse($$"""{"ordinaryUsageAllowed":{{allowed}},"rateLimits":{{snapshot}}}""")!);

    [Fact]
    public void Real_exhausted_plus_account()
    {
        var quota = Parse(Fake.Quota("plus-exhausted"));
        Assert.Equal(QuotaStatus.Exhausted, quota.Status);
        Assert.Equal("plus", quota.PlanType);
        Assert.Equal(new QuotaWindow(100, 300, DateTimeOffset.FromUnixTimeSeconds(1798382588)), quota.Primary);
        Assert.Equal(24, quota.Secondary!.UsedPercent);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798382588), quota.AvailableAt);
        Assert.Equal(Now, quota.FetchedAt);
    }

    [Fact]
    public void Real_available_accounts()
    {
        Assert.Equal(QuotaStatus.Available, Parse(Fake.Quota("plus-available")).Status);
        var free = Parse(Fake.Quota("free-available"));
        Assert.Equal(QuotaStatus.Available, free.Status);
        Assert.Null(free.Secondary);
        Assert.Null(free.AvailableAt);
    }

    private const string Full = "\"primary\":{\"usedPercent\":100}";
    private const string NoCredits = "\"credits\":{\"hasCredits\":false,\"unlimited\":false}";
    private const string Credits = "\"credits\":{\"hasCredits\":true,\"unlimited\":false}";

    [Theory]
    [InlineData("{\"spendControlReached\":true," + Credits + "}", "true", QuotaStatus.Exhausted)]
    [InlineData("{\"rateLimitReachedType\":\"workspace_member_credits_depleted\"," + Credits + "}", "true", QuotaStatus.Exhausted)]
    [InlineData("{\"rateLimitReachedType\":\"rate_limit_reached\"," + Credits + "}", "false", QuotaStatus.Available)]
    [InlineData("{\"credits\":{\"hasCredits\":false,\"unlimited\":true}}", "false", QuotaStatus.Available)]
    [InlineData("{\"rateLimitReachedType\":\"rate_limit_reached\"," + NoCredits + "}", "null", QuotaStatus.Exhausted)]
    [InlineData("{" + NoCredits + "}", "false", QuotaStatus.Exhausted)]
    [InlineData("{" + Full + "," + NoCredits + "}", "true", QuotaStatus.Available)]
    [InlineData("{" + Full + "," + NoCredits + "}", "null", QuotaStatus.Exhausted)]
    [InlineData("{" + Full + ",\"credits\":null}", "null", QuotaStatus.Unknown)]
    [InlineData("{\"primary\":{\"usedPercent\":99}}", "null", QuotaStatus.Available)]
    public void Status_table(string snapshot, string allowed, QuotaStatus expected) => Assert.Equal(expected, Parse(snapshot, allowed).Status);

    [Fact]
    public void Available_again_when_the_last_full_window_resets()
    {
        var quota = Parse("""{"primary":{"usedPercent":100,"resetsAt":100},"secondary":{"usedPercent":100,"resetsAt":900}}""", "false");
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(900), quota.AvailableAt);
        Assert.Null(Parse("""{"primary":{"usedPercent":100,"resetsAt":100},"secondary":{"usedPercent":100}}""", "false").AvailableAt);
    }

    [Fact]
    public void Codex_bucket_wins_and_unknown_fields_are_ignored()
    {
        var quota = Parse(JsonNode.Parse("""
            {"rateLimits":{"primary":{"usedPercent":1}},"moi":{"x":[1]},
             "rateLimitsByLimitId":{"image_gen":{"primary":{"usedPercent":2}},"codex":{"planType":"goi-moi","primary":{"usedPercent":55,"la":true}}}}
            """)!);
        Assert.Equal(55, quota.Primary!.UsedPercent);
        Assert.Equal("goi-moi", quota.PlanType);
    }

    [Fact]
    public void Unexpected_shape_is_unknown() => Assert.Equal(QuotaStatus.Unknown, Parse(JsonNode.Parse("""{"other":1}""")!).Status);
}
