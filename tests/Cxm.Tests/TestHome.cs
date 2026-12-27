using System.Text;
using System.Text.Json;
using Cxm.Core.Storage;

namespace Cxm.Tests;

/// <summary>Temporary ~/.cxm and ~/.codex. Tests never touch the real ones.</summary>
public sealed class TestHome : IDisposable
{
    public string Root { get; } = Path.Combine(Path.GetTempPath(), "cxm-tests", Guid.NewGuid().ToString("N"));
    public CxmPaths Paths { get; }
    public StateStore State { get; }
    public AccountStore Accounts { get; }

    public TestHome()
    {
        Paths = new CxmPaths(Path.Combine(Root, "cxm"), Path.Combine(Root, "codex"));
        Directory.CreateDirectory(Paths.CodexHome);
        State = new StateStore(Paths);
        Accounts = new AccountStore(Paths, State);
    }

    public static string Auth(string user, string account = "acct", string refresh = "refresh", string plan = "plus")
    {
        var claims = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["email"] = $"{user}@example.com",
            ["https://api.openai.com/auth"] = new Dictionary<string, string>
            { ["chatgpt_user_id"] = user, ["chatgpt_account_id"] = account, ["chatgpt_plan_type"] = plan },
        });
        var body = Convert.ToBase64String(Encoding.UTF8.GetBytes(claims)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return JsonSerializer.Serialize(new
        {
            auth_mode = "chatgpt",
            tokens = new { id_token = $"e30.{body}.sig", access_token = "SECRET-ACCESS", refresh_token = $"SECRET-{refresh}", account_id = account },
        });
    }

    public string WriteAuth(string user, string account = "acct", string refresh = "refresh")
    {
        var file = Path.Combine(Root, Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(file, Auth(user, account, refresh));
        return file;
    }

    /// <summary>Saves accounts whose user id equals their name and makes the first one active in Codex.</summary>
    public void AddAccounts(params string[] names)
    {
        foreach (var name in names) Accounts.Import(name, WriteAuth(name));
        File.Copy(Paths.AccountAuth(names[0]), Paths.CodexAuth, true);
        State.Save(State.Load() with { ActiveAccount = names[0] });
    }

    public static string RefreshToken(string authFile) =>
        JsonDocument.Parse(File.ReadAllText(authFile)).RootElement.GetProperty("tokens").GetProperty("refresh_token").GetString()!;

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
