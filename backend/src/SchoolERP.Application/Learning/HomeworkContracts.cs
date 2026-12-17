using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Learning;

public sealed record FileRef(Guid Id, string FileName, string ContentType, long SizeBytes);
public sealed record SectionRef(Guid SectionId, string Label);

/// <summary>Counts for one homework across its sections (teachers and office).</summary>
public sealed record HomeworkStats(int Students, int Submitted, int Late, int Evaluated, int Returned, int Pending);

/// <summary>The viewing student's own state (students and parents).</summary>
public sealed record MyHomeworkState(Guid StudentId, SubmissionStatus Status, bool IsLate, DateTime? SubmittedAt, decimal? Score, string? Feedback);

public sealed record HomeworkListItem(
    Guid Id, string Title, Guid SubjectId, string SubjectName, string TeacherName, DateTime AssignedAt, DateTime DueAt,
    bool RequiresSubmission, decimal? MaxScore, IReadOnlyList<SectionRef> Sections, int AttachmentCount, bool IsOverdue,
    HomeworkStats? Stats, MyHomeworkState? Mine);

public sealed record HomeworkDetail(
    Guid Id, string Title, string Description, Guid SubjectId, string SubjectName, Guid TeacherId, string TeacherName,
    DateTime AssignedAt, DateTime DueAt, bool RequiresSubmission, bool AllowLateSubmission, decimal? MaxScore,
    IReadOnlyList<SectionRef> Sections, IReadOnlyList<FileRef> Attachments, bool CanEdit, bool CanEvaluate, bool IsOverdue,
    HomeworkStats? Stats, SubmissionView? Mine);

public sealed record SubmissionView(
    Guid? Id, Guid StudentId, string StudentName, int? RollNumber, string SectionLabel, SubmissionStatus Status, bool IsLate,
    DateTime? SubmittedAt, string? Content, IReadOnlyList<FileRef> Files, int Attempts, decimal? Score, string? Feedback,
    DateTime? EvaluatedAt, string? EvaluatedBy, bool CanEdit, string? SubmittedByName);

/// <summary>A subject in a section that the caller may set homework for (as that teacher).</summary>
public sealed record HomeworkTarget(Guid TeacherId, string TeacherName, Guid SubjectId, string SubjectName, Guid SectionId, Guid ClassId, string SectionLabel);

public sealed record SaveHomeworkRequest(
    string Title, string Description, Guid SubjectId, IReadOnlyList<Guid> SectionIds, DateTime DueAt,
    bool RequiresSubmission, bool AllowLateSubmission, decimal? MaxScore, Guid? TeacherId);

public sealed class SaveHomeworkValidator : AbstractValidator<SaveHomeworkRequest>
{
    public SaveHomeworkValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).NotEmpty().MaximumLength(8000);
        RuleFor(x => x.SubjectId).NotEmpty();
        RuleFor(x => x.SectionIds).NotEmpty().WithMessage("Choose at least one section.")
            .Must(s => s.Distinct().Count() == s.Count).WithMessage("A section is listed twice.");
        RuleFor(x => x.MaxScore).InclusiveBetween(1, 1000).When(x => x.MaxScore is not null);
        RuleFor(x => x).Must(x => x.RequiresSubmission || x.MaxScore is null).WithMessage("Marks are only for homework that is submitted.");
    }
}

public sealed record SubmitRequest(Guid StudentId, string? Content);

public sealed class SubmitValidator : AbstractValidator<SubmitRequest>
{
    public SubmitValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.Content).MaximumLength(8000);
    }
}

public enum EvaluationAction { Evaluate = 1, Return = 2 }

public sealed record EvaluateRequest(Guid StudentId, EvaluationAction Action, decimal? Score, string? Feedback);

public sealed class EvaluateValidator : AbstractValidator<EvaluateRequest>
{
    public EvaluateValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.Action).IsInEnum();
        RuleFor(x => x.Score).GreaterThanOrEqualTo(0).When(x => x.Score is not null);
        RuleFor(x => x.Feedback).MaximumLength(4000);
        RuleFor(x => x).Must(x => x.Action != EvaluationAction.Return || !string.IsNullOrWhiteSpace(x.Feedback))
            .WithMessage("Tell the student what to redo when returning work.");
    }
}

/// <summary>Notebook check for homework that isn't submitted in the app: who did it.</summary>
public sealed record NotebookCheckRequest(Guid SectionId, IReadOnlyList<Guid> DoneStudentIds, string? Remark);

public sealed class NotebookCheckValidator : AbstractValidator<NotebookCheckRequest>
{
    public NotebookCheckValidator()
    {
        RuleFor(x => x.SectionId).NotEmpty();
        RuleFor(x => x.Remark).MaximumLength(500);
    }
}

// ---------------- Reports ----------------

public sealed record StudentHomeworkRow(Guid StudentId, int? RollNumber, string FullName, string AdmissionNumber,
    int Assigned, int OnTime, int Late, int Missing, int Evaluated, decimal? AveragePercent);

public sealed record SectionHomeworkReport(Guid SectionId, string ClassName, string SectionName, DateOnly From, DateOnly To, int HomeworkCount,
    IReadOnlyList<StudentHomeworkRow> Students);

public sealed record SubjectSummaryRow(Guid SectionId, string ClassName, string SectionName, Guid SubjectId, string SubjectName,
    int HomeworkCount, int Expected, int Submitted, decimal? SubmissionRate);

public sealed record HomeworkSummaryReport(DateOnly From, DateOnly To, IReadOnlyList<SubjectSummaryRow> Rows);

// ---------------- Study material ----------------

public sealed record MaterialItem(Guid Id, Guid ClassId, string ClassName, Guid SubjectId, string SubjectName, string MaterialType,
    string Title, string? Description, FileRef? File, string? LinkUrl, string UploadedByName, DateTime CreatedAt, bool CanDelete);

public sealed record SaveMaterialRequest(Guid ClassId, Guid SubjectId, string MaterialType, string Title, string? Description, string? LinkUrl);

public sealed class SaveMaterialValidator : AbstractValidator<SaveMaterialRequest>
{
    public static readonly string[] Types = ["Syllabus", "Notes", "Worksheet", "Material"];
    public SaveMaterialValidator()
    {
        RuleFor(x => x.ClassId).NotEmpty();
        RuleFor(x => x.SubjectId).NotEmpty();
        RuleFor(x => x.MaterialType).Must(t => Types.Contains(t)).WithMessage("Type must be Syllabus, Notes, Worksheet or Material.");
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Description).MaximumLength(2000);
        RuleFor(x => x.LinkUrl).MaximumLength(500)
            .Must(u => u is null || (Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            .WithMessage("Links must start with https://");
    }
}
