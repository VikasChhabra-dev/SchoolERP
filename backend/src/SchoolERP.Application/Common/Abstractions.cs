using Microsoft.EntityFrameworkCore;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Common;

/// <summary>Resolved per request from the validated JWT (never from a client header alone).</summary>
public interface ICurrentTenant
{
    Guid? SchoolId { get; }
    Guid? BranchId { get; }
}

public interface ICurrentUser
{
    Guid? UserId { get; }
    bool IsAuthenticated { get; }
    bool IsSuperAdmin { get; }
    IReadOnlyCollection<string> Roles { get; }
    IReadOnlyCollection<string> Permissions { get; }
    string? IpAddress { get; }
    string? UserAgent => null;
    /// <summary>The sign-in session (refresh-token family) this request's access token belongs to.</summary>
    Guid? SessionId => null;
    bool HasPermission(string code) => IsSuperAdmin || Permissions.Contains(code);
}

public interface IClock
{
    DateTime UtcNow { get; }
}

/// <summary>The persistence surface Application services depend on (implemented by AppDbContext).</summary>
public interface IAppDbContext
{
    DbSet<School> Schools { get; }
    DbSet<Branch> Branches { get; }
    DbSet<AcademicSession> AcademicSessions { get; }
    DbSet<User> Users { get; }
    DbSet<Role> Roles { get; }
    DbSet<Permission> Permissions { get; }
    DbSet<UserRole> UserRoles { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<OtpCode> OtpCodes { get; }
    DbSet<LoginHistory> LoginHistories { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<SchoolSetting> SchoolSettings { get; }
    DbSet<Timetable> Timetables { get; }
    DbSet<TimetablePeriod> TimetablePeriods { get; }
    DbSet<SubstituteAssignment> SubstituteAssignments { get; }
    DbSet<SchoolClass> Classes { get; }
    DbSet<Section> Sections { get; }
    DbSet<Subject> Subjects { get; }
    DbSet<ClassSubject> ClassSubjects { get; }
    DbSet<Holiday> Holidays { get; }
    DbSet<SchoolEvent> Events { get; }
    DbSet<GradeConfiguration> GradeConfigurations { get; }
    DbSet<FileAttachment> FileAttachments { get; }
    DbSet<Teacher> Teachers { get; }
    DbSet<StudentEnrollment> StudentEnrollments { get; }
    DbSet<TeacherAssignment> TeacherAssignments { get; }
    DbSet<Examination> Examinations { get; }
    DbSet<Student> Students { get; }
    DbSet<Parent> Parents { get; }
    DbSet<ParentStudentMapping> ParentStudentMappings { get; }
    DbSet<StudentDocument> StudentDocuments { get; }
    DbSet<Staff> Staff { get; }
    DbSet<EmployeeDocument> EmployeeDocuments { get; }
    DbSet<NumberSequence> NumberSequences { get; }
    DbSet<DeviceToken> DeviceTokens { get; }
    DbSet<StudentAttendance> StudentAttendance { get; }
    DbSet<AttendanceLog> AttendanceLogs { get; }
    DbSet<AttendanceRegister> AttendanceRegisters { get; }
    DbSet<LeaveApplication> LeaveApplications { get; }
    DbSet<EmployeeAttendance> EmployeeAttendance { get; }
    DbSet<EmployeeLeave> EmployeeLeaves { get; }
    DbSet<LeaveType> LeaveTypes { get; }
    DbSet<LeaveBalanceAdjustment> LeaveBalanceAdjustments { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<NotificationLog> NotificationLogs { get; }
    DbSet<Announcement> Announcements { get; }
    DbSet<AnnouncementRecipient> AnnouncementRecipients { get; }
    DbSet<MessageThread> MessageThreads { get; }
    DbSet<Message> Messages { get; }
    DbSet<MessagingChannelConfig> MessagingChannelConfigs { get; }
    DbSet<ParentTeacherMeeting> ParentTeacherMeetings { get; }
    DbSet<LibraryBook> LibraryBooks { get; }
    DbSet<LibraryBookCopy> LibraryBookCopies { get; }
    DbSet<BookIssue> BookIssues { get; }
    DbSet<BookReturn> BookReturns { get; }
    DbSet<LibraryReservation> LibraryReservations { get; }
    DbSet<Vehicle> Vehicles { get; }
    DbSet<Driver> Drivers { get; }
    DbSet<TransportRoute> TransportRoutes { get; }
    DbSet<TransportStop> TransportStops { get; }
    DbSet<StudentTransportMapping> StudentTransportMappings { get; }
    DbSet<VehicleLocation> VehicleLocations { get; }
    DbSet<AdmissionEnquiry> AdmissionEnquiries { get; }
    DbSet<AdmissionApplication> AdmissionApplications { get; }
    DbSet<AdmissionDocument> AdmissionDocuments { get; }
    DbSet<AdmissionFeePayment> AdmissionFeePayments { get; }
    DbSet<AdmissionActivity> AdmissionActivities { get; }
    DbSet<SavedReport> SavedReports { get; }
    DbSet<Homework> Homework { get; }
    DbSet<Assignment> Assignments { get; }
    DbSet<AssignmentSubmission> AssignmentSubmissions { get; }
    DbSet<AssignmentEvaluation> AssignmentEvaluations { get; }
    DbSet<LearningMaterial> LearningMaterials { get; }
    DbSet<ExaminationSubject> ExaminationSubjects { get; }
    DbSet<StudentMark> StudentMarks { get; }
    DbSet<MarksSheet> MarksSheets { get; }
    DbSet<ReportCard> ReportCards { get; }
    DbSet<EmployeeSalary> EmployeeSalaries { get; }
    DbSet<EmployeeSalaryStructure> EmployeeSalaryStructures { get; }
    DbSet<PayrollRun> PayrollRuns { get; }
    DbSet<PayrollAdjustment> PayrollAdjustments { get; }
    DbSet<FeeCategory> FeeCategories { get; }
    DbSet<FeeStructure> FeeStructures { get; }
    DbSet<FeeStructureItem> FeeStructureItems { get; }
    DbSet<FeeInstallment> FeeInstallments { get; }
    DbSet<StudentFeeAssignment> StudentFeeAssignments { get; }
    DbSet<FeeDemand> FeeDemands { get; }
    DbSet<FeePayment> FeePayments { get; }
    DbSet<FeePaymentAllocation> FeePaymentAllocations { get; }
    DbSet<FeeReceipt> FeeReceipts { get; }
    DbSet<ReceiptSequence> ReceiptSequences { get; }
    DbSet<FeeDiscount> FeeDiscounts { get; }
    DbSet<FeeConcession> FeeConcessions { get; }
    DbSet<LateFeeRule> LateFeeRules { get; }
    DbSet<LateFeeExemption> LateFeeExemptions { get; }
    DbSet<FeeRefund> FeeRefunds { get; }
    DbSet<FeeAdjustment> FeeAdjustments { get; }
    DbSet<StudentFeeLedger> StudentFeeLedgers { get; }
    DbSet<CashierCollection> CashierCollections { get; }
    DbSet<FeeAuditLog> FeeAuditLogs { get; }
    DbSet<StudentFeeSettlement> StudentFeeSettlements { get; }
    DbSet<PaymentTransaction> PaymentTransactions { get; }
    DbSet<PaymentGatewayEvent> PaymentGatewayEvents { get; }
    DbSet<PaymentGatewayConfig> PaymentGatewayConfigs { get; }
    DbSet<BankReconciliation> BankReconciliations { get; }
    DbSet<ReconciliationImport> ReconciliationImports { get; }
    Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade Database { get; }
    Microsoft.EntityFrameworkCore.ChangeTracking.ChangeTracker ChangeTracker { get; }
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}

/// <summary>Private object storage. Keys are opaque; files are never served by public URL.</summary>
public interface IFileStorage
{
    Task SaveAsync(string key, Stream content, string contentType, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string key, CancellationToken ct);
    Task DeleteAsync(string key, CancellationToken ct);
}

public interface IPasswordHasherService
{
    string Hash(string password);
    bool Verify(string hash, string password, out bool needsRehash);
}

/// <summary>Keyed one-way hashing for refresh tokens and OTP codes (HMAC-SHA256 with a server secret).</summary>
public interface ISecretHasher
{
    string Hash(string value);
    string NewRandomToken(int bytes = 32);
    string NewNumericCode(int digits = 6);
}

public interface IAccessTokenService
{
    /// <param name="sessionId">Refresh-token family, carried as the "sid" claim so a single session can be revoked.</param>
    /// <param name="twoFactorSetupRequired">Adds the "mfa"="setup" claim: only account endpoints are usable until 2FA is set up.</param>
    AccessToken Create(User user, IReadOnlyCollection<string> roles, IReadOnlyCollection<string> permissions,
        Guid? sessionId = null, bool twoFactorSetupRequired = false);
}

public sealed record AccessToken(string Token, DateTime ExpiresAt);

/// <summary>Drops cached session state (security stamp) so revocation takes effect on the next request.</summary>
public interface ISessionInvalidator
{
    /// <summary>Drop the cached session state so revocations and new sessions apply on the next request.</summary>
    void Invalidate(Guid userId);
}

/// <summary>Delivers OTPs by SMS or email through the school's provider (Phase 12).</summary>
public interface IOtpSender
{
    Task SendAsync(Guid? schoolId, string destination, string code, string purpose, CancellationToken ct);
}


/// <summary>Encrypts authenticator secrets at rest (separate key purpose from payment secrets).</summary>
public interface ITwoFactorSecretProtector
{
    string Protect(string plain);
    string Unprotect(string cipher);
}

public interface IQrCodeRenderer
{
    /// <summary>An SVG document encoding the text.</summary>
    string Svg(string text);
}
