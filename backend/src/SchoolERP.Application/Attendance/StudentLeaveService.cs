using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Attendance;

/// <summary>
/// Leave requests for students, raised by a linked parent (or recorded by the office).
/// Reviewed by the student's class teacher or anyone holding leave.approve. Approval turns matching "Absent"
/// days into "Leave" (logged as a correction) and pre-fills "Leave" on registers not yet marked.
/// </summary>
public sealed class StudentLeaveService(IAppDbContext db, ICurrentUser caller, StudentAccessService access,
    AttendanceSettingsService settingsService, AttendanceCalendar calendar, IClock clock)
{
    private Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
    private bool IsApprover => caller.HasPermission(PermissionCatalog.Codes.LeaveApprove);
    private bool IsOffice => caller.HasPermission(PermissionCatalog.Codes.AttendanceEdit);

    public async Task<PagedResult<StudentLeaveItem>> ListAsync(LeaveStatus? status, Guid? studentId, int page, int pageSize, CancellationToken ct)
    {
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var q = await VisibleAsync(ct);
        if (status is not null) q = q.Where(l => l.Status == status);
        if (studentId is not null) q = q.Where(l => l.StudentId == studentId);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderBy(l => l.Status == LeaveStatus.Pending ? 0 : 1).ThenByDescending(l => l.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize).Select(l => l.Id).ToListAsync(ct);
        return new PagedResult<StudentLeaveItem>(await ProjectAsync(rows, ct), page, pageSize, total);
    }

    public async Task<StudentLeaveItem> ApplyAsync(ApplyStudentLeaveRequest req, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var isParent = await db.ParentStudentMappings.AnyAsync(m => m.StudentId == req.StudentId && m.Parent.UserId == UserId, ct);
        if (isParent)
        {
            if (!caller.HasPermission(PermissionCatalog.Codes.LeaveApply)) throw new ForbiddenException();
            if (!settings.ParentLeaveRequests) throw new BusinessRuleException("Your school does not take leave requests in the app. Please contact the class teacher.");
        }
        else if (!IsOffice) { await access.EnsureCanAccessStudentAsync(req.StudentId, ct); throw new ForbiddenException("Only a parent of this student or the school office can apply for leave."); }

        var today = await calendar.TodayAsync(ct);
        var earliest = today.AddDays(-settings.MaxBackdatedLeaveDays);
        if (req.FromDate < earliest && !IsOffice)
            throw new BusinessRuleException(settings.MaxBackdatedLeaveDays == 0 ? "Leave can't start in the past." : $"Leave can start at most {settings.MaxBackdatedLeaveDays} days ago.");
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct) ?? throw new BusinessRuleException("There is no current academic session.");
        if (req.FromDate < session.StartDate || req.ToDate > session.EndDate) throw new BusinessRuleException($"Leave must fall within session {session.Name}.");
        if (await db.Students.Where(s => s.Id == req.StudentId).Select(s => s.Status).FirstOrDefaultAsync(ct) != StudentStatus.Active)
            throw new BusinessRuleException("Leave can only be requested for a current student.");

        var cal = await calendar.RangeAsync(req.FromDate, req.ToDate, ct);
        if (!cal.WorkingDates().Any()) throw new BusinessRuleException("These dates are all holidays or non-working days.");
        var overlap = await db.LeaveApplications.AnyAsync(l => l.StudentId == req.StudentId && l.FromDate <= req.ToDate && l.ToDate >= req.FromDate
            && (l.Status == LeaveStatus.Pending || l.Status == LeaveStatus.Approved), ct);
        if (overlap) throw new BusinessRuleException("There is already a leave request for some of these dates.");

        var leave = new LeaveApplication { StudentId = req.StudentId, AppliedByUserId = UserId, FromDate = req.FromDate, ToDate = req.ToDate, Reason = req.Reason.Trim() };
        db.LeaveApplications.Add(leave);
        await db.SaveChangesAsync(ct);
        return (await ProjectAsync([leave.Id], ct)).Single();
    }

    public async Task<StudentLeaveItem> ReviewAsync(Guid id, bool approve, string? comment, CancellationToken ct)
    {
        var leave = await db.LeaveApplications.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Leave request");
        if (!await CanReviewAsync(leave, ct)) throw (await (await VisibleAsync(ct)).AnyAsync(l => l.Id == id, ct)) ? new ForbiddenException() : new NotFoundException("Leave request");
        if (leave.Status != LeaveStatus.Pending) throw new BusinessRuleException($"This request is already {leave.Status.ToString().ToLowerInvariant()}.");
        if (!approve && string.IsNullOrWhiteSpace(comment)) throw new BusinessRuleException("Give a reason when rejecting a leave request.");

        leave.Status = approve ? LeaveStatus.Approved : LeaveStatus.Rejected;
        leave.ReviewedBy = UserId; leave.ReviewedAt = clock.UtcNow; leave.ReviewComment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();

        if (approve)
        {
            // Days already marked absent become leave (each change is logged as a correction).
            var absent = await db.StudentAttendance.Where(a => a.StudentId == leave.StudentId && a.Date >= leave.FromDate && a.Date <= leave.ToDate
                && a.Status == AttendanceStatus.Absent).ToListAsync(ct);
            foreach (var a in absent)
            {
                db.AttendanceLogs.Add(new AttendanceLog { StudentAttendanceId = a.Id, PreviousStatus = a.Status, NewStatus = AttendanceStatus.Leave,
                    Reason = "Leave request approved", ChangedBy = UserId, AuthorizedBy = UserId });
                a.Status = AttendanceStatus.Leave;
            }
        }
        await db.SaveChangesAsync(ct);
        return (await ProjectAsync([leave.Id], ct)).Single();
    }

    public async Task<StudentLeaveItem> CancelAsync(Guid id, CancellationToken ct)
    {
        var leave = await db.LeaveApplications.FirstOrDefaultAsync(l => l.Id == id, ct) ?? throw new NotFoundException("Leave request");
        var today = await calendar.TodayAsync(ct);
        if (!CanCancel(leave, today))
            throw (await (await VisibleAsync(ct)).AnyAsync(l => l.Id == id, ct))
                ? new BusinessRuleException("Only the person who applied can cancel, and only before the leave starts (or while it's pending).")
                : new NotFoundException("Leave request");
        leave.Status = LeaveStatus.Cancelled;
        await db.SaveChangesAsync(ct);
        return (await ProjectAsync([leave.Id], ct)).Single();
    }

    // ---------------- helpers ----------------

    private bool CanCancel(LeaveApplication l, DateOnly today) =>
        l.AppliedByUserId == UserId && (l.Status == LeaveStatus.Pending || (l.Status == LeaveStatus.Approved && l.FromDate > today));

    private async Task<bool> CanReviewAsync(LeaveApplication l, CancellationToken ct)
    {
        if (l.AppliedByUserId == UserId) return false;                       // nobody approves their own request
        if (IsApprover && (await access.GetScopeAsync(ct)).AllInSchool) return true;
        var classTeacherSections = await ClassTeacherSectionsAsync(ct);
        return classTeacherSections.Count > 0 && await db.StudentEnrollments.AnyAsync(e => e.StudentId == l.StudentId && e.IsCurrent && classTeacherSections.Contains(e.SectionId), ct);
    }

    private async Task<List<Guid>> ClassTeacherSectionsAsync(CancellationToken ct)
    {
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        return await db.Sections.Where(s => s.AcademicSessionId == session && s.ClassTeacherId != null
            && db.Teachers.Any(t => t.Id == s.ClassTeacherId && t.UserId == UserId && t.IsActive)).Select(s => s.Id).ToListAsync(ct);
    }

    /// <summary>Office/approvers: everything. Class teachers: their class. Parents and students: their own.</summary>
    private async Task<IQueryable<LeaveApplication>> VisibleAsync(CancellationToken ct)
    {
        var q = db.LeaveApplications.AsNoTracking();
        var scope = await access.GetScopeAsync(ct);
        if (scope.AllInSchool && (IsApprover || IsOffice || caller.HasPermission(PermissionCatalog.Codes.AttendanceRead))) return q;
        var classSections = await ClassTeacherSectionsAsync(ct);
        var classStudents = db.StudentEnrollments.Where(e => e.IsCurrent && classSections.Contains(e.SectionId)).Select(e => e.StudentId);
        var own = db.ParentStudentMappings.Where(m => m.Parent.UserId == UserId).Select(m => m.StudentId)
            .Union(db.Students.Where(s => s.UserId == UserId).Select(s => s.Id));
        return q.Where(l => classStudents.Contains(l.StudentId) || own.Contains(l.StudentId));
    }

    private async Task<List<StudentLeaveItem>> ProjectAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var rows = await db.LeaveApplications.AsNoTracking().Where(l => ids.Contains(l.Id))
            .Select(l => new
            {
                L = l, l.Student.FirstName, l.Student.LastName,
                E = l.Student.Enrollments.Where(e => e.IsCurrent).Select(e => new { C = e.Section.Class.Name, S = e.Section.Name, e.RollNumber }).FirstOrDefault()
            }).ToListAsync(ct);
        var userIds = rows.Select(r => r.L.AppliedByUserId).Concat(rows.Where(r => r.L.ReviewedBy != null).Select(r => r.L.ReviewedBy!.Value)).Distinct().ToList();
        var names = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var today = await calendar.TodayAsync(ct);
        var minFrom = rows.Min(r => r.L.FromDate);
        var maxTo = rows.Max(r => r.L.ToDate);
        var cal = await calendar.RangeAsync(minFrom, maxTo, ct);

        var result = new List<StudentLeaveItem>();
        foreach (var id in ids)
        {
            var r = rows.First(x => x.L.Id == id);
            var l = r.L;
            var canReview = l.Status == LeaveStatus.Pending && await CanReviewAsync(l, ct);
            result.Add(new StudentLeaveItem(l.Id, l.StudentId, r.LastName is null ? r.FirstName : $"{r.FirstName} {r.LastName}", r.E?.C, r.E?.S, r.E?.RollNumber,
                l.FromDate, l.ToDate, cal.Dates().Count(d => d >= l.FromDate && d <= l.ToDate && cal.IsWorkingDay(d)), l.Reason, l.Status,
                names.GetValueOrDefault(l.AppliedByUserId) ?? "—", l.CreatedAt, l.ReviewedBy is null ? null : names.GetValueOrDefault(l.ReviewedBy.Value),
                l.ReviewedAt, l.ReviewComment, canReview, CanCancel(l, today)));
        }
        return result;
    }
}
