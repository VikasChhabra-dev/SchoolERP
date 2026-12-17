using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Exams;

/// <summary>
/// Pure result rules (no database), so they can be unit tested:
/// * A subject total is theory + practical. Absent = 0 and fails the subject. Exempt = left out of totals and doesn't fail.
/// * A subject is passed when the total reaches its passing marks.
/// * Percentage = obtained ÷ maximum over subjects that count. The overall grade comes from the exam's grading scale.
/// * The student passes when every counted subject is passed.
/// * Ranks use standard competition ranking (1, 2, 2, 4) on percentage, among students with at least one counted subject.
/// </summary>
public static class ResultMath
{
    public sealed record Paper(Guid PaperId, Guid SubjectId, decimal MaxTheory, decimal MaxPractical, decimal Passing)
    {
        public decimal Max => MaxTheory + MaxPractical;
    }
    public sealed record Mark(decimal? Theory, decimal? Practical, bool Absent, bool Exempt);
    public sealed record SubjectOutcome(Guid PaperId, decimal Max, decimal? Total, bool Absent, bool Exempt, bool Passed, string? Grade);
    public sealed record Outcome(decimal Obtained, decimal Max, decimal Percentage, GradeResult? Grade, bool Passed, int Failed, IReadOnlyList<SubjectOutcome> Subjects);

    public static Outcome Compute(IReadOnlyList<Paper> papers, IReadOnlyDictionary<Guid, Mark> marks, IReadOnlyList<GradeBand> bands)
    {
        var subjects = new List<SubjectOutcome>();
        foreach (var p in papers)
        {
            var m = marks.GetValueOrDefault(p.PaperId) ?? new Mark(null, null, true, false);   // nothing recorded counts as absent
            if (m.Exempt) { subjects.Add(new SubjectOutcome(p.PaperId, p.Max, null, false, true, true, null)); continue; }
            if (m.Absent) { subjects.Add(new SubjectOutcome(p.PaperId, p.Max, 0, true, false, false, "AB")); continue; }
            var total = (m.Theory ?? 0) + (m.Practical ?? 0);
            var grade = bands.Count == 0 ? null : GradeCalculator.Grade(GradeCalculator.Percentage(total, p.Max), bands).Grade;
            subjects.Add(new SubjectOutcome(p.PaperId, p.Max, total, false, false, total >= p.Passing, grade));
        }
        var counted = subjects.Where(s => !s.Exempt).ToList();
        var obtained = counted.Sum(s => s.Total ?? 0);
        var max = counted.Sum(s => s.Max);
        var pct = GradeCalculator.Percentage(obtained, max);
        var failed = counted.Count(s => !s.Passed);
        return new Outcome(obtained, max, pct, bands.Count == 0 || max == 0 ? null : GradeCalculator.Grade(pct, bands), failed == 0 && counted.Count > 0, failed, subjects);
    }

    public static Dictionary<Guid, int> Rank(IEnumerable<(Guid Id, decimal Percentage)> rows)
    {
        var ordered = rows.OrderByDescending(r => r.Percentage).ToList();
        var ranks = new Dictionary<Guid, int>();
        for (var i = 0; i < ordered.Count; i++)
            ranks[ordered[i].Id] = i > 0 && ordered[i].Percentage == ordered[i - 1].Percentage ? ranks[ordered[i - 1].Id] : i + 1;
        return ranks;
    }
}

/// <summary>Loads marks for an exam, computes every student's result (live, from approved or draft marks) and stores report cards on publish.</summary>
public sealed class ResultCalculator(IAppDbContext db, IClock clock)
{
    public sealed record StudentRow(Guid StudentId, Guid SectionId, Guid ClassId, int? RollNumber, string FullName, string AdmissionNumber, string SectionName);

    public sealed record ClassResult(Guid ClassId, string ClassName, IReadOnlyList<ResultMath.Paper> Papers, IReadOnlyDictionary<Guid, string> SubjectNames,
        IReadOnlyList<StudentRow> Students, IReadOnlyDictionary<Guid, ResultMath.Outcome> Outcomes, IReadOnlyDictionary<Guid, int> ClassRanks,
        IReadOnlyDictionary<Guid, int> SectionRanks, IReadOnlyDictionary<(Guid Student, Guid Paper), StudentMark> Marks);

    public async Task<IReadOnlyList<GradeBand>> BandsAsync(Examination e, CancellationToken ct)
    {
        var json = e.GradeConfigurationId is { } id
            ? await db.GradeConfigurations.Where(g => g.Id == id).Select(g => g.BandsJson).FirstOrDefaultAsync(ct)
            : await db.GradeConfigurations.Where(g => g.IsDefault).Select(g => g.BandsJson).FirstOrDefaultAsync(ct);
        return json is null ? [] : GradingService.Deserialize(json);
    }

    public async Task<List<ClassResult>> ComputeAsync(Examination e, Guid? onlyClass, CancellationToken ct)
    {
        var bands = await BandsAsync(e, ct);
        var papers = await db.ExaminationSubjects.AsNoTracking().Where(p => p.ExaminationId == e.Id && (onlyClass == null || p.ClassId == onlyClass))
            .Select(p => new { p.Id, p.ClassId, p.SubjectId, Subject = p.Subject.Name, p.MaxTheoryMarks, p.MaxPracticalMarks, p.PassingMarks, p.ExamDate }).ToListAsync(ct);
        var classIds = papers.Select(p => p.ClassId).Distinct().ToList();
        var classes = await db.Classes.AsNoTracking().Where(c => classIds.Contains(c.Id)).OrderBy(c => c.DisplayOrder).Select(c => new { c.Id, c.Name }).ToListAsync(ct);
        var students = await db.StudentEnrollments.AsNoTracking()
            .Where(en => en.AcademicSessionId == e.AcademicSessionId && en.IsCurrent && en.Student.Status == StudentStatus.Active && classIds.Contains(en.Section.ClassId))
            .OrderBy(en => en.Section.Name).ThenBy(en => en.RollNumber)
            .Select(en => new StudentRow(en.StudentId, en.SectionId, en.Section.ClassId, en.RollNumber,
                en.Student.LastName == null ? en.Student.FirstName : en.Student.FirstName + " " + en.Student.LastName, en.Student.AdmissionNumber, en.Section.Name))
            .ToListAsync(ct);
        var paperIds = papers.Select(p => p.Id).ToList();
        var marks = await db.StudentMarks.AsNoTracking().Where(m => paperIds.Contains(m.ExaminationSubjectId)).ToListAsync(ct);
        var markMap = marks.ToDictionary(m => (m.StudentId, m.ExaminationSubjectId));

        var result = new List<ClassResult>();
        foreach (var c in classes)
        {
            var specs = papers.Where(p => p.ClassId == c.Id).OrderBy(p => p.ExamDate).ThenBy(p => p.Subject)
                .Select(p => new ResultMath.Paper(p.Id, p.SubjectId, p.MaxTheoryMarks, p.MaxPracticalMarks, p.PassingMarks)).ToList();
            var names = papers.Where(p => p.ClassId == c.Id).ToDictionary(p => p.Id, p => p.Subject);
            var roster = students.Where(s => s.ClassId == c.Id).ToList();
            var outcomes = roster.ToDictionary(s => s.StudentId, s => ResultMath.Compute(specs,
                specs.Where(p => markMap.ContainsKey((s.StudentId, p.PaperId))).ToDictionary(p => p.PaperId, p =>
                {
                    var m = markMap[(s.StudentId, p.PaperId)];
                    return new ResultMath.Mark(m.TheoryMarks, m.PracticalMarks, m.IsAbsent, m.IsExempt);
                }), bands));
            var eligible = roster.Where(s => outcomes[s.StudentId].Max > 0).ToList();
            var classRanks = ResultMath.Rank(eligible.Select(s => (s.StudentId, outcomes[s.StudentId].Percentage)));
            var sectionRanks = eligible.GroupBy(s => s.SectionId).SelectMany(g => ResultMath.Rank(g.Select(s => (s.StudentId, outcomes[s.StudentId].Percentage))))
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            result.Add(new ClassResult(c.Id, c.Name, specs, names, roster, outcomes, classRanks, sectionRanks,
                marks.Where(m => specs.Any(p => p.PaperId == m.ExaminationSubjectId)).ToDictionary(m => (m.StudentId, m.ExaminationSubjectId))));
        }
        return result;
    }

    /// <summary>On publish: writes a report card per student and stores subject grades. Returns the students affected.</summary>
    public async Task<List<Guid>> ComputeAndStoreAsync(Examination e, CancellationToken ct)
    {
        var classes = await ComputeAsync(e, null, ct);
        var studentIds = classes.SelectMany(c => c.Students.Select(s => s.StudentId)).ToList();
        var existing = await db.ReportCards.Where(r => r.ExaminationId == e.Id).ToDictionaryAsync(r => r.StudentId, ct);
        var attendance = (await db.StudentAttendance.AsNoTracking()
            .Where(a => studentIds.Contains(a.StudentId) && a.PeriodNumber == 0 && a.AcademicSessionId == e.AcademicSessionId && a.Date <= e.EndDate)
            .GroupBy(a => new { a.StudentId, a.Status }).Select(g => new { g.Key.StudentId, g.Key.Status, N = g.Count() }).ToListAsync(ct))
            .ToLookup(x => x.StudentId);
        var now = clock.UtcNow;
        foreach (var c in classes)
            foreach (var s in c.Students)
            {
                var o = c.Outcomes[s.StudentId];
                if (!existing.TryGetValue(s.StudentId, out var rc)) db.ReportCards.Add(rc = new ReportCard { StudentId = s.StudentId, ExaminationId = e.Id });
                var att = attendance[s.StudentId].ToList();
                rc.SectionId = s.SectionId; rc.TotalObtained = o.Obtained; rc.TotalMax = o.Max; rc.Percentage = o.Percentage; rc.OverallGrade = o.Grade?.Grade;
                rc.Passed = o.Passed; rc.FailedSubjects = o.Failed; rc.ClassRank = c.ClassRanks.GetValueOrDefault(s.StudentId); rc.SectionRank = c.SectionRanks.GetValueOrDefault(s.StudentId);
                rc.WorkingDays = att.Count == 0 ? null : att.Where(x => x.Status != AttendanceStatus.Holiday).Sum(x => x.N);
                rc.PresentDays = att.Count == 0 ? null : att.Where(x => x.Status is AttendanceStatus.Present or AttendanceStatus.Late or AttendanceStatus.HalfDay).Sum(x => x.N);
                rc.PrincipalRemarks = e.PrincipalRemarks; rc.GeneratedAt = now;
                if (rc.ClassRank == 0) rc.ClassRank = null;
                if (rc.SectionRank == 0) rc.SectionRank = null;
            }
        var paperIds = classes.SelectMany(c => c.Papers.Select(p => p.PaperId)).ToList();
        var marks = await db.StudentMarks.Where(m => paperIds.Contains(m.ExaminationSubjectId)).ToListAsync(ct);
        var grades = classes.SelectMany(c => c.Outcomes.SelectMany(o => o.Value.Subjects.Select(sub => (o.Key, sub.PaperId, sub.Grade)))).ToDictionary(x => (x.Key, x.PaperId), x => x.Grade);
        foreach (var m in marks) { m.Grade = grades.GetValueOrDefault((m.StudentId, m.ExaminationSubjectId)); m.Status = ResultStatus.Published; }
        return studentIds;
    }
}
