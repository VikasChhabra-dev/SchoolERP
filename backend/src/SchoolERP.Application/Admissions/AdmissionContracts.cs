using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Admissions;

// ---------------- Settings ----------------

/// <summary>One class's admission rules. Seats null = no limit on offers (section capacity still applies at enrolment).</summary>
public sealed record AdmissionClassRule(Guid ClassId, bool Open, int? Seats, decimal? MinAgeYears, decimal? MaxAgeYears);

public sealed record AdmissionDocumentRule(string Code, string Label, bool Required);

/// <param name="SessionId">The session admissions are for. Null: the next session if one exists, otherwise the current one.</param>
/// <param name="AgeAsOn">The date ages are worked out on. Null: the session's start date.</param>
/// <param name="FeeBeforeDecision">An application can only be approved once its fee is paid or waived.</param>
public sealed record AdmissionSettings(
    bool PortalOpen, Guid? SessionId, DateOnly? OpensOn, DateOnly? ClosesOn, DateOnly? AgeAsOn,
    decimal ApplicationFee, bool FeeBeforeDecision, bool AllowOnlineFee,
    IReadOnlyList<AdmissionClassRule> Classes, IReadOnlyList<AdmissionDocumentRule> Documents,
    string? Instructions, string? InstructionsHi, string NumberPrefix, bool NotifyApplicants, bool CopyDocumentsOnEnrol, bool AssignFeesOnEnrol)
{
    public static readonly AdmissionDocumentRule[] DefaultDocuments =
    [
        new("birth_certificate", "Birth certificate", true),
        new("photo", "Passport-size photo", true),
        new("aadhaar", "Aadhaar card (student)", false),
        new("report_card", "Last report card", false),
        new("transfer_certificate", "Transfer certificate", false),
        new("address_proof", "Address proof", false),
    ];

    public static AdmissionSettings Default => new(false, null, null, null, null, 0, true, true, [], DefaultDocuments, null, null, "APP", true, true, true);
}

public sealed class AdmissionSettingsValidator : AbstractValidator<AdmissionSettings>
{
    public AdmissionSettingsValidator()
    {
        RuleFor(x => x.ApplicationFee).InclusiveBetween(0, 100_000);
        RuleFor(x => x.NumberPrefix).NotEmpty().MaximumLength(8).Matches("^[A-Za-z0-9]+$").WithMessage("Use letters and digits only for the prefix.");
        RuleFor(x => x).Must(x => x.OpensOn is null || x.ClosesOn is null || x.OpensOn <= x.ClosesOn).WithMessage("The closing date is before the opening date.");
        RuleFor(x => x.Classes).Must(c => c.Select(r => r.ClassId).Distinct().Count() == c.Count).WithMessage("A class appears twice.");
        RuleForEach(x => x.Classes).ChildRules(c =>
        {
            c.RuleFor(r => r.Seats).InclusiveBetween(0, 2000);
            c.RuleFor(r => r.MinAgeYears).InclusiveBetween(1, 25);
            c.RuleFor(r => r.MaxAgeYears).InclusiveBetween(1, 25);
            c.RuleFor(r => r).Must(r => r.MinAgeYears is null || r.MaxAgeYears is null || r.MinAgeYears <= r.MaxAgeYears).WithMessage("Minimum age is above maximum age.");
        });
        RuleFor(x => x.Documents).Must(d => d.Count <= 15).WithMessage("At most 15 document types.")
            .Must(d => d.Select(r => r.Code).Distinct().Count() == d.Count).WithMessage("Two document types have the same code.");
        RuleForEach(x => x.Documents).ChildRules(d =>
        {
            d.RuleFor(r => r.Code).NotEmpty().MaximumLength(40).Matches("^[a-z0-9_]+$").WithMessage("Document codes use lower-case letters, digits and _.");
            d.RuleFor(r => r.Label).NotEmpty().MaximumLength(80);
        });
        RuleFor(x => x.Instructions).MaximumLength(3000);
        RuleFor(x => x.InstructionsHi).MaximumLength(3000);
    }
}

// ---------------- The application form ----------------

public sealed record ApplicantParent(string Relationship, string FullName, string? Mobile, string? Email, string? Occupation, string? Qualification, bool IsPrimary);

/// <summary>What the family fills in. Stored as JSON on the application; key fields are copied to columns.</summary>
public sealed record ApplicationForm(
    string FirstName, string? LastName, DateOnly DateOfBirth, Gender Gender, string? BloodGroup, string? Religion, string? Category,
    string? MotherTongue, string? Address, string? City, string? PostalCode, string? PreviousSchool, string? PreviousClass, string? PreviousBoard,
    string? PenNumber, string? MedicalNotes, IReadOnlyList<ApplicantParent> Parents, string? Language);

public sealed class ApplicationFormValidator : AbstractValidator<ApplicationForm>
{
    public ApplicationFormValidator()
    {
        RuleFor(x => x.FirstName).NotEmpty().MaximumLength(60);
        RuleFor(x => x.LastName).MaximumLength(60);
        RuleFor(x => x.DateOfBirth).Must(d => d > new DateOnly(1995, 1, 1) && d < DateOnly.FromDateTime(DateTime.UtcNow)).WithMessage("Enter a valid date of birth.");
        RuleFor(x => x.Gender).IsInEnum();
        RuleFor(x => x.BloodGroup).MaximumLength(5);
        RuleFor(x => x.Religion).MaximumLength(40);
        RuleFor(x => x.Category).MaximumLength(20);
        RuleFor(x => x.MotherTongue).MaximumLength(40);
        RuleFor(x => x.Address).MaximumLength(400);
        RuleFor(x => x.City).MaximumLength(60);
        RuleFor(x => x.PostalCode).Matches("^[0-9]{6}$").When(x => !string.IsNullOrWhiteSpace(x.PostalCode)).WithMessage("PIN code has 6 digits.");
        RuleFor(x => x.PreviousSchool).MaximumLength(150);
        RuleFor(x => x.PreviousClass).MaximumLength(30);
        RuleFor(x => x.PreviousBoard).MaximumLength(30);
        RuleFor(x => x.PenNumber).MaximumLength(20);
        RuleFor(x => x.MedicalNotes).MaximumLength(500);
        RuleFor(x => x.Language).Must(l => l is null or "en" or "hi");
        RuleFor(x => x.Parents).NotEmpty().WithMessage("Add at least one parent or guardian.").Must(p => p.Count <= 3).WithMessage("At most three parents or guardians.")
            .Must(p => p.Count(x => x.IsPrimary) == 1).WithMessage("Choose one main contact.")
            .Must(p => p.Any(x => x.IsPrimary && AdmissionMath.Mobile(x.Mobile) is not null)).WithMessage("The main contact needs a 10-digit mobile number.");
        RuleForEach(x => x.Parents).ChildRules(p =>
        {
            p.RuleFor(r => r.Relationship).Must(r => r is "Father" or "Mother" or "Guardian").WithMessage("Relationship is Father, Mother or Guardian.");
            p.RuleFor(r => r.FullName).NotEmpty().MaximumLength(100);
            p.RuleFor(r => r.Mobile).Must(m => string.IsNullOrWhiteSpace(m) || AdmissionMath.Mobile(m) is not null).WithMessage("Mobile numbers have 10 digits and start with 6–9.");
            p.RuleFor(r => r.Email).EmailAddress().MaximumLength(200).When(r => !string.IsNullOrWhiteSpace(r.Email));
            p.RuleFor(r => r.Occupation).MaximumLength(80);
            p.RuleFor(r => r.Qualification).MaximumLength(80);
        });
    }
}

// ---------------- Public portal ----------------

public sealed record PortalClass(Guid ClassId, string Name, int DisplayOrder, decimal? MinAgeYears, decimal? MaxAgeYears, int? SeatsLeft, bool Full);

public sealed record PortalInfo(string SchoolCode, string SchoolName, string? City, string? Phone, string? Email, Guid? LogoFileId, bool Open, string? ClosedReason,
    string SessionName, DateOnly? OpensOn, DateOnly? ClosesOn, DateOnly AgeAsOn, decimal ApplicationFee, bool OnlineFee,
    IReadOnlyList<PortalClass> Classes, IReadOnlyList<AdmissionDocumentRule> Documents, string? Instructions, string? InstructionsHi);

/// <param name="Website">Honeypot: real people never see or fill this field.</param>
public sealed record PublicApplicationRequest(Guid ClassId, ApplicationForm Form, bool Declaration, string? Website);

public sealed class PublicApplicationValidator : AbstractValidator<PublicApplicationRequest>
{
    public PublicApplicationValidator()
    {
        RuleFor(x => x.ClassId).NotEmpty();
        RuleFor(x => x.Form).NotNull().SetValidator(new ApplicationFormValidator());
        RuleFor(x => x.Declaration).Equal(true).WithMessage("Please confirm the declaration.");
    }
}

/// <summary>The tracking code is shown once (and sent by SMS/email); only its hash is stored.</summary>
public sealed record ApplicationSubmitted(string ApplicationNumber, string TrackingCode, string TrackUrl, decimal FeeDue, bool Messaged);

public sealed record PublicEnquiryRequest(string StudentName, string ParentName, string Mobile, string? Email, Guid? ClassId, string? Message, string? Website);

public sealed class PublicEnquiryValidator : AbstractValidator<PublicEnquiryRequest>
{
    public PublicEnquiryValidator()
    {
        RuleFor(x => x.StudentName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ParentName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Mobile).Must(m => AdmissionMath.Mobile(m) is not null).WithMessage("Enter a 10-digit mobile number.");
        RuleFor(x => x.Email).EmailAddress().MaximumLength(200).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Message).MaximumLength(1000);
    }
}

public sealed record TrackRequest(string ApplicationNumber, string Code);

public sealed class TrackRequestValidator : AbstractValidator<TrackRequest>
{
    public TrackRequestValidator()
    {
        RuleFor(x => x.ApplicationNumber).NotEmpty().MaximumLength(30);
        RuleFor(x => x.Code).NotEmpty().MaximumLength(20);
    }
}

public sealed record ResendCodeRequest(string ApplicationNumber, string Mobile);

public sealed record TrackedDocument(Guid Id, string DocumentType, string Label, string FileName, bool IsVerified, bool IsRejected, string? ReviewNote, DateTime UploadedAt);
public sealed record TrackedEvent(DateTime At, string Kind, string Text);
public sealed record DocumentNeed(string Code, string Label, bool Required, bool Uploaded, bool Rejected);

public sealed record TrackedApplication(string ApplicationNumber, string SchoolName, string StudentName, string ClassName, string SessionName, AdmissionStatus Status,
    int? WaitlistPosition, DateTime SubmittedAt, DateTime? InterviewAt, string? InterviewNote, string? DecisionNotes, decimal FeeDue, bool FeePaid, bool FeeWaived,
    string? FeeReceiptNumber, bool CanPayOnline, bool CanUpload, bool CanWithdraw, string? AdmissionNumber,
    IReadOnlyList<DocumentNeed> Needs, IReadOnlyList<TrackedDocument> Documents, IReadOnlyList<TrackedEvent> Timeline);

public sealed record FeeCheckoutStart(string CheckoutUrl, decimal Amount, bool TestMode);

// ---------------- Office ----------------

public sealed record ApplicationQuery(AdmissionStatus? Status, Guid? ClassId, Guid? SessionId, string? Search, bool? FeePaid, string? Sort, int Page = 1, int PageSize = 25)
{
    public int Skip => (Math.Max(Page, 1) - 1) * Math.Clamp(PageSize, 1, 200);
}

public sealed record ApplicationListItem(Guid Id, string ApplicationNumber, string StudentName, DateOnly DateOfBirth, Gender Gender, Guid ClassId, string ClassName,
    AdmissionStatus Status, int? WaitlistPosition, string ParentName, string Mobile, string Source, DateTime SubmittedAt, decimal FeeDue, bool FeePaid, bool FeeWaived,
    int Documents, int DocumentsMissing, bool AgeOk, bool Sibling, DateTime? InterviewAt);

public sealed record FeePaymentView(Guid Id, AdmissionFeeMethod Method, PaymentGateway Gateway, decimal Amount, PaymentStatus Status, DateTime CreatedAt, DateTime? PaidAt,
    string? ReceiptNumber, string? CounterMode, string? Reference, string? FailureReason, bool TestMode);

public sealed record OfficeDocument(Guid Id, string DocumentType, string Label, Guid FileId, string FileName, string ContentType, long SizeBytes, bool IsVerified,
    bool IsRejected, string? ReviewNote, DateTime UploadedAt);

public sealed record ActivityView(Guid Id, DateTime At, string Kind, string Text, bool Visible, string? By);

public sealed record SeatInfo(int? Seats, int Offered, int Enrolled, int? Left, int Waitlisted);

public sealed record ApplicationDetail(Guid Id, string ApplicationNumber, AdmissionStatus Status, Guid SessionId, string SessionName, Guid ClassId, string ClassName,
    ApplicationForm Form, string Source, DateTime SubmittedAt, int? WaitlistPosition, string? DecisionNotes, DateTime? DecidedAt, string? DecidedBy,
    DateTime? InterviewAt, string? InterviewNote, decimal FeeDue, bool FeePaid, bool FeeWaived, decimal AgeYears, string? AgeProblem,
    Guid? SiblingStudentId, string? SiblingName, Guid? StudentId, string? AdmissionNumber, Guid? EnquiryId, bool TrackingLocked,
    IReadOnlyList<DocumentNeed> Needs, IReadOnlyList<OfficeDocument> Documents, IReadOnlyList<FeePaymentView> Payments, IReadOnlyList<ActivityView> Activity,
    SeatInfo Seats, IReadOnlyList<string> Actions);

public sealed record OfficeApplicationRequest(Guid ClassId, ApplicationForm Form, Guid? EnquiryId, bool WaiveFee);

public sealed class OfficeApplicationValidator : AbstractValidator<OfficeApplicationRequest>
{
    public OfficeApplicationValidator()
    {
        RuleFor(x => x.ClassId).NotEmpty();
        RuleFor(x => x.Form).NotNull().SetValidator(new ApplicationFormValidator());
    }
}

public sealed record UpdateApplicationRequest(Guid ClassId, ApplicationForm Form);

public sealed class UpdateApplicationValidator : AbstractValidator<UpdateApplicationRequest>
{
    public UpdateApplicationValidator()
    {
        RuleFor(x => x.ClassId).NotEmpty();
        RuleFor(x => x.Form).NotNull().SetValidator(new ApplicationFormValidator());
    }
}

/// <param name="Action">review | approve | reject | waitlist | withdraw | reopen</param>
public sealed record DecisionRequest(string Action, string? Note, bool Notify = true);

public sealed class DecisionValidator : AbstractValidator<DecisionRequest>
{
    public DecisionValidator()
    {
        RuleFor(x => x.Action).Must(a => a is "review" or "approve" or "reject" or "waitlist" or "withdraw" or "reopen").WithMessage("Unknown action.");
        RuleFor(x => x.Note).MaximumLength(1000);
        RuleFor(x => x.Note).NotEmpty().When(x => x.Action == "reject").WithMessage("Give a reason for the family.");
    }
}

public sealed record InterviewRequest(DateTime? At, string? Note, bool Notify = true);

public sealed class InterviewValidator : AbstractValidator<InterviewRequest>
{
    public InterviewValidator() => RuleFor(x => x.Note).MaximumLength(500);
}

public sealed record WaitlistOrderRequest(Guid ClassId, IReadOnlyList<Guid> ApplicationIds);

public sealed record NoteRequest(string Text, bool Visible);

public sealed class NoteValidator : AbstractValidator<NoteRequest>
{
    public NoteValidator() => RuleFor(x => x.Text).NotEmpty().MaximumLength(1000);
}

public sealed record DocumentReviewRequest(bool Verified, string? Note);

public sealed class DocumentReviewValidator : AbstractValidator<DocumentReviewRequest>
{
    public DocumentReviewValidator()
    {
        RuleFor(x => x.Note).MaximumLength(300);
        RuleFor(x => x.Note).NotEmpty().When(x => !x.Verified).WithMessage("Tell the family what is wrong with the document.");
    }
}

public sealed record CounterFeeRequest(decimal Amount, string Mode, string? Reference);

public sealed class CounterFeeValidator : AbstractValidator<CounterFeeRequest>
{
    public CounterFeeValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).LessThanOrEqualTo(100_000);
        RuleFor(x => x.Mode).Must(m => m is "cash" or "upi" or "card" or "cheque" or "bank").WithMessage("Choose how it was paid.");
        RuleFor(x => x.Reference).MaximumLength(60);
    }
}

public sealed record WaiveFeeRequest(bool Waive, string? Note);

/// <param name="AdmissionNumber">Leave empty to use the school's numbering.</param>
public sealed record EnrolRequest(Guid SectionId, DateOnly AdmissionDate, int? RollNumber, string? AdmissionNumber, bool? CopyDocuments, bool? AssignFees);

public sealed class EnrolValidator : AbstractValidator<EnrolRequest>
{
    public EnrolValidator()
    {
        RuleFor(x => x.SectionId).NotEmpty();
        RuleFor(x => x.RollNumber).InclusiveBetween(1, 999);
        RuleFor(x => x.AdmissionNumber).MaximumLength(30);
    }
}

public sealed record EnrolResult(Guid StudentId, string AdmissionNumber, string StudentName, string Section, int ParentsCreated, int ParentsReused,
    int DocumentsCopied, string? FeeStructure, IReadOnlyList<string> Notes);

public sealed record SectionChoice(Guid Id, string Name, int Capacity, int Enrolled);

// ---------------- Enquiries ----------------

public sealed record EnquiryQuery(string? Status, bool DueOnly, string? Search, int Page = 1, int PageSize = 25)
{
    public int Skip => (Math.Max(Page, 1) - 1) * Math.Clamp(PageSize, 1, 200);
}

public sealed record EnquiryView(Guid Id, string StudentName, string ParentName, string Mobile, string? Email, string ClassSought, Guid? ClassId, string? Message,
    string Status, string? Source, DateOnly? NextFollowUpOn, DateTime? LastContactedAt, string? Notes, string? ClosedReason, Guid? ApplicationId,
    string? ApplicationNumber, DateTime CreatedAt, bool Overdue);

public sealed record SaveEnquiryRequest(string StudentName, string ParentName, string Mobile, string? Email, Guid? ClassId, string? ClassSought, string? Message, string? Source,
    DateOnly? NextFollowUpOn);

public sealed class SaveEnquiryValidator : AbstractValidator<SaveEnquiryRequest>
{
    public SaveEnquiryValidator()
    {
        RuleFor(x => x.StudentName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.ParentName).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Mobile).Must(m => AdmissionMath.Mobile(m) is not null).WithMessage("Enter a 10-digit mobile number.");
        RuleFor(x => x.Email).EmailAddress().MaximumLength(200).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x).Must(x => x.ClassId is not null || !string.IsNullOrWhiteSpace(x.ClassSought)).WithMessage("Choose the class.");
        RuleFor(x => x.ClassSought).MaximumLength(40);
        RuleFor(x => x.Message).MaximumLength(1000);
        RuleFor(x => x.Source).Must(s => s is null or "website" or "walk-in" or "phone" or "referral" or "event" or "other").WithMessage("Unknown source.");
    }
}

/// <param name="Status">Contacted | Closed | New (reopen). Converted is set by creating an application.</param>
public sealed record FollowUpRequest(string Status, string? Note, DateOnly? NextFollowUpOn, string? ClosedReason);

public sealed class FollowUpValidator : AbstractValidator<FollowUpRequest>
{
    public FollowUpValidator()
    {
        RuleFor(x => x.Status).Must(s => s is "New" or "Contacted" or "Closed").WithMessage("Unknown status.");
        RuleFor(x => x.Note).MaximumLength(500);
        RuleFor(x => x.ClosedReason).MaximumLength(200);
        RuleFor(x => x.ClosedReason).NotEmpty().When(x => x.Status == "Closed").WithMessage("Say why the enquiry is closed.");
    }
}

// ---------------- Summary ----------------

public sealed record ClassFunnel(Guid ClassId, string ClassName, int? Seats, int Applied, int InReview, int Approved, int Waitlisted, int Rejected, int Enrolled, int Withdrawn, int? SeatsLeft);

public sealed record AdmissionSummary(Guid SessionId, string SessionName, bool PortalOpen, string PortalUrl, int Total, int NewThisWeek, int AwaitingReview,
    int Approved, int Waitlisted, int Enrolled, int Rejected, int Withdrawn, decimal FeeCollected, int FeePending, int EnquiriesOpen, int FollowUpsDue,
    int InterviewsUpcoming, IReadOnlyList<ClassFunnel> Classes, IReadOnlyList<SourceCount> Sources, IReadOnlyList<DayCount> Daily);

public sealed record SourceCount(string Source, int Count);
public sealed record DayCount(DateOnly Day, int Count);

public sealed record AdmissionSessionOption(Guid Id, string Name, bool IsCurrent, bool IsTarget);
