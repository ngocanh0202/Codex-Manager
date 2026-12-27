using System.ComponentModel;
using System.Diagnostics;
using Cxm.Core;
using Cxm.UI;
using Cxm.Web;

namespace Cxm.Cli;

public sealed class CliApp(CxmServices services, TextReader input, TextWriter output, TextWriter error, string workingDirectory)
{
    private const string Help = """
        cxm add <tên>             Thêm tài khoản, đăng nhập trên trình duyệt
        cxm add <tên> --current   Lưu tài khoản Codex đang đăng nhập
        cxm list                  Xem tài khoản và quota
        cxm use <tên>             Chuyển tài khoản
        cxm model <tên>           Xem các model của tài khoản
        cxm model <tên> <model>   Luôn dùng model này cho tài khoản (--default để bỏ chọn)
        cxm remove <tên>          Xóa tài khoản khỏi Codex Manager
        cxm web [--no-browser]    Mở trang quản lý trên trình duyệt
        cxm [tham số của codex]   Mở Codex, tự chuyển tài khoản khi hết quota
        """;

    public async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        try
        {
            return args switch
            {
                ["help"] => Print(output, Help, 0),
                ["list"] => await ListAsync(ct),
                ["add", var name] => await AddAsync(name, false, ct),
                ["add", var name, "--current"] => await AddAsync(name, true, ct),
                ["use", var name] => await UseAsync(name, ct),
                ["model", var name] => await ModelsAsync(name, ct),
                ["model", var name, var model] => await SetModelAsync(name, model == "--default" ? null : model, ct),
                ["remove", var name] => await RemoveAsync(name, ct),
                ["web"] => await WebAsync(true, ct),
                ["web", "--no-browser"] => await WebAsync(false, ct),
                ["list" or "add" or "use" or "model" or "remove" or "web" or "help", ..] => Print(error, Help, 2),
                _ => await CodexAsync(args, ct),
            };
        }
        catch (CxmException problem) { return Print(error, problem.Message, 1); }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException) { return Print(error, QuotaText.FileProblem, 1); }
        catch (Win32Exception) { return Print(error, "Không mở được Codex. Hãy thử cài lại Codex.", 1); }
    }

    private static int Print(TextWriter writer, string text, int exitCode)
    {
        writer.WriteLine(text);
        return exitCode;
    }

    private bool Confirm(string question)
    {
        error.Write(question + " (c/K) ");
        return input.ReadLine()?.Trim() is "c" or "C";
    }

    private bool AcceptRisk()
    {
        if (services.State.Load().RiskAccepted) return true;
        error.WriteLine("Điều khoản của OpenAI cấm lách giới hạn sử dụng. Luân phiên nhiều tài khoản để có thêm quota có thể khiến các tài khoản này bị khóa. Bạn tự chịu trách nhiệm khi dùng tính năng này.");
        if (!Confirm("Tiếp tục?")) return false;
        services.State.Update(state => state with { RiskAccepted = true });
        return true;
    }

    private async Task<int> ListAsync(CancellationToken ct)
    {
        await services.Manager.InitializeAsync(ct);
        await services.Manager.RefreshAsync(ct);
        var now = DateTimeOffset.Now;
        var rows = services.Manager.Accounts.Select(account => new[]
        {
            (account.IsActive ? "* " : "  ") + account.Name,
            account.Quota?.PlanType ?? "-",
            string.Join(", ", new[] { account.Quota?.Primary, account.Quota?.Secondary }.OfType<Core.Quota.QuotaWindow>().Select(window =>
                $"{QuotaText.WindowLabel(window.DurationMinutes)} {QuotaText.Remaining(window)}" + (window.ResetsAt is { } at ? $" (hồi {QuotaText.ResetTime(at, now)})" : ""))),
            QuotaText.Status(account.Quota),
        }).ToList();
        if (rows.Count == 0) return Print(output, "Chưa có tài khoản nào. Dùng: cxm add <tên>", 0);
        rows.Insert(0, ["  TÊN", "GÓI", "HẠN MỨC", "TRẠNG THÁI"]);
        var widths = Enumerable.Range(0, 3).Select(column => rows.Max(row => row[column].Length)).ToArray();
        foreach (var row in rows)
            output.WriteLine(string.Join("  ", row.Select((cell, column) => column < 3 ? cell.PadRight(widths[column]) : cell)));
        return 0;
    }

    private async Task<int> AddAsync(string name, bool useCurrent, CancellationToken ct)
    {
        if (!AcceptRisk()) return 1;
        await services.Locator.RequireAsync(ct);
        if (!useCurrent) error.WriteLine("Hãy đăng nhập ở trang OpenAI vừa mở trong trình duyệt.");
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        ConsoleCancelEventHandler onCancel = (_, args) => { args.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += onCancel;
        try { await services.Manager.AddAsync(name, useCurrent, stop.Token); }
        catch (OperationCanceledException) { return Print(error, "Đã hủy.", 1); }
        finally { Console.CancelKeyPress -= onCancel; }
        return Print(output, $"Đã lưu tài khoản {name}.", 0);
    }

    private async Task<int> UseAsync(string name, CancellationToken ct)
    {
        await services.Manager.InitializeAsync(ct);
        return QuotaText.Problem(await services.Manager.UseAsync(name, ct)) is { } problem
            ? Print(error, problem, 1) : Print(output, $"Đang dùng {name}. Các cửa sổ Codex đang mở vẫn dùng tài khoản cũ cho đến khi mở lại.", 0);
    }

    private async Task<int> ModelsAsync(string name, CancellationToken ct)
    {
        var models = await services.Manager.ReadModelsAsync(name, ct) ?? throw new CxmException($"Không đọc được danh sách model của {name}. Hãy thử lại.");
        var chosen = services.State.Load().Models?.GetValueOrDefault(name);
        foreach (var model in models) output.WriteLine((model == chosen ? "* " : "  ") + model);
        return chosen is null ? Print(output, "Đang dùng model mặc định của Codex.", 0) : 0;
    }

    private async Task<int> SetModelAsync(string name, string? model, CancellationToken ct)
    {
        await services.Manager.SetModelAsync(name, model, ct);
        return Print(output, model is null ? $"{name} dùng model mặc định của Codex." : $"{name} luôn dùng model {model}.", 0);
    }

    private async Task<int> RemoveAsync(string name, CancellationToken ct)
    {
        if (!Confirm($"Xóa {name} khỏi Codex Manager? Tài khoản OpenAI không bị ảnh hưởng.")) return 1;
        await services.Manager.RemoveAsync(name, ct);
        return Print(output, $"Đã xóa {name}.", 0);
    }

    private async Task<int> WebAsync(bool openBrowser, CancellationToken ct)
    {
        if (!AcceptRisk()) return 1;
        await services.Manager.InitializeAsync(ct);
        await using var web = await WebHost.StartAsync(services.Manager, services.Runner, ct);
        if (openBrowser) web.OpenBrowser();
        output.WriteLine(openBrowser ? "Trang quản lý đã mở trong trình duyệt." : $"Mở địa chỉ này trong vòng 1 phút: {web.CreateOpenUrl()}");
        output.WriteLine("Nhấn Ctrl+C để tắt.");
        var stop = new TaskCompletionSource();
        ConsoleCancelEventHandler onCancel = (_, args) => { args.Cancel = true; stop.TrySetResult(); };
        Console.CancelKeyPress += onCancel;
        try { await stop.Task.WaitAsync(ct); }
        finally { Console.CancelKeyPress -= onCancel; }
        return 0;
    }

    private async Task<int> CodexAsync(string[] args, CancellationToken ct)
    {
        if (!AcceptRisk()) return 1;
        await services.Manager.InitializeAsync(ct);
        var missed = new List<string>();
        services.Runner.Notice += notice =>
        {
            var lines = QuotaText.Notice(notice, DateTimeOffset.Now);
            missed.AddRange(lines);
            if (!services.Runner.CodexOpen) foreach (var line in lines) error.WriteLine("[cxm] " + line);
            else if (!Console.IsOutputRedirected) Console.Title = "[cxm] " + lines.FirstOrDefault(); // writing would damage Codex's screen
        };
        try { return await services.Runner.RunAsync(workingDirectory, args, ct); }
        finally
        {
            if (missed.Count > 0) error.WriteLine("[cxm] Trong phiên vừa rồi:");
            foreach (var line in missed) error.WriteLine("  " + line);
        }
    }
}
