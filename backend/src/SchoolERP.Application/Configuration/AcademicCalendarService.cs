using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Exams;
using SchoolERP.Application.Fees;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Configuration;

public sealed record AcademicMonth(string Month, int WorkingDays, IReadOnlyList<AcademicPrintItem> Items);
public sealed record AcademicPrintItem(string Dates, string Title, string Kind);
public sealed record AcademicCalendarPrint(string Title, string Subtitle, IReadOnlyList<AcademicMonth> Months, int WorkingDays, string Footer);

public interface IAcademicCalendarPdf
{
    byte[] Render(AcademicCalendarPrint print, SchoolHeader school);
}

/// <summary>
/// The academic calendar beyond holidays and events: exams (the office sees each exam's window, a student or parent
/// sees the child's own papers) and, for a student, the fee installments falling due. Also prints the session calendar.
/// </summary>
public sealed class AcademicCalendarService(IAppDbContext db, CalendarService calendar, StudentAccessService students, ICurrentUser caller,
    SchoolProfileService profile, IAcademicCalendarPdf pdf, SchoolHeaderProvider header)
{
    public async Task<CalendarView> FeedAsync(DateOnly from, DateOnly to, Guid? studentId, CancellationToken ct)
    {
        var baseView = await calendar.GetCalendarAsync(from, to, ct);
        var items = baseView.Entries.ToList();
        if (studentId is { } sid)
        {
            await students.EnsureCanAccessStudentAsync(sid, ct);
            var enrol = await db.StudentEnrollments.AsNoTracking().Where(e => e.StudentId == sid && e.IsCurrent && e.AcademicSession.IsCurrent)
                .Select(e => new { e.Section.ClassId, e.AcademicSessionId }).FirstOrDefaultAsync(ct);
            if (enrol is not null)
            {
                var papers = await db.ExaminationSubjects.AsNoTracking()
                    .Where(p => p.ClassId == enrol.ClassId && p.Examination.AcademicSessionId == enrol.AcademicSessionId && p.ExamDate >= from && p.ExamDate <= to)
                    .Select(p => new { p.Id, p.Examination.Name, Subject = p.Subject.Name, p.ExamDate, p.StartTime, p.EndTime }).ToListAsync(ct);
                items.AddRange(papers.Select(p => new CalendarEntry("paper", p.Id, $"{p.Subject} · {p.Name}", p.ExamDate, p.ExamDate, $"{p.StartTime:HH\\:mm}–{p.EndTime:HH\\:mm}")));
            }
            if (caller.HasPermission(PermissionCatalog.Codes.FeesRead))
            {
                var dues = await db.FeeDemands.AsNoTracking()
                    .Where(d => d.StudentId == sid && d.DueDate >= from && d.DueDate <= to && d.Status != DemandStatus.Cancelled && d.Status != DemandStatus.CarriedForward)
                    .Select(d => new { d.FeeInstallmentId, Name = db.FeeInstallments.Where(i => i.Id == d.FeeInstallmentId).Select(i => i.Name).FirstOrDefault() ?? d.Description ?? "Fee", d.DueDate, Due = d.GrossAmount - d.DiscountAmount + d.LateFeeAmount - d.PaidAmount })
                    .ToListAsync(ct);
                items.AddRange(dues.GroupBy(d => (d.Name, d.DueDate)).Select(g =>
                {
                    var due = g.Sum(x => x.Due);
                    return new CalendarEntry("fee", g.First().FeeInstallmentId ?? Guid.Empty, $"Fee due: {g.Key.Name}", g.Key.DueDate, g.Key.DueDate,
                        due > 0 ? $"₹{due:#,##0.##} to pay" : "Paid");
                }));
            }
        }
        else
        {
            var exams = await db.Examinations.AsNoTracking().Where(e => e.StartDate <= to && e.EndDate >= from)
                .Select(e => new { e.Id, e.Name, e.ExamType, e.StartDate, e.EndDate }).ToListAsync(ct);
            items.AddRange(exams.Select(e => new CalendarEntry("exam", e.Id, e.Name, e.StartDate, e.EndDate, e.ExamType)));
        }
        return baseView with { Entries = items.OrderBy(i => i.From).ThenBy(i => Rank(i.Kind)).ThenBy(i => i.Title).ToList() };
    }

    private static int Rank(string kind) => kind switch { "holiday" => 0, "exam" => 1, "paper" => 1, "event" => 2, _ => 3 };

    /// <summary>The whole session, month by month: holidays, events and exam windows, with working days.</summary>
    public async Task<(byte[] Content, string FileName)> PdfAsync(Guid? sessionId, CancellationToken ct)
    {
        var session = sessionId is { } id ? await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id, ct)
            : await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct);
        if (session is null) throw new NotFoundException("Session");
        var feed = await FeedAsync(session.StartDate, session.EndDate, null, ct);
        var timings = await profile.GetTimingsAsync(ct);
        var holidays = feed.Entries.Where(e => e.Kind == "holiday").ToList();
        var months = new List<AcademicMonth>();
        for (var m = new DateOnly(session.StartDate.Year, session.StartDate.Month, 1); m <= session.EndDate; m = m.AddMonths(1))
        {
            var end = m.AddMonths(1).AddDays(-1);
            var working = 0;
            for (var d = m; d <= end; d = d.AddDays(1))
                if (d >= session.StartDate && d <= session.EndDate && timings.WorkingDays.Contains(d.DayOfWeek) && !holidays.Any(h => h.From <= d && h.To >= d)) working++;
            var inMonth = feed.Entries.Where(e => e.From <= end && e.To >= m)
                .Select(e => new AcademicPrintItem(e.From == e.To ? $"{e.From:ddd d MMM}" : $"{e.From:d MMM} – {e.To:d MMM}",
                    e.Detail is null || e.Kind == "holiday" ? e.Title : $"{e.Title} ({e.Detail})", e.Kind)).ToList();
            months.Add(new AcademicMonth(m.ToString("MMMM yyyy"), working, inMonth));
        }
        var print = new AcademicCalendarPrint($"Academic calendar {session.Name}", $"{session.StartDate:dd MMM yyyy} – {session.EndDate:dd MMM yyyy}", months,
            months.Sum(x => x.WorkingDays), $"Printed {DateTime.UtcNow:dd MMM yyyy}. Dates may change; the school app always has the latest calendar.");
        return (pdf.Render(print, await header.GetAsync(ct)), $"academic-calendar-{session.Name}.pdf");
    }
}
