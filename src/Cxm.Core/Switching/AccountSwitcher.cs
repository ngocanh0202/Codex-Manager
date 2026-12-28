using Cxm.Core.Codex;
using Cxm.Core.Storage;

namespace Cxm.Core.Switching;

/// <summary>UnsupportedLogin: Codex uses an API key or something else that is not a ChatGPT login.</summary>
public enum SwitchResult { Switched, AlreadyActive, UnsavedLogin, NeedsLogin, UnsupportedLogin }

/// <summary>Swaps the login Codex uses. Codex's own auth.json is always treated as the newest copy of whoever it belongs to.</summary>
public sealed class AccountSwitcher(CxmPaths paths, StateStore state, AccountStore accounts, CxmLock locks)
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(75); // longer than one quota read

    /// <summary>Lets tests stop the switch after each step.</summary>
    internal Action<string>? Checkpoint { get; set; }

    public async Task<SwitchResult> SwitchAsync(string target, CancellationToken ct)
    {
        CredentialStorage.RequireFile(paths);
        using var switching = await locks.AcquireAsync(CxmLock.Switch, LockTimeout, ct).ConfigureAwait(false);
        if (!state.Load().Accounts.Contains(target)) throw new CxmException($"Không có tài khoản tên '{target}'.");
        using var held = await HoldAccountsAsync(target, ct).ConfigureAwait(false);

        if (!Reconcile()) return UnknownLogin();
        Checkpoint?.Invoke("old-saved");
        if (state.Load().ActiveAccount == target && File.Exists(paths.CodexAuth)) return SwitchResult.AlreadyActive;
        if (accounts.Identity(target) is null) return SwitchResult.NeedsLogin;

        Directory.CreateDirectory(paths.CodexHome);
        AtomicFile.Copy(paths.AccountAuth(target), paths.CodexAuth);
        Checkpoint?.Invoke("login-replaced");
        state.Update(current => current with { ActiveAccount = target });
        Checkpoint?.Invoke("state-saved");
        return SwitchResult.Switched;
    }

    /// <summary>Says what SwitchAsync would do, without changing anything.</summary>
    public Task<SwitchResult> CheckAsync(string target, CancellationToken ct) => Task.Run(() =>
    {
        CredentialStorage.RequireFile(paths);
        var current = state.Load();
        if (!current.Accounts.Contains(target)) throw new CxmException($"Không có tài khoản tên '{target}'.");
        if (File.Exists(paths.CodexAuth))
        {
            if (CurrentAccount() is not { } owner) return UnknownLogin();
            if (owner == target) return SwitchResult.AlreadyActive;
        }
        return accounts.Identity(target) is null ? SwitchResult.NeedsLogin : SwitchResult.Switched;
    }, ct);

    /// <summary>The saved account Codex is logged in with now, whatever the state file says.</summary>
    public string? CurrentAccount() => AuthIdentity.TryRead(paths.CodexAuth) is { } identity ? accounts.FindByIdentity(identity) : null;

    public AuthIdentity? Identity(string account) => accounts.Identity(account);

    /// <summary>What an account is called now; it may have been renamed.</summary>
    public string? NameOf(AuthIdentity identity) => accounts.FindByIdentity(identity);

    /// <summary>Why the login Codex has now must not be replaced, when it belongs to no saved account.</summary>
    public SwitchResult UnknownLogin() => AuthIdentity.TryRead(paths.CodexAuth) is null ? SwitchResult.UnsupportedLogin : SwitchResult.UnsavedLogin;

    /// <summary>Repairs the state after a crash or after a login made outside this tool. False when that login was never saved here.</summary>
    public async Task<bool> RecoverAsync(CancellationToken ct)
    {
        using var switching = await locks.AcquireAsync(CxmLock.Switch, LockTimeout, ct).ConfigureAwait(false);
        using var held = await HoldAccountsAsync(null, ct).ConfigureAwait(false);
        if (!File.Exists(paths.CodexAuth) && state.Load().ActiveAccount is { } active && accounts.Identity(active) is not null)
        {
            Directory.CreateDirectory(paths.CodexHome);
            AtomicFile.Copy(paths.AccountAuth(active), paths.CodexAuth);
            return true;
        }
        return Reconcile();
    }

    /// <summary>Saves Codex's current login to its account. False when it belongs to nobody we know.</summary>
    private bool Reconcile()
    {
        if (!File.Exists(paths.CodexAuth)) return true;
        if (AuthIdentity.TryRead(paths.CodexAuth) is not { } identity || accounts.FindByIdentity(identity) is not { } owner) return false;
        AtomicFile.Copy(paths.CodexAuth, paths.AccountAuth(owner));
        if (state.Load().ActiveAccount != owner) state.Update(current => current with { ActiveAccount = owner });
        return true;
    }

    private async Task<IDisposable> HoldAccountsAsync(string? target, CancellationToken ct)
    {
        var owner = CurrentAccount();
        var held = new Held();
        try
        {
            // Always in the same order, so two switches can never wait for each other.
            foreach (var name in new[] { state.Load().ActiveAccount, owner, target }.OfType<string>().Distinct().Order(StringComparer.OrdinalIgnoreCase))
                held.Add(await locks.AcquireAsync(CxmLock.ForAccount(name), LockTimeout, ct).ConfigureAwait(false));
            return held;
        }
        catch { held.Dispose(); throw; }
    }

    private sealed class Held : List<IDisposable>, IDisposable
    {
        public void Dispose() => ForEach(item => item.Dispose());
    }
}
