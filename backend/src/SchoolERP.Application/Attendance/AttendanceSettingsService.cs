using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Attendance;

public sealed class AttendanceSettingsService(IAppDbContext db)
{
    public const string Key = "attendance";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };
    private AttendanceSettings? _cached;

    public async Task<AttendanceSettings> GetAsync(CancellationToken ct)
    {
        if (_cached is not null) return _cached;
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == Key, ct);
        return _cached = row is null ? AttendanceSettings.Default : JsonSerializer.Deserialize<AttendanceSettings>(row.Value, Json) ?? AttendanceSettings.Default;
    }

    public async Task<AttendanceSettings> SaveAsync(AttendanceSettings settings, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(settings, Json);
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == Key, ct);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = Key, Value = json });
        else row.Value = json;
        await db.SaveChangesAsync(ct);
        return _cached = settings;
    }
}

/// <summary>Working days, holidays and "today" in the school's own time zone. Scoped; caches the time zone and timings.</summary>
public sealed class AttendanceCalendar(IAppDbContext db, SchoolProfileService profile, ICurrentTenant tenant, IClock clock)
{
    private TimeZoneInfo? _tz;
    private SchoolTimings? _timings;

    public async Task<TimeZoneInfo> TimeZoneAsync(CancellationToken ct)
    {
        if (_tz is not null) return _tz;
        var id = await db.Schools.Where(s => s.Id == tenant.SchoolId).Select(s => s.TimeZone).FirstOrDefaultAsync(ct) ?? "Asia/Kolkata";
        return _tz = TimeZoneInfo.FindSystemTimeZoneById(id);
    }

    public async Task<SchoolTimings> TimingsAsync(CancellationToken ct) => _timings ??= await profile.GetTimingsAsync(ct);

    public async Task<DateTime> LocalNowAsync(CancellationToken ct) => TimeZoneInfo.ConvertTimeFromUtc(clock.UtcNow, await TimeZoneAsync(ct));

    public async Task<DateOnly> TodayAsync(CancellationToken ct) => DateOnly.FromDateTime(await LocalNowAsync(ct));

    /// <summary>UTC instant of the end of a school-local date.</summary>
    public async Task<DateTime> EndOfDayUtcAsync(DateOnly date, CancellationToken ct) =>
        TimeZoneInfo.ConvertTimeToUtc(date.ToDateTime(new TimeOnly(23, 59, 59)), await TimeZoneAsync(ct));

    public async Task<DayCalendar> RangeAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        var timings = await TimingsAsync(ct);
        var holidays = await db.Holidays.AsNoTracking().Where(h => h.FromDate <= to && h.ToDate >= from)
            .Select(h => new { h.Name, h.FromDate, h.ToDate }).ToListAsync(ct);
        var map = new Dictionary<DateOnly, string>();
        foreach (var h in holidays)
            for (var d = h.FromDate < from ? from : h.FromDate; d <= h.ToDate && d <= to; d = d.AddDays(1)) map.TryAdd(d, h.Name);
        return new DayCalendar(from, to, map, timings.WorkingDays.ToHashSet(), await TodayAsync(ct));
    }
}

public sealed class DayCalendar(DateOnly from, DateOnly to, IReadOnlyDictionary<DateOnly, string> holidays, IReadOnlySet<DayOfWeek> workingDays, DateOnly today)
{
    public DateOnly From => from;
    public DateOnly To => to;
    public DateOnly Today => today;
    public string? Holiday(DateOnly d) => holidays.TryGetValue(d, out var n) ? n : null;
    public bool IsWorkingDay(DateOnly d) => workingDays.Contains(d.DayOfWeek) && !holidays.ContainsKey(d);
    public IEnumerable<DateOnly> Dates() { for (var d = from; d <= to; d = d.AddDays(1)) yield return d; }
    public IEnumerable<DateOnly> WorkingDates() => Dates().Where(IsWorkingDay);
    public int WorkingDays(DateOnly upTo) => Dates().Count(d => d <= upTo && IsWorkingDay(d));

    public string Kind(DateOnly d, DateOnly? sessionStart = null) =>
        sessionStart is { } s && d < s ? "before-session"
        : holidays.ContainsKey(d) ? "holiday"
        : !workingDays.Contains(d.DayOfWeek) ? "weekend"
        : d > today ? "future"
        : "working";
}

public static class AttendanceMath
{
    public static readonly AttendanceStatus[] Markable =
        [AttendanceStatus.Present, AttendanceStatus.Absent, AttendanceStatus.Late, AttendanceStatus.Leave, AttendanceStatus.HalfDay];

    /// <summary>Attended = present + late + ½ × half-day (+ leave when the school counts leave as present) over days marked.</summary>
    public static AttendanceCounts Count(IEnumerable<AttendanceStatus> statuses, bool countLeaveAsPresent)
    {
        int p = 0, a = 0, l = 0, lv = 0, hd = 0;
        foreach (var s in statuses)
            switch (s)
            {
                case AttendanceStatus.Present: p++; break;
                case AttendanceStatus.Absent: a++; break;
                case AttendanceStatus.Late: l++; break;
                case AttendanceStatus.Leave: lv++; break;
                case AttendanceStatus.HalfDay: hd++; break;
            }
        var marked = p + a + l + lv + hd;
        decimal? pct = marked == 0 ? null
            : Math.Round((p + l + hd * 0.5m + (countLeaveAsPresent ? lv : 0)) * 100m / marked, 1, MidpointRounding.AwayFromZero);
        return new AttendanceCounts(marked, p, a, l, lv, hd, pct);
    }

    public static string Code(AttendanceStatus? s) => s switch
    {
        AttendanceStatus.Present => "P",
        AttendanceStatus.Absent => "A",
        AttendanceStatus.Late => "LT",
        AttendanceStatus.Leave => "LV",
        AttendanceStatus.HalfDay => "HD",
        AttendanceStatus.Holiday => "H",
        _ => ""
    };

    /// <summary>
    /// The day's status in a period-wise school, from the periods marked so far:
    /// absent in every period → Absent (Leave if any period was leave); missed more than half → HalfDay;
    /// otherwise Present (Late if late for the first period marked).
    /// </summary>
    public static AttendanceStatus DeriveDay(IReadOnlyList<(int Period, AttendanceStatus Status)> periods)
    {
        var n = periods.Count;
        var attended = periods.Sum(p => p.Status is AttendanceStatus.Present or AttendanceStatus.Late ? 1m : p.Status == AttendanceStatus.HalfDay ? 0.5m : 0m);
        if (attended == 0) return periods.Any(p => p.Status == AttendanceStatus.Leave) ? AttendanceStatus.Leave : AttendanceStatus.Absent;
        if (attended * 2 < n) return AttendanceStatus.HalfDay;
        return periods.MinBy(p => p.Period).Status == AttendanceStatus.Late ? AttendanceStatus.Late : AttendanceStatus.Present;
    }

    /// <summary>Great-circle distance in metres.</summary>
    public static double DistanceMeters(double lat1, double lon1, double lat2, double lon2)
    {
        const double r = 6371000;
        double Rad(double d) => d * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2) + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * r * Math.Asin(Math.Sqrt(a));
    }
}
