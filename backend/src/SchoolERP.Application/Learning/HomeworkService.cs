using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;
using HomeworkEntity = SchoolERP.Domain.Entities.Homework;

namespace SchoolERP.Application.Learning;

/// <summary>
/// Who is looking: office staff see everything; a teacher sees homework they set or that is set for sections they teach;
/// students see their own section's homework; parents see their children's.
/// </summary>
public sealed class HomeworkViewer(IAppDbContext db, ICurrentUser caller, StudentAccessService access)
{
    private Snapshot? _s;

    public sealed record Snapshot(Guid UserId, bool Office, Guid? TeacherId, HashSet<Guid> TeachSections, HashSet<Guid> OwnStudents,
        HashSet<Guid> OwnSections, Guid? SessionId);

    public async Task<Snapshot> GetAsync(CancellationToken ct)
    {
        if (_s is not null) return _s;
        var uid = caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var office = caller.HasPermission(PermissionCatalog.Codes.HomeworkRead) && (await access.GetScopeAsync(ct)).AllInSchool;
        var teacherId = await db.Teachers.Where(t => t.UserId == uid && t.IsActive).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        var teach = teacherId is null || session is null ? [] : await db.TeacherAssignments
            .Where(a => a.TeacherId == teacherId && a.AcademicSessionId == session).Select(a => a.SectionId)
            .Union(db.Sections.Where(s => s.ClassTeacherId == teacherId && s.AcademicSessionId == session).Select(s => s.Id)).ToListAsync(ct);
        var own = await db.Students.Where(s => s.UserId == uid).Select(s => s.Id)
            .Union(db.ParentStudentMappings.Where(m => m.Parent.UserId == uid).Select(m => m.StudentId)).ToListAsync(ct);
        var ownSections = session is null ? [] : await db.StudentEnrollments
            .Where(e => own.Contains(e.StudentId) && e.AcademicSessionId == session && e.IsCurrent).Select(e => e.SectionId).ToListAsync(ct);
        return _s = new Snapshot(uid, office, teacherId, teach.ToHashSet(), own.ToHashSet(), ownSections.ToHashSet(), session);
    }

    public IQueryable<HomeworkEntity> Visible(Snapshot v)
    {
        var q = db.Homework.AsNoTracking();
        if (v.Office) return q;
        var sections = v.TeachSections.Concat(v.OwnSections).ToList();
        return q.Where(h => h.TeacherId == v.TeacherId || h.Assignments.Any(a => sections.Contains(a.SectionId)));
    }

    public bool CanManage(Snapshot v, HomeworkEntity h) =>
        caller.HasPermission(PermissionCatalog.Codes.HomeworkManage) && (v.Office || (v.TeacherId is not null && h.TeacherId == v.TeacherId));
}

/// <summary>
/// Homework and assignments: set for one or more sections by the subject teacher, with attachments, a due time, optional
/// online submission (with late submissions allowed or not) and optional marks. Notices go to students and parents.
/// </summary>
public sealed class HomeworkService(IAppDbContext db, ICurrentUser caller, HomeworkViewer viewer, FileService files,
    NotificationQueue notices, IClock clock)
{
    public const int MaxAttachments = 5;

    // ---------------- Lists ----------------

    /// <summary>Teachers and office: homework they can see, newest due first, with submission counts.</summary>
    public async Task<PagedResult<HomeworkListItem>> ListAsync(Guid? sectionId, Guid? subjectId, bool mine, DateOnly? from, DateOnly? to,
        int page, int pageSize, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var q = viewer.Visible(v).Where(h => h.AcademicSessionId == v.SessionId);
        if (mine) q = q.Where(h => h.TeacherId == v.TeacherId);
        if (sectionId is not null) q = q.Where(h => h.Assignments.Any(a => a.SectionId == sectionId));
        if (subjectId is not null) q = q.Where(h => h.SubjectId == subjectId);
        if (from is not null) { var f = from.Value.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc).AddDays(-1); q = q.Where(h => h.DueAt >= f); }
        if (to is not null) { var t = to.Value.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc).AddDays(1); q = q.Where(h => h.DueAt <= t); }
        var total = await q.CountAsync(ct);
        var ids = await q.OrderByDescending(h => h.DueAt).Skip((page - 1) * pageSize).Take(pageSize).Select(h => h.Id).ToListAsync(ct);
        var items = await ProjectAsync(ids, null, withStats: v.Office || v.TeacherId is not null, ct);
        return new PagedResult<HomeworkListItem>(items, page, pageSize, total);
    }

    /// <summary>
    /// Students and parents: one student's homework this session. Filter: pending (to do, not overdue), overdue,
    /// submitted (waiting for the teacher), evaluated, or all.
    /// </summary>
    public async Task<PagedResult<HomeworkListItem>> ForStudentAsync(Guid? studentId, string? filter, int page, int pageSize, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        page = Math.Max(1, page); pageSize = Math.Clamp(pageSize, 1, 100);
        var sid = await ResolveStudentAsync(v, studentId, ct);
        var section = await db.StudentEnrollments.Where(e => e.StudentId == sid && e.AcademicSessionId == v.SessionId && e.IsCurrent)
            .Select(e => (Guid?)e.SectionId).FirstOrDefaultAsync(ct);
        if (section is null) return new PagedResult<HomeworkListItem>([], page, pageSize, 0);
        var now = clock.UtcNow;
        var rows = await db.Homework.AsNoTracking()
            .Where(h => h.AcademicSessionId == v.SessionId && h.AssignedAt <= now && h.Assignments.Any(a => a.SectionId == section))
            .Select(h => new
            {
                h.Id, h.DueAt, h.RequiresSubmission,
                Status = db.AssignmentSubmissions.Where(s => s.Assignment.HomeworkId == h.Id && s.StudentId == sid).Select(s => (SubmissionStatus?)s.Status).FirstOrDefault()
            }).ToListAsync(ct);
        bool Open(SubmissionStatus? s) => s is null or SubmissionStatus.Pending or SubmissionStatus.Returned;
        var filtered = (filter?.ToLowerInvariant() ?? "all") switch
        {
            "pending" => rows.Where(r => Open(r.Status) && (r.DueAt >= now || !r.RequiresSubmission)),
            "overdue" => rows.Where(r => r.RequiresSubmission && Open(r.Status) && r.DueAt < now),
            "submitted" => rows.Where(r => r.Status is SubmissionStatus.Submitted or SubmissionStatus.Late),
            "evaluated" => rows.Where(r => r.Status == SubmissionStatus.Evaluated),
            _ => rows,
        };
        var ordered = (filter?.ToLowerInvariant() is "pending" ? filtered.OrderBy(r => r.DueAt) : filtered.OrderByDescending(r => r.DueAt)).ToList();
        var ids = ordered.Skip((page - 1) * pageSize).Take(pageSize).Select(r => r.Id).ToList();
        return new PagedResult<HomeworkListItem>(await ProjectAsync(ids, sid, false, ct), page, pageSize, ordered.Count);
    }

    /// <summary>Teachers: their own subjects and sections. Office: every teaching assignment (homework is set in the teacher's name).</summary>
    public async Task<IReadOnlyList<HomeworkTarget>> TargetsAsync(CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        if (!caller.HasPermission(PermissionCatalog.Codes.HomeworkManage)) return [];
        var q = db.TeacherAssignments.AsNoTracking().Where(a => a.AcademicSessionId == v.SessionId && a.Teacher.IsActive);
        if (!v.Office) q = q.Where(a => a.TeacherId == v.TeacherId);
        return await q.OrderBy(a => a.Teacher.FullName).ThenBy(a => a.Subject.Name).ThenBy(a => a.Section.Class.DisplayOrder).ThenBy(a => a.Section.Name)
            .Select(a => new HomeworkTarget(a.TeacherId, a.Teacher.FullName, a.SubjectId, a.Subject.Name, a.SectionId, a.Section.ClassId, a.Section.Class.Name + " " + a.Section.Name))
            .ToListAsync(ct);
    }

    // ---------------- Detail ----------------

    public async Task<HomeworkDetail> GetAsync(Guid id, Guid? studentId, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        var h = await viewer.Visible(v).Include(x => x.Subject).Include(x => x.Assignments).ThenInclude(a => a.Section).ThenInclude(s => s.Class)
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Homework");
        var isStaffView = v.Office || (v.TeacherId is not null && (h.TeacherId == v.TeacherId || h.Assignments.Any(a => v.TeachSections.Contains(a.SectionId))));
        if (!isStaffView && h.AssignedAt > clock.UtcNow) throw new NotFoundException("Homework");

        var teacher = await db.Teachers.Where(t => t.Id == h.TeacherId).Select(t => t.FullName).FirstOrDefaultAsync(ct) ?? "—";
        var attachments = await FilesAsync("HomeworkAttachment", [h.Id], ct);
        HomeworkStats? stats = null;
        SubmissionView? mine = null;
        if (isStaffView) stats = (await StatsAsync([h.Id], ct)).GetValueOrDefault(h.Id);
        else
        {
            var sid = await ResolveStudentAsync(v, studentId, ct);
            var sections = h.Assignments.Select(a => a.SectionId).ToList();
            if (!await db.StudentEnrollments.AnyAsync(e => e.StudentId == sid && e.IsCurrent && sections.Contains(e.SectionId), ct))
                throw new NotFoundException("Homework");
            mine = (await SubmissionsAsync(h, [sid], v, ct)).FirstOrDefault();
        }
        return new HomeworkDetail(h.Id, h.Title, h.Description, h.SubjectId, h.Subject.Name, h.TeacherId, teacher, h.AssignedAt, h.DueAt,
            h.RequiresSubmission, h.AllowLateSubmission, h.MaxScore,
            h.Assignments.OrderBy(a => a.Section.Class.DisplayOrder).ThenBy(a => a.Section.Name).Select(a => new SectionRef(a.SectionId, $"{a.Section.Class.Name} {a.Section.Name}")).ToList(),
            attachments.GetValueOrDefault(h.Id) ?? [], viewer.CanManage(v, h), viewer.CanManage(v, h), h.RequiresSubmission && h.DueAt < clock.UtcNow, stats, mine);
    }

    // ---------------- Create / edit / delete ----------------

    public async Task<HomeworkDetail> CreateAsync(SaveHomeworkRequest req, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        if (!caller.HasPermission(PermissionCatalog.Codes.HomeworkManage)) throw new ForbiddenException();
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct) ?? throw new BusinessRuleException("There is no current academic session.");
        if (session.IsLocked) throw new BusinessRuleException("The current session is closed.");
        var teacherId = await TeacherForAsync(v, req.TeacherId, ct);
        await ValidateTargetsAsync(teacherId, req.SubjectId, req.SectionIds, session.Id, ct);
        var now = clock.UtcNow;
        var due = DateTime.SpecifyKind(req.DueAt.ToUniversalTime(), DateTimeKind.Utc);
        if (due <= now.AddMinutes(5)) throw new BusinessRuleException("The due time must be in the future.");
        if (due > session.EndDate.ToDateTime(TimeOnly.MaxValue, DateTimeKind.Utc)) throw new BusinessRuleException("The due date must be within the session.");

        var h = new HomeworkEntity
        {
            SubjectId = req.SubjectId, TeacherId = teacherId, AcademicSessionId = session.Id, Title = req.Title.Trim(), Description = req.Description.Trim(),
            AssignedAt = now, DueAt = due, RequiresSubmission = req.RequiresSubmission, AllowLateSubmission = req.AllowLateSubmission, MaxScore = req.MaxScore
        };
        foreach (var s in req.SectionIds) h.Assignments.Add(new Assignment { SectionId = s });
        db.Homework.Add(h);
        await QueueNewHomeworkAsync(h, req.SectionIds, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(h.Id, null, ct);
    }

    public async Task<HomeworkDetail> UpdateAsync(Guid id, SaveHomeworkRequest req, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        var h = await db.Homework.Include(x => x.Assignments).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Homework");
        if (!viewer.CanManage(v, h)) throw (await viewer.Visible(v).AnyAsync(x => x.Id == id, ct)) ? new ForbiddenException() : new NotFoundException("Homework");
        await ValidateTargetsAsync(h.TeacherId, req.SubjectId, req.SectionIds, h.AcademicSessionId, ct);

        var removed = h.Assignments.Where(a => !req.SectionIds.Contains(a.SectionId)).ToList();
        if (removed.Count > 0 && await db.AssignmentSubmissions.AnyAsync(s => removed.Select(r => r.Id).Contains(s.AssignmentId) && s.Status != SubmissionStatus.Pending, ct))
            throw new BusinessRuleException("A section with submitted work can't be removed from this homework.");
        var hasWork = await db.AssignmentSubmissions.AnyAsync(s => s.Assignment.HomeworkId == id && s.Status != SubmissionStatus.Pending, ct);
        if (hasWork && req.SubjectId != h.SubjectId) throw new BusinessRuleException("The subject can't change after students have submitted work.");
        if (hasWork && req.RequiresSubmission != h.RequiresSubmission) throw new BusinessRuleException("Online submission can't be switched after students have submitted work.");
        if (req.MaxScore is { } max && hasWork && await db.AssignmentEvaluations.AnyAsync(e => e.Submission.Assignment.HomeworkId == id && e.Score > max, ct))
            throw new BusinessRuleException("Some work already has more marks than the new maximum.");

        var due = DateTime.SpecifyKind(req.DueAt.ToUniversalTime(), DateTimeKind.Utc);
        if (due <= h.AssignedAt) throw new BusinessRuleException("The due time must be after the homework was set.");
        foreach (var a in removed) { db.AssignmentSubmissions.RemoveRange(db.AssignmentSubmissions.Where(s => s.AssignmentId == a.Id)); h.Assignments.Remove(a); db.Assignments.Remove(a); }
        var added = req.SectionIds.Where(s => h.Assignments.All(a => a.SectionId != s)).ToList();
        foreach (var s in added) h.Assignments.Add(new Assignment { SectionId = s });
        h.Title = req.Title.Trim(); h.Description = req.Description.Trim(); h.SubjectId = req.SubjectId; h.DueAt = due;
        h.RequiresSubmission = req.RequiresSubmission; h.AllowLateSubmission = req.AllowLateSubmission; h.MaxScore = req.MaxScore;
        if (added.Count > 0) await QueueNewHomeworkAsync(h, added, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, null, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        var h = await db.Homework.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Homework");
        if (!viewer.CanManage(v, h)) throw (await viewer.Visible(v).AnyAsync(x => x.Id == id, ct)) ? new ForbiddenException() : new NotFoundException("Homework");
        if (await db.AssignmentSubmissions.AnyAsync(s => s.Assignment.HomeworkId == id && s.Status != SubmissionStatus.Pending, ct))
            throw new BusinessRuleException("Students have already submitted work for this homework, so it can't be deleted. Edit it instead.");
        db.Homework.Remove(h);                         // soft delete
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<FileRef>> AddAttachmentAsync(Guid id, Stream content, string name, string type, long length, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        var h = await db.Homework.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Homework");
        if (!viewer.CanManage(v, h)) throw new ForbiddenException();
        if (await db.FileAttachments.CountAsync(f => f.OwnerEntityType == "HomeworkAttachment" && f.OwnerEntityId == id, ct) >= MaxAttachments)
            throw new BusinessRuleException($"A homework can have at most {MaxAttachments} attachments.");
        await files.UploadDocumentAsync(content, name, type, length, "HomeworkAttachment", id, ct);
        await db.SaveChangesAsync(ct);
        return (await FilesAsync("HomeworkAttachment", [id], ct)).GetValueOrDefault(id) ?? [];
    }

    public async Task RemoveAttachmentAsync(Guid id, Guid fileId, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        var h = await db.Homework.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Homework");
        if (!viewer.CanManage(v, h)) throw new ForbiddenException();
        if (!await db.FileAttachments.AnyAsync(f => f.Id == fileId && f.OwnerEntityType == "HomeworkAttachment" && f.OwnerEntityId == id, ct)) throw new NotFoundException("File");
        await files.DeleteAsync(fileId, ct);
    }

    // ---------------- helpers ----------------

    private async Task<Guid> TeacherForAsync(HomeworkViewer.Snapshot v, Guid? requested, CancellationToken ct)
    {
        if (v.TeacherId is { } own && (requested is null || requested == own)) return own;
        if (!v.Office) throw new ForbiddenException("Only teachers can set homework for their own classes.");
        if (requested is null) throw new BusinessRuleException("Choose the teacher who is setting this homework.");
        if (!await db.Teachers.AnyAsync(t => t.Id == requested && t.IsActive, ct)) throw new NotFoundException("Teacher");
        return requested.Value;
    }

    private async Task ValidateTargetsAsync(Guid teacherId, Guid subjectId, IReadOnlyList<Guid> sectionIds, Guid sessionId, CancellationToken ct)
    {
        var sections = await db.Sections.Where(s => sectionIds.Contains(s.Id)).Select(s => new { s.Id, s.AcademicSessionId, Label = s.Class.Name + " " + s.Name }).ToListAsync(ct);
        if (sections.Count != sectionIds.Count) throw new NotFoundException("Section");
        if (sections.Any(s => s.AcademicSessionId != sessionId)) throw new BusinessRuleException("All sections must be in the current session.");
        var taught = await db.TeacherAssignments.Where(a => a.TeacherId == teacherId && a.SubjectId == subjectId && sectionIds.Contains(a.SectionId))
            .Select(a => a.SectionId).ToListAsync(ct);
        var missing = sections.Where(s => !taught.Contains(s.Id)).Select(s => s.Label).ToList();
        if (missing.Count > 0) throw new BusinessRuleException($"This teacher doesn't teach the subject in {string.Join(", ", missing)}.");
    }

    private async Task QueueNewHomeworkAsync(HomeworkEntity h, IReadOnlyCollection<Guid> sectionIds, CancellationToken ct)
    {
        var students = await db.StudentEnrollments.Where(e => sectionIds.Contains(e.SectionId) && e.IsCurrent && e.Student.Status == StudentStatus.Active)
            .Select(e => e.StudentId).ToListAsync(ct);
        var subject = await db.Subjects.Where(s => s.Id == h.SubjectId).Select(s => s.Name).FirstAsync(ct);
        var ist = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        var due = TimeZoneInfo.ConvertTimeFromUtc(h.DueAt, ist);
        await notices.AddAsync(await notices.StudentAndParentUsersAsync(students, ct), new Notice("HOMEWORK_NEW",
            $"New {subject} homework", $"{h.Title} · due {due:dd MMM, h:mm tt}",
            $"{subject} का नया गृहकार्य", $"{h.Title} · अंतिम तिथि {due:dd-MM-yyyy HH:mm}", new { homeworkId = h.Id }), ct);
    }

    internal async Task<Guid> ResolveStudentAsync(HomeworkViewer.Snapshot v, Guid? requested, CancellationToken ct)
    {
        if (requested is { } id)
        {
            if (!v.OwnStudents.Contains(id)) throw new NotFoundException("Student");
            return id;
        }
        var own = await db.Students.Where(s => s.UserId == v.UserId).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        if (own is not null) return own.Value;
        // A parent without a choice: the first current child by name.
        var child = await db.Students.Where(s => v.OwnStudents.Contains(s.Id)).OrderBy(s => s.Status == StudentStatus.Active ? 0 : 1).ThenBy(s => s.FirstName)
            .Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        return child ?? throw new NotFoundException("Student");
    }

    internal async Task<Dictionary<Guid, List<FileRef>>> FilesAsync(string ownerType, IReadOnlyCollection<Guid> ownerIds, CancellationToken ct) =>
        (await db.FileAttachments.AsNoTracking().Where(f => f.OwnerEntityType == ownerType && f.OwnerEntityId != null && ownerIds.Contains(f.OwnerEntityId.Value))
            .OrderBy(f => f.CreatedAt).Select(f => new { Owner = f.OwnerEntityId!.Value, Ref = new FileRef(f.Id, f.FileName, f.ContentType, f.SizeBytes) }).ToListAsync(ct))
        .GroupBy(x => x.Owner).ToDictionary(g => g.Key, g => g.Select(x => x.Ref).ToList());

    internal async Task<Dictionary<Guid, HomeworkStats>> StatsAsync(IReadOnlyCollection<Guid> homeworkIds, CancellationToken ct)
    {
        var assignments = await db.Assignments.AsNoTracking().Where(a => homeworkIds.Contains(a.HomeworkId)).Select(a => new { a.HomeworkId, a.SectionId }).ToListAsync(ct);
        var sectionIds = assignments.Select(a => a.SectionId).Distinct().ToList();
        var strength = await db.StudentEnrollments.Where(e => sectionIds.Contains(e.SectionId) && e.IsCurrent && e.Student.Status == StudentStatus.Active)
            .GroupBy(e => e.SectionId).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var subs = await db.AssignmentSubmissions.AsNoTracking().Where(s => homeworkIds.Contains(s.Assignment.HomeworkId))
            .GroupBy(s => new { s.Assignment.HomeworkId, s.Status, s.IsLate }).Select(g => new { g.Key.HomeworkId, g.Key.Status, g.Key.IsLate, N = g.Count() }).ToListAsync(ct);
        return homeworkIds.ToDictionary(id => id, id =>
        {
            var students = assignments.Where(a => a.HomeworkId == id).Sum(a => strength.GetValueOrDefault(a.SectionId));
            int C(Func<SubmissionStatus, bool> f, bool? late = null) => subs.Where(s => s.HomeworkId == id && f(s.Status) && (late is null || s.IsLate == late)).Sum(s => s.N);
            var submitted = C(s => s is SubmissionStatus.Submitted or SubmissionStatus.Late);
            var evaluated = C(s => s == SubmissionStatus.Evaluated);
            var returned = C(s => s == SubmissionStatus.Returned);
            return new HomeworkStats(students, submitted + evaluated, C(s => s != SubmissionStatus.Pending, true), evaluated, returned,
                Math.Max(0, students - submitted - evaluated - returned));
        });
    }

    internal async Task<List<SubmissionView>> SubmissionsAsync(HomeworkEntity h, IReadOnlyCollection<Guid> studentIds, HomeworkViewer.Snapshot v, CancellationToken ct)
    {
        var sectionIds = h.Assignments.Select(a => a.SectionId).ToList();
        var students = await db.StudentEnrollments.AsNoTracking()
            .Where(e => studentIds.Contains(e.StudentId) && sectionIds.Contains(e.SectionId) && e.IsCurrent)
            .Select(e => new { e.StudentId, e.RollNumber, e.Student.FirstName, e.Student.LastName, Label = e.Section.Class.Name + " " + e.Section.Name, e.SectionId, Order = e.Section.Class.DisplayOrder })
            .ToListAsync(ct);
        var subs = await db.AssignmentSubmissions.AsNoTracking().Where(s => s.Assignment.HomeworkId == h.Id && studentIds.Contains(s.StudentId)).ToListAsync(ct);
        var subIds = subs.Select(s => s.Id).ToList();
        var evals = (await db.AssignmentEvaluations.AsNoTracking().Where(e => subIds.Contains(e.SubmissionId)).ToListAsync(ct))
            .GroupBy(e => e.SubmissionId).ToDictionary(g => g.Key, g => g.OrderByDescending(e => e.EvaluatedAt).First());
        var teacherNames = await db.Teachers.Where(t => evals.Values.Select(e => e.EvaluatedByTeacherId).Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.FullName, ct);
        var submitters = subs.Where(s => s.SubmittedByUserId != null).Select(s => s.SubmittedByUserId!.Value).Distinct().ToList();
        var submitterNames = await db.Users.IgnoreQueryFilters().Where(u => submitters.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var fileMap = await FilesAsync("SubmissionFile", subIds, ct);
        var now = clock.UtcNow;
        var canSubmitWindow = h.RequiresSubmission && (h.DueAt >= now || h.AllowLateSubmission);

        return students.OrderBy(s => s.Order).ThenBy(s => s.Label).ThenBy(s => s.RollNumber).Select(st =>
        {
            var sub = subs.FirstOrDefault(x => x.StudentId == st.StudentId);
            var ev = sub is null ? null : evals.GetValueOrDefault(sub.Id);
            var status = sub?.Status ?? SubmissionStatus.Pending;
            var canEdit = v.OwnStudents.Contains(st.StudentId) && canSubmitWindow && status != SubmissionStatus.Evaluated;
            return new SubmissionView(sub?.Id, st.StudentId, st.LastName is null ? st.FirstName : $"{st.FirstName} {st.LastName}", st.RollNumber, st.Label, status,
                sub?.IsLate ?? false, sub?.SubmittedAt, sub?.Content, sub is null ? [] : fileMap.GetValueOrDefault(sub.Id) ?? [], sub?.Attempts ?? 0, ev?.Score, ev?.Feedback,
                ev?.EvaluatedAt, ev is null ? null : teacherNames.GetValueOrDefault(ev.EvaluatedByTeacherId), canEdit,
                sub?.SubmittedByUserId is { } by ? submitterNames.GetValueOrDefault(by) : null);
        }).ToList();
    }

    internal async Task<List<HomeworkListItem>> ProjectAsync(IReadOnlyList<Guid> ids, Guid? studentId, bool withStats, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var rows = await db.Homework.AsNoTracking().Where(h => ids.Contains(h.Id))
            .Select(h => new
            {
                h.Id, h.Title, h.SubjectId, Subject = h.Subject.Name, h.TeacherId, h.AssignedAt, h.DueAt, h.RequiresSubmission, h.MaxScore,
                Sections = h.Assignments.OrderBy(a => a.Section.Class.DisplayOrder).ThenBy(a => a.Section.Name)
                    .Select(a => new SectionRef(a.SectionId, a.Section.Class.Name + " " + a.Section.Name)).ToList()
            }).ToListAsync(ct);
        var teacherIds = rows.Select(r => r.TeacherId).Distinct().ToList();
        var teachers = await db.Teachers.Where(t => teacherIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.FullName, ct);
        var attachments = await db.FileAttachments.Where(f => f.OwnerEntityType == "HomeworkAttachment" && f.OwnerEntityId != null && ids.Contains(f.OwnerEntityId.Value))
            .GroupBy(f => f.OwnerEntityId!.Value).Select(g => new { g.Key, N = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        var stats = withStats ? await StatsAsync(ids, ct) : [];
        Dictionary<Guid, MyHomeworkState> mine = [];
        if (studentId is { } sid)
        {
            var subs = await db.AssignmentSubmissions.AsNoTracking().Where(s => ids.Contains(s.Assignment.HomeworkId) && s.StudentId == sid)
                .Select(s => new { s.Assignment.HomeworkId, s.Status, s.IsLate, s.SubmittedAt,
                    Eval = db.AssignmentEvaluations.Where(e => e.SubmissionId == s.Id).OrderByDescending(e => e.EvaluatedAt).Select(e => new { e.Score, e.Feedback }).FirstOrDefault() })
                .ToListAsync(ct);
            mine = ids.ToDictionary(id => id, id =>
            {
                var s = subs.FirstOrDefault(x => x.HomeworkId == id);
                return new MyHomeworkState(sid, s?.Status ?? SubmissionStatus.Pending, s?.IsLate ?? false, s?.SubmittedAt, s?.Eval?.Score, s?.Eval?.Feedback);
            });
        }
        var now = clock.UtcNow;
        return ids.Select(id =>
        {
            var r = rows.First(x => x.Id == id);
            var my = mine.GetValueOrDefault(id);
            var overdue = r.RequiresSubmission && r.DueAt < now && (my is null || my.Status is SubmissionStatus.Pending or SubmissionStatus.Returned);
            return new HomeworkListItem(r.Id, r.Title, r.SubjectId, r.Subject, teachers.GetValueOrDefault(r.TeacherId) ?? "—", r.AssignedAt, r.DueAt,
                r.RequiresSubmission, r.MaxScore, r.Sections, attachments.GetValueOrDefault(r.Id), studentId is null ? r.RequiresSubmission && r.DueAt < now : overdue,
                stats.GetValueOrDefault(r.Id), my);
        }).ToList();
    }
}
