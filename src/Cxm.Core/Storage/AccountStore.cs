using System.Text.RegularExpressions;

namespace Cxm.Core.Storage;

public sealed partial class AccountStore(CxmPaths paths, StateStore state)
{
    private static readonly HashSet<string> Commands = new(StringComparer.OrdinalIgnoreCase) { "add", "list", "use", "remove", "web", "help" };

    [GeneratedRegex(@"\A[A-Za-z0-9_-]{1,32}\z")]
    private static partial Regex NamePattern();

    public static bool IsValidName(string name) => NamePattern().IsMatch(name) && !Commands.Contains(name);

    public AuthIdentity? Identity(string name) => AuthIdentity.TryRead(paths.AccountAuth(name));

    public string? FindByIdentity(AuthIdentity identity) => state.Load().Accounts.FirstOrDefault(name => identity.SameAs(Identity(name)));

    /// <summary>Throws a message for the user when the name cannot be used for a new account.</summary>
    /// <param name="replaced">The account that gets this name, when it is renamed.</param>
    public void CheckNewName(string name, string? replaced = null)
    {
        if (!IsValidName(name))
            throw new CxmException("Tên chỉ gồm chữ không dấu, số, '-' và '_', tối đa 32 ký tự, và không trùng với một lệnh của cxm.");
        if (state.Load().Accounts.Where(account => account != replaced).Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new CxmException($"Đã có tài khoản tên '{name}'.");
    }

    public void Import(string name, string authFile)
    {
        CheckNewName(name);
        var identity = AuthIdentity.TryRead(authFile)
            ?? throw new CxmException("Không đọc được đăng nhập. Chỉ hỗ trợ tài khoản đăng nhập bằng ChatGPT.");
        if (FindByIdentity(identity) is { } existing)
            throw new CxmException($"Tài khoản OpenAI này đã được lưu với tên '{existing}'.");
        state.Update(current => current); // a missing state file is rebuilt from folders, so write it before adding one
        PrepareHome(paths.AccountHome(name));
        AtomicFile.Copy(authFile, paths.AccountAuth(name));
        state.Update(current => current with { Accounts = [.. current.Accounts, name] });
    }

    public void Rename(string name, string newName)
    {
        if (!state.Load().Accounts.Contains(name)) throw new CxmException($"Không có tài khoản tên '{name}'.");
        CheckNewName(newName, name);
        // Windows sees "Acc" and "acc" as one folder, so there is nothing to move then.
        var sameFolder = string.Equals(name, newName, StringComparison.OrdinalIgnoreCase);
        // The login is copied before the old one goes, so stopping at any point never loses it.
        if (!sameFolder)
        {
            PrepareHome(paths.AccountHome(newName));
            if (File.Exists(paths.AccountAuth(name))) AtomicFile.Copy(paths.AccountAuth(name), paths.AccountAuth(newName));
        }
        state.Update(current => current.WithRenamed(name, newName));
        if (sameFolder) return;
        try { Directory.Delete(paths.AccountHome(name), recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* no longer used */ }
    }

    public void Remove(string name)
    {
        var current = state.Load();
        if (current.ActiveAccount == name) throw new CxmException("Không thể xóa tài khoản đang dùng. Hãy chuyển sang tài khoản khác trước.");
        if (!current.Accounts.Contains(name)) throw new CxmException($"Không có tài khoản tên '{name}'.");
        // The login goes first: if that fails, the account must stay visible.
        for (var attempt = 1; ; attempt++)
        {
            try { File.Delete(paths.AccountAuth(name)); break; }
            catch (DirectoryNotFoundException) { break; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (attempt == 10) throw new CxmException($"Chưa xóa được {name} vì file đăng nhập đang được dùng. Hãy thử lại sau giây lát.");
                Thread.Sleep(50);
            }
        }
        state.Update(latest => latest.WithModel(name, null) with { Accounts = [.. latest.Accounts.Where(account => account != name)] });
        try { Directory.Delete(paths.AccountHome(name), recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { /* only Codex's logs are left */ }
    }

    /// <summary>Account folders are only used for login and quota reads, never to run Codex interactively.</summary>
    internal static void PrepareHome(string directory)
    {
        Directory.CreateDirectory(directory);
        AtomicFile.WriteText(Path.Combine(directory, "config.toml"), "cli_auth_credentials_store = \"file\"\n");
    }
}
