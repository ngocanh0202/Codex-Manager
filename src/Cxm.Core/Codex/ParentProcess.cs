using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Cxm.Core.Codex;

internal static class ParentProcess
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicInformation { public nint ExitStatus, Peb, Affinity, Priority, Pid, ParentPid; }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int infoClass, ref BasicInformation info, int size, out int written);

    public static int IdOf(Process process)
    {
        var info = new BasicInformation();
        var status = NtQueryInformationProcess(process.Handle, 0, ref info, Marshal.SizeOf<BasicInformation>(), out _);
        return status == 0 ? (int)info.ParentPid : -1;
    }

    /// <summary>True when the process is the root or was started by it, directly or not.</summary>
    public static bool BelongsTo(int processId, int root)
    {
        for (var depth = 0; depth < 32 && processId > 0; depth++)
        {
            if (processId == root) return true;
            try
            {
                using var process = Process.GetProcessById(processId);
                processId = IdOf(process);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception) { return false; }
        }
        return false;
    }
}
