using System.Security.Cryptography;
using System.Text;
using Cxm.Core.Storage;

namespace Cxm.Desktop.Services;

/// <summary>Opening the app twice brings the first window forward instead.</summary>
public static class SingleInstance
{
    private static EventWaitHandle? _signal;
    private static Mutex? _running;

    public static event Action? Activated;

    /// <summary>False when another window is already open; that window has been told to show itself.</summary>
    public static bool TryStart()
    {
        var home = CxmPaths.FromEnvironment().CxmHome.ToUpperInvariant();
        var name = @"Local\CodexManager-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(home)))[..16];
        _signal = new EventWaitHandle(false, EventResetMode.AutoReset, name, out var isFirst);
        if (!isFirst)
        {
            _signal.Set();
            return false;
        }
        _running = new Mutex(false, "CodexManager-Running"); // AppMutex in installer/CodexManager.iss
        ThreadPool.RegisterWaitForSingleObject(_signal, (_, _) => Activated?.Invoke(), null, Timeout.Infinite, executeOnlyOnce: false);
        return true;
    }
}
