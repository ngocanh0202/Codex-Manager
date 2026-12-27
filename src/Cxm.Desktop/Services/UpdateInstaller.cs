using System.ComponentModel;
using System.Diagnostics;
using System.Reflection;
using Cxm.Core;
using Cxm.Core.Updates;

namespace Cxm.Desktop.Services;

/// <summary>Replaces this app with a downloaded version. The installer waits for us to close, then opens the new one.</summary>
public static class UpdateInstaller
{
    public static AppUpdater CreateUpdater() => new(
        typeof(UpdateInstaller).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexManager", "Updates"));

    public static Task RunAsync(string installer)
    {
        var cli = Path.Combine(AppContext.BaseDirectory, "cli", "cxm.exe");
        foreach (var process in Process.GetProcessesByName("cxm"))
            using (process)
                if (string.Equals(PathOf(process), cli, StringComparison.OrdinalIgnoreCase))
                    throw new CxmException("Lệnh cxm đang chạy trong một cửa sổ terminal. Hãy đóng nó rồi bấm Cập nhật.");

        var start = new ProcessStartInfo(installer) { UseShellExecute = false };
        // A copy that was not installed (a developer's build) gets the normal setup window.
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe")))
            foreach (var argument in new[] { "/SILENT", "/NORESTART", "/UPDATE=1" }) start.ArgumentList.Add(argument);
        try { Process.Start(start)!.Dispose(); }
        catch (Win32Exception) { throw new CxmException("Windows không cho mở bộ cài. Hãy tải bản mới từ trang phát hành."); }
        Application.Current!.Quit();
        return Task.CompletedTask;
    }

    private static string? PathOf(Process process)
    {
        try { return process.MainModule?.FileName; }
        catch (Exception error) when (error is Win32Exception or InvalidOperationException) { return null; }
    }
}
