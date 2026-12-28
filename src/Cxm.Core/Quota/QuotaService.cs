using System.ComponentModel;
using System.Text.Json;
using Cxm.Core.Codex;
using Cxm.Core.Storage;

namespace Cxm.Core.Quota;

public sealed class QuotaService(CxmPaths paths, StateStore state, AccountStore accounts, CxmLock locks, CodexLocator locator, TimeSpan? timeout = null)
    : IQuotaService
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(20);

    public async Task<QuotaSnapshot> ReadAsync(string account, CancellationToken ct)
    {
        if (accounts.Identity(account) is null) return QuotaSnapshot.Without(QuotaStatus.NeedsLogin);
        try
        {
            var result = await AskAsync(account, "account/rateLimits/read", null, ct).ConfigureAwait(false);
            return QuotaParser.Parse(result, DateTimeOffset.Now);
        }
        catch (AppServerException error) when (IsLoginProblem(error.Message)) { return QuotaSnapshot.Without(QuotaStatus.NeedsLogin); }
        catch (Exception error) when (IsTemporary(error, ct)) { return QuotaSnapshot.Without(QuotaStatus.Unknown); }
    }

    public async Task<IReadOnlyList<string>?> ReadModelsAsync(string account, CancellationToken ct)
    {
        try
        {
            var result = await AskAsync(account, "model/list", new { }, ct).ConfigureAwait(false);
            return [.. result.GetProperty("data").EnumerateArray()
                .OrderByDescending(model => model.TryGetProperty("isDefault", out var isDefault) && isDefault.ValueKind == JsonValueKind.True)
                .Select(model => model.GetProperty("model").GetString()!)];
        }
        catch (Exception error) when (IsTemporary(error, ct) || error is KeyNotFoundException or InvalidOperationException) { return null; }
    }

    private async Task<JsonElement> AskAsync(string account, string method, object? parameters, CancellationToken ct)
    {
        var codex = await locator.RequireAsync(ct).ConfigureAwait(false);
        // Codex may refresh the token while it runs, so nothing else may move this login meanwhile.
        using var held = await locks.AcquireAsync(CxmLock.ForAccount(account), _timeout * 3, ct).ConfigureAwait(false);
        if (accounts.Identity(account) is null) throw new CxmException($"Không có tài khoản tên '{account}'."); // renamed or removed while waiting
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_timeout);
        using var server = await AppServerClient.StartAsync(codex.Executable, HomeOf(account), limit.Token).ConfigureAwait(false);
        return await server.CallAsync(method, parameters, limit.Token).ConfigureAwait(false);
    }

    // The newest token of the active account is the one Codex itself uses.
    private string HomeOf(string account) =>
        state.Load().ActiveAccount == account && accounts.Identity(account)?.SameAs(AuthIdentity.TryRead(paths.CodexAuth)) == true
            ? paths.CodexHome : paths.AccountHome(account);

    private static bool IsLoginProblem(string message) =>
        message.Contains("authentication required", StringComparison.OrdinalIgnoreCase) || message.Contains("401 Unauthorized", StringComparison.OrdinalIgnoreCase);

    private static bool IsTemporary(Exception error, CancellationToken ct) =>
        error is AppServerException or IOException or Win32Exception or CxmException || error is OperationCanceledException && !ct.IsCancellationRequested;
}
