using FluentValidation;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Mobile;

// ---------------- Contracts ----------------

/// <summary>A module that isn't live yet; apps show an honest empty state naming the phase that delivers it.</summary>
public sealed record UpcomingModule(string Key, int Phase);

public sealed record ChildSummary(Guid StudentId, string FullName, string AdmissionNumber, Guid? PhotoFileId, string? ClassName, string? SectionName,
    int? RollNumber, string Relationship, bool CanPayFees, StudentStatus Status);

public sealed record SubjectTeacher(Guid SubjectId, string SubjectCode, string SubjectName, string? TeacherName, int PeriodsPerWeek);

public sealed record SessionProgress(string SessionName, DateOnly StartDate, DateOnly EndDate, int WorkingDaysSoFar, int WorkingDaysTotal);

public sealed record StudentDashboard(
    Guid StudentId, string FullName, string AdmissionNumber, Guid? PhotoFileId, string? ClassName, string? SectionName, int? RollNumber,
    Guid? SectionId, string? ClassTeacherName, SessionProgress? Session, bool TodayIsHoliday, string? TodayHolidayName,
    IReadOnlyList<SubjectTeacher> Subjects, IReadOnlyList<CalendarEntry> Upcoming, IReadOnlyList<UpcomingModule> ComingSoon,
    AttendanceSnapshot? Attendance, HomeworkSnapshot? Homework, ExamSnapshot? Exams, FeeSnapshot? Fees);

/// <summary>Dues at a glance for the student/parent home screen (amounts computed on the server).</summary>
public sealed record FeeSnapshot(decimal Outstanding, decimal Overdue, DateOnly? NextDueDate, decimal NextDueAmount, DateTime? LastPaidAt, decimal LastPaidAmount);

/// <summary>Next papers and the latest published result, for the student home screen.</summary>
public sealed record ExamSnapshot(IReadOnlyList<Exams.UpcomingPaper> NextPapers, Exams.PublishedResult? LatestResult);

/// <summary>What's due, for the student home screen.</summary>
public sealed record HomeworkSnapshot(int DueToday, int Overdue, int Pending, IReadOnlyList<Learning.HomeworkListItem> Next);

/// <summary>Today's mark and percentages for the student home screen.</summary>
public sealed record AttendanceSnapshot(AttendanceStatus? Today, AttendanceCounts Month, AttendanceCounts Session, decimal Threshold, int PendingLeaveRequests);

public sealed record SectionToMark(Guid SectionId, string ClassName, string SectionName, int Strength, bool Marked, int Present, int Absent, int OnLeave);

public sealed record TeachingSection(Guid SectionId, string ClassName, string SectionName, int StudentCount, bool IsClassTeacher,
    IReadOnlyList<string> Subjects, int PeriodsPerWeek);

public sealed record TeacherDashboard(Guid TeacherId, string FullName, string EmployeeCode, Guid? PhotoFileId, string? SessionName,
    IReadOnlyList<TeachingSection> Sections, int TotalStudents, int PeriodsPerWeek, string? ClassTeacherOf, bool TodayIsHoliday,
    string? TodayHolidayName, IReadOnlyList<CalendarEntry> Upcoming, IReadOnlyList<UpcomingModule> ComingSoon,
    IReadOnlyList<SectionToMark> AttendanceToday, int LeaveRequestsToReview, int SubmissionsToEvaluate, int HomeworkDueThisWeek, int MarksSheetsToComplete);

public sealed record RegisterDeviceRequest(string Token, string Platform);
public sealed record PreferencesRequest(string Language);

public sealed class RegisterDeviceValidator : AbstractValidator<RegisterDeviceRequest>
{
    public RegisterDeviceValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Platform).Must(p => p is "android" or "ios" or "web");
    }
}

public sealed class PreferencesValidator : AbstractValidator<PreferencesRequest>
{
    public PreferencesValidator() => RuleFor(x => x.Language).Must(l => l is "en" or "hi").WithMessage("Language must be 'en' or 'hi'.");
}

/// <summary>
/// "Me" endpoints for the mobile apps. Everything is resolved from the signed-in user: a student sees themselves,
/// a parent sees linked children, a teacher sees the sections they teach. Ids from the client are only used to pick
/// among those, and are checked through StudentAccessService.
/// </summary>
public sealed class MeService(IAppDbContext db, ICurrentUser caller, StudentAccessService access, CalendarService calendar,
    SchoolProfileService profile, ICurrentTenant tenant, IClock clock, ISessionInvalidator sessions,
    StudentAttendanceService attendance, StudentLeaveService studentLeave, Learning.HomeworkService homework,
    Exams.ResultService results, Exams.MarksService marks, Fees.StudentFeeService fees, Fees.FeeAccess feeAccess)
{
    // Modules delivered in later phases. Remove an entry when the module ships and fill its dashboard field instead.
    private static readonly UpcomingModule[] StudentModules = [];   // notices and messages shipped in Phase 12 (their own screens)
    private static readonly UpcomingModule[] TeacherModules = [];

    private Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");

    public async Task<IReadOnlyList<ChildSummary>> ChildrenAsync(CancellationToken ct)
    {
        var current = await CurrentSessionIdAsync(ct);
        var rows = await db.ParentStudentMappings.AsNoTracking().Where(m => m.Parent.UserId == UserId)
            .OrderBy(m => m.Student.FirstName)
            .Select(m => new
            {
                m.StudentId, m.Student.FirstName, m.Student.LastName, m.Student.AdmissionNumber, m.Student.PhotoFileId, m.Relationship, m.CanPayFees, m.Student.Status,
                E = m.Student.Enrollments.Where(e => e.AcademicSessionId == current).Select(e => new { C = e.Section.Class.Name, S = e.Section.Name, e.RollNumber }).FirstOrDefault()
            }).ToListAsync(ct);
        return rows.Select(r => new ChildSummary(r.StudentId, r.LastName is null ? r.FirstName : $"{r.FirstName} {r.LastName}", r.AdmissionNumber,
            StudentService.ParseId(r.PhotoFileId), r.E?.C, r.E?.S, r.E?.RollNumber, r.Relationship, r.CanPayFees, r.Status)).ToList();
    }

    /// <summary>For a student: themselves. For a parent: the given child (default: first active child).</summary>
    public async Task<StudentDashboard> StudentDashboardAsync(Guid? studentId, CancellationToken ct)
    {
        var id = await ResolveStudentAsync(studentId, ct);
        var s = await db.Students.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.IsCurrent, ct);
        var enrollment = session is null ? null : await db.StudentEnrollments.AsNoTracking()
            .Where(e => e.StudentId == id && e.AcademicSessionId == session.Id)
            .Select(e => new { e.SectionId, e.RollNumber, ClassId = e.Section.ClassId, ClassName = e.Section.Class.Name, SectionName = e.Section.Name, e.Section.ClassTeacherId })
            .FirstOrDefaultAsync(ct);

        IReadOnlyList<SubjectTeacher> subjects = [];
        string? classTeacher = null;
        if (enrollment is not null && session is not null)
        {
            classTeacher = enrollment.ClassTeacherId is null ? null
                : await db.Teachers.Where(t => t.Id == enrollment.ClassTeacherId).Select(t => t.FullName).FirstOrDefaultAsync(ct);
            subjects = await (from cs in db.ClassSubjects.AsNoTracking()
                              where cs.ClassId == enrollment.ClassId && cs.AcademicSessionId == session.Id
                              join sub in db.Subjects on cs.SubjectId equals sub.Id
                              join a in db.TeacherAssignments.Where(a => a.SectionId == enrollment.SectionId) on cs.SubjectId equals a.SubjectId into aj
                              from a in aj.DefaultIfEmpty()
                              orderby sub.Name
                              select new SubjectTeacher(sub.Id, sub.Code, sub.Name, a == null ? null : a.Teacher.FullName, cs.PeriodsPerWeek)).ToListAsync(ct);
        }

        var (progress, holidayToday, upcoming) = await CalendarBitsAsync(session, ct);
        return new StudentDashboard(s.Id, StudentService.FullName(s), s.AdmissionNumber, StudentService.ParseId(s.PhotoFileId), enrollment?.ClassName,
            enrollment?.SectionName, enrollment?.RollNumber, enrollment?.SectionId, classTeacher, progress, holidayToday is not null, holidayToday,
            subjects, upcoming, StudentModules, await SnapshotAsync(id, ct), await HomeworkSnapshotAsync(id, ct), await ExamSnapshotAsync(id, ct), await FeeSnapshotAsync(id, ct));
    }

    public async Task<TeacherDashboard> TeacherDashboardAsync(CancellationToken ct)
    {
        var teacher = await db.Teachers.AsNoTracking().FirstOrDefaultAsync(t => t.UserId == UserId && t.IsActive, ct)
                      ?? throw new NotFoundException("Teacher profile");
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.IsCurrent, ct);
        var sections = new List<TeachingSection>();
        string? classOf = null;
        if (session is not null)
        {
            var assignments = await db.TeacherAssignments.AsNoTracking().Where(a => a.TeacherId == teacher.Id && a.AcademicSessionId == session.Id)
                .Select(a => new { a.SectionId, a.SubjectId, Subject = a.Subject.Name, ClassId = a.Section.ClassId }).ToListAsync(ct);
            var classTeacherSection = await db.Sections.AsNoTracking().Where(s => s.ClassTeacherId == teacher.Id && s.AcademicSessionId == session.Id)
                .Select(s => s.Id).FirstOrDefaultAsync(ct);
            var sectionIds = assignments.Select(a => a.SectionId).Append(classTeacherSection).Where(x => x != Guid.Empty).Distinct().ToList();
            var info = await db.Sections.AsNoTracking().Where(s => sectionIds.Contains(s.Id))
                .Select(s => new { s.Id, s.ClassId, ClassName = s.Class.Name, s.Name, Order = s.Class.DisplayOrder,
                    Count = db.StudentEnrollments.Count(e => e.SectionId == s.Id && e.Student.Status == StudentStatus.Active) }).ToListAsync(ct);
            var periods = await db.ClassSubjects.AsNoTracking().Where(cs => cs.AcademicSessionId == session.Id)
                .Select(cs => new { cs.ClassId, cs.SubjectId, cs.PeriodsPerWeek }).ToListAsync(ct);

            foreach (var s in info.OrderBy(x => x.Order).ThenBy(x => x.Name))
            {
                var mine = assignments.Where(a => a.SectionId == s.Id).ToList();
                sections.Add(new TeachingSection(s.Id, s.ClassName, s.Name, s.Count, s.Id == classTeacherSection,
                    mine.Select(a => a.Subject).Order().ToList(),
                    mine.Sum(a => periods.FirstOrDefault(p => p.ClassId == s.ClassId && p.SubjectId == a.SubjectId)?.PeriodsPerWeek ?? 0)));
                if (s.Id == classTeacherSection) classOf = $"{s.ClassName} {s.Name}";
            }
        }
        var (_, holidayToday, upcoming) = await CalendarBitsAsync(session, ct);
        var today = await attendance.SectionsAsync(null, ct);
        var toMark = today.IsWorkingDay
            ? today.Sections.Where(x => x.CanMark).Select(x => new SectionToMark(x.SectionId, x.ClassName, x.SectionName, x.Strength, x.Marked, x.Present + x.Late + x.HalfDay, x.Absent, x.OnLeave)).ToList()
            : [];
        var toReview = (await studentLeave.ListAsync(LeaveStatus.Pending, null, 1, 100, ct)).Items.Count(i => i.CanReview);
        return new TeacherDashboard(teacher.Id, teacher.FullName, teacher.EmployeeCode, StudentService.ParseId(teacher.PhotoFileId), session?.Name, sections,
            sections.Sum(s => s.StudentCount), sections.Sum(s => s.PeriodsPerWeek), classOf, holidayToday is not null, holidayToday, upcoming, TeacherModules,
            toMark, toReview,
            await db.AssignmentSubmissions.CountAsync(x => x.Assignment.Homework.TeacherId == teacher.Id && (x.Status == SubmissionStatus.Submitted || x.Status == SubmissionStatus.Late), ct),
            await db.Homework.CountAsync(h => h.TeacherId == teacher.Id && h.DueAt >= clock.UtcNow && h.DueAt <= clock.UtcNow.AddDays(7), ct),
            caller.HasPermission(Domain.Authorization.PermissionCatalog.Codes.ExamsRead)
                ? (await marks.ListAsync(null, ResultStatus.Draft, ct)).Count(x => x.CanEdit && x.ExamDate <= DateOnly.FromDateTime(clock.UtcNow)) : 0);
    }

    // ---------------- Devices & preferences ----------------

    /// <summary>Stores the FCM/APNs token for push notifications (sending arrives with Phase 12). A token moves to the latest user.</summary>
    public async Task RegisterDeviceAsync(RegisterDeviceRequest req, CancellationToken ct)
    {
        var existing = await db.DeviceTokens.FirstOrDefaultAsync(d => d.Token == req.Token, ct);
        if (existing is null) db.DeviceTokens.Add(new DeviceToken { UserId = UserId, Token = req.Token, Platform = req.Platform, LastSeenAt = clock.UtcNow });
        else { existing.UserId = UserId; existing.Platform = req.Platform; existing.LastSeenAt = clock.UtcNow; }
        await db.SaveChangesAsync(ct);
    }

    public async Task UnregisterDeviceAsync(string token, CancellationToken ct)
    {
        var existing = await db.DeviceTokens.FirstOrDefaultAsync(d => d.Token == token && d.UserId == UserId, ct);
        if (existing is null) return;
        db.DeviceTokens.Remove(existing);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetPreferencesAsync(PreferencesRequest req, CancellationToken ct)
    {
        var user = await db.Users.IgnoreQueryFilters().FirstAsync(u => u.Id == UserId, ct);
        user.PreferredLanguage = req.Language;
        await db.SaveChangesAsync(ct);
        sessions.Invalidate(UserId);
    }

    // ---------------- helpers ----------------

    private async Task<FeeSnapshot?> FeeSnapshotAsync(Guid studentId, CancellationToken ct)
    {
        if (!await feeAccess.CanSeeAsync(studentId, ct)) return null;
        var demands = await fees.DemandsAsync(studentId, await CurrentSessionIdAsync(ct), ct);
        var sum = await fees.SummaryOfAsync(demands, ct);
        var last = await db.FeePayments.AsNoTracking().Where(p => p.StudentId == studentId && p.ReversalOfPaymentId == null && p.Status != Domain.Enums.PaymentStatus.Cancelled)
            .OrderByDescending(p => p.PaidAt).Select(p => new { p.PaidAt, p.Amount }).FirstOrDefaultAsync(ct);
        return new FeeSnapshot(sum.Outstanding, sum.Overdue, sum.NextDueDate, sum.NextDueAmount, last?.PaidAt, last?.Amount ?? 0);
    }

    private async Task<ExamSnapshot?> ExamSnapshotAsync(Guid studentId, CancellationToken ct)
    {
        if (!caller.HasPermission(Domain.Authorization.PermissionCatalog.Codes.ExamsRead)) return null;
        var x = await results.ForStudentAsync(studentId, ct);
        return new ExamSnapshot(x.Upcoming.Take(3).ToList(), x.Results.OrderByDescending(r => r.PublishedAt).FirstOrDefault());
    }

    private async Task<HomeworkSnapshot?> HomeworkSnapshotAsync(Guid studentId, CancellationToken ct)
    {
        if (!caller.HasPermission(Domain.Authorization.PermissionCatalog.Codes.HomeworkRead)) return null;
        var pending = await homework.ForStudentAsync(studentId, "pending", 1, 50, ct);
        var overdue = await homework.ForStudentAsync(studentId, "overdue", 1, 1, ct);
        var tzId = await db.Schools.Where(s => s.Id == tenant.SchoolId).Select(s => s.TimeZone).FirstAsync(ct);
        var tz = TimeZoneInfo.FindSystemTimeZoneById(tzId);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(clock.UtcNow, tz));
        var dueToday = pending.Items.Count(h => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(h.DueAt, tz)) == today);
        return new HomeworkSnapshot(dueToday, overdue.TotalCount, pending.TotalCount, pending.Items.Take(3).ToList());
    }

    private async Task<AttendanceSnapshot?> SnapshotAsync(Guid studentId, CancellationToken ct)
    {
        if (!caller.HasPermission(Domain.Authorization.PermissionCatalog.Codes.AttendanceRead)) return null;
        var month = await attendance.StudentSummaryAsync(studentId, null, null, ct);
        var tzId = await db.Schools.Where(s => s.Id == tenant.SchoolId).Select(s => s.TimeZone).FirstAsync(ct);
        var todayDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(tzId)));
        var today = month.Days.FirstOrDefault(d => d.Kind == "working" && d.Date == todayDate);
        var pending = await db.LeaveApplications.CountAsync(l => l.StudentId == studentId && l.Status == LeaveStatus.Pending, ct);
        return new AttendanceSnapshot(today?.Status, month.Range, month.Session, month.Threshold, pending);
    }

    private async Task<Guid> ResolveStudentAsync(Guid? requested, CancellationToken ct)
    {
        if (requested is { } id)
        {
            await access.EnsureCanAccessStudentAsync(id, ct);
            return id;
        }
        var own = await db.Students.Where(s => s.UserId == UserId).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        if (own is not null) return own.Value;
        var child = await db.ParentStudentMappings.Where(m => m.Parent.UserId == UserId)
            .OrderBy(m => m.Student.Status == StudentStatus.Active ? 0 : 1).ThenBy(m => m.Student.FirstName)
            .Select(m => (Guid?)m.StudentId).FirstOrDefaultAsync(ct);
        return child ?? throw new NotFoundException("Student");
    }

    private async Task<(SessionProgress?, string?, IReadOnlyList<CalendarEntry>)> CalendarBitsAsync(AcademicSession? session, CancellationToken ct)
    {
        var tzId = await db.Schools.Where(s => s.Id == tenant.SchoolId).Select(s => s.TimeZone).FirstOrDefaultAsync(ct) ?? "Asia/Kolkata";
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(tzId)));
        var upcoming = await calendar.GetCalendarAsync(today, today.AddDays(45), ct);
        var holiday = upcoming.Entries.FirstOrDefault(e => e.Kind == "holiday" && e.From <= today && e.To >= today)?.Title;

        SessionProgress? progress = null;
        if (session is not null)
        {
            var total = await calendar.GetCalendarAsync(session.StartDate, session.EndDate, ct);
            var end = today < session.StartDate ? session.StartDate.AddDays(-1) : today > session.EndDate ? session.EndDate : today;
            var soFar = end < session.StartDate ? 0 : (await calendar.GetCalendarAsync(session.StartDate, end, ct)).WorkingDays;
            progress = new SessionProgress(session.Name, session.StartDate, session.EndDate, soFar, total.WorkingDays);
        }
        return (progress, holiday, upcoming.Entries.Take(10).ToList());
    }

    private async Task<Guid?> CurrentSessionIdAsync(CancellationToken ct) =>
        await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
}
