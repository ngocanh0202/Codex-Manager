using System.Threading.Channels;
using Cxm.Core.Codex;
using Cxm.Core.Quota;
using Cxm.Core.Storage;
using Cxm.Core.Switching;

namespace Cxm.Core.Sessions;

public abstract record RunnerNotice
{
    /// <param name="ReplacedModel">The wanted model when the new account cannot use it.</param>
    /// <param name="NewModel">Null when the session keeps its model.</param>
    /// <param name="OtherCodexCount">Codex processes elsewhere that keep the old account until restarted.</param>
    public sealed record Switched(string? From, string To, string? ReplacedModel, string? NewModel, int OtherCodexCount) : RunnerNotice;
    /// <param name="SomeUnknown">Some accounts could not be checked, so "all" would not be certain.</param>
    public sealed record AllExhausted(string? Account, DateTimeOffset? At, bool SomeUnknown = false) : RunnerNotice;
    public sealed record ModelReplaced(string Account, string OldModel, string NewModel) : RunnerNotice;
    public sealed record Blocked(SwitchResult Reason) : RunnerNotice;
    public sealed record ManualResumeNeeded(string? SessionId) : RunnerNotice;
    public sealed record Failed(string Message) : RunnerNotice;
}

/// <summary>Keeps one Codex session open and moves it to the next account when quota runs out.</summary>
public sealed class SessionRunner
{
    private sealed record Request(string? Target, TaskCompletionSource<SwitchResult>? Answer);
    /// <param name="Same">Opens the session again as it was, if the switch fails.</param>
    private sealed record Plan(string Target, IReadOnlyList<string> Arguments, IReadOnlyList<string> Same, string? ReplacedModel, string? NewModel);

    private readonly CxmPaths _paths;
    private readonly StateStore _state;
    private readonly CodexLocator _locator;
    private readonly IQuotaService _quota;
    private readonly AccountSelector _selector;
    private readonly AccountSwitcher _switcher;
    private readonly ICodexProcesses _processes;
    private readonly Func<ICodexHost> _createHost;
    private readonly TimeSpan? _watchInterval;
    private readonly SessionCatalog _sessions;
    private int _running;
    private bool _open;
    private volatile ChannelWriter<Request>? _requests;

    internal SessionRunner(CxmPaths paths, StateStore state, CodexLocator locator, IQuotaService quota, AccountSelector selector,
        AccountSwitcher switcher, ICodexProcesses processes, Func<ICodexHost> createHost, TimeSpan? watchInterval, SessionCatalog sessions)
    {
        (_paths, _state, _locator, _quota, _sessions) = (paths, state, locator, quota, sessions);
        (_selector, _switcher, _processes, _createHost, _watchInterval) = (selector, switcher, processes, createHost, watchInterval);
    }

    /// <summary>Events may be raised on any thread.</summary>
    public event Action<RunnerNotice>? Notice;

    /// <summary>A new Codex is about to start. Handlers finish before it does, so no output is lost.</summary>
    public event Func<ICodexHost, Task>? HostChanged;

    internal event Action<string, QuotaSnapshot>? QuotaRead;

    /// <summary>True while Codex itself is on the screen; false while it is being reopened.</summary>
    public bool CodexOpen { get => Volatile.Read(ref _open); private set => Volatile.Write(ref _open, value); }

    public bool IsRunning => Volatile.Read(ref _running) == 1;

    /// <summary>Runs until the user leaves Codex; returns its exit code.</summary>
    public async Task<int> RunAsync(string projectDirectory, IReadOnlyList<string> arguments, CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1) throw new CxmException("Đang có một phiên Codex mở trong cửa sổ này.");
        // From here on switches go through this session, so the login cannot change between reading it and starting Codex.
        var requests = Channel.CreateUnbounded<Request>();
        _requests = requests.Writer;
        try
        {
            await PrepareAccountAsync(ct).ConfigureAwait(false);
            // The daemon keeps the account it started with, so our sessions never use it.
            IReadOnlyList<string> next = [.. arguments.Where(argument => argument != "--no-daemon")];
            if (ResumeArguments.IsInteractive(next) && !ResumeArguments.ChoosesModel(next)
                && _switcher.CurrentAccount() is { } first && await StartModelAsync(first, KnownSession(next), ct).ConfigureAwait(false) is { } model) next = ResumeArguments.WithModel(next, model);
            var lastModels = new Dictionary<string, string>(); // what each account used in this session
            while (true)
            {
                var (exitCode, reopen) = await RunOnceAsync(projectDirectory, next, lastModels, requests, ct).ConfigureAwait(false);
                if (reopen is null) return exitCode;
                next = reopen;
            }
        }
        finally
        {
            _requests = null;
            requests.Writer.TryComplete();
            while (requests.Reader.TryRead(out var left)) left.Answer?.TrySetCanceled(CancellationToken.None);
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>Switches now. If Codex is open here it is closed and its session reopened with the new account.</summary>
    public async Task<SwitchResult> SwitchToAsync(string account, CancellationToken ct)
    {
        var answer = new TaskCompletionSource<SwitchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (_requests is { } requests && requests.TryWrite(new Request(account, answer)))
        {
            try { return await answer.Task.WaitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* the session ended first */ }
        }
        return await _switcher.SwitchAsync(account, ct).ConfigureAwait(false);
    }

    private async Task PrepareAccountAsync(CancellationToken ct)
    {
        if (_state.Load().Accounts.Count == 0) return;
        // The user may have logged in outside this tool since the last session.
        if (!await _switcher.RecoverAsync(ct).ConfigureAwait(false))
        {
            Notice?.Invoke(new RunnerNotice.Blocked(_switcher.UnknownLogin()));
            return;
        }
        var state = _state.Load();
        if (state.ActiveAccount is { } active && (await ReadQuotaAsync(active, ct).ConfigureAwait(false)).Status is QuotaStatus.Available or QuotaStatus.Unknown) return;
        var selection = await _selector.NextAsync(state.ActiveAccount, ct).ConfigureAwait(false);
        if (selection.Account is null)
        {
            Notice?.Invoke(new RunnerNotice.AllExhausted(selection.EarliestAccount, selection.EarliestAt, selection.SomeUnknown));
            return;
        }
        var result = await _switcher.SwitchAsync(selection.Account, ct).ConfigureAwait(false);
        Notice?.Invoke(result is SwitchResult.Switched or SwitchResult.AlreadyActive
            ? new RunnerNotice.Switched(state.ActiveAccount, selection.Account, null, null, _processes.CountOthers(null))
            : new RunnerNotice.Blocked(result));
    }

    private async Task<(int ExitCode, IReadOnlyList<string>? Reopen)> RunOnceAsync(string project, IReadOnlyList<string> arguments,
        Dictionary<string, string> lastModels, Channel<Request> requests, CancellationToken ct)
    {
        var codex = await _locator.RequireAsync(ct).ConfigureAwait(false);
        // Clicks made during the last switch still count; what the previous Codex reported does not.
        for (var count = requests.Reader.Count; count > 0 && requests.Reader.TryRead(out var waiting); count--)
            if (waiting.Answer is not null) requests.Writer.TryWrite(waiting);
        ICodexHost? started = null;
        var account = _switcher.CurrentAccount();
        var identity = account is null ? null : _switcher.Identity(account);
        var limitSeen = false;
        await using var watcher = new SessionWatcher(_paths.CodexSessions, SessionDirectory(project, arguments), KnownSession(arguments), _watchInterval, PicksSession(arguments),
            file => started?.ProcessId is { } id ? FileOwner.IsHeldBy(file, id) : null);
        watcher.LimitSuspected += () => limitSeen = true;
        watcher.TurnEnded += () => // same thread as LimitSuspected, which comes first
        {
            if (limitSeen) requests.Writer.TryWrite(new Request(null, null));
            limitSeen = false;
        };
        await watcher.StartAsync(ct).ConfigureAwait(false);

        await using var host = _createHost();
        if (HostChanged is { } changed)
            foreach (var handler in changed.GetInvocationList().Cast<Func<ICodexHost, Task>>()) await handler(host).ConfigureAwait(false);
        await host.StartAsync(new CodexLaunch(codex.Executable, ResumeArguments.IsInteractive(arguments) ? InsertNoDaemon(arguments) : arguments, project, HomeVariable()), ct).ConfigureAwait(false);
        started = host;
        CodexOpen = true;
        var exit = host.WaitForExitAsync(CancellationToken.None);
        Request? request = null;
        try
        {
            while (true)
            {
                var pending = requests.Reader.WaitToReadAsync(ct).AsTask();
                await Task.WhenAny(exit, pending).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                if (exit.IsCompleted) return (await exit.ConfigureAwait(false), null);
                if (!requests.Reader.TryRead(out request)) continue;
                try
                {
                    if (identity is not null) account = _switcher.NameOf(identity) ?? account; // renamed meanwhile
                    var plan = await PlanAsync(request, account, arguments, lastModels, watcher, ct).ConfigureAwait(false);
                    if (plan is null || (exit.IsCompleted && request.Answer is null)) continue;
                    var others = _processes.CountOthers(host.ProcessId);
                    await host.StopAsync(ct).ConfigureAwait(false);
                    CodexOpen = false;
                    return (0, await ApplyAsync(plan, request, account, others).ConfigureAwait(false));
                }
                catch (CxmException error)
                {
                    Notice?.Invoke(new RunnerNotice.Failed(error.Message));
                    request.Answer?.TrySetException(error);
                }
            }
        }
        finally
        {
            CodexOpen = false;
            request?.Answer?.TrySetCanceled(CancellationToken.None);
        }
    }

    /// <summary>Checks everything that could go wrong while Codex is still open. Null means: leave it running.</summary>
    private async Task<Plan?> PlanAsync(Request request, string? account, IReadOnlyList<string> arguments,
        Dictionary<string, string> lastModels, SessionWatcher watcher, CancellationToken ct)
    {
        var target = request.Target ?? await ChooseAsync(account, ct).ConfigureAwait(false);
        if (target is null) return null;
        var check = await _switcher.CheckAsync(target, ct).ConfigureAwait(false);
        if (check is SwitchResult.UnsavedLogin or SwitchResult.UnsupportedLogin or SwitchResult.NeedsLogin || (check == SwitchResult.AlreadyActive && target == account))
        {
            if (request.Answer is null) Notice?.Invoke(new RunnerNotice.Blocked(check));
            request.Answer?.TrySetResult(check);
            return null;
        }
        // Without any session yet there is nothing to resume: open a fresh one with the same options.
        var resume = watcher.SessionId is null && !watcher.SeveralSessions && !PicksSession(arguments)
            ? ResumeArguments.Build(arguments, "none")?.Skip(2).ToList()
            : ResumeArguments.Build(arguments, watcher.SessionId);
        if (resume is null)
        {
            Notice?.Invoke(new RunnerNotice.ManualResumeNeeded(watcher.SessionId));
            request.Answer?.TrySetException(new CxmException("Không thể mở lại phiên này một cách an toàn. Hãy thoát Codex trước rồi chuyển tài khoản."));
            return null;
        }
        var current = watcher.Model ?? ResumeArguments.Model(resume);
        if (account is not null && current is not null) lastModels[account] = current;
        if ((ChosenModel(target) ?? lastModels.GetValueOrDefault(target) ?? current) is not { } wanted) return new Plan(target, resume, resume, null, null);
        if (await _quota.ReadModelsAsync(target, ct).ConfigureAwait(false) is { Count: > 0 } models && !models.Contains(wanted))
            return new Plan(target, ResumeArguments.WithModel(resume, models[0]), resume, wanted, models[0]);
        return wanted == current && ResumeArguments.Model(resume) is null
            ? new Plan(target, resume, resume, null, null)
            : new Plan(target, ResumeArguments.WithModel(resume, wanted), resume, null, wanted == current ? null : wanted);
    }

    /// <summary>The model to open a session with, or null for Codex's own setting or the one an old session already has.</summary>
    private async Task<string?> StartModelAsync(string account, string? oldSession, CancellationToken ct)
    {
        var chosen = ChosenModel(account);
        // Another account may have made the session, with a model this one cannot use.
        if ((chosen ?? (oldSession is null ? null : _sessions.LastModel(oldSession))) is not { } wanted) return null;
        if (await _quota.ReadModelsAsync(account, ct).ConfigureAwait(false) is not { Count: > 0 } models || models.Contains(wanted)) return chosen;
        Notice?.Invoke(new RunnerNotice.ModelReplaced(account, wanted, models[0]));
        return models[0];
    }

    private string? ChosenModel(string account) => _state.Load().Models?.GetValueOrDefault(account);

    private async Task<string?> ChooseAsync(string? account, CancellationToken ct)
    {
        if (account is null || (await ReadQuotaAsync(account, ct).ConfigureAwait(false)).Status != QuotaStatus.Exhausted) return null;
        // Another window may already have switched; then only this session has to follow.
        if (_state.Load().ActiveAccount is { } active && active != account
            && (await ReadQuotaAsync(active, ct).ConfigureAwait(false)).Status == QuotaStatus.Available) return active;
        var selection = await _selector.NextAsync(account, ct).ConfigureAwait(false);
        if (selection.Account is null) Notice?.Invoke(new RunnerNotice.AllExhausted(selection.EarliestAccount, selection.EarliestAt, selection.SomeUnknown));
        return selection.Account;
    }

    /// <summary>Codex is closed here, so this always returns arguments that open the session again, whatever happens.</summary>
    private async Task<IReadOnlyList<string>> ApplyAsync(Plan plan, Request request, string? account, int others)
    {
        try
        {
            var result = await _switcher.SwitchAsync(plan.Target, CancellationToken.None).ConfigureAwait(false);
            if (result is SwitchResult.Switched or SwitchResult.AlreadyActive)
            {
                Notice?.Invoke(new RunnerNotice.Switched(account, plan.Target, plan.ReplacedModel, plan.NewModel, others));
                request.Answer?.TrySetResult(SwitchResult.Switched);
                return plan.Arguments;
            }
            Notice?.Invoke(new RunnerNotice.Blocked(result));
            request.Answer?.TrySetResult(result);
        }
        catch (Exception error) when (error is CxmException or IOException or UnauthorizedAccessException)
        {
            var message = error is CxmException ? error.Message : "Không ghi được đăng nhập mới. Tài khoản cũ được giữ nguyên.";
            Notice?.Invoke(new RunnerNotice.Failed(message));
            request.Answer?.TrySetException(new CxmException(message));
        }
        return plan.Same;
    }

    private async Task<QuotaSnapshot> ReadQuotaAsync(string account, CancellationToken ct)
    {
        var snapshot = await _quota.ReadAsync(account, ct).ConfigureAwait(false);
        QuotaRead?.Invoke(account, snapshot);
        return snapshot;
    }

    // Before "--", because everything after it is the prompt.
    private static List<string> InsertNoDaemon(IReadOnlyList<string> arguments)
    {
        var result = arguments.ToList();
        var end = result.IndexOf("--");
        result.Insert(end < 0 ? result.Count : end, "--no-daemon");
        return result;
    }

    private Dictionary<string, string>? HomeVariable()
    {
        var usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");
        return string.Equals(usual, _paths.CodexHome, StringComparison.OrdinalIgnoreCase) ? null : new() { ["CODEX_HOME"] = _paths.CodexHome };
    }

    private static string? KnownSession(IReadOnlyList<string> arguments) =>
        arguments is ["resume", var id, ..] && Guid.TryParse(id, out _) ? id : null;

    /// <summary>The user chooses an old session inside Codex, so its id is unknown until that session grows.</summary>
    private static bool PicksSession(IReadOnlyList<string> arguments) => arguments.Contains("resume") && KnownSession(arguments) is null;

    /// <summary>Null when sessions of every folder are offered.</summary>
    private static string? SessionDirectory(string project, IReadOnlyList<string> arguments)
    {
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] is "-C" or "--cd" && i + 1 < arguments.Count) return Path.GetFullPath(arguments[i + 1], project);
            if (arguments[i].StartsWith("--cd=", StringComparison.Ordinal)) return Path.GetFullPath(arguments[i][5..], project);
        }
        return PicksSession(arguments) && arguments.Contains("--all") ? null : project;
    }
}
