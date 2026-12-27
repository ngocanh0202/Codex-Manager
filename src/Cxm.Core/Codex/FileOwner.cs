using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace Cxm.Core.Codex;

/// <summary>Codex keeps the file of every open conversation open. Asking Windows who holds it tells our Codex from another one.</summary>
internal static class FileOwner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct UniqueProcess { public int Id; public FILETIME StartTime; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessInfo
    {
        public UniqueProcess Process;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string AppName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string ServiceName;
        public int Type;
        public uint Status, SessionId;
        [MarshalAs(UnmanagedType.Bool)] public bool Restartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint session, int flags, StringBuilder key);
    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(uint session, uint fileCount, string[] files, uint processCount, nint processes, uint serviceCount, nint services);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(uint session, out uint needed, ref uint count, [In, Out] ProcessInfo[] processes, out uint rebootReasons);
    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint session);

    /// <summary>True when the process, or one it started, has the file open; false when only another program of the same name has; otherwise null.</summary>
    public static bool? IsHeldBy(string file, int processId)
    {
        var holders = Holders(file);
        if (holders.Any(holder => ParentProcess.BelongsTo(holder, processId))) return true;
        return NameOf(processId) is { } name && holders.Any(holder => NameOf(holder) == name) ? false : null;
    }

    private static IReadOnlyList<int> Holders(string file)
    {
        if (RmStartSession(out var session, 0, new StringBuilder(33)) != 0) return [];
        try
        {
            if (RmRegisterResources(session, 1, [file], 0, 0, 0, 0) != 0) return [];
            var processes = new ProcessInfo[32];
            var count = (uint)processes.Length;
            return RmGetList(session, out _, ref count, processes, out _) == 0 ? [.. processes.Take((int)count).Select(process => process.Process.Id)] : [];
        }
        finally { RmEndSession(session); }
    }

    private static string? NameOf(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.ProcessName;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { return null; }
    }
}
