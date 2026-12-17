using SchoolERP.Domain.Common;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Domain.Entities;

// ---------- Communication ----------

/// <summary>
/// A notice or circular. Drafts can be edited; publishing (now or at PublishAt) resolves the audience into
/// <see cref="AnnouncementRecipient"/> rows and notifies them. Attachments are files owned by "Announcement".
/// </summary>
public class Announcement : SoftDeletableTenantEntity
{
    public string Title { get; set; } = null!;
    public string Body { get; set; } = null!;
    public AudienceType Audience { get; set; }
    public string? AudienceIdsJson { get; set; }           // class/section/role/user ids
    public string AudienceGroups { get; set; } = "parents,students";   // who in those classes/sections: parents, students, staff
    public bool IsCircular { get; set; }
    public bool RequiresAcknowledgement { get; set; }
    public bool IsUrgent { get; set; }                     // ignores quiet hours
    public string? ExtraChannels { get; set; }             // "sms,email,whatsapp" on top of the app
    public AnnouncementStatus Status { get; set; } = AnnouncementStatus.Draft;
    public Guid? AttachmentFileId { get; set; }            // legacy single attachment (unused; files are owned by the announcement)
    public DateTime PublishAt { get; set; }
    public DateTime? PublishedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public Guid PublishedBy { get; set; }                  // author
    public int RecipientCount { get; set; }
    public DateTime? WithdrawnAt { get; set; }
    public string? WithdrawReason { get; set; }
}

/// <summary>Who received an announcement, and when they read and acknowledged it.</summary>
public class AnnouncementRecipient : TenantEntity
{
    public Guid AnnouncementId { get; set; }
    public Announcement Announcement { get; set; } = null!;
    public Guid UserId { get; set; }
    public string Role { get; set; } = null!;              // parent | student | staff
    public Guid? StudentId { get; set; }                   // the child (parents) or the student
    public Guid? SectionId { get; set; }
    public DateTime? ReadAt { get; set; }
    public DateTime? AcknowledgedAt { get; set; }
    public DateTime? RemindedAt { get; set; }
}

/// <summary>A one-to-one conversation between a parent and a member of staff, usually about one child.</summary>
public class MessageThread : TenantEntity
{
    public string Subject { get; set; } = null!;
    public string Category { get; set; } = "General";       // General | Complaint | Request
    public Guid? StudentId { get; set; }
    public Guid ParentUserId { get; set; }
    public Guid StaffUserId { get; set; }
    public Guid StartedByUserId { get; set; }
    public bool IsResolved { get; set; }
    public Guid? ResolvedByUserId { get; set; }
    public DateTime? ResolvedAt { get; set; }
    public DateTime LastMessageAt { get; set; }
    public string LastMessagePreview { get; set; } = "";
    public int ParentUnread { get; set; }
    public int StaffUnread { get; set; }
}

public class Message : TenantEntity
{
    public Guid ThreadId { get; set; }
    public MessageThread Thread { get; set; } = null!;
    public Guid SenderUserId { get; set; }
    public Guid RecipientUserId { get; set; }
    public Guid? StudentContextId { get; set; }            // which child the conversation is about
    public string Category { get; set; } = "General";       // General | Complaint | Request
    public string Body { get; set; } = null!;
    public Guid? AttachmentFileId { get; set; }
    public DateTime? ReadAt { get; set; }
}

/// <summary>
/// SMS, email or WhatsApp provider settings for a school. Secrets are encrypted (Data Protection) and never returned;
/// SettingsJson holds the non-secret parts (SMTP host/port, DLT template ids, WhatsApp template name).
/// </summary>
public class MessagingChannelConfig : TenantEntity
{
    public NotificationChannel Channel { get; set; }
    public string Provider { get; set; } = null!;          // msg91 | smtp | meta-whatsapp
    public bool IsEnabled { get; set; }
    public string? SenderId { get; set; }                  // SMS sender id / from email / WhatsApp phone-number id
    public string? Username { get; set; }                  // SMTP user
    public string EncryptedSecret { get; set; } = "";
    public string? SecretHint { get; set; }
    public string SettingsJson { get; set; } = "{}";
    public DateTime? LastTestedAt { get; set; }
    public string? LastTestResult { get; set; }
}

public class Notification : TenantEntity
{
    public Guid UserId { get; set; }
    public string Type { get; set; } = null!;              // STUDENT_ABSENT, FEE_DUE...
    public string Title { get; set; } = null!;
    public string Body { get; set; } = null!;
    public string? DataJson { get; set; }                  // deep-link payload
    public DateTime? ReadAt { get; set; }
}

public class NotificationLog : TenantEntity
{
    public Guid NotificationId { get; set; }
    public Notification Notification { get; set; } = null!;
    public NotificationChannel Channel { get; set; }
    public string Destination { get; set; } = null!;
    public DeliveryStatus Status { get; set; }
    public string? ProviderMessageId { get; set; }
    public string? Error { get; set; }
    public int Attempts { get; set; }
    public DateTime? NextAttemptAt { get; set; }           // quiet hours and retries; null = as soon as possible
    public DateTime? SentAt { get; set; }
    public DateTime? DeliveredAt { get; set; }
    public DateTime? ReceiptCheckAt { get; set; }          // push: when to ask the push service for the receipt
}

public class DeviceToken : BaseEntity
{
    public Guid UserId { get; set; }
    public string Token { get; set; } = null!;
    public string Platform { get; set; } = null!;          // android | ios | web
    public DateTime LastSeenAt { get; set; }
}

public class SchoolEvent : SoftDeletableTenantEntity        // table: events
{
    public string Title { get; set; } = null!;
    public string? Description { get; set; }
    public DateTime StartsAt { get; set; }
    public DateTime EndsAt { get; set; }
    public string? Location { get; set; }
    public AudienceType Audience { get; set; }
}

public class Holiday : SoftDeletableTenantEntity
{
    public Guid AcademicSessionId { get; set; }
    public string Name { get; set; } = null!;
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
}

public class LeaveApplication : TenantEntity                // student leave by parent
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public Guid AppliedByUserId { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public string Reason { get; set; } = null!;
    public LeaveStatus Status { get; set; } = LeaveStatus.Pending;
    public Guid? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewComment { get; set; }
}

/// <summary>
/// A parent-teacher meeting. Either side proposes a time; the other confirms, proposes another time or declines.
/// AwaitingUserId is whoever must answer next. The teacher records notes after it is done.
/// </summary>
public class ParentTeacherMeeting : TenantEntity
{
    public Guid StudentId { get; set; }
    public Guid ParentId { get; set; }
    public Guid TeacherId { get; set; }
    public DateTime ScheduledAt { get; set; }
    public int DurationMinutes { get; set; } = 15;
    public string Status { get; set; } = "Requested";      // Requested | Confirmed | Declined | Cancelled | Done
    public string Mode { get; set; } = "InPerson";         // InPerson | Phone | Video
    public string? Agenda { get; set; }
    public string? Notes { get; set; }
    public Guid RequestedByUserId { get; set; }
    public Guid? AwaitingUserId { get; set; }
    public string? Response { get; set; }                  // decline / cancel reason or a note with a new time
}

// ---------- Library ----------

/// <summary>A title in the catalogue. Physical copies are <see cref="LibraryBookCopy"/>; the counts are kept in step with them.</summary>
public class LibraryBook : SoftDeletableTenantEntity
{
    public string? Isbn { get; set; }
    public string Title { get; set; } = null!;
    public string Author { get; set; } = null!;
    public string? Publisher { get; set; }
    public string? Category { get; set; }
    public string? Edition { get; set; }
    public string? ShelfLocation { get; set; }
    public string? Language { get; set; }
    public int? PublishedYear { get; set; }
    public decimal? Price { get; set; }                     // replacement cost charged for a lost book
    public bool ReferenceOnly { get; set; }                  // read in the library, never issued
    public int TotalCopies { get; set; }
    public int AvailableCopies { get; set; }
    public ICollection<LibraryBookCopy> Copies { get; set; } = new List<LibraryBookCopy>();
}

/// <summary>One physical copy with its accession number (also its barcode).</summary>
public class LibraryBookCopy : TenantEntity
{
    public Guid LibraryBookId { get; set; }
    public LibraryBook LibraryBook { get; set; } = null!;
    public string AccessionNumber { get; set; } = null!;
    public CopyStatus Status { get; set; } = CopyStatus.Available;
    public DateOnly? AcquiredOn { get; set; }
    public string? Notes { get; set; }
}

/// <summary>A loan. The borrower is a student or an employee (teacher/staff); BorrowerUserId is their login if they have one.</summary>
public class BookIssue : TenantEntity
{
    public Guid LibraryBookId { get; set; }
    public LibraryBook LibraryBook { get; set; } = null!;
    public Guid LibraryBookCopyId { get; set; }
    public LibraryBookCopy LibraryBookCopy { get; set; } = null!;
    public Guid? BorrowerUserId { get; set; }
    public Guid? StudentId { get; set; }
    public Guid? EmployeeId { get; set; }
    public EmployeeType? EmployeeType { get; set; }
    public DateOnly IssuedOn { get; set; }
    public DateOnly DueOn { get; set; }
    public int Renewals { get; set; }
    public BookIssueStatus Status { get; set; } = BookIssueStatus.Issued;
    public Guid IssuedBy { get; set; }
    public BookReturn? Return { get; set; }
}

public class BookReturn : TenantEntity
{
    public Guid BookIssueId { get; set; }
    public BookIssue BookIssue { get; set; } = null!;
    public DateOnly ReturnedOn { get; set; }
    public int DaysLate { get; set; }
    public decimal FineAmount { get; set; }                  // late fine + replacement cost (lost) + damage charge
    public bool FinePaid { get; set; }
    public bool FineWaived { get; set; }
    public string? FineNote { get; set; }                    // how it was settled (fee account, cash receipt no., waiver reason)
    public Guid? FeeDemandId { get; set; }                   // when the fine was added to the student's fee account
    public bool Lost { get; set; }
    public string? Condition { get; set; }
    public Guid ReceivedBy { get; set; }
}

/// <summary>A hold on a title when no copy is free. The first in the queue is told when a copy comes back.</summary>
public class LibraryReservation : TenantEntity
{
    public Guid LibraryBookId { get; set; }
    public LibraryBook LibraryBook { get; set; } = null!;
    public Guid? StudentId { get; set; }
    public Guid? EmployeeId { get; set; }
    public EmployeeType? EmployeeType { get; set; }
    public Guid? BorrowerUserId { get; set; }
    public ReservationStatus Status { get; set; } = ReservationStatus.Waiting;
    public Guid? HeldCopyId { get; set; }
    public DateOnly? ReadyUntil { get; set; }
    public DateTime? ClosedAt { get; set; }
}

// ---------- Transport ----------

public class Vehicle : SoftDeletableTenantEntity
{
    public string RegistrationNumber { get; set; } = null!;
    public string VehicleType { get; set; } = "Bus";          // Bus | Van | Car
    public string? Model { get; set; }
    public int Capacity { get; set; }
    public DateOnly? FitnessValidTill { get; set; }
    public DateOnly? InsuranceValidTill { get; set; }
    public DateOnly? PucValidTill { get; set; }
    public DateOnly? PermitValidTill { get; set; }
    public string? GpsDeviceId { get; set; }
    public string? GpsKeyHash { get; set; }                  // SHA-256 of the device key; the key is shown once when generated
    public decimal? LastLatitude { get; set; }
    public decimal? LastLongitude { get; set; }
    public decimal? LastSpeedKmph { get; set; }
    public DateTime? LastSeenAt { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Driver : SoftDeletableTenantEntity
{
    public string FullName { get; set; } = null!;
    public string Mobile { get; set; } = null!;
    public string LicenseNumber { get; set; } = null!;
    public DateOnly LicenseValidTill { get; set; }
    public string? AttendantName { get; set; }
    public string? AttendantMobile { get; set; }
    public bool PoliceVerified { get; set; }
    public bool IsActive { get; set; } = true;
}

public class TransportRoute : SoftDeletableTenantEntity
{
    public string Name { get; set; } = null!;
    public string? Code { get; set; }
    public Guid? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public Guid? DriverId { get; set; }
    public Driver? Driver { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<TransportStop> Stops { get; set; } = new List<TransportStop>();
}

public class TransportStop : TenantEntity
{
    public Guid TransportRouteId { get; set; }
    public TransportRoute TransportRoute { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string? Landmark { get; set; }
    public int Sequence { get; set; }
    public TimeOnly PickupTime { get; set; }
    public TimeOnly DropTime { get; set; }
    public decimal? Latitude { get; set; }
    public decimal? Longitude { get; set; }
    public decimal MonthlyFee { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>A student's use of transport from a date (to a date). One open row per student and session.</summary>
public class StudentTransportMapping : TenantEntity
{
    public Guid StudentId { get; set; }
    public Student Student { get; set; } = null!;
    public Guid TransportStopId { get; set; }
    public TransportStop TransportStop { get; set; } = null!;
    public Guid AcademicSessionId { get; set; }
    public TransportDirection Direction { get; set; } = TransportDirection.Both;
    public DateOnly FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
    public string? Notes { get; set; }
}

/// <summary>GPS points from a vehicle's tracker (kept for a few days).</summary>
public class VehicleLocation : TenantEntity
{
    public Guid VehicleId { get; set; }
    public DateTime RecordedAt { get; set; }
    public decimal Latitude { get; set; }
    public decimal Longitude { get; set; }
    public decimal? SpeedKmph { get; set; }
    public decimal? Heading { get; set; }
}

// ---------- Admission ----------

public class AdmissionEnquiry : TenantEntity
{
    public string StudentName { get; set; } = null!;
    public string ParentName { get; set; } = null!;
    public string Mobile { get; set; } = null!;
    public string? Email { get; set; }
    public string ClassSought { get; set; } = null!;
    public Guid? ClassId { get; set; }
    public string? Message { get; set; }
    public string Status { get; set; } = "New";            // New | Contacted | Converted | Closed
    public string? Source { get; set; }                    // website | walk-in | phone | referral | other
    public DateOnly? NextFollowUpOn { get; set; }
    public DateTime? LastContactedAt { get; set; }
    public string? Notes { get; set; }                     // running follow-up notes, newest first
    public string? ClosedReason { get; set; }
    public Guid? ApplicationId { get; set; }               // set when converted
}

public class AdmissionApplication : TenantEntity
{
    public string ApplicationNumber { get; set; } = null!;
    public Guid? EnquiryId { get; set; }
    public Guid AcademicSessionId { get; set; }
    public Guid ClassId { get; set; }
    public string StudentDataJson { get; set; } = null!;   // student, parent, previous-school blocks
    public AdmissionStatus Status { get; set; } = AdmissionStatus.Submitted;
    public int? WaitlistPosition { get; set; }
    public Guid? ApplicationFeePaymentId { get; set; }     // the AdmissionFeePayment that paid the fee
    public Guid? ReviewedBy { get; set; }
    public string? DecisionNotes { get; set; }
    public Guid? CreatedStudentId { get; set; }
    public string TrackingToken { get; set; } = null!;     // SHA-256 of the applicant's tracking code (the code itself is never stored)
    // Copied out of the form for search, lists and duplicate checks.
    public string StudentName { get; set; } = null!;
    public DateOnly DateOfBirth { get; set; }
    public Gender Gender { get; set; }
    public string ApplicantMobile { get; set; } = null!;   // 10 digits
    public string? ApplicantEmail { get; set; }
    public string Source { get; set; } = "online";        // online | office
    public DateTime SubmittedAt { get; set; }
    public decimal FeeDue { get; set; }                    // application fee when submitted (settings may change later)
    public bool FeeWaived { get; set; }
    public DateTime? InterviewAt { get; set; }
    public string? InterviewNote { get; set; }
    public DateTime? DecidedAt { get; set; }
    public DateTime? EnrolledAt { get; set; }
    public Guid? SiblingStudentId { get; set; }            // a current student whose parent has the same mobile
    public int TrackingFailures { get; set; }              // wrong-code attempts (lookups lock after too many)
    public uint RowVersion { get; set; }
}

public class AdmissionDocument : TenantEntity
{
    public Guid AdmissionApplicationId { get; set; }
    public AdmissionApplication AdmissionApplication { get; set; } = null!;
    public string DocumentType { get; set; } = null!;
    public Guid FileAttachmentId { get; set; }
    public bool IsVerified { get; set; }
    public bool IsRejected { get; set; }
    public string? ReviewNote { get; set; }                // e.g. "Photo is blurred, please upload again"
    public Guid? ReviewedBy { get; set; }
}

/// <summary>Application fee: paid online through the school's gateway, or recorded at the counter.</summary>
public class AdmissionFeePayment : TenantEntity
{
    public Guid AdmissionApplicationId { get; set; }
    public AdmissionFeeMethod Method { get; set; }
    public PaymentGateway Gateway { get; set; }
    public decimal Amount { get; set; }
    public PaymentStatus Status { get; set; } = PaymentStatus.Initiated;
    public string MerchantOrderRef { get; set; } = null!;
    public string? GatewayOrderId { get; set; }
    public string? GatewaySessionId { get; set; }
    public string? GatewayPaymentId { get; set; }
    public bool IsTestMode { get; set; }
    public string? CheckoutTokenHash { get; set; }
    public DateTime? CheckoutTokenExpiresAt { get; set; }
    public DateTime? PaidAt { get; set; }
    public string? FailureReason { get; set; }
    public string? ReceiptNumber { get; set; }
    public string? CounterMode { get; set; }               // cash | upi | card | cheque (counter payments)
    public string? Reference { get; set; }
    public Guid? RecordedBy { get; set; }
    public string? SettledVia { get; set; }                // verify | webhook | status-check | counter
    public uint RowVersion { get; set; }
}

/// <summary>Timeline of an application. Visible entries are shown to the applicant on the tracking page.</summary>
public class AdmissionActivity : TenantEntity
{
    public Guid AdmissionApplicationId { get; set; }
    public string Kind { get; set; } = null!;              // submitted | status | note | message | document | payment | interview | edit
    public string Text { get; set; } = null!;
    public bool Visible { get; set; }
    public Guid? UserId { get; set; }
    public DateTime At { get; set; }
}

// ---------- Reports ----------

/// <summary>A report with its filters saved under a name, for the owner or (shared) for everyone who can run that report.</summary>
public class SavedReport : TenantEntity
{
    public Guid UserId { get; set; }
    public string ReportKey { get; set; } = null!;
    public string Name { get; set; } = null!;
    public string FiltersJson { get; set; } = "{}";
    public bool IsShared { get; set; }
}

// ---------- System ----------

public class AuditLog : BaseEntity
{
    public Guid? SchoolId { get; set; }
    public Guid? UserId { get; set; }
    public string Action { get; set; } = null!;            // Created | Updated | Deleted
    public string EntityType { get; set; } = null!;
    public string EntityId { get; set; } = null!;
    public string? ChangesJson { get; set; }
    public string? IpAddress { get; set; }
    public string? CorrelationId { get; set; }
}

public class FileAttachment : SoftDeletableTenantEntity
{
    public string StorageKey { get; set; } = null!;        // object-storage path, never a public URL
    public string FileName { get; set; } = null!;
    public string ContentType { get; set; } = null!;
    public long SizeBytes { get; set; }
    public string Sha256 { get; set; } = null!;
    public string OwnerEntityType { get; set; } = null!;
    public Guid? OwnerEntityId { get; set; }
    public bool MalwareScanned { get; set; }
}

public class SystemSetting : BaseEntity                   // platform-wide, not per school
{
    public string Key { get; set; } = null!;
    public string Value { get; set; } = null!;
}
