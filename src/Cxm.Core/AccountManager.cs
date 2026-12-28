using System.Collections.Concurrent;
using Cxm.Core.Codex;
using Cxm.Core.Quota;
using Cxm.Core.Sessions;
using Cxm.Core.Storage;
using Cxm.Core.Switching;

namespace Cxm.Core;

/// <param name="Quota">Null until it has been read once.</param>
/// <param name="Model">Null when the account uses Codex's own setting.</param>
public sealed record AccountView(string Name, string? Email, bool IsActive, QuotaSnapshot? Quota, string? Model = null);

/// <summary>The one entry point for account actions, used by every user interface.</summary>
public sealed class AccountManager : IAccounts
{
    private readonly CxmPaths _paths;
    private readonly StateStore _state;
    private readonly AccountStore _accounts;
    private readonly CxmLock _locks;
    private readonly IQuotaService _quota;
    private readonly AccountSwitcher _switcher;
    private readonly CodexLogin _login;
    private readonly SessionRunner _runner;
    private readonly ConcurrentDictionary<string, QuotaSnapshot> _known = new();
    private readonly Lock _gate = new();
    private Task? _refresh;

    internal AccountManager(CxmPaths paths, StateStore state, AccountStore accounts, CxmLock locks, IQuotaService quota,
        AccountSwitcher switcher, CodexLogin login, SessionRunner runner)
    {
        (_paths, _state, _accounts, _locks) = (paths, state, accounts, locks);
        (_quota, _switcher, _login, _runner) = (quota, switcher, login, runner);
        runner.QuotaRead += (account, snapshot) => { _known[account] = snapshot; Changed?.Invoke(); };
        runner.Notice += _ => Changed?.Invoke();
    }

    /// <summary>May be raised on any thread.</summary>
    public event Action? Changed;

    public IReadOnlyList<AccountView> Accounts
    {
        get
        {
            var state = _state.Load();
            return [.. state.Accounts.Select(name =>
                new AccountView(name, _accounts.Identity(name)?.Email, name == state.ActiveAccount, _known.GetValueOrDefault(name), state.Models?.GetValueOrDefault(name)))];
        }
    }

    public async Task InitializeAsync(CancellationToken ct)
    {
        await _login.CleanUpAsync(ct).ConfigureAwait(false);
        await _switcher.RecoverAsync(ct).ConfigureAwait(false);
        Changed?.Invoke();
    }

    /// <summary>True when Codex is logged in with an account that was never saved here.</summary>
    public Task<bool> HasUnsavedLoginAsync() => Task.Run(() =>
        AuthIdentity.TryRead(_paths.CodexAuth) is { } identity && _accounts.FindByIdentity(identity) is null);

    /// <summary>Reads every account's quota. Calls made while a refresh is running share it.</summary>
    public Task RefreshAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_refresh is null or { IsCompleted: true }) _refresh = RefreshAllAsync();
            return _refresh.WaitAsync(ct);
        }
    }

    private async Task RefreshAllAsync()
    {
        await Parallel.ForEachAsync(_state.Load().Accounts, new ParallelOptions { MaxDegreeOfParallelism = 3 },
            async (name, ct) => await RefreshOneAsync(name, ct).ConfigureAwait(false)).ConfigureAwait(false);
    }

    private async Task RefreshOneAsync(string name, CancellationToken ct)
    {
        _known[name] = await _quota.ReadAsync(name, ct).ConfigureAwait(false);
        Changed?.Invoke();
    }

    public async Task AddAsync(string name, bool useCurrent, CancellationToken ct)
    {
        if (useCurrent) await _login.AddCurrentAsync(name, ct).ConfigureAwait(false);
        else
        {
            await _login.AddAsync(name, ct).ConfigureAwait(false);
            // The first account goes straight into use, unless Codex already has a login we would overwrite.
            if (_state.Load().ActiveAccount is null && !File.Exists(_paths.CodexAuth)) await _switcher.SwitchAsync(name, ct).ConfigureAwait(false);
        }
        Changed?.Invoke();
        await RefreshOneAsync(name, ct).ConfigureAwait(false);
    }

    public async Task ReLoginAsync(string name, CancellationToken ct)
    {
        await _login.ReLoginAsync(name, ct).ConfigureAwait(false);
        await RefreshOneAsync(name, ct).ConfigureAwait(false);
    }

    /// <summary>Switches by hand. An open Codex session is reopened with the new account.</summary>
    public async Task<SwitchResult> UseAsync(string name, CancellationToken ct)
    {
        var result = await _runner.SwitchToAsync(name, ct).ConfigureAwait(false);
        Changed?.Invoke();
        return result;
    }

    public Task<IReadOnlyList<string>?> ReadModelsAsync(string name, CancellationToken ct) =>
        _state.Load().Accounts.Contains(name) ? _quota.ReadModelsAsync(name, ct) : throw new CxmException($"Không có tài khoản tên '{name}'.");

    public async Task SetModelAsync(string name, string? model, CancellationToken ct)
    {
        if (model is not null)
        {
            var models = await ReadModelsAsync(name, ct).ConfigureAwait(false) ?? throw new CxmException($"Không đọc được danh sách model của {name}. Hãy thử lại.");
            if (!models.Contains(model)) throw new CxmException($"{name} không dùng được model '{model}'. Chọn một trong: {string.Join(", ", models)}.");
        }
        _state.Update(state => state.WithModel(name, model));
        Changed?.Invoke();
    }

    public async Task RenameAsync(string name, string newName, CancellationToken ct)
    {
        using (await _locks.AcquireAsync(CxmLock.Switch, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false))
        using (await _locks.AcquireAsync(CxmLock.ForAccount(name), TimeSpan.FromSeconds(75), ct).ConfigureAwait(false))
            _accounts.Rename(name, newName);
        if (_known.TryRemove(name, out var quota)) _known[newName] = quota;
        Changed?.Invoke();
        if (quota is null) await RefreshOneAsync(newName, ct).ConfigureAwait(false); // a read under the old name may just have been missed
    }

    public Task MoveAsync(string name, string target, CancellationToken ct) => Task.Run(() =>
    {
        _state.Update(state => state.WithMoved(name, target));
        Changed?.Invoke();
    }, ct);

    public async Task RemoveAsync(string name, CancellationToken ct)
    {
        using (await _locks.AcquireAsync(CxmLock.Switch, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false))
        using (await _locks.AcquireAsync(CxmLock.ForAccount(name), TimeSpan.FromSeconds(75), ct).ConfigureAwait(false))
            _accounts.Remove(name);
        _known.TryRemove(name, out _);
        Changed?.Invoke();
    }
}
