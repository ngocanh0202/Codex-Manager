using System.Diagnostics;
using System.Net;
using Cxm.Core;
using Cxm.Core.Sessions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cxm.Web;

public sealed class RunningWeb : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly OneTimeAccess _access;
    private readonly string _origin;

    internal RunningWeb(WebApplication app, OneTimeAccess access, string origin) => (_app, _access, _origin) = (app, access, origin);

    /// <summary>An address that lets one browser in, once, within a minute.</summary>
    public Uri CreateOpenUrl() => new($"{_origin}/open?code={_access.CreateCode()}");

    public void OpenBrowser() => Process.Start(new ProcessStartInfo(CreateOpenUrl().AbsoluteUri) { UseShellExecute = true })?.Dispose();

    public async ValueTask DisposeAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2)); // open pages must not keep it alive
        try { await _app.StopAsync(limit.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>The account page for a browser on this computer. It cannot start Codex or run commands.</summary>
public static class WebHost
{
    // Browsers share cookies between ports, so each running page needs its own name.
    private static string Cookie(HttpContext context) => "cxm-session-" + context.Connection.LocalPort;

    public static async Task<RunningWeb> StartAsync(IAccounts accounts, SessionRunner runner, CancellationToken ct, Func<DateTimeOffset>? clock = null)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory, EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Listen(IPAddress.Loopback, 0);
        });
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddRazorComponents().AddInteractiveServerComponents();
        builder.Services.AddSingleton(accounts);
        builder.Services.AddSingleton(runner);

        var app = builder.Build();
        var access = new OneTimeAccess(clock ?? (() => DateTimeOffset.UtcNow));
        var origin = "";
        app.Use((context, next) => GuardAsync(context, next, access, origin));
        app.UseAntiforgery();
        app.MapGet("/blazor.web.js", () => Asset("blazor.web.js", "text/javascript"));
        app.MapGet("/cxm.css", () => Asset("cxm.css", "text/css"));
        app.MapGet("/icon.svg", () => Asset("icon.svg", "image/svg+xml"));
        app.MapRazorComponents<Components.App>().AddInteractiveServerRenderMode(options => options.ContentSecurityFrameAncestorsPolicy = null); // set by the guard
        await app.StartAsync(ct).ConfigureAwait(false);
        origin = app.Urls.Single();
        return new RunningWeb(app, access, origin);
    }

    private static async Task GuardAsync(HttpContext context, RequestDelegate next, OneTimeAccess access, string origin)
    {
        var (request, response) = (context.Request, context.Response);
        response.Headers.CacheControl = "no-store";
        response.Headers["Referrer-Policy"] = "no-referrer";
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy =
            $"default-src 'none'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self'; connect-src 'self' {origin.Replace("http:", "ws:")}; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

        // A foreign Host means DNS rebinding; a foreign Origin means another website is calling.
        if ("http://" + request.Host != origin || request.Headers.Origin is [{ } from, ..] && from != origin)
        {
            await RefuseAsync(StatusCodes.Status403Forbidden, "Yêu cầu bị từ chối.").ConfigureAwait(false);
            return;
        }
        if (request.Path == "/open" && access.Redeem(request.Query["code"]))
        {
            response.Cookies.Append(Cookie(context), access.Session, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict, Path = "/" });
            response.Redirect("/");
            return;
        }
        if (!access.IsSession(request.Cookies[Cookie(context)]))
        {
            await RefuseAsync(StatusCodes.Status401Unauthorized, "Hãy mở trang này từ Codex Manager.").ConfigureAwait(false);
            return;
        }
        await next(context).ConfigureAwait(false);

        Task RefuseAsync(int status, string message)
        {
            response.StatusCode = status;
            response.ContentType = "text/plain; charset=utf-8";
            return response.WriteAsync(message);
        }
    }

    private static IResult Asset(string name, string type) => Results.Stream(typeof(WebHost).Assembly.GetManifestResourceStream(name)!, type);
}
