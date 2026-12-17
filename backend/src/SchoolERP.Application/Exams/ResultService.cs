using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.People;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Exams;

public sealed record SchoolHeader(string Name, string Address, string Phone, string Email, string Board, string? Affiliation, byte[]? Logo);

/// <summary>Renders a report card to PDF (implemented in Infrastructure).</summary>
public interface IReportCardPdf
{
    byte[] Render(ReportCardView card, SchoolHeader school);
}

/// <summary>
/// Results for reading: report cards, the class result sheet (tabulation), analysis and a student's exams page.
/// Students and parents see results only after publishing. Staff with exams.manage or results.approve (and class teachers
/// for their section) can preview before publishing; results are always computed from the marks with the same rules.
/// </summary>
public sealed class ResultService(IAppDbContext db, ICurrentUser caller, ExamAccess access, StudentAccessService students, ResultCalculator calculator,
    AttendanceCalendar calendar, ISpreadsheet sheets, IReportCardPdf pdf, IFileStorage storage)
{
    public async Task<ReportCardView> ReportCardAsync(Guid examId, Guid studentId, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        var e = await db.Examinations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == examId, ct) ?? throw new NotFoundException("Examination");
        var enrollment = await db.StudentEnrollments.AsNoTracking().Where(en => en.StudentId == studentId && en.AcademicSessionId == e.AcademicSessionId)
            .OrderByDescending(en => en.IsCurrent).Select(en => new { en.SectionId, en.RollNumber, en.Section.ClassId, ClassName = en.Section.Class.Name, SectionName = en.Section.Name, en.Section.ClassTeacherId })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Report card");

        var own = s.OwnStudents.Contains(studentId);
        var staff = !own && caller.HasPermission(PermissionCatalog.Codes.ExamsRead) && await students.CanAccessStudentAsync(studentId, ct) && (s.Office || s.TeacherId is not null);
        if (!own && !staff) throw new NotFoundException("Report card");
        var preview = s.Approve || s.Manage || s.ClassTeacherOf.Contains(enrollment.SectionId);
        if (e.ResultStatus != ResultStatus.Published && !(staff && preview)) throw new NotFoundException("Report card");

        var cls = (await calculator.ComputeAsync(e, enrollment.ClassId, ct)).SingleOrDefault() ?? throw new NotFoundException("Report card");
        if (!cls.Outcomes.TryGetValue(studentId, out var o)) throw new NotFoundException("Report card");
        var stored = await db.ReportCards.AsNoTracking().FirstOrDefaultAsync(r => r.ExaminationId == examId && r.StudentId == studentId, ct);
        var student = await db.Students.AsNoTracking().FirstAsync(x => x.Id == studentId, ct);
        var parents = await db.ParentStudentMappings.AsNoTracking().Where(m => m.StudentId == studentId).Select(m => new { m.Relationship, m.Parent.FullName }).ToListAsync(ct);
        var session = await db.AcademicSessions.AsNoTracking().Where(x => x.Id == e.AcademicSessionId).Select(x => x.Name).FirstAsync(ct);
        var classTeacher = enrollment.ClassTeacherId is null ? null : await db.Teachers.Where(t => t.Id == enrollment.ClassTeacherId).Select(t => t.FullName).FirstOrDefaultAsync(ct);
        var att = await db.StudentAttendance.AsNoTracking().Where(a => a.StudentId == studentId && a.PeriodNumber == 0 && a.AcademicSessionId == e.AcademicSessionId && a.Date <= e.EndDate)
            .Select(a => a.Status).ToListAsync(ct);
        var bands = await calculator.BandsAsync(e, ct);

        var subjects = cls.Papers.Select(p =>
        {
            var sub = o.Subjects.First(x => x.PaperId == p.PaperId);
            cls.Marks.TryGetValue((studentId, p.PaperId), out var m);
            var totals = cls.Outcomes.Values.Select(v => v.Subjects.First(x => x.PaperId == p.PaperId)).Where(x => !x.Exempt && !x.Absent && x.Total is not null).Select(x => x.Total!.Value).ToList();
            return new SubjectResult(p.SubjectId, cls.SubjectNames[p.PaperId], p.Max, p.Passing, m?.TheoryMarks, m?.PracticalMarks, sub.Total, sub.Absent, sub.Exempt, sub.Grade, sub.Passed,
                m?.Remarks, totals.Count == 0 ? null : totals.Max(), totals.Count == 0 ? null : Math.Round(totals.Average(), 1));
        }).ToList();
        var showRank = e.ShowRank;
        return new ReportCardView(e.Id, e.Name, e.ExamType, session, e.StartDate, e.EndDate, studentId, StudentService.FullName(student), student.AdmissionNumber, enrollment.RollNumber,
            enrollment.ClassName, enrollment.SectionName, student.DateOfBirth, parents.FirstOrDefault(p => p.Relationship == "Father")?.FullName,
            parents.FirstOrDefault(p => p.Relationship == "Mother")?.FullName, subjects, o.Obtained, o.Max, o.Percentage, o.Grade?.Grade, o.Grade?.Remark, o.Passed, o.Failed,
            showRank ? cls.ClassRanks.GetValueOrDefault(studentId) is var cr && cr > 0 ? cr : null : null,
            showRank ? cls.SectionRanks.GetValueOrDefault(studentId) is var sr && sr > 0 ? sr : null : null, cls.Students.Count,
            att.Count == 0 ? null : att.Count(a => a is AttendanceStatus.Present or AttendanceStatus.Late or AttendanceStatus.HalfDay), att.Count == 0 ? null : att.Count,
            stored?.TeacherRemarks, e.PrincipalRemarks, classTeacher, e.PublishedAt,
            GradeCalculator.WithRanges(bands).Select(b => new GradeBandView(b.Band.Grade, b.Band.MinPercent, b.MaxPercent, b.Band.GradePoint, b.Band.Remark)).ToList());
    }

    public async Task<(byte[] Content, string FileName)> ReportCardPdfAsync(Guid examId, Guid studentId, CancellationToken ct)
    {
        var card = await ReportCardAsync(examId, studentId, ct);
        var school = await db.Schools.AsNoTracking().FirstAsync(ct);
        byte[]? logo = null;
        if (Guid.TryParse(school.LogoFileId, out var logoId))
        {
            var key = await db.FileAttachments.Where(f => f.Id == logoId).Select(f => f.StorageKey).FirstOrDefaultAsync(ct);
            if (key is not null && await storage.OpenReadAsync(key, ct) is { } stream) { using var ms = new MemoryStream(); await stream.CopyToAsync(ms, ct); logo = ms.ToArray(); await stream.DisposeAsync(); }
        }
        var header = new SchoolHeader(school.Name, string.Join(", ", new[] { school.AddressLine1, school.AddressLine2, school.City, school.State, school.PostalCode }.Where(x => !string.IsNullOrWhiteSpace(x))),
            school.Phone, school.Email, school.Board.ToString(), school.AffiliationNumber, logo);
        var name = $"report-card-{card.AdmissionNumber.Replace('/', '-')}-{card.ExamName}.pdf".Replace(' ', '-');
        return (pdf.Render(card, header), name);
    }

    public async Task<ResultSheet> ResultSheetAsync(Guid examId, Guid classId, CancellationToken ct)
    {
        var (e, cls, visibleSections) = await StaffClassAsync(examId, classId, ct);
        var rows = cls.Students.Where(st => visibleSections is null || visibleSections.Contains(st.SectionId)).Select(st =>
        {
            var o = cls.Outcomes[st.StudentId];
            return new ResultRow(st.StudentId, st.RollNumber, st.FullName, st.AdmissionNumber, st.SectionName,
                o.Subjects.Select(x => x.Exempt ? "EX" : x.Absent ? "AB" : x.Total?.ToString("0.##") ?? "").ToList(), o.Obtained, o.Max, o.Percentage, o.Grade?.Grade, o.Passed,
                cls.ClassRanks.GetValueOrDefault(st.StudentId) is var r && r > 0 ? r : null, cls.SectionRanks.GetValueOrDefault(st.StudentId) is var sr && sr > 0 ? sr : null);
        }).ToList();
        return new ResultSheet(e.Id, e.Name, cls.ClassName, e.ResultStatus, cls.Papers.Select(p => $"{cls.SubjectNames[p.PaperId]} ({p.Max:0.##})").ToList(), rows);
    }

    public async Task<(byte[] Content, string FileName)> ResultSheetExcelAsync(Guid examId, Guid classId, CancellationToken ct)
    {
        var r = await ResultSheetAsync(examId, classId, ct);
        var headers = new List<string> { "Section", "Roll", "Student", "Adm. no." };
        headers.AddRange(r.Subjects);
        headers.AddRange(["Total", "Max", "%", "Grade", "Result", "Class rank", "Section rank"]);
        var rows = r.Students.Select(s =>
        {
            var row = new List<object?> { s.SectionName, s.RollNumber, s.FullName, s.AdmissionNumber };
            row.AddRange(s.SubjectMarks);
            row.AddRange([s.TotalObtained, s.TotalMax, s.Percentage, s.Grade, s.Passed ? "Pass" : "Fail", s.ClassRank, s.SectionRank]);
            return (IReadOnlyList<object?>)row;
        }).ToList();
        return (sheets.Write([new Sheet($"{r.ClassName} {r.ExamName}", headers, rows, [r.Status == ResultStatus.Published ? "Published results." : "Not published yet: provisional, from the marks entered so far.", "AB absent · EX exempt"])]),
            $"result-{r.ClassName}-{r.ExamName}.xlsx".Replace(' ', '-'));
    }

    public async Task<ExamAnalysis> AnalysisAsync(Guid examId, Guid classId, CancellationToken ct)
    {
        var (e, cls, visibleSections) = await StaffClassAsync(examId, classId, ct);
        var roster = cls.Students.Where(st => visibleSections is null || visibleSections.Contains(st.SectionId)).ToList();
        var outcomes = roster.Select(st => cls.Outcomes[st.StudentId]).ToList();
        var subjects = cls.Papers.Select(p =>
        {
            var subs = outcomes.Select(o => o.Subjects.First(x => x.PaperId == p.PaperId)).Where(x => !x.Exempt).ToList();
            var appeared = subs.Where(x => !x.Absent).ToList();
            var totals = appeared.Select(x => x.Total ?? 0).ToList();
            return new SubjectAnalysis(cls.SubjectNames[p.PaperId], p.Max, appeared.Count, subs.Count(x => x.Absent), subs.Count(x => x.Passed),
                subs.Count == 0 ? null : Math.Round(subs.Count(x => x.Passed) * 100m / subs.Count, 1), totals.Count == 0 ? null : Math.Round(totals.Average(), 1),
                totals.Count == 0 ? null : totals.Max(), totals.Count == 0 ? null : totals.Min(),
                appeared.Where(x => x.Grade is not null).GroupBy(x => x.Grade!).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count()));
        }).ToList();
        var counted = outcomes.Where(o => o.Max > 0).ToList();
        var toppers = roster.Where(st => cls.Outcomes[st.StudentId].Max > 0).OrderByDescending(st => cls.Outcomes[st.StudentId].Percentage).Take(5)
            .Select(st => new Topper(st.StudentId, st.FullName, st.SectionName, cls.Outcomes[st.StudentId].Percentage, cls.ClassRanks.GetValueOrDefault(st.StudentId))).ToList();
        return new ExamAnalysis(e.Id, e.Name, cls.ClassName, roster.Count, counted.Count(o => o.Passed),
            counted.Count == 0 ? null : Math.Round(counted.Count(o => o.Passed) * 100m / counted.Count, 1), counted.Count == 0 ? null : Math.Round(counted.Average(o => o.Percentage), 1),
            subjects, toppers, counted.Where(o => o.Grade is not null).GroupBy(o => o.Grade!.Grade).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count()));
    }

    /// <summary>Students and parents: upcoming papers (date sheet), published results and the session's weighted percentage.</summary>
    public async Task<StudentExams> ForStudentAsync(Guid? studentId, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        var sid = studentId ?? await db.Students.Where(x => x.UserId == s.UserId).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
                  ?? s.OwnStudents.FirstOrDefault();
        if (sid == Guid.Empty || !(s.OwnStudents.Contains(sid) || await students.CanAccessStudentAsync(sid, ct))) throw new NotFoundException("Student");
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.IsCurrent, ct);
        var student = await db.Students.AsNoTracking().FirstAsync(x => x.Id == sid, ct);
        var classId = await db.StudentEnrollments.Where(en => en.StudentId == sid && en.AcademicSessionId == session!.Id && en.IsCurrent).Select(en => (Guid?)en.Section.ClassId).FirstOrDefaultAsync(ct);
        var today = await calendar.TodayAsync(ct);
        var upcoming = classId is null ? [] : await db.ExaminationSubjects.AsNoTracking()
            .Where(p => p.ClassId == classId && p.Examination.AcademicSessionId == session!.Id && p.ExamDate >= today)
            .OrderBy(p => p.ExamDate).ThenBy(p => p.StartTime)
            .Select(p => new UpcomingPaper(p.ExaminationId, p.Examination.Name, p.Subject.Name, p.ExamDate, p.StartTime, p.EndTime, p.MaxTheoryMarks + p.MaxPracticalMarks)).ToListAsync(ct);
        var results = await db.ReportCards.AsNoTracking().Where(r => r.StudentId == sid && r.Examination.ResultStatus == ResultStatus.Published && r.Examination.AcademicSessionId == session!.Id)
            .OrderBy(r => r.Examination.EndDate)
            .Select(r => new PublishedResult(r.ExaminationId, r.Examination.Name, r.Examination.ExamType, r.Examination.EndDate, r.Examination.WeightagePercent, r.Percentage,
                r.OverallGrade, r.Passed, r.Examination.ShowRank ? r.ClassRank : null, r.Examination.PublishedAt)).ToListAsync(ct);
        var weighted = results.Where(r => r.WeightagePercent > 0).ToList();
        decimal? pct = weighted.Count == 0 ? null : Math.Round(weighted.Sum(r => r.Percentage * r.WeightagePercent) / weighted.Sum(r => r.WeightagePercent), 2);
        string? grade = null;
        if (pct is { } p2)
        {
            var json = await db.GradeConfigurations.Where(g => g.IsDefault).Select(g => g.BandsJson).FirstOrDefaultAsync(ct);
            var bands = json is null ? [] : GradingService.Deserialize(json);
            grade = bands.Count == 0 ? null : GradeCalculator.Grade(p2, bands).Grade;
        }
        return new StudentExams(sid, StudentService.FullName(student), upcoming, results, pct, grade);
    }

    // ---------------- helpers ----------------

    /// <summary>Office (manage/approve or school-wide read) see the whole class; teachers see the sections they teach.</summary>
    private async Task<(Examination, ResultCalculator.ClassResult, HashSet<Guid>?)> StaffClassAsync(Guid examId, Guid classId, CancellationToken ct)
    {
        var s = await access.GetAsync(ct);
        var e = await db.Examinations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == examId, ct) ?? throw new NotFoundException("Examination");
        HashSet<Guid>? visible = null;
        if (!(s.Approve || s.Manage || (s.Office && caller.HasPermission(PermissionCatalog.Codes.ExamsRead))))
        {
            if (s.TeacherId is null) throw new ForbiddenException("Result sheets are for teachers and the exam office.");
            visible = s.Teaches.Select(t => t.Section).Concat(s.ClassTeacherOf).ToHashSet();
        }
        var cls = (await calculator.ComputeAsync(e, classId, ct)).SingleOrDefault() ?? throw new NotFoundException("Class");
        if (visible is not null && !cls.Students.Any(st => visible.Contains(st.SectionId))) throw new NotFoundException("Class");
        return (e, cls, visible);
    }
}
