using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Configuration;

/// <summary>Holidays, school events and the combined academic calendar.</summary>
public sealed class CalendarService(IAppDbContext db, AcademicSessionService sessions, SchoolProfileService profile, ICurrentTenant tenant)
{
    // ---------- Holidays ----------

    public async Task<IReadOnlyList<HolidayItem>> ListHolidaysAsync(Guid? sessionId, CancellationToken ct)
    {
        var sid = sessionId ?? await CurrentSessionIdAsync(ct);
        return (await db.Holidays.AsNoTracking().Where(h => h.AcademicSessionId == sid).OrderBy(h => h.FromDate).ToListAsync(ct))
            .Select(ToItem).ToList();
    }

    public async Task<HolidayItem> CreateHolidayAsync(SaveHolidayRequest req, CancellationToken ct)
    {
        await ValidateHolidayAsync(null, req, ct);
        var h = new Holiday { AcademicSessionId = req.AcademicSessionId, Name = req.Name.Trim(), FromDate = req.FromDate, ToDate = req.ToDate };
        db.Holidays.Add(h);
        await db.SaveChangesAsync(ct);
        return ToItem(h);
    }

    public async Task<HolidayItem> UpdateHolidayAsync(Guid id, SaveHolidayRequest req, CancellationToken ct)
    {
        var h = await db.Holidays.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Holiday");
        if (req.AcademicSessionId != h.AcademicSessionId) throw new BusinessRuleException("A holiday cannot be moved to another session.");
        await ValidateHolidayAsync(id, req, ct);
        h.Name = req.Name.Trim(); h.FromDate = req.FromDate; h.ToDate = req.ToDate;
        await db.SaveChangesAsync(ct);
        return ToItem(h);
    }

    public async Task DeleteHolidayAsync(Guid id, CancellationToken ct)
    {
        var h = await db.Holidays.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Holiday");
        await sessions.EditableAsync(h.AcademicSessionId, ct);
        db.Holidays.Remove(h);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Events ----------

    public async Task<IReadOnlyList<EventItem>> ListEventsAsync(DateTime? fromUtc, DateTime? toUtc, CancellationToken ct)
    {
        var q = db.Events.AsNoTracking();
        if (fromUtc is not null) q = q.Where(e => e.EndsAt >= fromUtc);
        if (toUtc is not null) q = q.Where(e => e.StartsAt <= toUtc);
        return await q.OrderBy(e => e.StartsAt)
            .Select(e => new EventItem(e.Id, e.Title, e.Description, e.StartsAt, e.EndsAt, e.Location, e.Audience)).ToListAsync(ct);
    }

    public async Task<EventItem> CreateEventAsync(SaveEventRequest req, CancellationToken ct)
    {
        var e = new SchoolEvent();
        Apply(e, req);
        db.Events.Add(e);
        await db.SaveChangesAsync(ct);
        return ToItem(e);
    }

    public async Task<EventItem> UpdateEventAsync(Guid id, SaveEventRequest req, CancellationToken ct)
    {
        var e = await db.Events.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Event");
        Apply(e, req);
        await db.SaveChangesAsync(ct);
        return ToItem(e);
    }

    public async Task DeleteEventAsync(Guid id, CancellationToken ct)
    {
        var e = await db.Events.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Event");
        db.Events.Remove(e);
        await db.SaveChangesAsync(ct);
    }

    // ---------- Calendar ----------

    /// <summary>Holidays and events between two school-local dates, plus the number of working days.</summary>
    public async Task<CalendarView> GetCalendarAsync(DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (to < from) throw new BusinessRuleException("'to' must be on or after 'from'.");
        if (to.DayNumber - from.DayNumber > 400) throw new BusinessRuleException("The calendar range cannot exceed 400 days.");

        var tz = await SchoolTimeZoneAsync(ct);
        var holidays = await db.Holidays.AsNoTracking().Where(h => h.FromDate <= to && h.ToDate >= from).ToListAsync(ct);

        var fromUtc = TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), tz);
        var toUtc = TimeZoneInfo.ConvertTimeToUtc(to.ToDateTime(TimeOnly.MaxValue), tz);
        var events = await db.Events.AsNoTracking().Where(e => e.StartsAt <= toUtc && e.EndsAt >= fromUtc).ToListAsync(ct);

        var entries = holidays.Select(h => new CalendarEntry("holiday", h.Id, h.Name, h.FromDate, h.ToDate, null))
            .Concat(events.Select(e => new CalendarEntry("event", e.Id, e.Title,
                DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(e.StartsAt, tz)),
                DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(e.EndsAt, tz)), e.Location)))
            .OrderBy(e => e.From).ThenBy(e => e.Kind).ToList();

        var timings = await profile.GetTimingsAsync(ct);
        var working = 0;
        for (var d = from; d <= to; d = d.AddDays(1))
            if (timings.WorkingDays.Contains(d.DayOfWeek) && !holidays.Any(h => h.FromDate <= d && h.ToDate >= d)) working++;

        return new CalendarView(from, to, entries, working);
    }

    // ---------- helpers ----------

    private async Task ValidateHolidayAsync(Guid? id, SaveHolidayRequest req, CancellationToken ct)
    {
        var session = await sessions.EditableAsync(req.AcademicSessionId, ct);
        if (req.FromDate < session.StartDate || req.ToDate > session.EndDate)
            throw new BusinessRuleException($"Holiday dates must fall within session {session.Name} ({session.StartDate:dd MMM yyyy} – {session.EndDate:dd MMM yyyy}).");
        var clash = await db.Holidays.Where(h => h.Id != id && h.AcademicSessionId == req.AcademicSessionId
                && h.FromDate <= req.ToDate && h.ToDate >= req.FromDate).Select(h => h.Name).FirstOrDefaultAsync(ct);
        if (clash is not null) throw new BusinessRuleException($"These dates overlap the holiday '{clash}'.");
    }

    private async Task<Guid?> CurrentSessionIdAsync(CancellationToken ct) =>
        await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);

    private async Task<TimeZoneInfo> SchoolTimeZoneAsync(CancellationToken ct)
    {
        var id = tenant.SchoolId;
        var tzId = await db.Schools.Where(s => s.Id == id).Select(s => s.TimeZone).FirstOrDefaultAsync(ct) ?? "Asia/Kolkata";
        return TimeZoneInfo.FindSystemTimeZoneById(tzId);
    }

    private static void Apply(SchoolEvent e, SaveEventRequest r)
    {
        e.Title = r.Title.Trim();
        e.Description = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();
        e.StartsAt = DateTime.SpecifyKind(r.StartsAt.ToUniversalTime(), DateTimeKind.Utc);
        e.EndsAt = DateTime.SpecifyKind(r.EndsAt.ToUniversalTime(), DateTimeKind.Utc);
        e.Location = string.IsNullOrWhiteSpace(r.Location) ? null : r.Location.Trim();
        e.Audience = r.Audience;
    }

    private static HolidayItem ToItem(Holiday h) => new(h.Id, h.AcademicSessionId, h.Name, h.FromDate, h.ToDate, h.ToDate.DayNumber - h.FromDate.DayNumber + 1);
    private static EventItem ToItem(SchoolEvent e) => new(e.Id, e.Title, e.Description, e.StartsAt, e.EndsAt, e.Location, e.Audience);
}
