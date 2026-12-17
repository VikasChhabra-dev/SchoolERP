using SchoolERP.Application.Communication;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Tests;

public class NotificationRoutingTests
{
    private static readonly TimeZoneInfo Ist = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
    private static DateTime UtcFromIst(int y, int m, int d, int h, int min) => DateTime.SpecifyKind(new DateTime(y, m, d, h, min, 0) - TimeSpan.FromHours(5.5), DateTimeKind.Utc);

    [Theory]
    [InlineData("STUDENT_ABSENT", "attendance")]
    [InlineData("FEE_DUE", "fees")]
    [InlineData("HOMEWORK_ASSIGNED", "homework")]
    [InlineData("RESULT_PUBLISHED", "exams")]
    [InlineData("ANNOUNCEMENT_REMINDER", "announcements")]
    [InlineData("MESSAGE_NEW", "messages")]
    [InlineData("MEETING_CONFIRMED", "meetings")]
    [InlineData("SUBSTITUTION_ASSIGNED", "staff")]
    [InlineData("SOMETHING_ELSE", "general")]
    public void Notice_types_map_to_categories(string type, string category) => Assert.Equal(category, NotificationRouting.Category(type));

    [Fact]
    public void Quiet_hours_cross_midnight_and_release_at_the_end_time()
    {
        // 22:30 IST inside 21:00–07:00 → held until 07:00 next morning.
        Assert.Equal(UtcFromIst(2026, 12, 10, 7, 0), NotificationRouting.NotBefore(UtcFromIst(2026, 12, 9, 22, 30), Ist, "21:00", "07:00"));
        // 05:15 IST → held until 07:00 the same morning.
        Assert.Equal(UtcFromIst(2026, 12, 9, 7, 0), NotificationRouting.NotBefore(UtcFromIst(2026, 12, 9, 5, 15), Ist, "21:00", "07:00"));
        // Outside quiet hours, or with none set, sends now.
        var noon = UtcFromIst(2026, 12, 9, 12, 0);
        Assert.Equal(noon, NotificationRouting.NotBefore(noon, Ist, "21:00", "07:00"));
        Assert.Equal(noon, NotificationRouting.NotBefore(noon, Ist, null, null));
        Assert.Equal(noon, NotificationRouting.NotBefore(noon, Ist, "09:00", "09:00"));
        // A same-day window (13:00–14:00).
        Assert.Equal(UtcFromIst(2026, 12, 9, 14, 0), NotificationRouting.NotBefore(UtcFromIst(2026, 12, 9, 13, 20), Ist, "13:00", "14:00"));
    }

    [Fact]
    public void Retries_back_off_then_give_up()
    {
        Assert.Equal([TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2)],
            Enumerable.Range(1, 4).Select(i => NotificationRouting.Backoff(i)!.Value));
        Assert.Null(NotificationRouting.Backoff(NotificationRouting.MaxAttempts));
    }

    [Fact]
    public void Sms_text_is_one_line_signed_and_trimmed()
    {
        Assert.Equal("Holiday: School closed tomorrow. - Demo School", NotificationRouting.SmsText("Holiday", "School closed\ntomorrow.", "Demo School"));
        Assert.Equal("Fee due: Rs 500 by Friday", NotificationRouting.SmsText("Fee due", "Fee due: Rs 500 by Friday", null));
        var long_ = NotificationRouting.SmsText("T", new string('x', 500), "Sig", 160);
        Assert.Equal(160, long_.Length);
        Assert.EndsWith("… - Sig", long_);
    }

    [Theory]
    [InlineData("98765 43210", "919876543210")]
    [InlineData("+91-98765-43210", "919876543210")]
    [InlineData("919876543210", "919876543210")]
    [InlineData("5876543210", null)]
    [InlineData("12345", null)]
    [InlineData(null, null)]
    public void Mobiles_are_normalised_for_providers(string? input, string? expected) => Assert.Equal(expected, NotificationRouting.MobileForProvider(input));

    [Fact]
    public void Channels_held_by_quiet_hours_and_expo_tokens()
    {
        Assert.True(NotificationRouting.HeldByQuietHours(NotificationChannel.Sms));
        Assert.True(NotificationRouting.HeldByQuietHours(NotificationChannel.Push));
        Assert.False(NotificationRouting.HeldByQuietHours(NotificationChannel.Email));
        Assert.True(NotificationRouting.IsExpoToken("ExponentPushToken[abc]"));
        Assert.False(NotificationRouting.IsExpoToken("fcm-native-token-123"));
    }
}
