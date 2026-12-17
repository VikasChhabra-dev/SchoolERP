using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Exams;

/// <summary>
/// Marks sheets (one per paper and section).
/// * The subject teacher of that section (or exam office staff) enters marks while the sheet is a draft; drafts can be partial.
/// * Submitting needs every student marked, absent or exempt, and locks the sheet for the teacher.
/// * results.approve holders can correct a submitted sheet, approve it, or return it with a reason (back to draft).
/// * Nothing changes after results are published; unpublish first.
/// </summary>
public sealed class MarksService(IAppDbContext db, ExamAccess access, NotificationQueue notices, IClock clock)
{
    public async Task<IReadOnlyList<SheetListItem>> ListAsync(Guid? examId, ResultStatus? status, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        var session = await db.AcademicSessions.Where(x => x.IsCurrent).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct);
        var papers = await db.ExaminationSubjects.AsNoTracking()
            .Where(p => p.Examination.AcademicSessionId == session && (examId == null || p.ExaminationId == examId) && p.Examination.ResultStatus != ResultStatus.Published)
            .Select(p => new { p.Id, p.ExaminationId, Exam = p.Examination.Name, p.ClassId, p.SubjectId, Subject = p.Subject.Name, p.ExamDate }).ToListAsync(ct);
        var classIds = papers.Select(p => p.ClassId).Distinct().ToList();
        var sections = await db.Sections.AsNoTracking().Where(x => classIds.Contains(x.ClassId) && x.AcademicSessionId == session)
            .Select(x => new { x.Id, x.ClassId, ClassName = x.Class.Name, Order = x.Class.DisplayOrder, x.Name,
                N = db.StudentEnrollments.Count(en => en.SectionId == x.Id && en.IsCurrent && en.Student.Status == StudentStatus.Active) })
            .Where(x => x.N > 0).ToListAsync(ct);
        var paperIds = papers.Select(p => p.Id).ToList();
        var sheets = await db.MarksSheets.AsNoTracking().Where(m => paperIds.Contains(m.ExaminationSubjectId)).ToListAsync(ct);
        var enteredRows = await db.StudentMarks.AsNoTracking().Where(m => paperIds.Contains(m.ExaminationSubjectId)
                && (m.IsAbsent || m.IsExempt || m.TheoryMarks != null || m.PracticalMarks != null))
            .Select(m => new { m.ExaminationSubjectId, m.StudentId }).ToListAsync(ct);
        var sectionIds = sections.Select(x => x.Id).ToList();
        var sectionOf = await db.StudentEnrollments.AsNoTracking().Where(en => sectionIds.Contains(en.SectionId) && en.IsCurrent)
            .Select(en => new { en.StudentId, en.SectionId }).ToDictionaryAsync(x => x.StudentId, x => x.SectionId, ct);
        var entered = enteredRows.Where(r => sectionOf.ContainsKey(r.StudentId))
            .GroupBy(r => new { r.ExaminationSubjectId, Section = sectionOf[r.StudentId] })
            .Select(g => new { g.Key.ExaminationSubjectId, g.Key.Section, N = g.Count() }).ToList();
        var list = new List<(int Order, SheetListItem Item)>();
        foreach (var p in papers)
            foreach (var sec in sections.Where(x => x.ClassId == p.ClassId))
            {
                var canEnter = access.CanEnter(s, sec.Id, p.SubjectId);
                if (!canEnter && !s.Approve) continue;
                var sheet = sheets.FirstOrDefault(x => x.ExaminationSubjectId == p.Id && x.SectionId == sec.Id);
                var st = sheet?.Status ?? ResultStatus.Draft;
                if (status is not null && st != status) continue;
                list.Add((sec.Order, new SheetListItem(p.ExaminationId, p.Exam, p.Id, sec.Id, sec.ClassName, sec.Name, p.Subject, p.ExamDate, st, sec.N,
                    entered.FirstOrDefault(x => x.ExaminationSubjectId == p.Id && x.Section == sec.Id)?.N ?? 0, sheet?.ReturnReason,
                    canEnter && st == ResultStatus.Draft || s.Approve && st == ResultStatus.Submitted, s.Approve && st == ResultStatus.Submitted)));
            }
        return list.OrderBy(x => x.Item.ExamDate).ThenBy(x => x.Order).ThenBy(x => x.Item.SectionName).ThenBy(x => x.Item.SubjectName).Select(x => x.Item).ToList();
    }

    public async Task<MarksSheetView> GetAsync(Guid paperId, Guid sectionId, CancellationToken ct)
    {
        var (s, paper, section, sheet, canEnter) = await LoadAsync(paperId, sectionId, ct);
        var roster = await RosterAsync(sectionId, ct);
        var marks = await db.StudentMarks.AsNoTracking().Where(m => m.ExaminationSubjectId == paperId && roster.Select(r => r.StudentId).Contains(m.StudentId))
            .ToDictionaryAsync(m => m.StudentId, ct);
        var users = new[] { sheet?.SubmittedBy, sheet?.ApprovedBy }.Where(x => x != null).Select(x => x!.Value).ToList();
        var names = await db.Users.IgnoreQueryFilters().Where(u => users.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var published = paper.Examination.ResultStatus == ResultStatus.Published;
        var st = sheet?.Status ?? ResultStatus.Draft;
        return new MarksSheetView(paper.ExaminationId, paper.Examination.Name, paper.Id, sectionId, section.ClassName, section.Name, paper.Subject.Name, paper.ExamDate,
            paper.MaxTheoryMarks, paper.MaxPracticalMarks, paper.PassingMarks, st, sheet?.ReturnReason,
            sheet?.SubmittedBy is { } sb ? names.GetValueOrDefault(sb) : null, sheet?.SubmittedAt, sheet?.ApprovedBy is { } ab ? names.GetValueOrDefault(ab) : null, sheet?.ApprovedAt,
            !published && (canEnter && st == ResultStatus.Draft || s.Approve && st == ResultStatus.Submitted), !published && s.Approve && st == ResultStatus.Submitted, published,
            roster.Select(r =>
            {
                marks.TryGetValue(r.StudentId, out var m);
                return new MarkRow(r.StudentId, r.RollNumber, r.FullName, r.AdmissionNumber, m?.TheoryMarks, m?.PracticalMarks, m?.IsAbsent ?? false, m?.IsExempt ?? false, m?.Remarks, m?.Grade);
            }).ToList());
    }

    public async Task<MarksSheetView> SaveAsync(Guid paperId, Guid sectionId, SaveMarksRequest req, CancellationToken ct)
    {
        var view = await GetAsync(paperId, sectionId, ct);
        if (!view.CanEdit) throw new BusinessRuleException(view.ExamPublished ? "Results are published. Ask for them to be unpublished to change marks."
            : view.Status == ResultStatus.Draft ? "You can't enter marks for this subject and section." : "This sheet has been submitted. Ask for it to be returned to make changes.");
        var s = await access.GetAsync(ct);
        var rosterIds = view.Students.Select(r => r.StudentId).ToHashSet();
        if (req.Entries.Any(e => !rosterIds.Contains(e.StudentId))) throw new BusinessRuleException("Some students are not in this section.");
        foreach (var e in req.Entries)
        {
            if (e.TheoryMarks > view.MaxTheoryMarks) throw new BusinessRuleException($"Theory marks can't be more than {view.MaxTheoryMarks:0.##}.");
            if (e.PracticalMarks > view.MaxPracticalMarks) throw new BusinessRuleException($"Practical marks can't be more than {view.MaxPracticalMarks:0.##}.");
            if (view.MaxPracticalMarks == 0 && e.PracticalMarks is > 0) throw new BusinessRuleException("This paper has no practical marks.");
        }
        var ids = req.Entries.Select(e => e.StudentId).ToList();
        var existing = await db.StudentMarks.Where(m => m.ExaminationSubjectId == paperId && ids.Contains(m.StudentId)).ToDictionaryAsync(m => m.StudentId, ct);
        foreach (var e in req.Entries)
        {
            if (!existing.TryGetValue(e.StudentId, out var m)) db.StudentMarks.Add(m = new StudentMark { ExaminationSubjectId = paperId, StudentId = e.StudentId });
            var blank = e.IsAbsent || e.IsExempt;
            m.TheoryMarks = blank ? null : e.TheoryMarks; m.PracticalMarks = blank ? null : e.PracticalMarks;
            m.IsAbsent = e.IsAbsent; m.IsExempt = e.IsExempt; m.Remarks = string.IsNullOrWhiteSpace(e.Remarks) ? null : e.Remarks.Trim();
            m.EnteredByUserId = s.UserId; m.Status = view.Status;
        }
        await EnsureSheetAsync(paperId, sectionId, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(paperId, sectionId, ct);
    }

    public async Task<MarksSheetView> SubmitAsync(Guid paperId, Guid sectionId, CancellationToken ct)
    {
        var view = await GetAsync(paperId, sectionId, ct);
        if (!view.CanEdit || view.Status != ResultStatus.Draft) throw new BusinessRuleException("Only a draft sheet can be submitted, by its subject teacher or the exam office.");
        var missing = view.Students.Count(r => !r.IsAbsent && !r.IsExempt
            && ((view.MaxTheoryMarks > 0 && r.TheoryMarks is null) || (view.MaxPracticalMarks > 0 && r.PracticalMarks is null)));
        if (missing > 0) throw new BusinessRuleException($"Enter marks for every student (or mark absent/exempt) before submitting. {missing} still blank.");
        var s = await access.GetAsync(ct);
        var sheet = await EnsureSheetAsync(paperId, sectionId, ct);
        sheet.Status = ResultStatus.Submitted; sheet.SubmittedBy = s.UserId; sheet.SubmittedAt = clock.UtcNow; sheet.ReturnReason = null;
        await SetMarkStatusAsync(paperId, sectionId, ResultStatus.Submitted, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(paperId, sectionId, ct);
    }

    public async Task<MarksSheetView> ApproveAsync(Guid paperId, Guid sectionId, CancellationToken ct)
    {
        var view = await GetAsync(paperId, sectionId, ct);
        var s = await access.GetAsync(ct);
        if (!s.Approve) throw new ForbiddenException();
        if (view.ExamPublished || view.Status != ResultStatus.Submitted) throw new BusinessRuleException("Only a submitted sheet can be approved.");
        var sheet = await EnsureSheetAsync(paperId, sectionId, ct);
        sheet.Status = ResultStatus.Approved; sheet.ApprovedBy = s.UserId; sheet.ApprovedAt = clock.UtcNow;
        await SetMarkStatusAsync(paperId, sectionId, ResultStatus.Approved, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(paperId, sectionId, ct);
    }

    public async Task<MarksSheetView> ReturnAsync(Guid paperId, Guid sectionId, string reason, CancellationToken ct)
    {
        var view = await GetAsync(paperId, sectionId, ct);
        var s = await access.GetAsync(ct);
        if (!s.Approve) throw new ForbiddenException();
        if (view.ExamPublished || view.Status == ResultStatus.Draft) throw new BusinessRuleException("Only a submitted or approved sheet can be returned.");
        var sheet = await EnsureSheetAsync(paperId, sectionId, ct);
        var teacher = sheet.SubmittedBy;
        sheet.Status = ResultStatus.Draft; sheet.ReturnReason = reason.Trim(); sheet.ApprovedBy = null; sheet.ApprovedAt = null;
        await SetMarkStatusAsync(paperId, sectionId, ResultStatus.Draft, ct);
        if (teacher is { } t)
            await notices.AddAsync([t], new Notice("MARKS_RETURNED", "Marks returned for correction", $"{view.ExamName} · {view.SubjectName} · {view.ClassName} {view.SectionName}: {reason.Trim()}",
                "अंक सुधार हेतु लौटाए गए", $"{view.ExamName} · {view.SubjectName} · {view.ClassName} {view.SectionName}: {reason.Trim()}",
                new { paperId, sectionId, at = clock.UtcNow.Ticks }), ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(paperId, sectionId, ct);
    }

    // ---------------- Class-teacher remarks ----------------

    public async Task<RemarksView> RemarksAsync(Guid examId, Guid sectionId, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        var e = await db.Examinations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == examId, ct) ?? throw new NotFoundException("Examination");
        var section = await db.Sections.AsNoTracking().Where(x => x.Id == sectionId).Select(x => new { ClassName = x.Class.Name, x.Name }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Section");
        var allowed = s.ClassTeacherOf.Contains(sectionId) || s.Approve || (s.Manage && s.Office);
        if (!allowed) throw new ForbiddenException("Report card remarks are written by the class teacher.");
        var roster = await RosterAsync(sectionId, ct);
        var ids = roster.Select(r => r.StudentId).ToList();
        var remarks = await db.ReportCards.AsNoTracking().Where(r => r.ExaminationId == examId && ids.Contains(r.StudentId)).ToDictionaryAsync(r => r.StudentId, r => r.TeacherRemarks, ct);
        return new RemarksView(examId, sectionId, section.ClassName, section.Name, e.ResultStatus != ResultStatus.Published,
            roster.Select(r => new RemarkRow(r.StudentId, r.RollNumber, r.FullName, remarks.GetValueOrDefault(r.StudentId))).ToList());
    }

    public async Task<RemarksView> SaveRemarksAsync(Guid examId, Guid sectionId, SaveRemarksRequest req, CancellationToken ct)
    {
        var view = await RemarksAsync(examId, sectionId, ct);
        if (!view.CanEdit) throw new BusinessRuleException("Results are published. Unpublish them to change remarks.");
        var roster = view.Students.Select(r => r.StudentId).ToHashSet();
        if (req.Entries.Any(e => !roster.Contains(e.StudentId))) throw new BusinessRuleException("Some students are not in this section.");
        var ids = req.Entries.Select(e => e.StudentId).ToList();
        var cards = await db.ReportCards.Where(r => r.ExaminationId == examId && ids.Contains(r.StudentId)).ToDictionaryAsync(r => r.StudentId, ct);
        foreach (var e in req.Entries)
        {
            if (!cards.TryGetValue(e.StudentId, out var rc)) db.ReportCards.Add(rc = new ReportCard { ExaminationId = examId, StudentId = e.StudentId, SectionId = sectionId });
            rc.TeacherRemarks = string.IsNullOrWhiteSpace(e.TeacherRemarks) ? null : e.TeacherRemarks.Trim();
        }
        await db.SaveChangesAsync(ct);
        return await RemarksAsync(examId, sectionId, ct);
    }

    // ---------------- helpers ----------------

    private sealed record SectionInfo(string ClassName, string Name, Guid ClassId);

    private async Task<(ExamAccess.Snapshot, ExaminationSubject, SectionInfo, MarksSheet?, bool)> LoadAsync(Guid paperId, Guid sectionId, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        var paper = await db.ExaminationSubjects.AsNoTracking().Include(p => p.Examination).Include(p => p.Subject).FirstOrDefaultAsync(p => p.Id == paperId, ct)
                    ?? throw new NotFoundException("Paper");
        var section = await db.Sections.AsNoTracking().Where(x => x.Id == sectionId).Select(x => new SectionInfo(x.Class.Name, x.Name, x.ClassId)).FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Section");
        if (section.ClassId != paper.ClassId) throw new NotFoundException("Section");
        var canEnter = access.CanEnter(s, sectionId, paper.SubjectId);
        if (!canEnter && !s.Approve && !(s.Office && s.Manage)) throw new NotFoundException("Marks sheet");
        var sheet = await db.MarksSheets.AsNoTracking().FirstOrDefaultAsync(m => m.ExaminationSubjectId == paperId && m.SectionId == sectionId, ct);
        return (s, paper, section, sheet, canEnter);
    }

    private async Task<MarksSheet> EnsureSheetAsync(Guid paperId, Guid sectionId, CancellationToken ct)
    {
        var sheet = db.MarksSheets.Local.FirstOrDefault(m => m.ExaminationSubjectId == paperId && m.SectionId == sectionId)
                    ?? await db.MarksSheets.FirstOrDefaultAsync(m => m.ExaminationSubjectId == paperId && m.SectionId == sectionId, ct);
        if (sheet is null) db.MarksSheets.Add(sheet = new MarksSheet { ExaminationSubjectId = paperId, SectionId = sectionId });
        return sheet;
    }

    private async Task SetMarkStatusAsync(Guid paperId, Guid sectionId, ResultStatus status, CancellationToken ct)
    {
        var ids = (await RosterAsync(sectionId, ct)).Select(r => r.StudentId).ToList();
        foreach (var m in await db.StudentMarks.Where(m => m.ExaminationSubjectId == paperId && ids.Contains(m.StudentId)).ToListAsync(ct)) m.Status = status;
    }

    private sealed record RosterRow(Guid StudentId, int? RollNumber, string FullName, string AdmissionNumber);

    private async Task<List<RosterRow>> RosterAsync(Guid sectionId, CancellationToken ct) =>
        await db.StudentEnrollments.AsNoTracking().Where(en => en.SectionId == sectionId && en.IsCurrent && en.Student.Status == StudentStatus.Active)
            .OrderBy(en => en.RollNumber).ThenBy(en => en.Student.FirstName)
            .Select(en => new RosterRow(en.StudentId, en.RollNumber, en.Student.LastName == null ? en.Student.FirstName : en.Student.FirstName + " " + en.Student.LastName, en.Student.AdmissionNumber))
            .ToListAsync(ct);
}
