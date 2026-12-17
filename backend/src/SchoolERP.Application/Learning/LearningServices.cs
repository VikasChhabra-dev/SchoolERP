using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Learning;

/// <summary>Homework completion per student (a section) and submission rates per subject. Teachers see their own sections.</summary>
public sealed class HomeworkReportService(IAppDbContext db, HomeworkViewer viewer, ISpreadsheet sheets, IClock clock)
{
    public async Task<SectionHomeworkReport> SectionAsync(Guid sectionId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var v = await RequireStaffAsync(ct);
        if (!v.Office && !v.TeachSections.Contains(sectionId)) throw new NotFoundException("Section");
        var section = await db.Sections.AsNoTracking().Where(s => s.Id == sectionId).Select(s => new { ClassName = s.Class.Name, s.Name, s.AcademicSession.StartDate })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Section");
        var (f, t, fromUtc, toUtc) = Range(from ?? section.StartDate, to);

        // Only homework whose due time has passed counts; "missing" means not handed in by now.
        var hw = await db.Homework.AsNoTracking().Where(h => h.RequiresSubmission && h.DueAt >= fromUtc && h.DueAt <= toUtc && h.Assignments.Any(a => a.SectionId == sectionId))
            .Select(h => new { h.Id, h.MaxScore }).ToListAsync(ct);
        var ids = hw.Select(h => h.Id).ToList();
        var students = await db.StudentEnrollments.AsNoTracking().Where(e => e.SectionId == sectionId && e.IsCurrent && e.Student.Status == StudentStatus.Active)
            .OrderBy(e => e.RollNumber).Select(e => new { e.StudentId, e.RollNumber, e.Student.FirstName, e.Student.LastName, e.Student.AdmissionNumber }).ToListAsync(ct);
        var subs = await db.AssignmentSubmissions.AsNoTracking().Where(s => ids.Contains(s.Assignment.HomeworkId))
            .Select(s => new { s.StudentId, s.Assignment.HomeworkId, s.Status, s.IsLate,
                Score = db.AssignmentEvaluations.Where(e => e.SubmissionId == s.Id).OrderByDescending(e => e.EvaluatedAt).Select(e => e.Score).FirstOrDefault() })
            .ToListAsync(ct);
        var max = hw.ToDictionary(h => h.Id, h => h.MaxScore);
        var rows = students.Select(st =>
        {
            var mine = subs.Where(s => s.StudentId == st.StudentId && s.Status is not (SubmissionStatus.Pending or SubmissionStatus.Returned)).ToList();
            var late = mine.Count(s => s.IsLate);
            var scored = mine.Where(s => s.Status == SubmissionStatus.Evaluated && s.Score is not null && max[s.HomeworkId] is > 0)
                .Select(s => s.Score!.Value * 100m / max[s.HomeworkId]!.Value).ToList();
            return new StudentHomeworkRow(st.StudentId, st.RollNumber, st.LastName is null ? st.FirstName : $"{st.FirstName} {st.LastName}", st.AdmissionNumber,
                ids.Count, mine.Count - late, late, ids.Count - mine.Count, mine.Count(s => s.Status == SubmissionStatus.Evaluated),
                scored.Count == 0 ? null : Math.Round(scored.Average(), 1));
        }).ToList();
        return new SectionHomeworkReport(sectionId, section.ClassName, section.Name, f, t, ids.Count, rows);
    }

    public async Task<byte[]> SectionExcelAsync(Guid sectionId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var r = await SectionAsync(sectionId, from, to, ct);
        return sheets.Write([new Sheet($"{r.ClassName} {r.SectionName} homework",
            ["Roll", "Student", "Adm. no.", "Homework due", "On time", "Late", "Missing", "Evaluated", "Average %"],
            r.Students.Select(s => (IReadOnlyList<object?>)new object?[] { s.RollNumber, s.FullName, s.AdmissionNumber, s.Assigned, s.OnTime, s.Late, s.Missing, s.Evaluated, s.AveragePercent }).ToList(),
            [$"Homework with online submission, due {r.From:dd MMM yyyy} – {r.To:dd MMM yyyy} (only past due times count)."])]);
    }

    public async Task<HomeworkSummaryReport> SummaryAsync(DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var v = await RequireStaffAsync(ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(s => s.IsCurrent, ct) ?? throw new BusinessRuleException("There is no current academic session.");
        var (f, t, fromUtc, toUtc) = Range(from ?? session.StartDate, to);
        var q = db.Assignments.AsNoTracking().Where(a => a.Homework.AcademicSessionId == session.Id && a.Homework.DueAt >= fromUtc && a.Homework.DueAt <= toUtc);
        if (!v.Office) { var mine = v.TeachSections.ToList(); q = q.Where(a => mine.Contains(a.SectionId)); }
        var rows = await q.Select(a => new
        {
            a.SectionId, ClassName = a.Section.Class.Name, SectionName = a.Section.Name, Order = a.Section.Class.DisplayOrder, a.Homework.SubjectId,
            Subject = a.Homework.Subject.Name, a.Homework.RequiresSubmission,
            Strength = db.StudentEnrollments.Count(e => e.SectionId == a.SectionId && e.IsCurrent && e.Student.Status == StudentStatus.Active),
            Done = db.AssignmentSubmissions.Count(s => s.AssignmentId == a.Id && s.Status != SubmissionStatus.Pending && s.Status != SubmissionStatus.Returned)
        }).ToListAsync(ct);
        var list = rows.GroupBy(r => new { r.SectionId, r.SubjectId }).Select(g =>
        {
            var first = g.First();
            var expected = g.Where(x => x.RequiresSubmission).Sum(x => x.Strength);
            var submitted = g.Where(x => x.RequiresSubmission).Sum(x => x.Done);
            return (first.Order, Row: new SubjectSummaryRow(first.SectionId, first.ClassName, first.SectionName, first.SubjectId, first.Subject, g.Count(), expected, submitted,
                expected == 0 ? null : Math.Round(submitted * 100m / expected, 1)));
        }).OrderBy(x => x.Order).ThenBy(x => x.Row.SectionName).ThenBy(x => x.Row.SubjectName).Select(x => x.Row).ToList();
        return new HomeworkSummaryReport(f, t, list);
    }

    private (DateOnly, DateOnly, DateTime, DateTime) Range(DateOnly from, DateOnly? to)
    {
        var ist = TimeZoneInfo.FindSystemTimeZoneById("Asia/Kolkata");
        var now = clock.UtcNow;
        var t = to ?? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(now, ist));
        if (t < from) throw new BusinessRuleException("'to' must be on or after 'from'.");
        var toUtc = TimeZoneInfo.ConvertTimeToUtc(t.ToDateTime(TimeOnly.MaxValue), ist);
        return (from, t, TimeZoneInfo.ConvertTimeToUtc(from.ToDateTime(TimeOnly.MinValue), ist), toUtc < now ? toUtc : now);
    }

    private async Task<HomeworkViewer.Snapshot> RequireStaffAsync(CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        if (!v.Office && v.TeacherId is null) throw new ForbiddenException("Homework reports are for teachers and school staff.");
        return v;
    }
}

/// <summary>Syllabus, notes, worksheets and other material per class and subject (a PDF/image file and/or an https link).</summary>
public sealed class MaterialService(IAppDbContext db, ICurrentUser caller, HomeworkViewer viewer, FileService files)
{
    public async Task<IReadOnlyList<MaterialItem>> ListAsync(Guid? classId, Guid? subjectId, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        var q = db.LearningMaterials.AsNoTracking().Where(m => m.AcademicSessionId == v.SessionId);
        if (!v.Office)
        {
            var sections = v.TeachSections.Concat(v.OwnSections).ToList();
            var classes = await db.Sections.Where(s => sections.Contains(s.Id)).Select(s => s.ClassId).Distinct().ToListAsync(ct);
            q = q.Where(m => classes.Contains(m.ClassId));
        }
        if (classId is not null) q = q.Where(m => m.ClassId == classId);
        if (subjectId is not null) q = q.Where(m => m.SubjectId == subjectId);
        var rows = await q.OrderByDescending(m => m.CreatedAt).Take(300).ToListAsync(ct);
        return await ProjectAsync(rows, v, ct);
    }

    public async Task<MaterialItem> CreateAsync(SaveMaterialRequest req, Stream? content, string? fileName, string? contentType, long length, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        if (!caller.HasPermission(PermissionCatalog.Codes.HomeworkManage)) throw new ForbiddenException();
        if (content is null && string.IsNullOrWhiteSpace(req.LinkUrl)) throw new BusinessRuleException("Attach a file or add a link.");
        if (v.SessionId is null) throw new BusinessRuleException("There is no current academic session.");
        if (!await db.ClassSubjects.AnyAsync(cs => cs.ClassId == req.ClassId && cs.SubjectId == req.SubjectId && cs.AcademicSessionId == v.SessionId, ct))
            throw new BusinessRuleException("This subject isn't taught in that class this session.");
        if (!v.Office && !await db.TeacherAssignments.AnyAsync(a => a.TeacherId == v.TeacherId && a.SubjectId == req.SubjectId && a.Section.ClassId == req.ClassId && a.AcademicSessionId == v.SessionId, ct))
            throw new ForbiddenException("You can share material only for subjects you teach in that class.");
        var m = new LearningMaterial { ClassId = req.ClassId, SubjectId = req.SubjectId, AcademicSessionId = v.SessionId.Value, MaterialType = req.MaterialType,
            Title = req.Title.Trim(), Description = string.IsNullOrWhiteSpace(req.Description) ? null : req.Description.Trim(),
            LinkUrl = string.IsNullOrWhiteSpace(req.LinkUrl) ? null : req.LinkUrl.Trim(), UploadedBy = v.UserId };
        if (content is not null) m.FileAttachmentId = (await files.UploadDocumentAsync(content, fileName ?? "file", contentType ?? "", length, "LearningMaterial", m.Id, ct)).Id;
        db.LearningMaterials.Add(m);
        await db.SaveChangesAsync(ct);
        return (await ProjectAsync([m], v, ct)).Single();
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        var m = await db.LearningMaterials.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Material");
        if (!(m.UploadedBy == v.UserId || (v.Office && caller.HasPermission(PermissionCatalog.Codes.HomeworkManage)))) throw new ForbiddenException();
        db.LearningMaterials.Remove(m);
        if (m.FileAttachmentId is { } f) await files.DeleteAsync(f, ct);
        await db.SaveChangesAsync(ct);
    }

    private async Task<List<MaterialItem>> ProjectAsync(IReadOnlyList<LearningMaterial> rows, HomeworkViewer.Snapshot v, CancellationToken ct)
    {
        var classIds = rows.Select(r => r.ClassId).Distinct().ToList();
        var subjectIds = rows.Select(r => r.SubjectId).Distinct().ToList();
        var userIds = rows.Select(r => r.UploadedBy).Distinct().ToList();
        var fileIds = rows.Where(r => r.FileAttachmentId != null).Select(r => r.FileAttachmentId!.Value).ToList();
        var classes = await db.Classes.Where(c => classIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var subjects = await db.Subjects.Where(s => subjectIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var users = await db.Users.IgnoreQueryFilters().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var fileRefs = await db.FileAttachments.Where(f => fileIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => new FileRef(f.Id, f.FileName, f.ContentType, f.SizeBytes), ct);
        var canManage = caller.HasPermission(PermissionCatalog.Codes.HomeworkManage);
        return rows.Select(m => new MaterialItem(m.Id, m.ClassId, classes.GetValueOrDefault(m.ClassId) ?? "—", m.SubjectId, subjects.GetValueOrDefault(m.SubjectId) ?? "—",
            m.MaterialType, m.Title, m.Description, m.FileAttachmentId is { } f ? fileRefs.GetValueOrDefault(f) : null, m.LinkUrl,
            users.GetValueOrDefault(m.UploadedBy) ?? "—", m.CreatedAt, m.UploadedBy == v.UserId || (v.Office && canManage))).ToList();
    }
}
