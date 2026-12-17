using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Attendance;

/// <summary>
/// Student attendance registers. Rules:
/// * Daily schools: the class teacher marks (any assigned teacher if the section has no class teacher).
///   Period-wise schools: any teacher assigned to the section marks their period; the day's status is derived. A teacher
///   covering a period (substitution) may mark that period; the timetable's subject for the period is suggested.
/// * Teachers work on today's register only. First marking is allowed all day; changes are allowed until the
///   school's cut-off time, or while the office has reopened the register (with a reason).
/// * Users with attendance.edit can mark or correct any date in an open session; corrections need a reason
///   and are written to the attendance log.
/// * Closed (locked) sessions are read-only for everyone.
/// </summary>
public sealed class StudentAttendanceService(IAppDbContext db, ICurrentUser caller, StudentAccessService access,
    AttendanceSettingsService settingsService, AttendanceCalendar calendar, IClock clock, Timetabling.TimetableLookup timetable, NotificationQueue notices)
{
    private const string AbsentNotice = "STUDENT_ABSENT";
    private Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
    private bool CanCorrect => caller.HasPermission(PermissionCatalog.Codes.AttendanceEdit);
    private bool CanMarkPerm => caller.HasPermission(PermissionCatalog.Codes.AttendanceMark) || CanCorrect;
    private Guid? _teacherId; private bool _teacherLoaded;

    // ---------------- Sections for a date ----------------

    public async Task<SectionsForDate> SectionsAsync(DateOnly? date, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var d = date ?? await calendar.TodayAsync(ct);
        var cal = await calendar.RangeAsync(d, d, ct);
        var session = await SessionForDateAsync(d, ct);
        if (session is null) return new SectionsForDate(d, false, cal.Holiday(d), settings.Mode, settings.PeriodsPerDay, []);

        var teacherId = await TeacherIdAsync(ct);
        var scope = await access.GetScopeAsync(ct);
        var sectionsQ = db.Sections.AsNoTracking().Where(s => s.AcademicSessionId == session.Id);
        if (!scope.AllInSchool)
        {
            if (teacherId is null) return new SectionsForDate(d, cal.IsWorkingDay(d), cal.Holiday(d), settings.Mode, settings.PeriodsPerDay, []);
            var mine = db.TeacherAssignments.Where(a => a.TeacherId == teacherId && a.AcademicSessionId == session.Id).Select(a => a.SectionId);
            var covering = db.SubstituteAssignments.Where(c => c.SubstituteTeacherId == teacherId && c.Date == d).Select(c => c.SectionId);
            sectionsQ = sectionsQ.Where(s => s.ClassTeacherId == teacherId || mine.Contains(s.Id) || (settings.Mode == AttendanceMode.PeriodWise && covering.Contains(s.Id)));
        }
        var sections = await sectionsQ.OrderBy(s => s.Class.DisplayOrder).ThenBy(s => s.Name)
            .Select(s => new { s.Id, s.ClassTeacherId, ClassName = s.Class.Name, s.Name }).ToListAsync(ct);
        var ids = sections.Select(s => s.Id).ToList();

        var strength = await RosterQuery(d).Where(e => ids.Contains(e.SectionId))
            .GroupBy(e => e.SectionId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var registers = await db.AttendanceRegisters.AsNoTracking().Where(r => ids.Contains(r.SectionId) && r.Date == d)
            .Select(r => new { r.SectionId, r.PeriodNumber, r.MarkedAt, r.MarkedByUserId }).ToListAsync(ct);
        var counts = await db.StudentAttendance.AsNoTracking().Where(a => ids.Contains(a.SectionId) && a.Date == d && a.PeriodNumber == 0)
            .GroupBy(a => new { a.SectionId, a.Status }).Select(g => new { g.Key.SectionId, g.Key.Status, Count = g.Count() }).ToListAsync(ct);
        var names = await UserNamesAsync(registers.Select(r => r.MarkedByUserId), ct);
        var assigned = teacherId is null ? [] : await db.TeacherAssignments
            .Where(a => a.TeacherId == teacherId && a.AcademicSessionId == session.Id).Select(a => a.SectionId).Distinct().ToListAsync(ct);
        var covers = teacherId is null || settings.Mode != AttendanceMode.PeriodWise ? [] : await db.SubstituteAssignments
            .Where(c => c.SubstituteTeacherId == teacherId && c.Date == d).Select(c => c.SectionId).Distinct().ToListAsync(ct);

        var list = sections.Select(s =>
        {
            int C(AttendanceStatus st) => counts.Where(c => c.SectionId == s.Id && c.Status == st).Sum(c => c.Count);
            var regs = registers.Where(r => r.SectionId == s.Id).ToList();
            var last = regs.MaxBy(r => r.MarkedAt);
            var canMark = !session.IsLocked && CanMarkPerm && (CanCorrect || (teacherId is not null && (TeacherMayMark(settings.Mode, s.ClassTeacherId, teacherId.Value, assigned.Contains(s.Id)) || covers.Contains(s.Id))));
            return new SectionAttendanceStatus(s.Id, s.ClassName, s.Name, strength.GetValueOrDefault(s.Id), s.ClassTeacherId == teacherId && teacherId is not null,
                canMark, regs.Count > 0, regs.Count(r => r.PeriodNumber > 0),
                C(AttendanceStatus.Present), C(AttendanceStatus.Absent), C(AttendanceStatus.Late), C(AttendanceStatus.Leave), C(AttendanceStatus.HalfDay),
                last?.MarkedAt, last is null ? null : names.GetValueOrDefault(last.MarkedByUserId));
        }).ToList();
        return new SectionsForDate(d, cal.IsWorkingDay(d), cal.Holiday(d), settings.Mode, settings.PeriodsPerDay, list);
    }

    // ---------------- Register sheet ----------------

    public async Task<AttendanceSheet> GetSheetAsync(Guid sectionId, DateOnly? date, int period, CancellationToken ct)
    {
        var d = date ?? await calendar.TodayAsync(ct);
        var ctx = await LoadContextAsync(sectionId, d, period, ct);
        if (!ctx.CanView) throw new NotFoundException("Section");

        var roster = await RosterAsync(sectionId, d, ct);
        var ids = roster.Select(r => r.StudentId).ToList();
        var marks = await db.StudentAttendance.AsNoTracking().Where(a => ids.Contains(a.StudentId) && a.Date == d && a.PeriodNumber == period)
            .ToDictionaryAsync(a => a.StudentId, ct);
        var onLeave = await ApprovedLeaveAsync(ids, d, ct);

        var rows = roster.Select(r =>
        {
            marks.TryGetValue(r.StudentId, out var m);
            var leave = onLeave.Contains(r.StudentId);
            return new SheetRow(r.StudentId, r.RollNumber, r.FullName, r.AdmissionNumber, r.PhotoFileId, m?.Status, m?.ArrivalTime, m?.Remarks,
                leave, m?.Status ?? (leave ? AttendanceStatus.Leave : AttendanceStatus.Present));
        }).ToList();
        var markedBy = ctx.Register is null ? null : (await UserNamesAsync([ctx.Register.MarkedByUserId], ct)).GetValueOrDefault(ctx.Register.MarkedByUserId);
        var subjectHint = ctx.Register?.SubjectId ?? (ctx.TimetableSubjectId is { } ts && ctx.Subjects.Any(x => x.SubjectId == ts) ? ts : null);
        return new AttendanceSheet(sectionId, ctx.ClassName, ctx.SectionName, d, period, subjectHint, ctx.Settings.Mode, ctx.Settings.PeriodsPerDay,
            ctx.IsWorkingDay, ctx.HolidayName, ctx.Register is not null, ctx.Register?.MarkedAt, markedBy,
            ctx.CanEdit, ctx.NeedsReason, ctx.LockedReason, ctx.Register?.ReopenedUntil, ctx.CanReopen, rows, ctx.Subjects);
    }

    public async Task<AttendanceSheet> SaveSheetAsync(SaveRegisterRequest req, CancellationToken ct)
    {
        var ctx = await LoadContextAsync(req.SectionId, req.Date, req.PeriodNumber, ct);
        if (!ctx.CanView) throw new NotFoundException("Section");
        if (!ctx.CanEdit) throw new BusinessRuleException(ctx.LockedReason ?? "You cannot mark this register.");
        if (ctx.NeedsReason && string.IsNullOrWhiteSpace(req.Reason))
            throw new BusinessRuleException("This register was already submitted. Give a reason for the correction.");

        Guid? subjectId = null;
        if (ctx.Settings.Mode == AttendanceMode.PeriodWise)
        {
            if (req.SubjectId is null || ctx.Subjects.All(s => s.SubjectId != req.SubjectId))
                throw new BusinessRuleException("Choose one of your subjects for this period.");
            subjectId = req.SubjectId;
        }

        var roster = await RosterAsync(req.SectionId, req.Date, ct);
        var rosterIds = roster.Select(r => r.StudentId).ToHashSet();
        var given = req.Entries.Select(e => e.StudentId).ToHashSet();
        if (given.Except(rosterIds).Any()) throw new BusinessRuleException("Some students are not on this section's roll for that date.");
        var missing = rosterIds.Except(given).Count();
        if (missing > 0) throw new BusinessRuleException($"Mark every student before submitting ({missing} not marked).");

        var now = clock.UtcNow;
        var reason = string.IsNullOrWhiteSpace(req.Reason) ? "Changed before the cut-off time" : req.Reason.Trim();
        var existing = await db.StudentAttendance.Where(a => rosterIds.Contains(a.StudentId) && a.Date == req.Date && a.PeriodNumber == req.PeriodNumber)
            .ToDictionaryAsync(a => a.StudentId, ct);
        var previousDay = await db.StudentAttendance.AsNoTracking().Where(a => rosterIds.Contains(a.StudentId) && a.Date == req.Date && a.PeriodNumber == 0)
            .ToDictionaryAsync(a => a.StudentId, a => a.Status, ct);

        foreach (var e in req.Entries)
        {
            var arrival = e.Status is AttendanceStatus.Late or AttendanceStatus.Present or AttendanceStatus.HalfDay ? e.ArrivalTime : null;
            var remarks = string.IsNullOrWhiteSpace(e.Remarks) ? null : e.Remarks.Trim();
            if (existing.TryGetValue(e.StudentId, out var row))
            {
                if (row.Status != e.Status)
                    db.AttendanceLogs.Add(new AttendanceLog { StudentAttendanceId = row.Id, PreviousStatus = row.Status, NewStatus = e.Status,
                        Reason = reason, ChangedBy = UserId, AuthorizedBy = ctx.ReopenedBy });
                row.Status = e.Status; row.ArrivalTime = arrival; row.Remarks = remarks; row.SectionId = req.SectionId;
                row.SubjectId = subjectId; row.MarkedByUserId = UserId;
            }
            else
            {
                db.StudentAttendance.Add(existing[e.StudentId] = new StudentAttendance
                {
                    StudentId = e.StudentId, SectionId = req.SectionId, AcademicSessionId = ctx.SessionId, Date = req.Date,
                    PeriodNumber = req.PeriodNumber, SubjectId = subjectId, Status = e.Status, ArrivalTime = arrival, Remarks = remarks, MarkedByUserId = UserId
                });
            }
        }

        if (ctx.Register is null)
            db.AttendanceRegisters.Add(new AttendanceRegister { SectionId = req.SectionId, AcademicSessionId = ctx.SessionId, Date = req.Date,
                PeriodNumber = req.PeriodNumber, SubjectId = subjectId, MarkedByUserId = UserId, MarkedAt = now });
        else
        {
            var reg = await db.AttendanceRegisters.FirstAsync(r => r.Id == ctx.Register.Id, ct);
            reg.MarkedByUserId = UserId; reg.MarkedAt = now; reg.SubjectId = subjectId;
        }

        // The day's status: the register itself (daily) or derived from all periods marked so far (period-wise).
        var dayStatus = new Dictionary<Guid, AttendanceStatus>();
        if (req.PeriodNumber == 0)
            foreach (var e in req.Entries) dayStatus[e.StudentId] = e.Status;
        else
        {
            var otherPeriods = await db.StudentAttendance.AsNoTracking()
                .Where(a => rosterIds.Contains(a.StudentId) && a.Date == req.Date && a.PeriodNumber > 0 && a.PeriodNumber != req.PeriodNumber)
                .Select(a => new { a.StudentId, a.PeriodNumber, a.Status }).ToListAsync(ct);
            var dayRows = await db.StudentAttendance.Where(a => rosterIds.Contains(a.StudentId) && a.Date == req.Date && a.PeriodNumber == 0)
                .ToDictionaryAsync(a => a.StudentId, ct);
            foreach (var e in req.Entries)
            {
                var periods = otherPeriods.Where(p => p.StudentId == e.StudentId).Select(p => (p.PeriodNumber, p.Status))
                    .Append((req.PeriodNumber, e.Status)).ToList();
                var status = AttendanceMath.DeriveDay(periods);
                dayStatus[e.StudentId] = status;
                var firstArrival = periods.MinBy(p => p.Item1).Item1 == req.PeriodNumber ? existing[e.StudentId].ArrivalTime : dayRows.GetValueOrDefault(e.StudentId)?.ArrivalTime;
                if (dayRows.TryGetValue(e.StudentId, out var day))
                {
                    if (day.Status != status && previousDay.ContainsKey(e.StudentId))
                        db.AttendanceLogs.Add(new AttendanceLog { StudentAttendanceId = day.Id, PreviousStatus = day.Status, NewStatus = status,
                            Reason = $"Day recalculated from period {req.PeriodNumber}: {reason}", ChangedBy = UserId, AuthorizedBy = ctx.ReopenedBy });
                    day.Status = status; day.SectionId = req.SectionId; day.MarkedByUserId = UserId; day.ArrivalTime = firstArrival;
                }
                else
                    db.StudentAttendance.Add(new StudentAttendance { StudentId = e.StudentId, SectionId = req.SectionId, AcademicSessionId = ctx.SessionId,
                        Date = req.Date, PeriodNumber = 0, Status = status, ArrivalTime = firstArrival, MarkedByUserId = UserId });
            }
        }

        if (ctx.Settings.NotifyParentsOnAbsence && req.Date == ctx.Today)
        {
            var newlyAbsent = dayStatus.Where(kv => kv.Value == AttendanceStatus.Absent
                && previousDay.GetValueOrDefault(kv.Key) != AttendanceStatus.Absent).Select(kv => kv.Key).ToList();
            await QueueAbsenceNoticesAsync(newlyAbsent, roster, req.Date, ct);
        }

        await db.SaveChangesAsync(ct);
        return await GetSheetAsync(req.SectionId, req.Date, req.PeriodNumber, ct);
    }

    /// <summary>Lets the teacher change today's register again until the end of the day (after the cut-off).</summary>
    public async Task<AttendanceSheet> ReopenAsync(ReopenRegisterRequest req, CancellationToken ct)
    {
        if (!CanCorrect) throw new ForbiddenException();
        var today = await calendar.TodayAsync(ct);
        if (req.Date != today) throw new BusinessRuleException("Only today's register can be reopened for the teacher. Correct earlier dates directly.");
        var reg = await db.AttendanceRegisters.FirstOrDefaultAsync(r => r.SectionId == req.SectionId && r.Date == req.Date && r.PeriodNumber == req.PeriodNumber, ct)
                  ?? throw new BusinessRuleException("This register has not been marked yet, so it is not locked.");
        reg.ReopenedUntil = await calendar.EndOfDayUtcAsync(today, ct);
        reg.ReopenedBy = UserId;
        await db.SaveChangesAsync(ct);
        return await GetSheetAsync(req.SectionId, req.Date, req.PeriodNumber, ct);
    }

    public async Task<IReadOnlyList<CorrectionItem>> CorrectionsAsync(Guid sectionId, DateOnly date, CancellationToken ct)
    {
        var ctx = await LoadContextAsync(sectionId, date, 0, ct, ignoreMode: true);
        if (!ctx.CanView) throw new NotFoundException("Section");
        var logs = await db.AttendanceLogs.AsNoTracking()
            .Where(l => l.StudentAttendance.SectionId == sectionId && l.StudentAttendance.Date == date)
            .OrderByDescending(l => l.CreatedAt)
            .Select(l => new { l.StudentAttendance.StudentId, l.StudentAttendance.Student.FirstName, l.StudentAttendance.Student.LastName,
                l.StudentAttendance.PeriodNumber, l.PreviousStatus, l.NewStatus, l.Reason, l.ChangedBy, l.AuthorizedBy, l.CreatedAt })
            .ToListAsync(ct);
        var names = await UserNamesAsync(logs.Select(l => l.ChangedBy).Concat(logs.Where(l => l.AuthorizedBy != null).Select(l => l.AuthorizedBy!.Value)), ct);
        return logs.Select(l => new CorrectionItem(l.StudentId, l.LastName is null ? l.FirstName : $"{l.FirstName} {l.LastName}", l.PeriodNumber,
            l.PreviousStatus, l.NewStatus, l.Reason, names.GetValueOrDefault(l.ChangedBy) ?? "—",
            l.AuthorizedBy is null ? null : names.GetValueOrDefault(l.AuthorizedBy.Value), l.CreatedAt)).ToList();
    }

    // ---------------- Student summary ----------------

    public async Task<StudentAttendanceSummary> StudentSummaryAsync(Guid studentId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        await access.EnsureCanAccessStudentAsync(studentId, ct);
        var settings = await settingsService.GetAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var f = from ?? new DateOnly(today.Year, today.Month, 1);
        var t = to ?? f.AddMonths(1).AddDays(-1);
        if (t < f) throw new BusinessRuleException("'to' must be on or after 'from'.");
        if (t.DayNumber - f.DayNumber > 370) throw new BusinessRuleException("The range cannot exceed one year.");

        var student = await db.Students.AsNoTracking().Where(s => s.Id == studentId).Select(s => new { s.FirstName, s.LastName }).FirstAsync(ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct);
        var cal = await calendar.RangeAsync(f, t, ct);
        var rows = await db.StudentAttendance.AsNoTracking().Where(a => a.StudentId == studentId && a.PeriodNumber == 0 && a.Date >= f && a.Date <= t)
            .ToDictionaryAsync(a => a.Date, ct);

        var days = cal.Dates().Select(d =>
        {
            rows.TryGetValue(d, out var r);
            return new DayMark(d, cal.Kind(d, session?.StartDate), r?.Status, r?.ArrivalTime, r?.Remarks, cal.Holiday(d));
        }).ToList();
        var range = AttendanceMath.Count(rows.Values.Select(r => r.Status), settings.CountLeaveAsPresent);

        var sessionCounts = new AttendanceCounts(0, 0, 0, 0, 0, 0, null);
        if (session is not null)
        {
            var statuses = await db.StudentAttendance.AsNoTracking()
                .Where(a => a.StudentId == studentId && a.PeriodNumber == 0 && a.AcademicSessionId == session.Id).Select(a => a.Status).ToListAsync(ct);
            sessionCounts = AttendanceMath.Count(statuses, settings.CountLeaveAsPresent);
        }
        return new StudentAttendanceSummary(studentId, student.LastName is null ? student.FirstName : $"{student.FirstName} {student.LastName}",
            f, t, cal.WorkingDays(t < today ? t : today), range, sessionCounts, settings.LowAttendanceThreshold, days);
    }

    // ---------------- context & rules ----------------

    private sealed record RegisterContext(
        bool CanView, bool CanEdit, bool NeedsReason, string? LockedReason, bool CanReopen, Guid? ReopenedBy,
        string ClassName, string SectionName, Guid SessionId, DateOnly Today, bool IsWorkingDay, string? HolidayName,
        AttendanceRegister? Register, AttendanceSettings Settings, IReadOnlyList<SubjectOption> Subjects, Guid? TimetableSubjectId = null);

    private async Task<RegisterContext> LoadContextAsync(Guid sectionId, DateOnly date, int period, CancellationToken ct, bool ignoreMode = false)
    {
        var settings = await settingsService.GetAsync(ct);
        var section = await db.Sections.AsNoTracking().Where(s => s.Id == sectionId)
            .Select(s => new { s.Id, s.ClassId, s.ClassTeacherId, ClassName = s.Class.Name, s.Name, s.AcademicSessionId,
                SessionLocked = s.AcademicSession.IsLocked, s.AcademicSession.StartDate, s.AcademicSession.EndDate })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Section");

        var today = await calendar.TodayAsync(ct);
        var cal = await calendar.RangeAsync(date, date, ct);
        var teacherId = await TeacherIdAsync(ct);
        var assigned = teacherId is not null && await db.TeacherAssignments.AnyAsync(a => a.TeacherId == teacherId && a.SectionId == sectionId, ct);
        var isClassTeacher = teacherId is not null && section.ClassTeacherId == teacherId;
        // The timetable's cell for this period, and whether this teacher covers it today.
        var cell = settings.Mode == AttendanceMode.PeriodWise && period > 0 ? await timetable.CellAsync(sectionId, date, period, ct) : null;
        var covering = teacherId is not null && cell?.SubstituteTeacherId == teacherId;
        var scope = await access.GetScopeAsync(ct);
        var canView = caller.HasPermission(PermissionCatalog.Codes.AttendanceRead) && (scope.AllInSchool || assigned || isClassTeacher || covering) || CanCorrect;

        var register = await db.AttendanceRegisters.AsNoTracking()
            .FirstOrDefaultAsync(r => r.SectionId == sectionId && r.Date == date && r.PeriodNumber == period, ct);

        var subjects = new List<SubjectOption>();
        if (settings.Mode == AttendanceMode.PeriodWise)
        {
            var classSubjects = db.ClassSubjects.Where(cs => cs.ClassId == section.ClassId && cs.AcademicSessionId == section.AcademicSessionId).Select(cs => cs.SubjectId);
            var q = db.Subjects.AsNoTracking().Where(s => classSubjects.Contains(s.Id));
            if (covering && cell?.SubjectId is { } coverSubject && !CanCorrect && !isClassTeacher) q = q.Where(s => s.Id == coverSubject);
            else if (!CanCorrect && !isClassTeacher && !covering)
            {
                var mine = db.TeacherAssignments.Where(a => a.TeacherId == teacherId && a.SectionId == sectionId).Select(a => a.SubjectId);
                q = q.Where(s => mine.Contains(s.Id));
            }
            subjects = await q.OrderBy(s => s.Name).Select(s => new SubjectOption(s.Id, s.Code, s.Name)).ToListAsync(ct);
        }

        string? locked = null;
        var needsReason = false;
        var teacherAllowed = teacherId is not null && CanMarkPerm && (TeacherMayMark(settings.Mode, section.ClassTeacherId, teacherId.Value, assigned) || covering);
        var canMarkSection = CanCorrect || teacherAllowed;

        var modeOk = ignoreMode || (settings.Mode == AttendanceMode.Daily ? period == 0 : period >= 1 && period <= settings.PeriodsPerDay);
        if (!modeOk) locked = settings.Mode == AttendanceMode.Daily ? "This school marks attendance once a day." : $"Choose a period between 1 and {settings.PeriodsPerDay}.";
        else if (section.SessionLocked) locked = "This academic session is closed, so its attendance is read-only.";
        else if (date < section.StartDate || date > section.EndDate) locked = "This date is outside the academic session.";
        else if (date > today) locked = "Attendance cannot be marked for a future date.";
        else if (!cal.IsWorkingDay(date)) locked = cal.Holiday(date) is { } h ? $"{date:dd MMM yyyy} is a holiday ({h})." : $"{date:dddd}s are not working days.";
        else if (!canMarkSection) locked = settings.Mode == AttendanceMode.Daily ? "Only the class teacher or the office can mark this section." : "Only teachers of this section or the office can mark it.";
        else if (!ignoreMode && await OtherKindMarkedAsync(sectionId, date, period, ct)) locked = settings.Mode == AttendanceMode.Daily
            ? "This day was marked period-wise before the school changed its attendance mode."
            : "This day was marked as a whole day before the school switched to period-wise attendance.";
        else
        {
            var nowLocal = await calendar.LocalNowAsync(ct);
            var beforeCutoff = settings.TeacherCutoffTime is null || TimeOnly.FromDateTime(nowLocal) < settings.TeacherCutoffTime;
            var reopened = register?.ReopenedUntil is { } until && until > clock.UtcNow;
            var freeWindow = date == today && (register is null || beforeCutoff);
            if (CanCorrect) needsReason = register is not null && !freeWindow;
            else if (date != today) locked = "Registers from earlier days can be corrected by the office only.";
            else if (!freeWindow && !reopened) locked = $"Locked at {settings.TeacherCutoffTime:HH\\:mm}. Ask the office to reopen it if something needs changing.";
            else needsReason = register is not null && !freeWindow;
        }

        var canReopen = CanCorrect && register is not null && date == today && !section.SessionLocked
                        && settings.TeacherCutoffTime is not null && register.ReopenedUntil is null;
        return new RegisterContext(canView, locked is null, needsReason, locked, canReopen,
            register?.ReopenedUntil > clock.UtcNow && !CanCorrect ? register.ReopenedBy : null,
            section.ClassName, section.Name, section.AcademicSessionId, today, cal.IsWorkingDay(date), cal.Holiday(date), register, settings, subjects, cell?.SubjectId);
    }

    private static bool TeacherMayMark(AttendanceMode mode, Guid? classTeacherId, Guid teacherId, bool assigned) =>
        mode == AttendanceMode.Daily ? classTeacherId == teacherId || (classTeacherId is null && assigned) : assigned || classTeacherId == teacherId;

    private async Task<bool> OtherKindMarkedAsync(Guid sectionId, DateOnly date, int period, CancellationToken ct) =>
        period == 0
            ? await db.AttendanceRegisters.AnyAsync(r => r.SectionId == sectionId && r.Date == date && r.PeriodNumber > 0, ct)
            : await db.AttendanceRegisters.AnyAsync(r => r.SectionId == sectionId && r.Date == date && r.PeriodNumber == 0, ct);

    private async Task<Guid?> TeacherIdAsync(CancellationToken ct)
    {
        if (_teacherLoaded) return _teacherId;
        _teacherLoaded = true;
        if (caller.UserId is not { } uid) return null;
        return _teacherId = await db.Teachers.Where(t => t.UserId == uid && t.IsActive).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
    }

    private async Task<AcademicSession?> SessionForDateAsync(DateOnly d, CancellationToken ct) =>
        await db.AcademicSessions.AsNoTracking().Where(s => s.StartDate <= d && s.EndDate >= d)
            .OrderByDescending(s => s.IsCurrent).FirstOrDefaultAsync(ct);

    /// <summary>Students on a section's roll on a given date (includes pupils who left later, for corrections of past days).</summary>
    internal IQueryable<StudentEnrollment> RosterQuery(DateOnly d) =>
        db.StudentEnrollments.Where(e => e.EnrolledOn <= d && (e.LeftOn == null || e.LeftOn >= d)
                                         && (e.LeftOn != null || e.Student.Status == StudentStatus.Active));

    internal sealed record RosterRow(Guid StudentId, int? RollNumber, string FullName, string AdmissionNumber, Guid? PhotoFileId);

    internal async Task<List<RosterRow>> RosterAsync(Guid sectionId, DateOnly d, CancellationToken ct)
    {
        var rows = await RosterQuery(d).AsNoTracking().Where(e => e.SectionId == sectionId)
            .OrderBy(e => e.RollNumber == null).ThenBy(e => e.RollNumber).ThenBy(e => e.Student.FirstName)
            .Select(e => new { e.StudentId, e.RollNumber, e.Student.FirstName, e.Student.LastName, e.Student.AdmissionNumber, e.Student.PhotoFileId })
            .ToListAsync(ct);
        return rows.Select(r => new RosterRow(r.StudentId, r.RollNumber, r.LastName is null ? r.FirstName : $"{r.FirstName} {r.LastName}",
            r.AdmissionNumber, StudentService.ParseId(r.PhotoFileId))).ToList();
    }

    private async Task<HashSet<Guid>> ApprovedLeaveAsync(IReadOnlyCollection<Guid> ids, DateOnly d, CancellationToken ct) =>
        (await db.LeaveApplications.AsNoTracking()
            .Where(l => ids.Contains(l.StudentId) && l.Status == LeaveStatus.Approved && l.FromDate <= d && l.ToDate >= d)
            .Select(l => l.StudentId).ToListAsync(ct)).ToHashSet();

    private async Task<Dictionary<Guid, string>> UserNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return [];
        return await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => list.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
    }

    /// <summary>
    /// Tells each parent with a login (in their language), on the channels the school chose for attendance notices.
    /// One notice per student per day, even if the register is saved again.
    /// </summary>
    private async Task QueueAbsenceNoticesAsync(IReadOnlyCollection<Guid> studentIds, IReadOnlyList<RosterRow> roster, DateOnly date, CancellationToken ct)
    {
        if (studentIds.Count == 0) return;
        var parents = await db.ParentStudentMappings.AsNoTracking()
            .Where(m => studentIds.Contains(m.StudentId) && m.Parent.UserId != null)
            .Select(m => new { m.StudentId, UserId = m.Parent.UserId!.Value }).ToListAsync(ct);
        foreach (var g in parents.GroupBy(p => p.StudentId))
        {
            var name = roster.First(r => r.StudentId == g.Key).FullName;
            await notices.AddAsync(g.Select(p => p.UserId), new Notice(AbsentNotice, "Absent today", $"{name} was marked absent on {date:dd MMM yyyy}.",
                "आज अनुपस्थित", $"{name} को {date:dd-MM-yyyy} को अनुपस्थित दर्ज किया गया है।", new { studentId = g.Key, date = date.ToString("yyyy-MM-dd") }), ct);
        }
    }
}
