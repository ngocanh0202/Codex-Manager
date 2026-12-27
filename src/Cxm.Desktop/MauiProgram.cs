using Cxm.Core;
using Cxm.Core.Codex;
using Cxm.Core.Storage;
using Cxm.Core.Terminal;
using Cxm.Core.Updates;
using Cxm.Desktop.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Maui.LifecycleEvents;
using Microsoft.UI.Windowing;

namespace Cxm.Desktop;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>()
            .ConfigureLifecycleEvents(events => events.AddWindows(windows => windows.OnWindowCreated(OnWindowCreated)));

        builder.Services.AddMauiBlazorWebView();
        builder.Services.AddSingleton<TerminalSize>();
        builder.Services.AddSingleton<FolderPicker>();
        builder.Services.AddSingleton<IAppUpdater>(_ => UpdateInstaller.CreateUpdater());
        builder.Services.AddSingleton(services =>
        {
            var size = services.GetRequiredService<TerminalSize>();
            return CxmServices.Create(CxmPaths.FromEnvironment(), CodexLocator.FromEnvironment(), () => new ConPtyHost(size.Columns, size.Rows));
        });
#if DEBUG
        builder.Services.AddBlazorWebViewDeveloperTools();
        builder.Logging.AddDebug();
#endif
        return builder.Build();
    }

    private static void OnWindowCreated(Microsoft.UI.Xaml.Window window)
    {
        SingleInstance.Activated += () => window.DispatcherQueue.TryEnqueue(() =>
        {
            if (window.AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter) presenter.Restore();
            window.Activate();
            window.AppWindow.MoveInZOrderAtTop();
        });

        var confirmed = false;
        window.AppWindow.Closing += async (_, closing) =>
        {
            var services = IPlatformApplication.Current!.Services.GetRequiredService<CxmServices>();
            if (confirmed || !services.Runner.IsRunning) return;
            closing.Cancel = true;
            confirmed = await Application.Current!.Windows[0].Page!.DisplayAlertAsync("Đóng Codex Manager?",
                "Codex đang mở. Việc đang chạy sẽ dừng, nhưng bạn có thể mở lại phiên này sau.", "Đóng", "Ở lại");
            if (confirmed) window.Close();
        };
    }
}
