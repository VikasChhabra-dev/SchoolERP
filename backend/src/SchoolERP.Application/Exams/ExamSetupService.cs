using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Exams;

/// <summary>Who may do what with exams, resolved once per request.</summary>
public sealed class ExamAccess(IAppDbContext db, ICurrentUser caller, StudentAccessService students)
{
    private Snapshot? _s;
    public sealed record Snapshot(Guid UserId, bool Manage, bool Approve, bool Office, Guid? TeacherId, HashSet<(Guid Section, Guid Subject)> Teaches,
        HashSet<Guid> ClassTeacherOf, HashSet<Guid> OwnStudents);

    public async Task<Snapshot> GetAsync(CancellationToken ct)
    {
        if (_s is not null) return _s;
        var uid = caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
        var session = await db.AcademicSessions.Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var teacherId = await db.Teachers.Where(t => t.UserId == uid && t.IsActive).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        var teaches = teacherId is null ? [] : await db.TeacherAssignments.Where(a => a.TeacherId == teacherId && a.AcademicSessionId == session)
            .Select(a => new { a.SectionId, a.SubjectId }).ToListAsync(ct);
        var classTeacher = teacherId is null ? [] : await db.Sections.Where(s => s.ClassTeacherId == teacherId && s.AcademicSessionId == session).Select(s => s.Id).ToListAsync(ct);
        var own = await db.Students.Where(s => s.UserId == uid).Select(s => s.Id)
            .Union(db.ParentStudentMappings.Where(m => m.Parent.UserId == uid).Select(m => m.StudentId)).ToListAsync(ct);
        var office = (await students.GetScopeAsync(ct)).AllInSchool;
        return _s = new Snapshot(uid, caller.HasPermission(PermissionCatalog.Codes.ExamsManage), caller.HasPermission(PermissionCatalog.Codes.ResultsApprove),
            office, teacherId, teaches.Select(t => (t.SectionId, t.SubjectId)).ToHashSet(), classTeacher.ToHashSet(), own.ToHashSet());
    }

    public bool CanEnter(Snapshot s, Guid sectionId, Guid subjectId) =>
        (s.Manage && s.Office) || (caller.HasPermission(PermissionCatalog.Codes.MarksEnter) && s.Teaches.Contains((sectionId, subjectId)));
}

/// <summary>Exams, their papers (class × subject with date, time and marks), publishing and unpublishing results.</summary>
public sealed class ExamSetupService(IAppDbContext db, ExamAccess access, AttendanceCalendar calendar,
    ResultCalculator calculator, NotificationQueue notices, IClock clock)
{
    public async Task<IReadOnlyList<ExamListItem>> ListAsync(Guid? sessionId, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        var sid = sessionId ?? await db.AcademicSessions.Where(x => x.IsCurrent).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var exams = await db.Examinations.AsNoTracking().Where(e => e.AcademicSessionId == sid).OrderBy(e => e.StartDate).ToListAsync(ct);
        // The exam list and date sheet are open to the school; results and marks are checked separately.
        _ = s;
        var ids = exams.Select(e => e.Id).ToList();
        var papers = await db.ExaminationSubjects.AsNoTracking().Where(p => ids.Contains(p.ExaminationId))
            .Select(p => new { p.Id, p.ExaminationId, p.ClassId, ClassName = db.Classes.Where(c => c.Id == p.ClassId).Select(c => c.Name).First(),
                Order = db.Classes.Where(c => c.Id == p.ClassId).Select(c => c.DisplayOrder).First() }).ToListAsync(ct);
        var progress = await SheetProgressAsync(ids, ct);
        return exams.Select(e =>
        {
            var mine = papers.Where(p => p.ExaminationId == e.Id).ToList();
            var pr = progress.GetValueOrDefault(e.Id);
            return new ExamListItem(e.Id, e.Name, e.ExamType, e.StartDate, e.EndDate, e.WeightagePercent, e.ResultStatus, e.PublishedAt,
                mine.OrderBy(p => p.Order).Select(p => p.ClassName).Distinct().ToList(), mine.Count, pr.Total, pr.Approved, pr.Submitted);
        }).ToList();
    }

    public async Task<ExamDetail> GetAsync(Guid id, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        var e = await db.Examinations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Examination");
        var papers = await PapersAsync(id, ct);
        var scale = e.GradeConfigurationId is { } gid ? await db.GradeConfigurations.Where(g => g.Id == gid).Select(g => g.Name).FirstOrDefaultAsync(ct)
            : await db.GradeConfigurations.Where(g => g.IsDefault).Select(g => g.Name + " (default)").FirstOrDefaultAsync(ct);
        var blockers = e.ResultStatus == ResultStatus.Published ? [] : await BlockersAsync(e, ct);
        return new ExamDetail(e.Id, e.Name, e.ExamType, e.StartDate, e.EndDate, e.WeightagePercent, e.GradeConfigurationId, scale, e.ShowRank, e.PrincipalRemarks,
            e.ResultStatus, e.PublishedAt, papers, s.Manage && e.ResultStatus != ResultStatus.Published, s.Approve && e.ResultStatus != ResultStatus.Published && blockers.Count == 0, blockers);
    }

    public async Task<ExamDetail> CreateAsync(SaveExamRequest req, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.IsCurrent, ct) ?? throw new BusinessRuleException("There is no current academic session.");
        if (session.IsLocked) throw new BusinessRuleException("The current session is closed.");
        if (req.StartDate < session.StartDate || req.EndDate > session.EndDate) throw new BusinessRuleException($"Exam dates must fall within session {session.Name}.");
        await ValidateScaleAsync(req.GradeConfigurationId, ct);
        if (await db.Examinations.AnyAsync(x => x.AcademicSessionId == session.Id && x.Name == req.Name.Trim(), ct)) throw new ConflictException("An exam with this name already exists this session.");
        var e = new Examination { AcademicSessionId = session.Id };
        Apply(e, req);
        db.Examinations.Add(e);
        await db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<ExamDetail> UpdateAsync(Guid id, SaveExamRequest req, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        var e = await EditableAsync(id, ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstAsync(x => x.Id == e.AcademicSessionId, ct);
        if (req.StartDate < session.StartDate || req.EndDate > session.EndDate) throw new BusinessRuleException($"Exam dates must fall within session {session.Name}.");
        if (await db.ExaminationSubjects.AnyAsync(p => p.ExaminationId == id && (p.ExamDate < req.StartDate || p.ExamDate > req.EndDate), ct))
            throw new BusinessRuleException("Some papers fall outside the new dates. Move them first.");
        await ValidateScaleAsync(req.GradeConfigurationId, ct);
        if (await db.Examinations.AnyAsync(x => x.Id != id && x.AcademicSessionId == e.AcademicSessionId && x.Name == req.Name.Trim(), ct)) throw new ConflictException("An exam with this name already exists this session.");
        Apply(e, req);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        var e = await EditableAsync(id, ct);
        if (await db.StudentMarks.AnyAsync(m => m.ExaminationSubject.ExaminationId == id, ct))
            throw new BusinessRuleException("Marks have been entered for this exam, so it can't be deleted.");
        db.ExaminationSubjects.RemoveRange(db.ExaminationSubjects.Where(p => p.ExaminationId == id));
        db.Examinations.Remove(e);
        await db.SaveChangesAsync(ct);
    }

    // ---------------- Papers ----------------

    public async Task<ExamDetail> AddPaperAsync(Guid examId, SavePaperRequest req, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        var e = await EditableAsync(examId, ct);
        await ValidatePaperAsync(e, null, req, ct);
        db.ExaminationSubjects.Add(new ExaminationSubject
        {
            ExaminationId = examId, ClassId = req.ClassId, SubjectId = req.SubjectId, ExamDate = req.ExamDate, StartTime = req.StartTime, EndTime = req.EndTime,
            MaxTheoryMarks = req.MaxTheoryMarks, MaxPracticalMarks = req.MaxPracticalMarks, PassingMarks = req.PassingMarks
        });
        await db.SaveChangesAsync(ct);
        return await GetAsync(examId, ct);
    }

    public async Task<ExamDetail> AddClassPapersAsync(Guid examId, AddClassPapersRequest req, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        var e = await EditableAsync(examId, ct);
        var subjects = await db.ClassSubjects.Where(cs => cs.ClassId == req.ClassId && cs.AcademicSessionId == e.AcademicSessionId)
            .OrderBy(cs => cs.Subject.Name).Select(cs => cs.SubjectId).ToListAsync(ct);
        if (subjects.Count == 0) throw new BusinessRuleException("This class has no subjects this session.");
        var existing = await db.ExaminationSubjects.Where(p => p.ExaminationId == examId && p.ClassId == req.ClassId).Select(p => p.SubjectId).ToListAsync(ct);
        if (req.FirstDate < e.StartDate) throw new BusinessRuleException("The first paper can't be before the exam starts.");
        var cal = await calendar.RangeAsync(req.FirstDate, e.EndDate < req.FirstDate ? req.FirstDate : e.EndDate, ct);
        var date = req.FirstDate;
        foreach (var subject in subjects.Except(existing))
        {
            while (!cal.IsWorkingDay(date) && date <= e.EndDate) date = date.AddDays(1);
            if (date > e.EndDate) throw new BusinessRuleException("Not enough school days between the first date and the exam's end date for all subjects. Extend the exam or start earlier.");
            db.ExaminationSubjects.Add(new ExaminationSubject { ExaminationId = examId, ClassId = req.ClassId, SubjectId = subject, ExamDate = date, StartTime = req.StartTime,
                EndTime = req.EndTime, MaxTheoryMarks = req.MaxTheoryMarks, MaxPracticalMarks = req.MaxPracticalMarks, PassingMarks = req.PassingMarks });
            date = date.AddDays(1);
        }
        await db.SaveChangesAsync(ct);
        return await GetAsync(examId, ct);
    }

    public async Task<ExamDetail> UpdatePaperAsync(Guid examId, Guid paperId, SavePaperRequest req, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        var e = await EditableAsync(examId, ct);
        var p = await db.ExaminationSubjects.FirstOrDefaultAsync(x => x.Id == paperId && x.ExaminationId == examId, ct) ?? throw new NotFoundException("Paper");
        await ValidatePaperAsync(e, p, req, ct);
        if (await PaperLockedAsync(paperId, ct) && (p.MaxTheoryMarks != req.MaxTheoryMarks || p.MaxPracticalMarks != req.MaxPracticalMarks || p.PassingMarks != req.PassingMarks))
            throw new BusinessRuleException("Marks have been submitted for this paper, so its marks can't change. Ask for the sheets to be returned first.");
        if (await db.StudentMarks.AnyAsync(m => m.ExaminationSubjectId == paperId && (m.TheoryMarks > req.MaxTheoryMarks || m.PracticalMarks > req.MaxPracticalMarks), ct))
            throw new BusinessRuleException("Some entered marks are higher than the new maximum.");
        p.ExamDate = req.ExamDate; p.StartTime = req.StartTime; p.EndTime = req.EndTime;
        p.MaxTheoryMarks = req.MaxTheoryMarks; p.MaxPracticalMarks = req.MaxPracticalMarks; p.PassingMarks = req.PassingMarks;
        await db.SaveChangesAsync(ct);
        return await GetAsync(examId, ct);
    }

    public async Task<ExamDetail> DeletePaperAsync(Guid examId, Guid paperId, CancellationToken ct)
    {
        await RequireManageAsync(ct);
        await EditableAsync(examId, ct);
        var p = await db.ExaminationSubjects.FirstOrDefaultAsync(x => x.Id == paperId && x.ExaminationId == examId, ct) ?? throw new NotFoundException("Paper");
        if (await db.StudentMarks.AnyAsync(m => m.ExaminationSubjectId == paperId, ct)) throw new BusinessRuleException("Marks have been entered for this paper, so it can't be removed.");
        db.MarksSheets.RemoveRange(db.MarksSheets.Where(x => x.ExaminationSubjectId == paperId));
        db.ExaminationSubjects.Remove(p);
        await db.SaveChangesAsync(ct);
        return await GetAsync(examId, ct);
    }

    // ---------------- Publishing ----------------

    public async Task<ExamDetail> PublishAsync(Guid id, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        if (!s.Approve) throw new ForbiddenException();
        var e = await db.Examinations.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Examination");
        if (e.ResultStatus == ResultStatus.Published) throw new BusinessRuleException("Results are already published.");
        var blockers = await BlockersAsync(e, ct);
        if (blockers.Count > 0) throw new BusinessRuleException("Results can't be published yet: " + string.Join(" ", blockers));

        var students = await calculator.ComputeAndStoreAsync(e, ct);
        e.ResultStatus = ResultStatus.Published;
        e.PublishedAt = clock.UtcNow;
        e.PublishedBy = s.UserId;
        await notices.AddAsync(await notices.StudentAndParentUsersAsync(students, ct), new Notice("RESULT_PUBLISHED",
            $"{e.Name} results", "Results and the report card are now available.", $"{e.Name} परिणाम", "परिणाम और रिपोर्ट कार्ड अब उपलब्ध हैं।",
            new { examId = e.Id, at = e.PublishedAt.Value.Ticks }), ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    /// <summary>Hides results again so marks can be corrected. The reason is kept in the audit log.</summary>
    public async Task<ExamDetail> UnpublishAsync(Guid id, string reason, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        if (!s.Approve) throw new ForbiddenException();
        var e = await db.Examinations.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Examination");
        if (e.ResultStatus != ResultStatus.Published) throw new BusinessRuleException("Results aren't published.");
        e.ResultStatus = ResultStatus.Approved;
        e.PublishedAt = null;
        var papers = db.ExaminationSubjects.Where(p => p.ExaminationId == id).Select(p => p.Id);
        await db.StudentMarks.Where(m => papers.Contains(m.ExaminationSubjectId)).ExecuteUpdateAsync(u => u.SetProperty(m => m.Status, ResultStatus.Approved), ct);
        db.AuditLogs.Add(new AuditLog { SchoolId = e.SchoolId, UserId = s.UserId, Action = "Unpublished", EntityType = nameof(Examination), EntityId = e.Id.ToString(),
            ChangesJson = JsonSerializer.Serialize(new { reason = reason.Trim() }) });
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    // ---------------- helpers ----------------

    internal async Task<List<string>> BlockersAsync(Examination e, CancellationToken ct)
    {
        var list = new List<string>();
        var papers = await db.ExaminationSubjects.AsNoTracking().Where(p => p.ExaminationId == e.Id).ToListAsync(ct);
        if (papers.Count == 0) { list.Add("Add papers to the exam."); return list; }
        if (e.GradeConfigurationId is null && !await db.GradeConfigurations.AnyAsync(g => g.IsDefault, ct)) list.Add("Choose a grading scale.");
        var progress = (await SheetProgressAsync([e.Id], ct)).GetValueOrDefault(e.Id);
        if (progress.Approved < progress.Total) list.Add($"{progress.Total - progress.Approved} of {progress.Total} marks sheets are not approved yet.");
        return list;
    }

    internal readonly record struct Progress(int Total, int Approved, int Submitted);

    /// <summary>Sheets = papers × sections of that class that have students.</summary>
    internal async Task<Dictionary<Guid, Progress>> SheetProgressAsync(IReadOnlyCollection<Guid> examIds, CancellationToken ct)
    {
        var papers = await db.ExaminationSubjects.AsNoTracking().Where(p => examIds.Contains(p.ExaminationId))
            .Select(p => new { p.Id, p.ExaminationId, p.ClassId, Session = p.Examination.AcademicSessionId }).ToListAsync(ct);
        var classIds = papers.Select(p => p.ClassId).Distinct().ToList();
        var sections = await db.Sections.AsNoTracking().Where(s => classIds.Contains(s.ClassId)
                && db.StudentEnrollments.Any(en => en.SectionId == s.Id && en.IsCurrent && en.Student.Status == StudentStatus.Active))
            .Select(s => new { s.Id, s.ClassId, s.AcademicSessionId }).ToListAsync(ct);
        var paperIds = papers.Select(p => p.Id).ToList();
        var sheets = await db.MarksSheets.AsNoTracking().Where(m => paperIds.Contains(m.ExaminationSubjectId)).Select(m => new { m.ExaminationSubjectId, m.SectionId, m.Status }).ToListAsync(ct);
        return examIds.ToDictionary(id => id, id =>
        {
            int total = 0, approved = 0, submitted = 0;
            foreach (var p in papers.Where(x => x.ExaminationId == id))
                foreach (var sec in sections.Where(x => x.ClassId == p.ClassId && x.AcademicSessionId == p.Session))
                {
                    total++;
                    var st = sheets.FirstOrDefault(x => x.ExaminationSubjectId == p.Id && x.SectionId == sec.Id)?.Status;
                    if (st == ResultStatus.Approved) approved++;
                    else if (st == ResultStatus.Submitted) submitted++;
                }
            return new Progress(total, approved, submitted);
        });
    }

    private async Task<List<ExamPaper>> PapersAsync(Guid examId, CancellationToken ct)
    {
        var rows = await db.ExaminationSubjects.AsNoTracking().Where(p => p.ExaminationId == examId)
            .Select(p => new { P = p, Subject = p.Subject.Name, Class = db.Classes.Where(c => c.Id == p.ClassId).Select(c => new { c.Name, c.DisplayOrder }).First(),
                Locked = db.MarksSheets.Any(m => m.ExaminationSubjectId == p.Id && m.Status != ResultStatus.Draft) })
            .ToListAsync(ct);
        return rows.OrderBy(r => r.Class.DisplayOrder).ThenBy(r => r.P.ExamDate).ThenBy(r => r.P.StartTime).Select(r => new ExamPaper(r.P.Id, r.P.ClassId, r.Class.Name, r.P.SubjectId,
            r.Subject, r.P.ExamDate, r.P.StartTime, r.P.EndTime, r.P.MaxTheoryMarks, r.P.MaxPracticalMarks, r.P.PassingMarks, r.Locked)).ToList();
    }

    private async Task<bool> PaperLockedAsync(Guid paperId, CancellationToken ct) =>
        await db.MarksSheets.AnyAsync(m => m.ExaminationSubjectId == paperId && m.Status != ResultStatus.Draft, ct);

    private async Task ValidatePaperAsync(Examination e, ExaminationSubject? current, SavePaperRequest req, CancellationToken ct)
    {
        if (req.ExamDate < e.StartDate || req.ExamDate > e.EndDate) throw new BusinessRuleException($"The paper date must be between {e.StartDate:dd MMM} and {e.EndDate:dd MMM yyyy}.");
        if (current is not null && (current.ClassId != req.ClassId || current.SubjectId != req.SubjectId))
            throw new BusinessRuleException("Class and subject of a paper can't change. Remove it and add another.");
        if (!await db.ClassSubjects.AnyAsync(cs => cs.ClassId == req.ClassId && cs.SubjectId == req.SubjectId && cs.AcademicSessionId == e.AcademicSessionId, ct))
            throw new BusinessRuleException("This subject isn't taught in that class this session.");
        if (current is null && await db.ExaminationSubjects.AnyAsync(p => p.ExaminationId == e.Id && p.ClassId == req.ClassId && p.SubjectId == req.SubjectId, ct))
            throw new ConflictException("This class already has a paper for that subject in this exam.");
        var clash = await db.ExaminationSubjects.AnyAsync(p => p.ExaminationId == e.Id && p.ClassId == req.ClassId && p.Id != (current == null ? Guid.Empty : current.Id)
            && p.ExamDate == req.ExamDate && p.StartTime < req.EndTime && req.StartTime < p.EndTime, ct);
        if (clash) throw new BusinessRuleException("This class already has another paper at that time.");
    }

    private async Task ValidateScaleAsync(Guid? id, CancellationToken ct)
    {
        if (id is { } gid && !await db.GradeConfigurations.AnyAsync(g => g.Id == gid, ct)) throw new NotFoundException("Grading scale");
    }

    private async Task<Examination> EditableAsync(Guid id, CancellationToken ct)
    {
        var e = await db.Examinations.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Examination");
        if (e.ResultStatus == ResultStatus.Published) throw new BusinessRuleException("Results are published. Unpublish them first to make changes.");
        if (await db.AcademicSessions.AnyAsync(x => x.Id == e.AcademicSessionId && x.IsLocked, ct)) throw new BusinessRuleException("This session is closed.");
        return e;
    }

    private async Task RequireManageAsync(CancellationToken ct)
    {
        if (!(await access.GetAsync(ct)).Manage) throw new ForbiddenException();
    }

    private static void Apply(Examination e, SaveExamRequest r)
    {
        e.Name = r.Name.Trim(); e.ExamType = r.ExamType; e.StartDate = r.StartDate; e.EndDate = r.EndDate; e.WeightagePercent = r.WeightagePercent;
        e.GradeConfigurationId = r.GradeConfigurationId; e.ShowRank = r.ShowRank; e.PrincipalRemarks = string.IsNullOrWhiteSpace(r.PrincipalRemarks) ? null : r.PrincipalRemarks.Trim();
    }
}
