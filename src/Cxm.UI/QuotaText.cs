using Cxm.Core.Quota;
using Cxm.Core.Sessions;
using Cxm.Core.Switching;

namespace Cxm.UI;

/// <summary>Every Vietnamese sentence about quota and switching, shared by desktop, web and command line.</summary>
public static class QuotaText
{
    public const string FileProblem = "Không đọc hoặc ghi được dữ liệu của Codex Manager. File có thể đang được chương trình khác dùng, hãy thử lại sau giây lát.";

    private static readonly string[] Days = ["CN", "T2", "T3", "T4", "T5", "T6", "T7"];

    public static string WindowLabel(long? minutes) => minutes switch
    {
        null => "Hạn mức",
        10080 => "Tuần",
        >= 1440 when minutes % 1440 == 0 => $"{minutes / 1440} ngày",
        >= 60 when minutes % 60 == 0 => $"{minutes / 60} giờ",
        _ => $"{minutes} phút",
    };

    public static int RemainingPercent(QuotaWindow window) => Math.Clamp(100 - window.UsedPercent, 0, 100);
    public static string Remaining(QuotaWindow window) => $"còn {RemainingPercent(window)}%";

    public static string ResetTime(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        if (at <= now) return "bất cứ lúc nào";
        if (local.Date == now.ToLocalTime().Date) return $"{local:HH\\:mm}";
        return at - now < TimeSpan.FromDays(7) ? $"{Days[(int)local.DayOfWeek]} {local:HH\\:mm}" : $"{local:dd\\/MM}";
    }

    /// <summary>When something last happened.</summary>
    public static string PastTime(DateTimeOffset at, DateTimeOffset now)
    {
        var (local, today) = (at.ToLocalTime(), now.ToLocalTime());
        if (local.Date == today.Date) return $"hôm nay {local:HH\\:mm}";
        if (local.Date == today.Date.AddDays(-1)) return $"hôm qua {local:HH\\:mm}";
        return local.Year == today.Year ? $"{local:dd\\/MM HH\\:mm}" : $"{local:dd\\/MM\\/yyyy}";
    }

    public static string Status(QuotaSnapshot? quota) => quota?.Status switch
    {
        null => "đang đọc…",
        QuotaStatus.Available => "sẵn sàng",
        QuotaStatus.Exhausted => "hết quota",
        QuotaStatus.NeedsLogin => "cần đăng nhập lại",
        _ => "không rõ",
    };

    /// <summary>Null when the switch worked.</summary>
    public static string? Problem(SwitchResult result) => result switch
    {
        SwitchResult.UnsavedLogin => "Codex đang đăng nhập một tài khoản chưa được lưu. Hãy lưu tài khoản đó trước để không bị mất đăng nhập.",
        SwitchResult.UnsupportedLogin => "Codex đang đăng nhập bằng API key hoặc một kiểu đăng nhập mà app không lưu được. Nếu muốn chuyển, hãy chạy lệnh codex logout trong terminal rồi thử lại.",
        SwitchResult.NeedsLogin => "Tài khoản này cần đăng nhập lại trước khi dùng.",
        _ => null,
    };

    public static IReadOnlyList<string> Notice(RunnerNotice notice, DateTimeOffset now) => notice switch
    {
        RunnerNotice.Switched switched => [.. SwitchedLines(switched)],
        RunnerNotice.AllExhausted { Account: { } account, At: { } at, SomeUnknown: true } =>
            [$"Chưa có tài khoản nào dùng được ngay. {account} hồi lúc {ResetTime(at, now)}. Các tài khoản khác chưa đọc được quota hoặc cần đăng nhập lại."],
        RunnerNotice.ModelReplaced replaced => [$"{replaced.Account} không dùng được model {replaced.OldModel}, nên phiên này dùng {replaced.NewModel}."],
        RunnerNotice.AllExhausted { Account: { } account, At: { } at } =>
            [$"Mọi tài khoản đều hết quota. {account} hồi sớm nhất lúc {ResetTime(at, now)}."],
        RunnerNotice.AllExhausted => ["Không còn tài khoản nào dùng được. Hãy làm mới quota hoặc đăng nhập lại."],
        RunnerNotice.Blocked blocked => ["Chưa chuyển được tài khoản. " + (Problem(blocked.Reason) ?? "Hãy thử lại.")],
        RunnerNotice.ManualResumeNeeded =>
            ["Tài khoản đã hết quota nhưng không thể tự mở lại phiên này một cách an toàn. Hãy thoát Codex, chọn tài khoản khác rồi mở lại phiên."],
        RunnerNotice.Failed failed => [failed.Message],
        _ => [],
    };

    private static IEnumerable<string> SwitchedLines(RunnerNotice.Switched notice)
    {
        yield return $"Đã chuyển {(notice.From is null ? "" : $"từ {notice.From} ")}sang {notice.To}. Nếu câu lệnh vừa rồi chưa xong, hãy gửi lại.";
        if (notice.ReplacedModel is not null)
            yield return $"{notice.To} không dùng được model {notice.ReplacedModel}, nên phiên này chuyển sang {notice.NewModel}.";
        else if (notice.NewModel is not null)
            yield return $"Phiên này dùng model {notice.NewModel}.";
        if (notice.OtherCodexCount > 0)
            yield return "Các cửa sổ Codex khác vẫn dùng tài khoản cũ cho đến khi bạn mở lại chúng.";
    }
}
