using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;
using HomeworkEntity = SchoolERP.Domain.Entities.Homework;

namespace SchoolERP.Application.Learning;

/// <summary>
/// Submitting and evaluating work.
/// * The student (or a linked parent, for young children) adds text and files, then submits. Work can be changed and
///   resubmitted until the teacher evaluates it; after the due time only if the homework allows late work (marked late).
/// * The teacher who set the homework evaluates (marks within the maximum, feedback) or returns it for redoing with a note;
///   returned work can be submitted again. Work handed in on paper can be evaluated without an online submission.
/// * Homework without online submission gets a notebook check instead: who did it.
/// </summary>
public sealed class SubmissionService(IAppDbContext db, HomeworkViewer viewer, HomeworkService homework, FileService files,
    NotificationQueue notices, IClock clock)
{
    public const int MaxFiles = 5;

    public async Task<IReadOnlyList<SubmissionView>> ListAsync(Guid homeworkId, Guid? sectionId, CancellationToken ct)
    {
        var (v, h) = await LoadAsync(homeworkId, ct);
        var staff = v.Office || (v.TeacherId is not null && (h.TeacherId == v.TeacherId || h.Assignments.Any(a => v.TeachSections.Contains(a.SectionId))));
        if (!staff) throw new ForbiddenException();
        var sections = h.Assignments.Select(a => a.SectionId).Where(s => sectionId is null || s == sectionId).ToList();
        var students = await db.StudentEnrollments.Where(e => sections.Contains(e.SectionId) && e.IsCurrent && e.Student.Status == StudentStatus.Active)
            .Select(e => e.StudentId).ToListAsync(ct);
        return await homework.SubmissionsAsync(h, students, v, ct);
    }

    public async Task<SubmissionView> SubmitAsync(Guid homeworkId, SubmitRequest req, CancellationToken ct)
    {
        var (v, h, sub) = await OwnSubmissionAsync(homeworkId, req.StudentId, create: true, ct);
        var content = string.IsNullOrWhiteSpace(req.Content) ? null : req.Content.Trim();
        var hasFiles = await db.FileAttachments.AnyAsync(f => f.OwnerEntityType == "SubmissionFile" && f.OwnerEntityId == sub!.Id, ct);
        if (content is null && !hasFiles) throw new BusinessRuleException("Write an answer or attach at least one file before submitting.");
        var now = clock.UtcNow;
        if (sub!.Status is SubmissionStatus.Pending or SubmissionStatus.Returned) sub.Attempts++;
        sub.Content = content;
        sub.SubmittedAt = now;
        sub.IsLate = now > h.DueAt;
        sub.Status = sub.IsLate ? SubmissionStatus.Late : SubmissionStatus.Submitted;
        sub.SubmittedByUserId = v.UserId;
        await db.SaveChangesAsync(ct);
        return await ViewAsync(h, req.StudentId, v, ct);
    }

    public async Task<SubmissionView> AddFileAsync(Guid homeworkId, Guid studentId, Stream content, string name, string type, long length, CancellationToken ct)
    {
        var (v, h, sub) = await OwnSubmissionAsync(homeworkId, studentId, create: true, ct);
        if (await db.FileAttachments.CountAsync(f => f.OwnerEntityType == "SubmissionFile" && f.OwnerEntityId == sub!.Id, ct) >= MaxFiles)
            throw new BusinessRuleException($"You can attach at most {MaxFiles} files.");
        await db.SaveChangesAsync(ct);                       // make sure the submission row exists before the file points at it
        await files.UploadDocumentAsync(content, name, type, length, "SubmissionFile", sub!.Id, ct);
        await db.SaveChangesAsync(ct);
        return await ViewAsync(h, studentId, v, ct);
    }

    public async Task<SubmissionView> RemoveFileAsync(Guid homeworkId, Guid studentId, Guid fileId, CancellationToken ct)
    {
        var (v, h, sub) = await OwnSubmissionAsync(homeworkId, studentId, create: false, ct);
        if (sub is null || !await db.FileAttachments.AnyAsync(f => f.Id == fileId && f.OwnerEntityType == "SubmissionFile" && f.OwnerEntityId == sub.Id, ct))
            throw new NotFoundException("File");
        await files.DeleteAsync(fileId, ct);
        return await ViewAsync(h, studentId, v, ct);
    }

    public async Task<SubmissionView> EvaluateAsync(Guid homeworkId, EvaluateRequest req, CancellationToken ct)
    {
        var (v, h) = await LoadAsync(homeworkId, ct);
        if (!viewer.CanManage(v, h)) throw new ForbiddenException();
        if (v.TeacherId is null) throw new BusinessRuleException("Work is evaluated by teachers. Ask the subject teacher to do this.");
        if (!h.RequiresSubmission) throw new BusinessRuleException("This homework isn't submitted online. Use the notebook check instead.");
        await EnsureInSectionsAsync(h, req.StudentId, ct);

        var sub = await db.AssignmentSubmissions.FirstOrDefaultAsync(s => s.Assignment.HomeworkId == h.Id && s.StudentId == req.StudentId, ct);
        if (req.Action == EvaluationAction.Return)
        {
            if (sub is null || sub.Status is SubmissionStatus.Pending or SubmissionStatus.Returned)
                throw new BusinessRuleException("Only submitted work can be returned.");
            sub.Status = SubmissionStatus.Returned;
            db.AssignmentEvaluations.Add(new AssignmentEvaluation { SubmissionId = sub.Id, EvaluatedByTeacherId = v.TeacherId.Value, Feedback = req.Feedback!.Trim(), EvaluatedAt = clock.UtcNow });
            await Notify(h, req.StudentId, "HOMEWORK_RETURNED", "Homework returned", "Please redo and resubmit", "गृहकार्य लौटाया गया", "कृपया फिर से करके जमा करें", ct);
        }
        else
        {
            if (h.MaxScore is null && req.Score is not null) throw new BusinessRuleException("This homework has no marks. Leave the score empty.");
            if (h.MaxScore is { } max && req.Score > max) throw new BusinessRuleException($"The score can't be more than {max:0.##}.");
            sub ??= await NewSubmissionAsync(h, req.StudentId, ct);
            sub.Status = SubmissionStatus.Evaluated;
            db.AssignmentEvaluations.Add(new AssignmentEvaluation { SubmissionId = sub.Id, EvaluatedByTeacherId = v.TeacherId.Value, Score = req.Score,
                Feedback = string.IsNullOrWhiteSpace(req.Feedback) ? null : req.Feedback.Trim(), EvaluatedAt = clock.UtcNow });
            var scoreEn = req.Score is { } sc && h.MaxScore is { } m ? $"{sc:0.##}/{m:0.##}" : "Checked";
            await Notify(h, req.StudentId, "HOMEWORK_EVALUATED", "Homework checked", scoreEn, "गृहकार्य जाँचा गया", scoreEn == "Checked" ? "जाँच पूरी" : scoreEn, ct);
        }
        await db.SaveChangesAsync(ct);
        return await ViewAsync(h, req.StudentId, v, ct);
    }

    /// <summary>For homework done in notebooks: students in the list did it, everyone else in the section did not.</summary>
    public async Task<IReadOnlyList<SubmissionView>> NotebookCheckAsync(Guid homeworkId, NotebookCheckRequest req, CancellationToken ct)
    {
        var (v, h) = await LoadAsync(homeworkId, ct);
        if (!viewer.CanManage(v, h)) throw new ForbiddenException();
        if (v.TeacherId is null) throw new BusinessRuleException("Work is checked by teachers. Ask the subject teacher to do this.");
        if (h.RequiresSubmission) throw new BusinessRuleException("This homework is submitted online. Evaluate each submission instead.");
        var assignment = h.Assignments.FirstOrDefault(a => a.SectionId == req.SectionId) ?? throw new NotFoundException("Section");
        var roster = await db.StudentEnrollments.Where(e => e.SectionId == req.SectionId && e.IsCurrent && e.Student.Status == StudentStatus.Active)
            .Select(e => e.StudentId).ToListAsync(ct);
        if (req.DoneStudentIds.Except(roster).Any()) throw new BusinessRuleException("Some students are not in this section.");
        var existing = await db.AssignmentSubmissions.Where(s => s.AssignmentId == assignment.Id).ToDictionaryAsync(s => s.StudentId, ct);
        var now = clock.UtcNow;
        foreach (var sid in roster)
        {
            if (!existing.TryGetValue(sid, out var sub))
                db.AssignmentSubmissions.Add(sub = new AssignmentSubmission { AssignmentId = assignment.Id, StudentId = sid });
            var done = req.DoneStudentIds.Contains(sid);
            sub.Status = done ? SubmissionStatus.Evaluated : SubmissionStatus.Returned;
            sub.SubmittedByUserId = v.UserId;
            db.AssignmentEvaluations.Add(new AssignmentEvaluation { SubmissionId = sub.Id, EvaluatedByTeacherId = v.TeacherId.Value, EvaluatedAt = now,
                Feedback = done ? (string.IsNullOrWhiteSpace(req.Remark) ? "Done" : req.Remark.Trim()) : "Not done" });
        }
        var notDone = roster.Except(req.DoneStudentIds).ToList();
        await notices.AddAsync(await notices.StudentAndParentUsersAsync(notDone, ct), new Notice("HOMEWORK_NOT_DONE",
            "Homework not done", h.Title, "गृहकार्य नहीं किया", h.Title, new { homeworkId = h.Id }), ct);
        await db.SaveChangesAsync(ct);
        return await homework.SubmissionsAsync(h, roster, v, ct);
    }

    // ---------------- helpers ----------------

    private async Task<(HomeworkViewer.Snapshot, HomeworkEntity)> LoadAsync(Guid id, CancellationToken ct)
    {
        var v = await viewer.GetAsync(ct);
        var h = await viewer.Visible(v).Include(x => x.Assignments).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Homework");
        return (v, h);
    }

    /// <summary>The caller's own (or own child's) submission, checked for the submission window.</summary>
    private async Task<(HomeworkViewer.Snapshot, HomeworkEntity, AssignmentSubmission?)> OwnSubmissionAsync(Guid homeworkId, Guid studentId, bool create, CancellationToken ct)
    {
        var (v, h) = await LoadAsync(homeworkId, ct);
        if (!v.OwnStudents.Contains(studentId)) throw new ForbiddenException("Only the student or their parent can submit this work.");
        if (h.AssignedAt > clock.UtcNow) throw new NotFoundException("Homework");
        if (!h.RequiresSubmission) throw new BusinessRuleException("This homework is done in the notebook; there is nothing to submit online.");
        await EnsureInSectionsAsync(h, studentId, ct);
        if (h.DueAt < clock.UtcNow && !h.AllowLateSubmission) throw new BusinessRuleException("The due time has passed and this homework doesn't accept late work.");
        var sub = await db.AssignmentSubmissions.FirstOrDefaultAsync(s => s.Assignment.HomeworkId == h.Id && s.StudentId == studentId, ct);
        if (sub?.Status == SubmissionStatus.Evaluated) throw new BusinessRuleException("This work has already been evaluated.");
        if (sub is null && create) sub = await NewSubmissionAsync(h, studentId, ct);
        return (v, h, sub);
    }

    private async Task<AssignmentSubmission> NewSubmissionAsync(HomeworkEntity h, Guid studentId, CancellationToken ct)
    {
        var section = await db.StudentEnrollments.Where(e => e.StudentId == studentId && e.IsCurrent).Select(e => e.SectionId).FirstAsync(ct);
        var assignment = h.Assignments.First(a => a.SectionId == section);
        var sub = new AssignmentSubmission { AssignmentId = assignment.Id, StudentId = studentId };
        db.AssignmentSubmissions.Add(sub);
        return sub;
    }

    private async Task EnsureInSectionsAsync(HomeworkEntity h, Guid studentId, CancellationToken ct)
    {
        var sections = h.Assignments.Select(a => a.SectionId).ToList();
        if (!await db.StudentEnrollments.AnyAsync(e => e.StudentId == studentId && e.IsCurrent && sections.Contains(e.SectionId), ct))
            throw new NotFoundException("Student");
    }

    private async Task<SubmissionView> ViewAsync(HomeworkEntity h, Guid studentId, HomeworkViewer.Snapshot v, CancellationToken ct) =>
        (await homework.SubmissionsAsync(h, [studentId], v, ct)).Single();

    private async Task Notify(HomeworkEntity h, Guid studentId, string type, string titleEn, string bodyEn, string titleHi, string bodyHi, CancellationToken ct) =>
        await notices.AddAsync(await notices.StudentAndParentUsersAsync([studentId], ct),
            new Notice(type, titleEn, $"{h.Title}: {bodyEn}", titleHi, $"{h.Title}: {bodyHi}", new { homeworkId = h.Id, studentId, at = clock.UtcNow.Ticks }), ct);
}
