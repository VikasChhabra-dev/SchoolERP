using SchoolERP.Application.Attendance;
using SchoolERP.Domain.Enums;
using S = SchoolERP.Domain.Enums.AttendanceStatus;

namespace SchoolERP.Tests;

public class AttendanceMathTests
{
    [Fact]
    public void Percentage_counts_late_as_present_half_day_as_half_and_leave_by_setting()
    {
        S[] days = [S.Present, S.Present, S.Late, S.HalfDay, S.Absent, S.Leave, S.Present, S.Present];
        var strict = AttendanceMath.Count(days, countLeaveAsPresent: false);
        Assert.Equal((8, 4, 1, 1, 1, 1), (strict.Marked, strict.Present, strict.Absent, strict.Late, strict.Leave, strict.HalfDay));
        Assert.Equal(68.8m, strict.Percentage);                 // (4 + 1 + 0.5) / 8
        Assert.Equal(81.3m, AttendanceMath.Count(days, countLeaveAsPresent: true).Percentage);
        Assert.Null(AttendanceMath.Count([], false).Percentage);
    }

    [Theory]
    [InlineData(new[] { S.Absent, S.Absent, S.Absent }, S.Absent)]
    [InlineData(new[] { S.Leave, S.Leave, S.Absent }, S.Leave)]
    [InlineData(new[] { S.Absent, S.Absent, S.Present }, S.HalfDay)]   // missed more than half
    [InlineData(new[] { S.Absent, S.Present }, S.Present)]             // exactly half attended
    [InlineData(new[] { S.Late, S.Present, S.Present }, S.Late)]       // late for the first period
    [InlineData(new[] { S.Present, S.Late, S.Present }, S.Present)]
    public void Day_status_is_derived_from_periods(S[] periods, S expected) =>
        Assert.Equal(expected, AttendanceMath.DeriveDay(periods.Select((s, i) => (i + 1, s)).ToList()));

    [Fact]
    public void Distance_is_in_metres()
    {
        var d = AttendanceMath.DistanceMeters(30.6425, 76.8173, 30.7333, 76.7794);   // Zirakpur → Chandigarh
        Assert.InRange(d, 10_000, 11_500);
        Assert.Equal(0, AttendanceMath.DistanceMeters(30.6425, 76.8173, 30.6425, 76.8173), 3);
    }

    [Fact]
    public void Register_codes()
    {
        Assert.Equal(["P", "A", "LT", "LV", "HD", "H", ""],
            new AttendanceStatus?[] { S.Present, S.Absent, S.Late, S.Leave, S.HalfDay, S.Holiday, null }.Select(AttendanceMath.Code));
    }
}
