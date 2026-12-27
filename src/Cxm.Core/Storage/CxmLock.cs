namespace Cxm.Core.Storage;

/// <summary>Locks shared by the desktop app, the web page and the cxm command. Windows frees them if the owner dies.</summary>
public sealed class CxmLock(CxmPaths paths)
{
    public const string Switch = "switch";
    public static string ForAccount(string name) => "account-" + name.ToLowerInvariant();

    public async Task<IDisposable> AcquireAsync(string name, TimeSpan timeout, CancellationToken ct)
    {
        paths.EnsureHome();
        Directory.CreateDirectory(paths.LocksDirectory);
        var file = Path.Combine(paths.LocksDirectory, name + ".lock");
        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try { return new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                if (Environment.TickCount64 >= deadline)
                    throw new CxmException("Một cửa sổ Codex Manager khác đang xử lý tài khoản. Hãy thử lại sau giây lát.");
            }
            await Task.Delay(50, ct).ConfigureAwait(false);
        }
    }
}
