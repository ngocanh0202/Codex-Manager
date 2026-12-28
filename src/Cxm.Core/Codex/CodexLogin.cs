using System.Text.RegularExpressions;
using Cxm.Core.Storage;

namespace Cxm.Core.Codex;

/// <summary>Adds accounts through Codex's own login page. This app never sees the password.</summary>
public sealed class CodexLogin(CxmPaths paths, AccountStore accounts, StateStore state, CxmLock locks, CodexLocator locator)
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(30);

    public async Task AddAsync(string name, CancellationToken ct)
    {
        accounts.CheckNewName(name);
        await LoginAsync(async authFile =>
        {
            using (await locks.AcquireAsync(CxmLock.Switch, LockTimeout, ct).ConfigureAwait(false))
                accounts.Import(name, authFile);
        }, ct).ConfigureAwait(false);
    }

    public async Task AddCurrentAsync(string name, CancellationToken ct)
    {
        CredentialStorage.RequireFile(paths);
        using (await locks.AcquireAsync(CxmLock.Switch, LockTimeout, ct).ConfigureAwait(false))
        {
            accounts.Import(name, paths.CodexAuth);
            state.Update(current => current with { ActiveAccount = name });
        }
    }

    public async Task ReLoginAsync(string name, CancellationToken ct)
    {
        var expected = accounts.Identity(name) ?? throw new CxmException($"Không có tài khoản tên '{name}'.");
        await LoginAsync(async authFile =>
        {
            if (!expected.SameAs(AuthIdentity.TryRead(authFile)))
                throw new CxmException($"Bạn vừa đăng nhập một tài khoản OpenAI khác với '{name}'. Đăng nhập cũ được giữ nguyên.");
            using (await locks.AcquireAsync(CxmLock.Switch, LockTimeout, ct).ConfigureAwait(false))
            {
                // It may have been renamed or removed in another window during the login.
                var saved = accounts.FindByIdentity(expected) ?? throw new CxmException($"Không có tài khoản tên '{name}'.");
                using var held = await locks.AcquireAsync(CxmLock.ForAccount(saved), LockTimeout, ct).ConfigureAwait(false);
                AtomicFile.Copy(authFile, paths.AccountAuth(saved));
                if (expected.SameAs(AuthIdentity.TryRead(paths.CodexAuth))) AtomicFile.Copy(authFile, paths.CodexAuth);
            }
        }, ct).ConfigureAwait(false);
    }

    private async Task LoginAsync(Func<string, Task> save, CancellationToken ct)
    {
        var codex = await locator.RequireAsync(ct).ConfigureAwait(false);
        paths.EnsureHome();
        var id = Guid.NewGuid().ToString("N");
        var home = Path.Combine(paths.TempDirectory, id);
        using var inUse = await locks.AcquireAsync(LockName(id), TimeSpan.Zero, ct).ConfigureAwait(false);
        AccountStore.PrepareHome(home);
        try
        {
            using (var child = ChildProcess.Start(codex.Executable, home, "login"))
            {
                child.Process.OutputDataReceived += static (_, _) => { };
                child.Process.BeginOutputReadLine();
                await child.Process.WaitForExitAsync(ct).ConfigureAwait(false);
                if (child.Process.ExitCode != 0) throw new CxmException("Đăng nhập chưa hoàn tất. Hãy thử lại.");
            }
            await save(Path.Combine(home, "auth.json")).ConfigureAwait(false);
        }
        finally { Directory.Delete(home, recursive: true); }
    }

    private static string LockName(string id) => "login-" + id;

    /// <summary>Deletes logins that were interrupted by a crash. One that is running in another window is left alone.</summary>
    public async Task CleanUpAsync(CancellationToken ct)
    {
        if (Directory.Exists(paths.TempDirectory))
            foreach (var home in Directory.GetDirectories(paths.TempDirectory))
            {
                try
                {
                    using var unused = await locks.AcquireAsync(LockName(Path.GetFileName(home)), TimeSpan.Zero, ct).ConfigureAwait(false);
                    if (Directory.Exists(home)) Directory.Delete(home, recursive: true);
                }
                catch (Exception error) when (error is CxmException or IOException or UnauthorizedAccessException) { /* in use */ }
            }
        if (!Directory.Exists(paths.LocksDirectory)) return;
        foreach (var file in Directory.GetFiles(paths.LocksDirectory, LockName("*.lock")))
        {
            try { File.Delete(file); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* in use */ }
        }
    }
}

internal static partial class CredentialStorage
{
    [GeneratedRegex("""^\s*cli_auth_credentials_store\s*=\s*["'](?<mode>\w+)["']""", RegexOptions.Multiline)]
    private static partial Regex Setting();

    /// <summary>Accounts can only be swapped when Codex keeps its login in auth.json.</summary>
    public static void RequireFile(CxmPaths paths)
    {
        if (!File.Exists(paths.CodexConfig)) return;
        var match = Setting().Match(File.ReadAllText(paths.CodexConfig));
        if (match.Success && match.Groups["mode"].Value != "file")
            throw new CxmException($"Codex đang lưu đăng nhập ngoài file nên không thể chuyển tài khoản. Hãy sửa thành cli_auth_credentials_store = \"file\" trong {paths.CodexConfig}, rồi đăng nhập lại Codex.");
    }
}
