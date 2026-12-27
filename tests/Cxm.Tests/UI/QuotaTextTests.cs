using Cxm.Core.Quota;
using Cxm.Core.Sessions;
using Cxm.Core.Switching;
using Cxm.UI;

namespace Cxm.Tests.UI;

public sealed class QuotaTextTests
{
    private static readonly DateTimeOffset Now = new(new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Local)); // a Sunday

    [Theory]
    [InlineData(300L, "5 giờ")]
    [InlineData(10080L, "Tuần")]
    [InlineData(43200L, "30 ngày")]
    [InlineData(1440L, "1 ngày")]
    [InlineData(90L, "90 phút")]
    [InlineData(null, "Hạn mức")]
    public void Window_labels_follow_duration(long? minutes, string expected) => Assert.Equal(expected, QuotaText.WindowLabel(minutes));

    [Theory]
    [InlineData(40, "còn 60%")]
    [InlineData(100, "còn 0%")]
    [InlineData(130, "còn 0%")]
    public void Shows_remaining_not_used(int used, string expected) => Assert.Equal(expected, QuotaText.Remaining(new QuotaWindow(used, 300, null)));

    [Theory]
    [InlineData(5.67, "15:40")]
    [InlineData(24, "T2 10:00")]
    [InlineData(144, "T7 10:00")]
    [InlineData(480, "16/01")]
    [InlineData(-1, "bất cứ lúc nào")]
    public void Reset_time_is_short(double hours, string expected) => Assert.Equal(expected, QuotaText.ResetTime(Now.AddHours(hours), Now));

    [Fact]
    public void Sunday_is_CN() => Assert.Equal("CN 09:00", QuotaText.ResetTime(Now.AddHours(24 * 7 - 1), Now));

    [Theory]
    [InlineData(QuotaStatus.Available, "sẵn sàng")]
    [InlineData(QuotaStatus.Exhausted, "hết quota")]
    [InlineData(QuotaStatus.NeedsLogin, "cần đăng nhập lại")]
    [InlineData(QuotaStatus.Unknown, "không rõ")]
    public void Status(QuotaStatus status, string expected) => Assert.Equal(expected, QuotaText.Status(QuotaSnapshot.Without(status)));

    public static TheoryData<RunnerNotice, string[]> Notices => new()
    {
        { new RunnerNotice.Switched("acc1", "acc2", null, null, 0), ["Đã chuyển từ acc1 sang acc2. Nếu câu lệnh vừa rồi chưa xong, hãy gửi lại."] },
        { new RunnerNotice.Switched(null, "acc2", null, null, 0), ["Đã chuyển sang acc2. Nếu câu lệnh vừa rồi chưa xong, hãy gửi lại."] },
        { new RunnerNotice.Switched(null, "acc2", null, "gpt-y", 0), ["Đã chuyển sang acc2. Nếu câu lệnh vừa rồi chưa xong, hãy gửi lại.", "Phiên này dùng model gpt-y."] },
        { new RunnerNotice.Switched("acc1", "acc2", "gpt-x", "gpt-y", 3),
            ["Đã chuyển từ acc1 sang acc2. Nếu câu lệnh vừa rồi chưa xong, hãy gửi lại.",
             "acc2 không dùng được model gpt-x, nên phiên này chuyển sang gpt-y.",
             "Các cửa sổ Codex khác vẫn dùng tài khoản cũ cho đến khi bạn mở lại chúng."] },
        { new RunnerNotice.AllExhausted("acc3", Now.AddHours(5.67)), ["Mọi tài khoản đều hết quota. acc3 hồi sớm nhất lúc 15:40."] },
        { new RunnerNotice.AllExhausted("acc3", Now.AddHours(5.67), true), ["Chưa có tài khoản nào dùng được ngay. acc3 hồi lúc 15:40. Các tài khoản khác chưa đọc được quota hoặc cần đăng nhập lại."] },
        { new RunnerNotice.AllExhausted(null, null), ["Không còn tài khoản nào dùng được. Hãy làm mới quota hoặc đăng nhập lại."] },
        { new RunnerNotice.Failed("lỗi x"), ["lỗi x"] },
    };

    [Theory]
    [MemberData(nameof(Notices))]
    public void Notice_texts(RunnerNotice notice, string[] expected) => Assert.Equal(expected, QuotaText.Notice(notice, Now));
}
