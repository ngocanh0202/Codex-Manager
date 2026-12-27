using System.ComponentModel;
using System.Runtime.InteropServices;
using static Cxm.Core.Terminal.NativeMethods;

namespace Cxm.Core.Terminal;

/// <summary>Groups a process with everything it starts. All of it ends when this is terminated, disposed, or our process dies.</summary>
public sealed class KillOnCloseJob : IDisposable
{
    private readonly Lock _gate = new();
    private nint _handle;

    public KillOnCloseJob()
    {
        _handle = CreateJobObjectW(0, 0);
        if (_handle == 0) throw new Win32Exception();
        var limits = new ExtendedLimits { Basic = { LimitFlags = JobObjectLimitKillOnJobClose } };
        if (SetInformationJobObject(_handle, JobObjectExtendedLimitInformation, ref limits, Marshal.SizeOf<ExtendedLimits>())) return;
        var error = new Win32Exception();
        Dispose();
        throw error;
    }

    public void Add(nint process)
    {
        if (!AssignProcessToJobObject(_handle, process)) throw new Win32Exception();
    }

    public void Terminate() { lock (_gate) if (_handle != 0) TerminateJobObject(_handle, 1); }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_handle != 0) CloseHandle(_handle);
            _handle = 0;
        }
    }
}
