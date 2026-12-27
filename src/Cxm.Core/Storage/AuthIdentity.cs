using System.Buffers.Text;
using System.Text;
using System.Text.Json;

namespace Cxm.Core.Storage;

/// <summary>Who a Codex login belongs to. Holds no tokens.</summary>
public sealed record AuthIdentity(string AccountId, string UserId, string? Email, string? PlanType)
{
    // People in one workspace share the account id, so the user id is needed too.
    public bool SameAs(AuthIdentity? other) => other is not null && AccountId == other.AccountId && UserId == other.UserId;

    public static AuthIdentity? TryRead(string authFile)
    {
        try
        {
            using var stream = new FileStream(authFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var auth = JsonDocument.Parse(stream);
            if (!TryObject(auth.RootElement, "tokens", out var tokens) || Text(tokens, "id_token") is not { } token) return null;
            var parts = token.Split('.');
            if (parts.Length != 3) return null;
            using var claims = JsonDocument.Parse(Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[1])));
            if (!TryObject(claims.RootElement, "https://api.openai.com/auth", out var info)) return null;
            return Text(info, "chatgpt_account_id") is { } account && Text(info, "chatgpt_user_id") is { } user
                ? new AuthIdentity(account, user, Text(claims.RootElement, "email"), Text(info, "chatgpt_plan_type"))
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or FormatException) { return null; }
    }

    private static bool TryObject(JsonElement parent, string name, out JsonElement value)
    {
        value = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;
    }

    private static string? Text(JsonElement parent, string name) =>
        parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
}
