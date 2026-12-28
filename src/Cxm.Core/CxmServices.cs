using Cxm.Core.Codex;
using Cxm.Core.Quota;
using Cxm.Core.Sessions;
using Cxm.Core.Storage;
using Cxm.Core.Switching;

namespace Cxm.Core;

/// <summary>Everything a user interface needs, wired together.</summary>
public sealed record CxmServices(CxmPaths Paths, StateStore State, CodexLocator Locator, AccountManager Manager, SessionRunner Runner, SessionCatalog Sessions)
{
    public static CxmServices Create(CxmPaths paths, CodexLocator locator, Func<ICodexHost> createHost,
        ICodexProcesses? processes = null, TimeSpan? watchInterval = null)
    {
        var state = new StateStore(paths);
        var accounts = new AccountStore(paths, state);
        var locks = new CxmLock(paths);
        var quota = new QuotaService(paths, state, accounts, locks, locator);
        var switcher = new AccountSwitcher(paths, state, accounts, locks);
        var sessions = new SessionCatalog(paths, state, accounts);
        var runner = new SessionRunner(paths, state, locator, quota, new AccountSelector(state, quota), switcher,
            processes ?? new CodexProcesses(), createHost, watchInterval, sessions);
        var manager = new AccountManager(paths, state, accounts, locks, quota, switcher, new CodexLogin(paths, accounts, state, locks, locator), runner);
        return new CxmServices(paths, state, locator, manager, runner, sessions);
    }
}
