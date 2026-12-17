using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Exams;

public static class ExamTypes
{
    public static readonly string[] All = ["Unit Test", "Periodic Test", "Half Yearly", "Term", "Annual", "Pre-Board", "Other"];
}

// ---------------- Setup ----------------

public sealed record ExamListItem(Guid Id, string Name, string ExamType, DateOnly StartDate, DateOnly EndDate, decimal WeightagePercent,
    ResultStatus Status, DateTime? PublishedAt, IReadOnlyList<string> Classes, int Papers, int SheetsTotal, int SheetsApproved, int SheetsSubmitted);

public sealed record ExamPaper(Guid Id, Guid ClassId, string ClassName, Guid SubjectId, string SubjectName, DateOnly ExamDate, TimeOnly StartTime, TimeOnly EndTime,
    decimal MaxTheoryMarks, decimal MaxPracticalMarks, decimal PassingMarks, bool Locked);

public sealed record ExamDetail(Guid Id, string Name, string ExamType, DateOnly StartDate, DateOnly EndDate, decimal WeightagePercent, Guid? GradeConfigurationId,
    string? GradeScaleName, bool ShowRank, string? PrincipalRemarks, ResultStatus Status, DateTime? PublishedAt, IReadOnlyList<ExamPaper> Papers,
    bool CanManage, bool CanPublish, IReadOnlyList<string> PublishBlockers);

public sealed record SaveExamRequest(string Name, string ExamType, DateOnly StartDate, DateOnly EndDate, decimal WeightagePercent, Guid? GradeConfigurationId,
    bool ShowRank, string? PrincipalRemarks);

public sealed class SaveExamValidator : AbstractValidator<SaveExamRequest>
{
    public SaveExamValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(120);
        RuleFor(x => x.ExamType).Must(t => ExamTypes.All.Contains(t)).WithMessage($"Type must be one of: {string.Join(", ", ExamTypes.All)}.");
        RuleFor(x => x.EndDate).GreaterThanOrEqualTo(x => x.StartDate).WithMessage("The end date must be on or after the start date.");
        RuleFor(x => x.WeightagePercent).InclusiveBetween(0, 100);
        RuleFor(x => x.PrincipalRemarks).MaximumLength(500);
    }
}

public sealed record SavePaperRequest(Guid ClassId, Guid SubjectId, DateOnly ExamDate, TimeOnly StartTime, TimeOnly EndTime,
    decimal MaxTheoryMarks, decimal MaxPracticalMarks, decimal PassingMarks);

public sealed class SavePaperValidator : AbstractValidator<SavePaperRequest>
{
    public SavePaperValidator()
    {
        RuleFor(x => x.ClassId).NotEmpty();
        RuleFor(x => x.SubjectId).NotEmpty();
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime).WithMessage("The paper must end after it starts.");
        RuleFor(x => x.MaxTheoryMarks).InclusiveBetween(0, 500);
        RuleFor(x => x.MaxPracticalMarks).InclusiveBetween(0, 500);
        RuleFor(x => x).Must(x => x.MaxTheoryMarks + x.MaxPracticalMarks > 0).WithMessage("Maximum marks must be more than zero.");
        RuleFor(x => x.PassingMarks).GreaterThanOrEqualTo(0)
            .Must((x, p) => p <= x.MaxTheoryMarks + x.MaxPracticalMarks).WithMessage("Passing marks can't be more than the maximum.");
    }
}

/// <summary>Adds every subject of a class, one per day from the start date (skipping Sundays and holidays).</summary>
public sealed record AddClassPapersRequest(Guid ClassId, DateOnly FirstDate, TimeOnly StartTime, TimeOnly EndTime, decimal MaxTheoryMarks,
    decimal MaxPracticalMarks, decimal PassingMarks);

public sealed class AddClassPapersValidator : AbstractValidator<AddClassPapersRequest>
{
    public AddClassPapersValidator()
    {
        RuleFor(x => x.ClassId).NotEmpty();
        RuleFor(x => x.EndTime).GreaterThan(x => x.StartTime);
        RuleFor(x => x.MaxTheoryMarks + x.MaxPracticalMarks).GreaterThan(0).WithMessage("Maximum marks must be more than zero.");
        RuleFor(x => x.PassingMarks).GreaterThanOrEqualTo(0).Must((x, p) => p <= x.MaxTheoryMarks + x.MaxPracticalMarks).WithMessage("Passing marks can't be more than the maximum.");
    }
}

// ---------------- Marks entry ----------------

public sealed record SheetListItem(Guid ExamId, string ExamName, Guid PaperId, Guid SectionId, string ClassName, string SectionName, string SubjectName,
    DateOnly ExamDate, ResultStatus Status, int Students, int Entered, string? ReturnReason, bool CanEdit, bool CanApprove);

public sealed record MarkRow(Guid StudentId, int? RollNumber, string FullName, string AdmissionNumber, decimal? TheoryMarks, decimal? PracticalMarks,
    bool IsAbsent, bool IsExempt, string? Remarks, string? Grade);

public sealed record MarksSheetView(Guid ExamId, string ExamName, Guid PaperId, Guid SectionId, string ClassName, string SectionName, string SubjectName,
    DateOnly ExamDate, decimal MaxTheoryMarks, decimal MaxPracticalMarks, decimal PassingMarks, ResultStatus Status, string? ReturnReason,
    string? SubmittedByName, DateTime? SubmittedAt, string? ApprovedByName, DateTime? ApprovedAt, bool CanEdit, bool CanApprove, bool ExamPublished,
    IReadOnlyList<MarkRow> Students);

public sealed record MarkEntry(Guid StudentId, decimal? TheoryMarks, decimal? PracticalMarks, bool IsAbsent, bool IsExempt, string? Remarks);

public sealed record SaveMarksRequest(IReadOnlyList<MarkEntry> Entries);

public sealed class SaveMarksValidator : AbstractValidator<SaveMarksRequest>
{
    public SaveMarksValidator()
    {
        RuleFor(x => x.Entries).NotEmpty().Must(e => e.Select(i => i.StudentId).Distinct().Count() == e.Count).WithMessage("Each student can appear only once.");
        RuleForEach(x => x.Entries).ChildRules(e =>
        {
            e.RuleFor(i => i.TheoryMarks).GreaterThanOrEqualTo(0).When(i => i.TheoryMarks is not null);
            e.RuleFor(i => i.PracticalMarks).GreaterThanOrEqualTo(0).When(i => i.PracticalMarks is not null);
            e.RuleFor(i => i).Must(i => !(i.IsAbsent && i.IsExempt)).WithMessage("A student can't be both absent and exempt.");
            e.RuleFor(i => i.Remarks).MaximumLength(200);
        });
    }
}

public sealed record ReturnSheetRequest(string Reason);
public sealed class ReturnSheetValidator : AbstractValidator<ReturnSheetRequest>
{
    public ReturnSheetValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

// ---------------- Remarks, publishing ----------------

public sealed record RemarkRow(Guid StudentId, int? RollNumber, string FullName, string? TeacherRemarks);
public sealed record RemarksView(Guid ExamId, Guid SectionId, string ClassName, string SectionName, bool CanEdit, IReadOnlyList<RemarkRow> Students);
public sealed record SaveRemarksRequest(IReadOnlyList<RemarkEntry> Entries);
public sealed record RemarkEntry(Guid StudentId, string? TeacherRemarks);

public sealed class SaveRemarksValidator : AbstractValidator<SaveRemarksRequest>
{
    public SaveRemarksValidator() => RuleForEach(x => x.Entries).ChildRules(e => e.RuleFor(i => i.TeacherRemarks).MaximumLength(500));
}

public sealed record UnpublishRequest(string Reason);
public sealed class UnpublishValidator : AbstractValidator<UnpublishRequest>
{
    public UnpublishValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
}

// ---------------- Results ----------------

public sealed record SubjectResult(Guid SubjectId, string SubjectName, decimal MaxMarks, decimal PassingMarks, decimal? TheoryMarks, decimal? PracticalMarks,
    decimal? Total, bool IsAbsent, bool IsExempt, string? Grade, bool Passed, string? Remarks, decimal? ClassHighest, decimal? ClassAverage);

public sealed record ReportCardView(Guid ExamId, string ExamName, string ExamType, string SessionName, DateOnly StartDate, DateOnly EndDate,
    Guid StudentId, string StudentName, string AdmissionNumber, int? RollNumber, string? ClassName, string? SectionName, DateOnly? DateOfBirth,
    string? FatherName, string? MotherName, IReadOnlyList<SubjectResult> Subjects, decimal TotalObtained, decimal TotalMax, decimal Percentage,
    string? OverallGrade, string? GradeRemark, bool Passed, int FailedSubjects, int? ClassRank, int? SectionRank, int ClassSize,
    int? PresentDays, int? WorkingDays, string? TeacherRemarks, string? PrincipalRemarks, string? ClassTeacherName, DateTime? PublishedAt,
    IReadOnlyList<GradeBandView> GradeScale);

public sealed record GradeBandView(string Grade, decimal MinPercent, decimal MaxPercent, decimal? GradePoint, string? Remark);

public sealed record ResultRow(Guid StudentId, int? RollNumber, string FullName, string AdmissionNumber, string SectionName,
    IReadOnlyList<string> SubjectMarks, decimal TotalObtained, decimal TotalMax, decimal Percentage, string? Grade, bool Passed, int? ClassRank, int? SectionRank);

public sealed record ResultSheet(Guid ExamId, string ExamName, string ClassName, ResultStatus Status, IReadOnlyList<string> Subjects, IReadOnlyList<ResultRow> Students);

public sealed record SubjectAnalysis(string SubjectName, decimal MaxMarks, int Appeared, int Absent, int Passed, decimal? PassPercent, decimal? Average,
    decimal? Highest, decimal? Lowest, IReadOnlyDictionary<string, int> GradeDistribution);

public sealed record Topper(Guid StudentId, string FullName, string SectionName, decimal Percentage, int Rank);

public sealed record ExamAnalysis(Guid ExamId, string ExamName, string ClassName, int Students, int Passed, decimal? PassPercent, decimal? AveragePercent,
    IReadOnlyList<SubjectAnalysis> Subjects, IReadOnlyList<Topper> Toppers, IReadOnlyDictionary<string, int> GradeDistribution);

// ---------------- Student view ----------------

public sealed record UpcomingPaper(Guid ExamId, string ExamName, string SubjectName, DateOnly ExamDate, TimeOnly StartTime, TimeOnly EndTime, decimal MaxMarks);

public sealed record PublishedResult(Guid ExamId, string ExamName, string ExamType, DateOnly EndDate, decimal WeightagePercent, decimal Percentage,
    string? Grade, bool Passed, int? ClassRank, DateTime? PublishedAt);

public sealed record StudentExams(Guid StudentId, string StudentName, IReadOnlyList<UpcomingPaper> Upcoming, IReadOnlyList<PublishedResult> Results,
    decimal? WeightedPercentage, string? WeightedGrade);
