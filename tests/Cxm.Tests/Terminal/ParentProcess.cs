using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Cxm.Tests.Terminal;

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
}
