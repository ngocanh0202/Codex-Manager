using System.ComponentModel;
using System.Runtime.InteropServices;
using Cxm.Core.Sessions;
using Microsoft.Win32.SafeHandles;
using static Cxm.Core.Terminal.NativeMethods;

namespace Cxm.Core.Terminal;

/// <summary>Runs Codex inside a Windows pseudo console so a UI can render it.</summary>
public sealed class ConPtyHost(int columns, int rows) : ICodexHost
{
    private readonly Lock _gate = new();
    private readonly TaskCompletionSource<int> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Coord _size = ToCoord(columns, rows);
    private nint _console;
    private nint _job;
    private FileStream? _input;
    private bool _started;

    /// <summary>Raw terminal output. Raised on a background thread; the memory is only valid during the call.</summary>
    public event Action<ReadOnlyMemory<byte>>? Output;

    public int? ProcessId { get; private set; }

    public Task StartAsync(CodexLaunch launch, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.Run(() => Start(launch), ct);
    }

    private void Start(CodexLaunch launch)
    {
        lock (_gate)
        {
            if (_started) throw new InvalidOperationException("This host was already started.");
            _started = true;

            Check(CreatePipe(out var inputRead, out var inputWrite, 0, 0));
            Check(CreatePipe(out var outputRead, out var outputWrite, 0, 0));
            using (inputRead)
            using (outputWrite)
                Marshal.ThrowExceptionForHR(CreatePseudoConsole(_size, inputRead, outputWrite, 0, out _console));
            _input = new FileStream(inputWrite, FileAccess.Write, 0);
            var output = new FileStream(outputRead, FileAccess.Read, 0);

            SafeProcessHandle process;
            try
            {
                _job = CreateKillOnCloseJob();
                process = CreateProcess(launch);
            }
            catch
            {
                CloseConsole();
                output.Dispose();
                CloseJob();
                throw;
            }

            var reader = Task.Factory.StartNew(() => ReadOutput(output), TaskCreationOptions.LongRunning);
            _ = CompleteOnExitAsync(process, reader);
        }
    }

    private SafeProcessHandle CreateProcess(CodexLaunch launch)
    {
        nuint listSize = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref listSize);
        var list = Marshal.AllocHGlobal((nint)listSize);
        var initialized = false;
        try
        {
            Check(InitializeProcThreadAttributeList(list, 1, 0, ref listSize));
            initialized = true;
            Check(UpdateProcThreadAttribute(list, 0, ProcThreadAttributePseudoConsole, _console, (nuint)nint.Size, 0, 0));

            // Empty std handles stop the child from inheriting ours when our own output is redirected.
            var startup = new StartupInfoEx { AttributeList = list };
            startup.Info.Size = Marshal.SizeOf<StartupInfoEx>();
            startup.Info.Flags = StartfUseStdHandles;

            var commandLine = (CommandLine.Build(launch.Executable, launch.Arguments) + '\0').ToCharArray();
            Check(CreateProcessW(launch.Executable, commandLine, 0, 0, false,
                CreateSuspended | CreateUnicodeEnvironment | ExtendedStartupInfoPresent,
                CommandLine.EnvironmentBlock(launch.Environment), launch.WorkingDirectory, ref startup, out var info));

            var process = new SafeProcessHandle(info.Process, ownsHandle: true);
            try
            {
                Check(AssignProcessToJobObject(_job, info.Process));
                if (ResumeThread(info.Thread) == uint.MaxValue) throw new Win32Exception();
            }
            catch
            {
                TerminateProcess(info.Process, 1);
                process.Dispose();
                throw;
            }
            finally { CloseHandle(info.Thread); }

            ProcessId = info.ProcessId;
            return process;
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(list);
            Marshal.FreeHGlobal(list);
        }
    }

    private static nint CreateKillOnCloseJob()
    {
        var job = CreateJobObjectW(0, 0);
        if (job == 0) throw new Win32Exception();
        var limits = new ExtendedLimits { Basic = { LimitFlags = JobObjectLimitKillOnJobClose } };
        if (SetInformationJobObject(job, JobObjectExtendedLimitInformation, ref limits, Marshal.SizeOf<ExtendedLimits>())) return job;
        var error = new Win32Exception();
        CloseHandle(job);
        throw error;
    }

    private void ReadOutput(FileStream output)
    {
        using (output)
        {
            var buffer = new byte[16 * 1024];
            try
            {
                int count;
                while ((count = output.Read(buffer)) > 0) Output?.Invoke(buffer.AsMemory(0, count));
            }
            catch (IOException) { /* the pseudo console was closed */ }
        }
    }

    private async Task CompleteOnExitAsync(SafeProcessHandle process, Task reader)
    {
        try
        {
            using (process)
            {
                await WaitAsync(process).ConfigureAwait(false);
                Check(GetExitCodeProcess(process, out var exitCode));
                // Closing the console flushes what is left, so the reader sees the last output before it ends.
                await Task.Run(CloseConsole).ConfigureAwait(false);
                await reader.ConfigureAwait(false);
                lock (_gate) CloseJob();
                _exited.TrySetResult(exitCode);
            }
        }
        catch (Exception error) { _exited.TrySetException(error); }
    }

    private static async Task WaitAsync(SafeProcessHandle process)
    {
        using var handle = new ManualResetEvent(false);
        handle.SafeWaitHandle = new SafeWaitHandle(process.DangerousGetHandle(), ownsHandle: false);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = ThreadPool.RegisterWaitForSingleObject(handle, (_, _) => done.TrySetResult(), null, Timeout.Infinite, true);
        await done.Task.ConfigureAwait(false);
        registration.Unregister(null);
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        var input = _input;
        if (input is null) return;
        try { await input.WriteAsync(data, ct).ConfigureAwait(false); }
        catch (Exception error) when (error is IOException or ObjectDisposedException) { /* Codex just exited */ }
    }

    public void Resize(int columns, int rows)
    {
        lock (_gate)
        {
            _size = ToCoord(columns, rows);
            if (_console != 0) Marshal.ThrowExceptionForHR(ResizePseudoConsole(_console, _size));
        }
    }

    public Task<int> WaitForExitAsync(CancellationToken ct) => _exited.Task.WaitAsync(ct);

    public async Task StopAsync(CancellationToken ct)
    {
        lock (_gate)
        {
            if (ProcessId is null) return;
            if (_job != 0) TerminateJobObject(_job, 1);
        }
        await _exited.Task.WaitAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None).ConfigureAwait(false);

    private void CloseConsole()
    {
        nint console;
        FileStream? input;
        lock (_gate)
        {
            (console, _console) = (_console, 0);
            (input, _input) = (_input, null);
        }
        // Outside the lock: closing may wait for pending output, whose handler may call Resize.
        if (console != 0) ClosePseudoConsole(console);
        input?.Dispose();
    }

    private void CloseJob()
    {
        if (_job == 0) return;
        CloseHandle(_job);
        _job = 0;
    }

    private static Coord ToCoord(int columns, int rows) => new()
    {
        X = (short)Math.Clamp(columns, 1, short.MaxValue),
        Y = (short)Math.Clamp(rows, 1, short.MaxValue),
    };

    private static void Check(bool succeeded)
    {
        if (!succeeded) throw new Win32Exception();
    }
}
