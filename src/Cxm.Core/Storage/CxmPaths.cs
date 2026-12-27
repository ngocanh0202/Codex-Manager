using System.Security.AccessControl;
using System.Security.Principal;

namespace Cxm.Core.Storage;

public sealed record CxmPaths(string CxmHome, string CodexHome)
{
    public string StateFile => Path.Combine(CxmHome, "state.json");
    public string LocksDirectory => Path.Combine(CxmHome, "locks");
    public string AccountsDirectory => Path.Combine(CxmHome, "accounts");
    public string TempDirectory => Path.Combine(CxmHome, "tmp");
    public string CodexAuth => Path.Combine(CodexHome, "auth.json");
    public string CodexConfig => Path.Combine(CodexHome, "config.toml");
    public string CodexSessions => Path.Combine(CodexHome, "sessions");
    public string AccountHome(string name) => Path.Combine(AccountsDirectory, name);
    public string AccountAuth(string name) => Path.Combine(AccountHome(name), "auth.json");

    public static CxmPaths FromEnvironment()
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return new CxmPaths(Get("CXM_HOME", ".cxm"), Get("CODEX_HOME", ".codex"));

        string Get(string variable, string folder) =>
            Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value ? Path.GetFullPath(value) : Path.Combine(user, folder);
    }

    /// <summary>Creates ~/.cxm so that only the current user and SYSTEM can open it.</summary>
    public void EnsureHome()
    {
        var home = new DirectoryInfo(CxmHome);
        if (home.Exists) return;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { WindowsIdentity.GetCurrent().User!, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null) })
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        home.Create(security);
    }
}
