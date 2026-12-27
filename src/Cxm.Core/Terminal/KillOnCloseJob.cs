using System.ComponentModel;
using System.Runtime.InteropServices;
using static Cxm.Core.Terminal.NativeMethods;

namespace Cxm.Core.Terminal;

/// <summary>Ends a process when this is terminated, disposed, or our own process dies.</summary>
public sealed class KillOnCloseJob : IDisposable
{
    private readonly Lock _gate = new();
    private nint _handle;

    /// <param name="includeChildren">Also end everything the process starts.</param>
    public KillOnCloseJob(bool includeChildren = true)
    {
        _handle = CreateJobObjectW(0, 0);
        if (_handle == 0) throw new Win32Exception();
        var limits = new ExtendedLimits { Basic = { LimitFlags = JobObjectLimitKillOnJobClose | (includeChildren ? 0 : JobObjectLimitSilentBreakawayOk) } };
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
