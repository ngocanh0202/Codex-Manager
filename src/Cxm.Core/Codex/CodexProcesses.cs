using System.ComponentModel;
using System.Diagnostics;

namespace Cxm.Core.Codex;

public interface ICodexProcesses
{
    /// <summary>Codex processes outside the given process tree. They keep their old account until restarted.</summary>
    int CountOthers(int? ownRootPid);
}

public sealed class CodexProcesses(string processName = "codex") : ICodexProcesses
{
    public int CountOthers(int? ownRootPid)
    {
        var parents = new Dictionary<int, int>();
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try { parents[process.Id] = ParentProcess.IdOf(process); }
                catch (Exception error) when (error is Win32Exception or InvalidOperationException) { }
            }
        }
        var count = 0;
        foreach (var process in Process.GetProcessesByName(processName))
            using (process)
                if (!BelongsTo(process.Id, ownRootPid)) count++;
        return count;

        bool BelongsTo(int pid, int? root)
        {
            for (var depth = 0; root is not null && depth < 32; depth++)
            {
                if (pid == root) return true;
                if (!parents.TryGetValue(pid, out pid)) return false;
            }
            return false;
        }
    }
}
