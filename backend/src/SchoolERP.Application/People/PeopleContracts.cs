using FluentValidation;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.People;

// =====================================================================
// Students
// =====================================================================

public sealed record StudentListQuery : PageQuery
{
    public Guid? SessionId { get; init; }
    public Guid? ClassId { get; init; }
    public Guid? SectionId { get; init; }
    public StudentStatus? Status { get; init; }
}

public sealed record StudentListItem(Guid Id, string AdmissionNumber, string FullName, Gender Gender, DateOnly DateOfBirth,
    Guid? SectionId, string? ClassName, string? SectionName, int? RollNumber, StudentStatus Status,
    string? PrimaryParentName, string? PrimaryParentMobile, Guid? PhotoFileId, bool HasLogin);

public sealed record ParentLink(Guid ParentId, string FullName, string Mobile, string? Email, string Relationship,
    bool IsPrimaryContact, bool CanPayFees, bool HasLogin);

public sealed record DocumentItem(Guid Id, string DocumentType, Guid FileId, string FileName, long SizeBytes, string ContentType,
    bool IsVerified, DateTime UploadedAt);

public sealed record EnrollmentItem(Guid Id, Guid SessionId, string SessionName, Guid SectionId, string ClassName, string SectionName,
    int? RollNumber, DateOnly EnrolledOn, DateOnly? LeftOn, bool IsCurrent);

public sealed record StudentDetail(
    Guid Id, string AdmissionNumber, DateOnly AdmissionDate, string FirstName, string? LastName, string FullName,
    DateOnly DateOfBirth, Gender Gender, string? BloodGroup, string? Address, string? PreviousSchool, string? PenNumber,
    StudentStatus Status, DateOnly? LeftOn, string? LeavingReason, string? TransferCertificateNumber, string? TransferredToSchool,
    Guid? PhotoFileId, bool HasLogin, EnrollmentItem? Current, IReadOnlyList<ParentLink> Parents,
    IReadOnlyList<DocumentItem> Documents, IReadOnlyList<EnrollmentItem> History);

public sealed record AdmitParent(Guid? ExistingParentId, string? FullName, string? Mobile, string? Email, string? Occupation,
    string Relationship, bool IsPrimaryContact, bool CanPayFees = true);

/// <param name="AdmissionNumber">Leave empty to generate from the school's numbering format.</param>
public sealed record AdmitStudentRequest(
    string? AdmissionNumber, string FirstName, string? LastName, DateOnly DateOfBirth, Gender Gender, string? BloodGroup,
    string? Address, string? PreviousSchool, string? PenNumber, DateOnly AdmissionDate, Guid SectionId, int? RollNumber,
    IReadOnlyList<AdmitParent> Parents);

public sealed record AdmitStudentResult(StudentDetail Student, int ParentsCreated, int ParentsReused);

public sealed record UpdateStudentRequest(
    string AdmissionNumber, string FirstName, string? LastName, DateOnly DateOfBirth, Gender Gender, string? BloodGroup,
    string? Address, string? PreviousSchool, string? PenNumber, DateOnly AdmissionDate);

public sealed record ChangeSectionRequest(Guid SectionId, int? RollNumber);
public sealed record RollNumberRequest(string Order);   // "name" | "admission" | "gender-name"
public sealed record RollNumberResult(int Assigned);
public sealed record TransferStudentRequest(DateOnly LeavingDate, string Reason, string? TransferredToSchool, bool IssueTransferCertificate);
public sealed record WithdrawStudentRequest(DateOnly LeavingDate, string Reason);

public enum PromotionAction { Promote, Detain, Graduate }
public sealed record PromotionItem(Guid StudentId, PromotionAction Action, Guid? ToSectionId);
public sealed record PromoteRequest(Guid FromSectionId, Guid ToSessionId, IReadOnlyList<PromotionItem> Items);
public sealed record PromoteResult(int Promoted, int Detained, int Graduated);

public sealed record IdCard(string SchoolName, Guid? SchoolLogoFileId, string SchoolAddress, string SchoolPhone,
    Guid StudentId, string StudentName, string AdmissionNumber, string? ClassName, string? SectionName, int? RollNumber,
    DateOnly DateOfBirth, string? BloodGroup, Guid? PhotoFileId, string? ParentName, string? ParentMobile,
    string? SessionName, DateOnly? ValidTill, string QrPayload);

public sealed record CardVerification(bool Valid, string? StudentName, string? AdmissionNumber, string? ClassName, string? SectionName,
    StudentStatus? Status, Guid? PhotoFileId);

public sealed record ImportRowError(int Row, IReadOnlyList<string> Messages);
public sealed record ImportResult(int TotalRows, int ValidRows, IReadOnlyList<ImportRowError> Errors, bool Committed,
    int StudentsCreated, int ParentsCreated, int ParentsReused);

public sealed record CreateLoginRequest(string? InitialPassword, Guid? RoleId);
public sealed record CreateLoginResult(Guid UserId, string Identifier, bool MustSetPassword);

public static class Validation
{
    public static bool BeMobile(string? m) => Identifiers.NormalizeMobile(m) is not null;
    public static readonly string[] BloodGroups = ["A+", "A-", "B+", "B-", "AB+", "AB-", "O+", "O-"];
    public static readonly string[] Relationships = ["Father", "Mother", "Guardian", "Grandparent", "Sibling", "Other"];
    public static readonly string[] StudentDocumentTypes =
        ["Birth certificate", "Transfer certificate", "Previous report card", "Aadhaar (masked)", "Photograph", "Medical certificate", "Caste/category certificate", "Other"];
    public static readonly string[] EmployeeDocumentTypes =
        ["Appointment letter", "Qualification certificate", "Experience certificate", "ID proof", "Address proof", "Police verification", "Other"];
}

public sealed class AdmitStudentValidator : AbstractValidator<AdmitStudentRequest>
{
    public AdmitStudentValidator(IClock clock)
    {
        RuleFor(x => x.AdmissionNumber).MaximumLength(30).Matches("^[A-Za-z0-9/_-]+$").When(x => !string.IsNullOrWhiteSpace(x.AdmissionNumber));
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(80);
        RuleFor(x => x.LastName).MaximumLength(80);
        RuleFor(x => x.Gender).IsInEnum();
        RuleFor(x => x.DateOfBirth).Must(d => d < DateOnly.FromDateTime(clock.UtcNow) && d > DateOnly.FromDateTime(clock.UtcNow).AddYears(-25))
            .WithMessage("Enter a valid date of birth.");
        RuleFor(x => x.BloodGroup).Must(b => Validation.BloodGroups.Contains(b)).When(x => !string.IsNullOrEmpty(x.BloodGroup));
        RuleFor(x => x.PenNumber).MaximumLength(20);
        RuleFor(x => x.Address).MaximumLength(300);
        RuleFor(x => x.PreviousSchool).MaximumLength(200);
        RuleFor(x => x.SectionId).NotEmpty();
        RuleFor(x => x.RollNumber).InclusiveBetween(1, 999).When(x => x.RollNumber is not null);
        RuleFor(x => x.Parents).Must(p => p.Count <= 4).WithMessage("At most 4 parents/guardians.")
            .Must(p => p.Count(x => x.IsPrimaryContact) <= 1).WithMessage("Only one primary contact.");
        RuleForEach(x => x.Parents).ChildRules(p =>
        {
            p.RuleFor(x => x.FullName).NotEmpty().MaximumLength(150).When(x => x.ExistingParentId is null);
            p.RuleFor(x => x.Mobile).Must(Validation.BeMobile).When(x => x.ExistingParentId is null).WithMessage("Enter a valid mobile number.");
            p.RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
            p.RuleFor(x => x.Relationship).Must(r => Validation.Relationships.Contains(r)).WithMessage("Choose a relationship.");
        });
    }
}

public sealed class UpdateStudentValidator : AbstractValidator<UpdateStudentRequest>
{
    public UpdateStudentValidator(IClock clock)
    {
        RuleFor(x => x.AdmissionNumber).NotEmpty().MaximumLength(30).Matches("^[A-Za-z0-9/_-]+$");
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(80);
        RuleFor(x => x.LastName).MaximumLength(80);
        RuleFor(x => x.Gender).IsInEnum();
        RuleFor(x => x.DateOfBirth).Must(d => d < DateOnly.FromDateTime(clock.UtcNow)).WithMessage("Enter a valid date of birth.");
        RuleFor(x => x.BloodGroup).Must(b => Validation.BloodGroups.Contains(b)).When(x => !string.IsNullOrEmpty(x.BloodGroup));
        RuleFor(x => x.Address).MaximumLength(300);
    }
}

public sealed class TransferStudentValidator : AbstractValidator<TransferStudentRequest>
{
    public TransferStudentValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
        RuleFor(x => x.TransferredToSchool).MaximumLength(200);
    }
}

public sealed class WithdrawStudentValidator : AbstractValidator<WithdrawStudentRequest>
{
    public WithdrawStudentValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
}

public sealed class PromoteValidator : AbstractValidator<PromoteRequest>
{
    public PromoteValidator()
    {
        RuleFor(x => x.Items).NotEmpty();
        RuleForEach(x => x.Items).ChildRules(i =>
        {
            i.RuleFor(x => x.Action).IsInEnum();
            i.RuleFor(x => x.ToSectionId).NotNull().When(x => x.Action != PromotionAction.Graduate).WithMessage("Choose the new section.");
        });
        RuleFor(x => x.Items).Must(i => i.Select(x => x.StudentId).Distinct().Count() == i.Count).WithMessage("A student is listed twice.");
    }
}

public sealed class RollNumberValidator : AbstractValidator<RollNumberRequest>
{
    public RollNumberValidator() => RuleFor(x => x.Order).Must(o => o is "name" or "admission" or "gender-name");
}

// =====================================================================
// Parents
// =====================================================================

public sealed record ParentListItem(Guid Id, string FullName, string Mobile, string? Email, IReadOnlyList<string> Children, bool HasLogin);
public sealed record ChildLink(Guid StudentId, string StudentName, string AdmissionNumber, string? ClassName, string? SectionName,
    string Relationship, bool IsPrimaryContact, bool CanPayFees, StudentStatus Status);
public sealed record ParentDetail(Guid Id, string FullName, string Mobile, string? AlternateMobile, string? Email, string? Occupation,
    string? Address, bool HasLogin, IReadOnlyList<ChildLink> Children);
public sealed record SaveParentRequest(string FullName, string Mobile, string? AlternateMobile, string? Email, string? Occupation, string? Address);
public sealed record LinkChildRequest(Guid StudentId, string Relationship, bool IsPrimaryContact, bool CanPayFees);

public sealed class SaveParentValidator : AbstractValidator<SaveParentRequest>
{
    public SaveParentValidator()
    {
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Mobile).Must(Validation.BeMobile).WithMessage("Enter a valid mobile number.");
        RuleFor(x => x.AlternateMobile).Must(Validation.BeMobile).When(x => !string.IsNullOrWhiteSpace(x.AlternateMobile)).WithMessage("Enter a valid mobile number.");
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Occupation).MaximumLength(100);
        RuleFor(x => x.Address).MaximumLength(300);
    }
}

public sealed class LinkChildValidator : AbstractValidator<LinkChildRequest>
{
    public LinkChildValidator()
    {
        RuleFor(x => x.StudentId).NotEmpty();
        RuleFor(x => x.Relationship).Must(r => Validation.Relationships.Contains(r)).WithMessage("Choose a relationship.");
    }
}

// =====================================================================
// Employees (teachers & staff)
// =====================================================================

public sealed record EmployeeListQuery : PageQuery
{
    public EmployeeType? Type { get; init; }
    public bool? IsActive { get; init; }
}

public sealed record EmployeeListItem(Guid Id, EmployeeType Type, string EmployeeCode, string FullName, string? Designation, string Mobile,
    string? Email, bool IsActive, bool HasLogin, Guid? PhotoFileId, int Assignments, string? ClassTeacherOf);

public sealed record AssignmentItem(Guid Id, Guid TeacherId, string TeacherName, Guid SectionId, string ClassName, string SectionName,
    Guid SubjectId, string SubjectName, int PeriodsPerWeek);

public sealed record EmployeeDetail(Guid Id, EmployeeType Type, string EmployeeCode, string FullName, Gender Gender, DateOnly? DateOfBirth,
    string Mobile, string? Email, DateOnly JoiningDate, DateOnly? RelievingDate, string? Designation, string? Qualification,
    string? SpecializationOrDepartment, Guid? BranchId, bool IsActive, bool HasLogin, Guid? PhotoFileId,
    IReadOnlyList<AssignmentItem> Assignments, IReadOnlyList<SectionRef> ClassTeacherOf, IReadOnlyList<DocumentItem> Documents);

public sealed record SectionRef(Guid SectionId, string ClassName, string SectionName, string SessionName);

/// <param name="EmployeeCode">Leave empty to generate.</param>
public sealed record SaveEmployeeRequest(string? EmployeeCode, string FullName, Gender Gender, DateOnly? DateOfBirth, string Mobile,
    string? Email, DateOnly JoiningDate, string? Designation, string? Qualification, string? SpecializationOrDepartment, Guid? BranchId);

public sealed record RelieveEmployeeRequest(DateOnly RelievingDate, string Reason);
public sealed record CreateAssignmentRequest(Guid TeacherId, Guid SectionId, Guid SubjectId);
public sealed record SetClassTeacherRequest(Guid? TeacherId);

public sealed class SaveEmployeeValidator : AbstractValidator<SaveEmployeeRequest>
{
    public SaveEmployeeValidator()
    {
        RuleFor(x => x.EmployeeCode).MaximumLength(20).Matches("^[A-Za-z0-9/_-]+$").When(x => !string.IsNullOrWhiteSpace(x.EmployeeCode));
        RuleFor(x => x.FullName).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Gender).IsInEnum();
        RuleFor(x => x.Mobile).Must(Validation.BeMobile).WithMessage("Enter a valid mobile number.");
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Designation).MaximumLength(100);
        RuleFor(x => x.Qualification).MaximumLength(200);
        RuleFor(x => x.SpecializationOrDepartment).MaximumLength(100);
        RuleFor(x => x).Must(x => x.DateOfBirth is null || x.DateOfBirth < x.JoiningDate.AddYears(-16))
            .WithMessage("Date of birth must be at least 16 years before joining.");
    }
}

public sealed class RelieveEmployeeValidator : AbstractValidator<RelieveEmployeeRequest>
{
    public RelieveEmployeeValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(300);
}
