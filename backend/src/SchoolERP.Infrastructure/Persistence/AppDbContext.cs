using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Infrastructure.Persistence;

public class AppDbContext(DbContextOptions<AppDbContext> options, ICurrentTenant tenant)
    : DbContext(options), IAppDbContext, IStudentAccessData, SchoolERP.Application.Configuration.ICurrentTenantSource
{
    /// <summary>
    /// Read by the global query filter on every query. Guid.Empty (no tenant) matches nothing,
    /// so a missing tenant fails closed. Platform jobs must call IgnoreQueryFilters() explicitly.
    /// </summary>
    public Guid CurrentSchoolId => tenant.SchoolId ?? Guid.Empty;

    // Tenant & school
    public DbSet<School> Schools => Set<School>();
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<SchoolSetting> SchoolSettings => Set<SchoolSetting>();
    public DbSet<AcademicSession> AcademicSessions => Set<AcademicSession>();
    // Identity
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();
    public DbSet<LoginHistory> LoginHistories => Set<LoginHistory>();
    // Academic
    public DbSet<SchoolClass> Classes => Set<SchoolClass>();
    public DbSet<Section> Sections => Set<Section>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<ClassSubject> ClassSubjects => Set<ClassSubject>();
    public DbSet<StudentEnrollment> StudentEnrollments => Set<StudentEnrollment>();
    public DbSet<TeacherAssignment> TeacherAssignments => Set<TeacherAssignment>();
    public DbSet<Timetable> Timetables => Set<Timetable>();
    public DbSet<TimetablePeriod> TimetablePeriods => Set<TimetablePeriod>();
    public DbSet<SubstituteAssignment> SubstituteAssignments => Set<SubstituteAssignment>();
    // People
    public DbSet<Student> Students => Set<Student>();
    public DbSet<Parent> Parents => Set<Parent>();
    public DbSet<ParentStudentMapping> ParentStudentMappings => Set<ParentStudentMapping>();
    public DbSet<StudentDocument> StudentDocuments => Set<StudentDocument>();
    public DbSet<EmployeeDocument> EmployeeDocuments => Set<EmployeeDocument>();
    public DbSet<NumberSequence> NumberSequences => Set<NumberSequence>();
    public DbSet<Teacher> Teachers => Set<Teacher>();
    public DbSet<Staff> Staff => Set<Staff>();
    public DbSet<EmployeeAttendance> EmployeeAttendance => Set<EmployeeAttendance>();
    public DbSet<EmployeeLeave> EmployeeLeaves => Set<EmployeeLeave>();
    public DbSet<LeaveType> LeaveTypes => Set<LeaveType>();
    public DbSet<LeaveBalanceAdjustment> LeaveBalanceAdjustments => Set<LeaveBalanceAdjustment>();
    public DbSet<EmployeeSalary> EmployeeSalaries => Set<EmployeeSalary>();
    public DbSet<EmployeeSalaryStructure> EmployeeSalaryStructures => Set<EmployeeSalaryStructure>();
    public DbSet<PayrollRun> PayrollRuns => Set<PayrollRun>();
    public DbSet<PayrollAdjustment> PayrollAdjustments => Set<PayrollAdjustment>();
    // Attendance / homework / exams
    public DbSet<StudentAttendance> StudentAttendance => Set<StudentAttendance>();
    public DbSet<AttendanceLog> AttendanceLogs => Set<AttendanceLog>();
    public DbSet<AttendanceRegister> AttendanceRegisters => Set<AttendanceRegister>();
    public DbSet<Homework> Homework => Set<Homework>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<AssignmentSubmission> AssignmentSubmissions => Set<AssignmentSubmission>();
    public DbSet<AssignmentEvaluation> AssignmentEvaluations => Set<AssignmentEvaluation>();
    public DbSet<LearningMaterial> LearningMaterials => Set<LearningMaterial>();
    public DbSet<Examination> Examinations => Set<Examination>();
    public DbSet<ExaminationSubject> ExaminationSubjects => Set<ExaminationSubject>();
    public DbSet<StudentMark> StudentMarks => Set<StudentMark>();
    public DbSet<MarksSheet> MarksSheets => Set<MarksSheet>();
    public DbSet<GradeConfiguration> GradeConfigurations => Set<GradeConfiguration>();
    public DbSet<ReportCard> ReportCards => Set<ReportCard>();
    public DbSet<BehaviouralRemark> BehaviouralRemarks => Set<BehaviouralRemark>();
    // Fees
    public DbSet<FeeCategory> FeeCategories => Set<FeeCategory>();
    public DbSet<FeeStructure> FeeStructures => Set<FeeStructure>();
    public DbSet<FeeStructureItem> FeeStructureItems => Set<FeeStructureItem>();
    public DbSet<FeeInstallment> FeeInstallments => Set<FeeInstallment>();
    public DbSet<StudentFeeAssignment> StudentFeeAssignments => Set<StudentFeeAssignment>();
    public DbSet<FeeDemand> FeeDemands => Set<FeeDemand>();
    public DbSet<FeePayment> FeePayments => Set<FeePayment>();
    public DbSet<FeePaymentAllocation> FeePaymentAllocations => Set<FeePaymentAllocation>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<PaymentGatewayEvent> PaymentGatewayEvents => Set<PaymentGatewayEvent>();
    public DbSet<PaymentGatewayConfig> PaymentGatewayConfigs => Set<PaymentGatewayConfig>();
    public DbSet<FeeReceipt> FeeReceipts => Set<FeeReceipt>();
    public DbSet<ReceiptSequence> ReceiptSequences => Set<ReceiptSequence>();
    public DbSet<FeeDiscount> FeeDiscounts => Set<FeeDiscount>();
    public DbSet<FeeConcession> FeeConcessions => Set<FeeConcession>();
    public DbSet<LateFeeRule> LateFeeRules => Set<LateFeeRule>();
    public DbSet<LateFeeExemption> LateFeeExemptions => Set<LateFeeExemption>();
    public DbSet<FeeRefund> FeeRefunds => Set<FeeRefund>();
    public DbSet<FeeAdjustment> FeeAdjustments => Set<FeeAdjustment>();
    public DbSet<StudentFeeLedger> StudentFeeLedgers => Set<StudentFeeLedger>();
    public DbSet<CashierCollection> CashierCollections => Set<CashierCollection>();
    public DbSet<BankReconciliation> BankReconciliations => Set<BankReconciliation>();
    public DbSet<FeeAuditLog> FeeAuditLogs => Set<FeeAuditLog>();
    public DbSet<StudentFeeSettlement> StudentFeeSettlements => Set<StudentFeeSettlement>();
    public DbSet<ReconciliationImport> ReconciliationImports => Set<ReconciliationImport>();
    // Communication
    public DbSet<Announcement> Announcements => Set<Announcement>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<MessageThread> MessageThreads => Set<MessageThread>();
    public DbSet<AnnouncementRecipient> AnnouncementRecipients => Set<AnnouncementRecipient>();
    public DbSet<MessagingChannelConfig> MessagingChannelConfigs => Set<MessagingChannelConfig>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();
    public DbSet<DeviceToken> DeviceTokens => Set<DeviceToken>();
    public DbSet<SchoolEvent> Events => Set<SchoolEvent>();
    public DbSet<Holiday> Holidays => Set<Holiday>();
    public DbSet<LeaveApplication> LeaveApplications => Set<LeaveApplication>();
    public DbSet<ParentTeacherMeeting> ParentTeacherMeetings => Set<ParentTeacherMeeting>();
    // Library / transport / admission / system
    public DbSet<LibraryBook> LibraryBooks => Set<LibraryBook>();
    public DbSet<BookIssue> BookIssues => Set<BookIssue>();
    public DbSet<BookReturn> BookReturns => Set<BookReturn>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Driver> Drivers => Set<Driver>();
    public DbSet<TransportRoute> TransportRoutes => Set<TransportRoute>();
    public DbSet<TransportStop> TransportStops => Set<TransportStop>();
    public DbSet<StudentTransportMapping> StudentTransportMappings => Set<StudentTransportMapping>();
    public DbSet<LibraryBookCopy> LibraryBookCopies => Set<LibraryBookCopy>();
    public DbSet<LibraryReservation> LibraryReservations => Set<LibraryReservation>();
    public DbSet<VehicleLocation> VehicleLocations => Set<VehicleLocation>();
    public DbSet<AdmissionEnquiry> AdmissionEnquiries => Set<AdmissionEnquiry>();
    public DbSet<AdmissionApplication> AdmissionApplications => Set<AdmissionApplication>();
    public DbSet<AdmissionDocument> AdmissionDocuments => Set<AdmissionDocument>();
    public DbSet<AdmissionFeePayment> AdmissionFeePayments => Set<AdmissionFeePayment>();
    public DbSet<AdmissionActivity> AdmissionActivities => Set<AdmissionActivity>();
    public DbSet<SavedReport> SavedReports => Set<SavedReport>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<FileAttachment> FileAttachments => Set<FileAttachment>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<decimal>().HavePrecision(18, 2);
        b.Properties<string>().HaveMaxLength(500);
    }

    protected override void OnModelCreating(ModelBuilder mb)
    {
        mb.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        foreach (var et in mb.Model.GetEntityTypes().Where(t => t.BaseType is null).ToList())
        {
            var clr = et.ClrType;

            // Every tenant row references its school.
            if (typeof(ITenantEntity).IsAssignableFrom(clr))
            {
                mb.Entity(clr).HasOne(typeof(School)).WithMany().HasForeignKey(nameof(ITenantEntity.SchoolId))
                    .OnDelete(DeleteBehavior.Restrict);
                mb.Entity(clr).HasIndex(nameof(ITenantEntity.SchoolId));
            }

            var filter = BuildFilter(clr);
            if (filter is not null) mb.Entity(clr).HasQueryFilter(filter);
        }

        // No cascading deletes anywhere: history (especially financial) must never vanish silently.
        foreach (var fk in mb.Model.GetEntityTypes().SelectMany(t => t.GetForeignKeys()))
            fk.DeleteBehavior = DeleteBehavior.Restrict;
    }

    /// <summary>Combines tenant isolation and soft-delete into one filter per entity type.</summary>
    private LambdaExpression? BuildFilter(Type clr)
    {
        var isTenant = typeof(ITenantEntity).IsAssignableFrom(clr);
        var isUser = clr == typeof(User);                   // nullable SchoolId: platform admins never match a school
        var isSoft = typeof(ISoftDelete).IsAssignableFrom(clr);
        if (!isTenant && !isSoft && !isUser) return null;

        var p = Expression.Parameter(clr, "e");
        Expression? body = null;
        var ctxSchool = Expression.Property(Expression.Constant(this), nameof(CurrentSchoolId));
        if (isTenant)
            body = Expression.Equal(Expression.Property(p, nameof(ITenantEntity.SchoolId)), ctxSchool);
        if (isUser)
            body = Expression.Equal(Expression.Property(p, nameof(User.SchoolId)), Expression.Convert(ctxSchool, typeof(Guid?)));
        if (isSoft)
        {
            var notDeleted = Expression.Not(Expression.Property(p, nameof(ISoftDelete.IsDeleted)));
            body = body is null ? notDeleted : Expression.AndAlso(body, notDeleted);
        }
        return Expression.Lambda(body!, p);
    }
}
