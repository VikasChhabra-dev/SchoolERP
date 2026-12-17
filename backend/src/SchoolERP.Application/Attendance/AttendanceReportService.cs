using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Attendance;

/// <summary>Daily summary, monthly register and low-attendance list. Teachers see their own sections; office roles see all.</summary>
public sealed class AttendanceReportService(IAppDbContext db, ICurrentUser caller, StudentAccessService access,
    AttendanceSettingsService settingsService, AttendanceCalendar calendar, StudentAttendanceService attendance, ISpreadsheet sheets)
{
    public async Task<DailyReport> DailyAsync(DateOnly? date, CancellationToken ct)
    {
        var session = await db.AcademicSessions.Where(x => x.IsCurrent).Select(x => x.Id).FirstOrDefaultAsync(ct);
        await VisibleSectionIdsAsync(session, ct);                          // reports are for teachers and office staff
        var s = await attendance.SectionsAsync(date, ct);
        var settings = await settingsService.GetAsync(ct);
        var rows = s.Sections.Select(x =>
        {
            var c = AttendanceMath.Count(Repeat(x), settings.CountLeaveAsPresent);
            return new SectionDaily(x.SectionId, x.ClassName, x.SectionName, x.Strength, x.Marked, x.Present, x.Absent, x.Late, x.OnLeave, x.HalfDay,
                c.Percentage, x.MarkedBy, x.MarkedAt);
        }).ToList();
        var total = AttendanceMath.Count(s.Sections.SelectMany(Repeat), settings.CountLeaveAsPresent);
        return new DailyReport(s.Date, s.IsWorkingDay, s.HolidayName, rows, rows.Sum(r => r.Strength), total.Present, total.Absent, total.Late,
            total.Leave, total.HalfDay, total.Percentage, s.IsWorkingDay ? rows.Count(r => !r.Marked && r.Strength > 0) : 0);

        static IEnumerable<AttendanceStatus> Repeat(SectionAttendanceStatus x) =>
            Enumerable.Repeat(AttendanceStatus.Present, x.Present).Concat(Enumerable.Repeat(AttendanceStatus.Absent, x.Absent))
                .Concat(Enumerable.Repeat(AttendanceStatus.Late, x.Late)).Concat(Enumerable.Repeat(AttendanceStatus.Leave, x.OnLeave))
                .Concat(Enumerable.Repeat(AttendanceStatus.HalfDay, x.HalfDay));
    }

    public async Task<byte[]> DailyExcelAsync(DateOnly? date, CancellationToken ct)
    {
        var r = await DailyAsync(date, ct);
        var rows = r.Sections.Select(x => (IReadOnlyList<object?>)new object?[]
            { x.ClassName, x.SectionName, x.Strength, x.Marked ? "Yes" : "No", x.Present, x.Late, x.HalfDay, x.Leave, x.Absent, x.Percentage, x.MarkedBy })
            .Append(new object?[] { "Total", "", r.Strength, "", r.Present, r.Late, r.HalfDay, r.Leave, r.Absent, r.Percentage, "" }).ToList();
        return sheets.Write([new Sheet($"Attendance {r.Date:dd-MM-yyyy}",
            ["Class", "Section", "Strength", "Marked", "Present", "Late", "Half day", "Leave", "Absent", "Attendance %", "Marked by"], rows,
            [r.IsWorkingDay ? $"Date: {r.Date:dd MMM yyyy}. Sections not marked: {r.SectionsNotMarked}." : $"{r.Date:dd MMM yyyy} is not a working day ({r.HolidayName ?? "weekly off"})."])]);
    }

    public async Task<MonthlyRegister> MonthlyAsync(Guid sectionId, int year, int month, CancellationToken ct)
    {
        if (month is < 1 or > 12 || year is < 2000 or > 2100) throw new BusinessRuleException("Invalid month.");
        var section = await VisibleSectionAsync(sectionId, ct);
        var settings = await settingsService.GetAsync(ct);
        var from = new DateOnly(year, month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var cal = await calendar.RangeAsync(from, to, ct);

        // Everyone on the roll at any point in the month.
        var students = await db.StudentEnrollments.AsNoTracking()
            .Where(e => e.SectionId == sectionId && e.EnrolledOn <= to && (e.LeftOn == null || e.LeftOn >= from))
            .OrderBy(e => e.RollNumber == null).ThenBy(e => e.RollNumber).ThenBy(e => e.Student.FirstName)
            .Select(e => new { e.StudentId, e.RollNumber, e.Student.FirstName, e.Student.LastName, e.Student.AdmissionNumber }).ToListAsync(ct);
        var ids = students.Select(x => x.StudentId).ToList();
        var marks = await db.StudentAttendance.AsNoTracking()
            .Where(a => ids.Contains(a.StudentId) && a.PeriodNumber == 0 && a.Date >= from && a.Date <= to)
            .Select(a => new { a.StudentId, a.Date, a.Status }).ToListAsync(ct);
        var byStudent = marks.ToLookup(m => m.StudentId);
        var days = cal.Dates().Select(d => new RegisterDay(d, cal.Kind(d))).ToList();

        var rows = students.Select(st =>
        {
            var mine = byStudent[st.StudentId].ToDictionary(m => m.Date, m => m.Status);
            var codes = days.Select(d => mine.TryGetValue(d.Date, out var status) ? AttendanceMath.Code(status)
                : d.Kind == "holiday" ? "H" : d.Kind == "weekend" ? "—" : "").ToList();
            return new RegisterRow(st.StudentId, st.RollNumber, st.LastName is null ? st.FirstName : $"{st.FirstName} {st.LastName}", st.AdmissionNumber,
                codes, AttendanceMath.Count(mine.Values, settings.CountLeaveAsPresent));
        }).ToList();
        return new MonthlyRegister(sectionId, section.ClassName, section.SectionName, year, month, days, rows, cal.WorkingDays(to < cal.Today ? to : cal.Today));
    }

    public async Task<(byte[] Content, string FileName)> MonthlyExcelAsync(Guid sectionId, int year, int month, CancellationToken ct)
    {
        var r = await MonthlyAsync(sectionId, year, month, ct);
        var headers = new List<string> { "Roll", "Student", "Adm. no." };
        headers.AddRange(r.Days.Select(d => d.Date.Day.ToString()));
        headers.AddRange(["Present", "Late", "Half day", "Leave", "Absent", "Days marked", "Attendance %"]);
        var rows = r.Students.Select(s =>
        {
            var row = new List<object?> { s.RollNumber, s.FullName, s.AdmissionNumber };
            row.AddRange(s.Codes);
            row.AddRange([s.Counts.Present, s.Counts.Late, s.Counts.HalfDay, s.Counts.Leave, s.Counts.Absent, s.Counts.Marked, s.Counts.Percentage]);
            return (IReadOnlyList<object?>)row;
        }).ToList();
        var title = $"{r.ClassName} {r.SectionName} {new DateOnly(year, month, 1):MMM yyyy}";
        return (sheets.Write([new Sheet(title, headers, rows,
            ["P present · LT late · HD half day · LV leave · A absent · H holiday · — weekly off. Blank = not marked.", $"Working days so far: {r.WorkingDays}"])]),
            $"attendance-{r.ClassName}-{r.SectionName}-{year}-{month:00}.xlsx".Replace(' ', '-'));
    }

    /// <summary>Students below the threshold for the current session so far (or a custom range).</summary>
    public async Task<LowAttendanceReport> LowAsync(decimal? threshold, Guid? classId, Guid? sectionId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var limit = threshold ?? settings.LowAttendanceThreshold;
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct) ?? throw new BusinessRuleException("There is no current academic session.");
        var today = await calendar.TodayAsync(ct);
        var f = from ?? session.StartDate;
        var t = to ?? (today < session.EndDate ? today : session.EndDate);

        var sectionIds = await VisibleSectionIdsAsync(session.Id, ct);
        var q = db.StudentEnrollments.AsNoTracking().Where(e => e.AcademicSessionId == session.Id && e.IsCurrent && e.Student.Status == StudentStatus.Active);
        if (sectionIds is not null) q = q.Where(e => sectionIds.Contains(e.SectionId));
        if (classId is not null) q = q.Where(e => e.Section.ClassId == classId);
        if (sectionId is not null) q = q.Where(e => e.SectionId == sectionId);
        var students = await q.Select(e => new
        {
            e.StudentId, e.RollNumber, e.Student.FirstName, e.Student.LastName, e.Student.AdmissionNumber, ClassName = e.Section.Class.Name,
            SectionName = e.Section.Name, Order = e.Section.Class.DisplayOrder,
            Parent = e.Student.Parents.OrderByDescending(p => p.IsPrimaryContact).Select(p => new { p.Parent.FullName, p.Parent.Mobile }).FirstOrDefault()
        }).ToListAsync(ct);
        var ids = students.Select(s => s.StudentId).ToList();
        var marks = (await db.StudentAttendance.AsNoTracking()
            .Where(a => ids.Contains(a.StudentId) && a.PeriodNumber == 0 && a.Date >= f && a.Date <= t)
            .Select(a => new { a.StudentId, a.Status }).ToListAsync(ct)).ToLookup(a => a.StudentId, a => a.Status);

        var rows = students.Select(s => new { s, c = AttendanceMath.Count(marks[s.StudentId], settings.CountLeaveAsPresent) })
            .Where(x => x.c.Percentage is not null && x.c.Percentage < limit)
            .OrderBy(x => x.c.Percentage).ThenBy(x => x.s.Order).ThenBy(x => x.s.SectionName).ThenBy(x => x.s.RollNumber)
            .Select(x => new LowAttendanceRow(x.s.StudentId, x.s.LastName is null ? x.s.FirstName : $"{x.s.FirstName} {x.s.LastName}", x.s.AdmissionNumber,
                x.s.ClassName, x.s.SectionName, x.s.RollNumber, x.c, x.s.Parent?.FullName, x.s.Parent?.Mobile)).ToList();
        return new LowAttendanceReport(limit, f, t, rows);
    }

    public async Task<byte[]> LowExcelAsync(decimal? threshold, Guid? classId, Guid? sectionId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var r = await LowAsync(threshold, classId, sectionId, from, to, ct);
        var rows = r.Students.Select(s => (IReadOnlyList<object?>)new object?[]
        { s.ClassName, s.SectionName, s.RollNumber, s.FullName, s.AdmissionNumber, s.Counts.Marked, s.Counts.Present + s.Counts.Late, s.Counts.HalfDay,
          s.Counts.Leave, s.Counts.Absent, s.Counts.Percentage, s.ParentName, s.ParentMobile }).ToList();
        return sheets.Write([new Sheet("Low attendance",
            ["Class", "Section", "Roll", "Student", "Adm. no.", "Days marked", "Present (incl. late)", "Half day", "Leave", "Absent", "Attendance %", "Parent", "Parent mobile"],
            rows, [$"Below {r.Threshold}% between {r.From:dd MMM yyyy} and {r.To:dd MMM yyyy}."])]);
    }

    // ---------------- scoping ----------------

    /// <summary>null = all sections (office); otherwise sections the teacher teaches or is class teacher of.</summary>
    private async Task<List<Guid>?> VisibleSectionIdsAsync(Guid sessionId, CancellationToken ct)
    {
        if (!caller.HasPermission(PermissionCatalog.Codes.AttendanceRead)) throw new ForbiddenException();
        if ((await access.GetScopeAsync(ct)).AllInSchool) return null;
        var uid = caller.UserId;
        var teacherIds = db.Teachers.Where(t => t.UserId == uid && t.IsActive).Select(t => t.Id);
        if (!await teacherIds.AnyAsync(ct)) throw new ForbiddenException("Attendance reports are for teachers and school staff.");
        return await db.TeacherAssignments.Where(a => teacherIds.Contains(a.TeacherId) && a.AcademicSessionId == sessionId).Select(a => a.SectionId)
            .Union(db.Sections.Where(s => s.AcademicSessionId == sessionId && s.ClassTeacherId != null && teacherIds.Contains(s.ClassTeacherId.Value)).Select(s => s.Id))
            .ToListAsync(ct);
    }

    private async Task<(string ClassName, string SectionName)> VisibleSectionAsync(Guid sectionId, CancellationToken ct)
    {
        var s = await db.Sections.AsNoTracking().Where(x => x.Id == sectionId)
            .Select(x => new { ClassName = x.Class.Name, x.Name, x.AcademicSessionId }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Section");
        var visible = await VisibleSectionIdsAsync(s.AcademicSessionId, ct);
        if (visible is not null && !visible.Contains(sectionId)) throw new NotFoundException("Section");
        return (s.ClassName, s.Name);
    }
}
