using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Infrastructure.Persistence.Configurations;

// Unique constraints and hot-path indexes. Uniques are scoped by SchoolId so two schools
// can both have admission number "2026/001" without clashing.

internal sealed class SchoolConfig : IEntityTypeConfiguration<School>
{
    public void Configure(EntityTypeBuilder<School> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.CurrencyCode).HasMaxLength(3);
    }
}

internal sealed class UserConfig : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.HasOne<School>().WithMany().HasForeignKey(x => x.SchoolId);
        b.HasIndex(x => new { x.SchoolId, x.NormalizedEmail }).IsUnique().HasFilter("normalized_email IS NOT NULL");
        b.HasIndex(x => new { x.SchoolId, x.Mobile }).IsUnique().HasFilter("mobile IS NOT NULL");
    }
}

internal sealed class RoleConfig : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> b) => b.HasIndex(x => new { x.SchoolId, x.NormalizedName }).IsUnique();
}

internal sealed class PermissionConfig : IEntityTypeConfiguration<Permission>
{
    public void Configure(EntityTypeBuilder<Permission> b) => b.HasIndex(x => x.Code).IsUnique();
}

internal sealed class UserRoleConfig : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> b) => b.HasIndex(x => new { x.UserId, x.RoleId, x.BranchId }).IsUnique();
}

internal sealed class RolePermissionConfig : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> b) => b.HasIndex(x => new { x.RoleId, x.PermissionId }).IsUnique();
}

internal sealed class RefreshTokenConfig : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => x.FamilyId);
    }
}

internal sealed class BranchConfig : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> b) => b.HasIndex(x => new { x.SchoolId, x.Code }).IsUnique();
}

internal sealed class SchoolSettingConfig : IEntityTypeConfiguration<SchoolSetting>
{
    public void Configure(EntityTypeBuilder<SchoolSetting> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Key }).IsUnique();
        b.Property(x => x.Value).HasColumnType("jsonb");
    }
}

internal sealed class AcademicSessionConfig : IEntityTypeConfiguration<AcademicSession>
{
    public void Configure(EntityTypeBuilder<AcademicSession> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Name }).IsUnique();
        // At most one current session per school.
        b.HasIndex(x => x.SchoolId).IsUnique().HasFilter("is_current = true AND is_deleted = false")
            .HasDatabaseName("ux_academic_sessions_one_current");
    }
}

internal sealed class SectionConfig : IEntityTypeConfiguration<Section>
{
    public void Configure(EntityTypeBuilder<Section> b) =>
        b.HasIndex(x => new { x.ClassId, x.AcademicSessionId, x.Name }).IsUnique();
}

internal sealed class ClassSubjectConfig : IEntityTypeConfiguration<ClassSubject>
{
    public void Configure(EntityTypeBuilder<ClassSubject> b) =>
        b.HasIndex(x => new { x.ClassId, x.SubjectId, x.AcademicSessionId }).IsUnique();
}

internal sealed class HolidayConfig : IEntityTypeConfiguration<Holiday>
{
    public void Configure(EntityTypeBuilder<Holiday> b) => b.HasIndex(x => new { x.AcademicSessionId, x.FromDate });
}

internal sealed class SchoolEventConfig : IEntityTypeConfiguration<SchoolEvent>
{
    public void Configure(EntityTypeBuilder<SchoolEvent> b) => b.HasIndex(x => new { x.SchoolId, x.StartsAt });
}

internal sealed class SubjectConfig : IEntityTypeConfiguration<Subject>
{
    public void Configure(EntityTypeBuilder<Subject> b) => b.HasIndex(x => new { x.SchoolId, x.Code }).IsUnique();
}

internal sealed class StudentConfig : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.AdmissionNumber }).IsUnique();
        b.HasIndex(x => new { x.SchoolId, x.FirstName, x.LastName });   // cashier name search
    }
}

internal sealed class EnrollmentConfig : IEntityTypeConfiguration<StudentEnrollment>
{
    public void Configure(EntityTypeBuilder<StudentEnrollment> b)
    {
        b.HasIndex(x => new { x.StudentId, x.AcademicSessionId }).IsUnique();
        b.HasIndex(x => new { x.SectionId, x.RollNumber }).IsUnique().HasFilter("roll_number IS NOT NULL");
    }
}

internal sealed class ParentConfig : IEntityTypeConfiguration<Parent>
{
    public void Configure(EntityTypeBuilder<Parent> b) =>
        b.HasIndex(x => new { x.SchoolId, x.Mobile }).IsUnique().HasFilter("is_deleted = false");   // siblings share one parent record
}

internal sealed class NumberSequenceConfig : IEntityTypeConfiguration<NumberSequence>
{
    public void Configure(EntityTypeBuilder<NumberSequence> b)
    {
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.SchoolId, x.Key }).IsUnique();
    }
}

internal sealed class EmployeeDocumentConfig : IEntityTypeConfiguration<EmployeeDocument>
{
    public void Configure(EntityTypeBuilder<EmployeeDocument> b) => b.HasIndex(x => new { x.EmployeeId, x.EmployeeType });
}

internal sealed class StudentDocumentConfig : IEntityTypeConfiguration<StudentDocument>
{
    public void Configure(EntityTypeBuilder<StudentDocument> b) => b.HasIndex(x => x.StudentId);
}

internal sealed class ParentStudentConfig : IEntityTypeConfiguration<ParentStudentMapping>
{
    public void Configure(EntityTypeBuilder<ParentStudentMapping> b) => b.HasIndex(x => new { x.ParentId, x.StudentId }).IsUnique();
}

internal sealed class TeacherConfig : IEntityTypeConfiguration<Teacher>
{
    public void Configure(EntityTypeBuilder<Teacher> b) => b.HasIndex(x => new { x.SchoolId, x.EmployeeCode }).IsUnique();
}

internal sealed class StaffConfig : IEntityTypeConfiguration<Staff>
{
    public void Configure(EntityTypeBuilder<Staff> b) => b.HasIndex(x => new { x.SchoolId, x.EmployeeCode }).IsUnique();
}

internal sealed class EmployeeAttendanceConfig : IEntityTypeConfiguration<EmployeeAttendance>
{
    public void Configure(EntityTypeBuilder<EmployeeAttendance> b) =>
        b.HasIndex(x => new { x.EmployeeId, x.EmployeeType, x.Date }).IsUnique();
}

internal sealed class TeacherAssignmentConfig : IEntityTypeConfiguration<TeacherAssignment>
{
    public void Configure(EntityTypeBuilder<TeacherAssignment> b) =>
        b.HasIndex(x => new { x.TeacherId, x.SectionId, x.SubjectId, x.AcademicSessionId }).IsUnique();
}

internal sealed class TimetablePeriodConfig : IEntityTypeConfiguration<TimetablePeriod>
{
    public void Configure(EntityTypeBuilder<TimetablePeriod> b)
    {
        b.HasIndex(x => new { x.TimetableId, x.Day, x.PeriodNumber }).IsUnique();
        b.HasIndex(x => new { x.TeacherId, x.Day, x.PeriodNumber });    // teacher clash detection
        b.Property(x => x.Room).HasMaxLength(40);
    }
}

internal sealed class TimetableConfig : IEntityTypeConfiguration<Timetable>
{
    public void Configure(EntityTypeBuilder<Timetable> b)
    {
        b.HasIndex(x => new { x.SectionId, x.IsPublished, x.EffectiveFrom });
        b.HasIndex(x => x.SectionId).IsUnique().HasFilter("is_published = false").HasDatabaseName("ix_timetables_one_draft_per_section");
        b.Property(x => x.Notes).HasMaxLength(200);
        b.HasMany(x => x.Periods).WithOne(x => x.Timetable).HasForeignKey(x => x.TimetableId);
    }
}

internal sealed class SubstituteAssignmentConfig : IEntityTypeConfiguration<SubstituteAssignment>
{
    public void Configure(EntityTypeBuilder<SubstituteAssignment> b)
    {
        b.HasIndex(x => new { x.TimetablePeriodId, x.Date }).IsUnique();                       // one cover per period and day
        b.HasIndex(x => new { x.SchoolId, x.Date, x.PeriodNumber, x.SubstituteTeacherId }).IsUnique();   // a teacher covers one class at a time
        b.HasIndex(x => new { x.SchoolId, x.SectionId, x.Date });
        b.Property(x => x.Reason).HasMaxLength(200);
    }
}

internal sealed class StudentAttendanceConfig : IEntityTypeConfiguration<StudentAttendance>
{
    public void Configure(EntityTypeBuilder<StudentAttendance> b)
    {
        b.HasIndex(x => new { x.StudentId, x.Date, x.PeriodNumber }).IsUnique();
        b.HasIndex(x => new { x.SectionId, x.Date });
        b.HasIndex(x => new { x.AcademicSessionId, x.StudentId, x.PeriodNumber });
    }
}

internal sealed class AttendanceRegisterConfig : IEntityTypeConfiguration<AttendanceRegister>
{
    public void Configure(EntityTypeBuilder<AttendanceRegister> b)
    {
        b.HasIndex(x => new { x.SectionId, x.Date, x.PeriodNumber }).IsUnique();
        b.HasIndex(x => x.Date);
    }
}

internal sealed class LeaveTypeConfig : IEntityTypeConfiguration<LeaveType>
{
    public void Configure(EntityTypeBuilder<LeaveType> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Code }).IsUnique().HasFilter("is_deleted = false");
        b.Property(x => x.Code).HasMaxLength(10);
        b.Property(x => x.Name).HasMaxLength(80);
        b.Property(x => x.AnnualQuota).HasPrecision(5, 1);
    }
}

internal sealed class EmployeeLeaveConfig : IEntityTypeConfiguration<EmployeeLeave>
{
    public void Configure(EntityTypeBuilder<EmployeeLeave> b)
    {
        b.HasIndex(x => new { x.EmployeeId, x.EmployeeType, x.FromDate });
        b.HasIndex(x => new { x.Status, x.FromDate });
        b.Property(x => x.Days).HasPrecision(5, 1);
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.ReviewComment).HasMaxLength(500);
    }
}

internal sealed class LeaveBalanceAdjustmentConfig : IEntityTypeConfiguration<LeaveBalanceAdjustment>
{
    public void Configure(EntityTypeBuilder<LeaveBalanceAdjustment> b)
    {
        b.HasIndex(x => new { x.EmployeeId, x.EmployeeType, x.AcademicSessionId });
        b.Property(x => x.Days).HasPrecision(5, 1);
        b.Property(x => x.Reason).HasMaxLength(300);
    }
}

internal sealed class LeaveApplicationConfig : IEntityTypeConfiguration<LeaveApplication>
{
    public void Configure(EntityTypeBuilder<LeaveApplication> b)
    {
        b.HasIndex(x => new { x.StudentId, x.FromDate });
        b.Property(x => x.Reason).HasMaxLength(500);
        b.Property(x => x.ReviewComment).HasMaxLength(500);
    }
}

internal sealed class AssignmentConfig : IEntityTypeConfiguration<Assignment>
{
    public void Configure(EntityTypeBuilder<Assignment> b) => b.HasIndex(x => new { x.HomeworkId, x.SectionId }).IsUnique();
}

internal sealed class SubmissionConfig : IEntityTypeConfiguration<AssignmentSubmission>
{
    public void Configure(EntityTypeBuilder<AssignmentSubmission> b)
    {
        b.HasIndex(x => new { x.AssignmentId, x.StudentId }).IsUnique();
        b.Property(x => x.Content).HasMaxLength(8000);
    }
}

internal sealed class StudentMarkConfig : IEntityTypeConfiguration<StudentMark>
{
    public void Configure(EntityTypeBuilder<StudentMark> b)
    {
        b.HasIndex(x => new { x.ExaminationSubjectId, x.StudentId }).IsUnique();
        b.Property(x => x.TheoryMarks).HasPrecision(6, 2);
        b.Property(x => x.PracticalMarks).HasPrecision(6, 2);
        b.Property(x => x.Remarks).HasMaxLength(200);
    }
}

internal sealed class MarksSheetConfig : IEntityTypeConfiguration<MarksSheet>
{
    public void Configure(EntityTypeBuilder<MarksSheet> b)
    {
        b.HasIndex(x => new { x.ExaminationSubjectId, x.SectionId }).IsUnique();
        b.Property(x => x.ReturnReason).HasMaxLength(500);
    }
}

internal sealed class ExaminationConfig : IEntityTypeConfiguration<Examination>
{
    public void Configure(EntityTypeBuilder<Examination> b)
    {
        b.Property(x => x.Name).HasMaxLength(120);
        b.Property(x => x.ExamType).HasMaxLength(40);
        b.Property(x => x.WeightagePercent).HasPrecision(5, 2);
        b.Property(x => x.PrincipalRemarks).HasMaxLength(500);
        b.HasIndex(x => new { x.AcademicSessionId, x.StartDate });
    }
}

internal sealed class ExaminationSubjectConfig : IEntityTypeConfiguration<ExaminationSubject>
{
    public void Configure(EntityTypeBuilder<ExaminationSubject> b)
    {
        b.HasIndex(x => new { x.ExaminationId, x.ClassId, x.SubjectId }).IsUnique();
        b.Property(x => x.MaxTheoryMarks).HasPrecision(6, 2);
        b.Property(x => x.MaxPracticalMarks).HasPrecision(6, 2);
        b.Property(x => x.PassingMarks).HasPrecision(6, 2);
    }
}

internal sealed class GradeConfigurationConfig : IEntityTypeConfiguration<GradeConfiguration>
{
    public void Configure(EntityTypeBuilder<GradeConfiguration> b) => b.Property(x => x.BandsJson).HasColumnType("jsonb");
}

internal sealed class ReportCardConfig : IEntityTypeConfiguration<ReportCard>
{
    public void Configure(EntityTypeBuilder<ReportCard> b)
    {
        b.HasIndex(x => new { x.StudentId, x.ExaminationId }).IsUnique();
        b.HasIndex(x => new { x.ExaminationId, x.SectionId });
        b.Property(x => x.TotalObtained).HasPrecision(8, 2);
        b.Property(x => x.TotalMax).HasPrecision(8, 2);
        b.Property(x => x.Percentage).HasPrecision(5, 2);
        b.Property(x => x.TeacherRemarks).HasMaxLength(500);
        b.Property(x => x.PrincipalRemarks).HasMaxLength(500);
    }
}

internal sealed class HomeworkConfig : IEntityTypeConfiguration<Homework>
{
    public void Configure(EntityTypeBuilder<Homework> b)
    {
        b.Property(x => x.Description).HasMaxLength(8000);
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.MaxScore).HasPrecision(6, 2);
        b.HasIndex(x => new { x.TeacherId, x.DueAt });
        b.HasIndex(x => new { x.AcademicSessionId, x.DueAt });
    }
}

internal sealed class SubmissionContentConfig : IEntityTypeConfiguration<AssignmentEvaluation>
{
    public void Configure(EntityTypeBuilder<AssignmentEvaluation> b)
    {
        b.Property(x => x.Feedback).HasMaxLength(4000);
        b.Property(x => x.Score).HasPrecision(6, 2);
        b.HasIndex(x => x.SubmissionId);
    }
}

internal sealed class LearningMaterialConfig : IEntityTypeConfiguration<LearningMaterial>
{
    public void Configure(EntityTypeBuilder<LearningMaterial> b)
    {
        b.HasIndex(x => new { x.ClassId, x.SubjectId, x.AcademicSessionId });
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.Description).HasMaxLength(2000);
        b.Property(x => x.MaterialType).HasMaxLength(20);
        b.Property(x => x.LinkUrl).HasMaxLength(500);
    }
}

// ---------- Fees ----------

internal sealed class FeeCategoryConfig : IEntityTypeConfiguration<FeeCategory>
{
    public void Configure(EntityTypeBuilder<FeeCategory> b) => b.HasIndex(x => new { x.SchoolId, x.Code }).IsUnique();
}

internal sealed class FeeDemandConfig : IEntityTypeConfiguration<FeeDemand>
{
    public void Configure(EntityTypeBuilder<FeeDemand> b)
    {
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.CurrencyCode).HasMaxLength(3);
        b.Property(x => x.Description).HasMaxLength(200);
        b.HasIndex(x => new { x.StudentId, x.AcademicSessionId, x.Status });
        b.HasIndex(x => new { x.SchoolId, x.DueDate, x.Status });         // defaulter & late-fee jobs
        b.HasIndex(x => new { x.StudentId, x.FeeInstallmentId, x.FeeCategoryId }).IsUnique()
            .HasFilter("fee_installment_id IS NOT NULL");                // no double demand generation
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_fee_demands_amounts_non_negative",
                "gross_amount >= 0 AND discount_amount >= 0 AND late_fee_amount >= 0 AND paid_amount >= 0");
            t.HasCheckConstraint("ck_fee_demands_not_overpaid",
                "paid_amount <= gross_amount - discount_amount + late_fee_amount");
        });
    }
}

internal sealed class FeePaymentConfig : IEntityTypeConfiguration<FeePayment>
{
    public void Configure(EntityTypeBuilder<FeePayment> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.IdempotencyKey }).IsUnique();
        b.Property(x => x.IdempotencyKey).HasMaxLength(80);
        b.Property(x => x.Remarks).HasMaxLength(400);
        b.Property(x => x.InstrumentNumber).HasMaxLength(50);
        b.Property(x => x.BankName).HasMaxLength(80);
        b.HasIndex(x => x.StudentId);
        b.HasIndex(x => x.CashierCollectionId);
        b.HasIndex(x => x.PaymentTransactionId).IsUnique().HasFilter("payment_transaction_id IS NOT NULL");
        b.HasIndex(x => new { x.SchoolId, x.PaidAt });
        b.HasIndex(x => new { x.CollectedByUserId, x.PaidAt });
        b.ToTable(t => t.HasCheckConstraint("ck_fee_payments_amount_nonzero", "amount <> 0"));
    }
}

internal sealed class PaymentTransactionConfig : IEntityTypeConfiguration<PaymentTransaction>
{
    public void Configure(EntityTypeBuilder<PaymentTransaction> b)
    {
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.DemandIdsJson).HasColumnType("jsonb");
        b.HasIndex(x => new { x.Gateway, x.GatewayOrderId }).IsUnique();
        b.HasIndex(x => new { x.Gateway, x.GatewayPaymentId }).IsUnique().HasFilter("gateway_payment_id IS NOT NULL");
        b.HasIndex(x => new { x.SchoolId, x.MerchantOrderRef }).IsUnique();
        b.HasIndex(x => x.CheckoutTokenHash).IsUnique().HasFilter("checkout_token_hash IS NOT NULL");
        b.HasIndex(x => new { x.SchoolId, x.Status, x.CreatedAt });
        b.HasIndex(x => x.StudentId);
        b.Property(x => x.MerchantOrderRef).HasMaxLength(45);
        b.Property(x => x.GatewayOrderId).HasMaxLength(80);
        b.Property(x => x.GatewayPaymentId).HasMaxLength(80);
        b.Property(x => x.GatewaySessionId).HasMaxLength(400);
        b.Property(x => x.FailureReason).HasMaxLength(300);
        b.Property(x => x.ReviewNote).HasMaxLength(300);
        b.Property(x => x.CheckoutTokenHash).HasMaxLength(100);
    }
}

internal sealed class PaymentGatewayEventConfig : IEntityTypeConfiguration<PaymentGatewayEvent>
{
    public void Configure(EntityTypeBuilder<PaymentGatewayEvent> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Gateway, x.EventId }).IsUnique();   // webhook idempotency
        b.Property(x => x.PayloadJson).HasColumnType("text");                    // raw body as received (may not be JSON if forged)
        b.Property(x => x.EventId).HasMaxLength(120);
        b.Property(x => x.EventType).HasMaxLength(80);
    }
}

internal sealed class PaymentGatewayConfigConfig : IEntityTypeConfiguration<PaymentGatewayConfig>
{
    public void Configure(EntityTypeBuilder<PaymentGatewayConfig> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Gateway }).IsUnique();
        b.Property(x => x.EncryptedSecret).HasMaxLength(2000);
        b.Property(x => x.EncryptedWebhookSecret).HasMaxLength(2000);
        b.Property(x => x.KeyId).HasMaxLength(100);
        b.Property(x => x.SecretHint).HasMaxLength(8);
        b.Property(x => x.LastTestResult).HasMaxLength(300);
    }
}

internal sealed class FeeReceiptConfig : IEntityTypeConfiguration<FeeReceipt>
{
    public void Configure(EntityTypeBuilder<FeeReceipt> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.ReceiptNumber }).IsUnique();
        b.HasIndex(x => x.FeePaymentId).IsUnique();
        b.Property(x => x.SnapshotJson).HasColumnType("jsonb");
    }
}

internal sealed class ReceiptSequenceConfig : IEntityTypeConfiguration<ReceiptSequence>
{
    public void Configure(EntityTypeBuilder<ReceiptSequence> b)
    {
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasIndex(x => new { x.SchoolId, x.AcademicSessionId }).IsUnique();
    }
}

internal sealed class FeeRefundConfig : IEntityTypeConfiguration<FeeRefund>
{
    public void Configure(EntityTypeBuilder<FeeRefund> b)
    {
        b.Property(x => x.RowVersion).IsRowVersion();
        b.Property(x => x.Notes).HasMaxLength(500);
        b.Property(x => x.RejectionReason).HasMaxLength(300);
        b.Property(x => x.RefundReference).HasMaxLength(50);
        b.HasIndex(x => new { x.StudentId, x.Status });
        b.HasIndex(x => x.FeePaymentId);
        b.ToTable(t => t.HasCheckConstraint("ck_fee_refunds_amount_positive", "amount > 0"));
    }
}

internal sealed class LedgerConfig : IEntityTypeConfiguration<StudentFeeLedger>
{
    public void Configure(EntityTypeBuilder<StudentFeeLedger> b)
    {
        b.HasIndex(x => new { x.StudentId, x.AcademicSessionId, x.EntryDate });
        b.HasIndex(x => new { x.ReferenceType, x.ReferenceId });
        b.ToTable(t => t.HasCheckConstraint("ck_ledger_one_side",
            "(debit >= 0 AND credit >= 0) AND (debit = 0 OR credit = 0)"));
    }
}

internal sealed class CashierCollectionConfig : IEntityTypeConfiguration<CashierCollection>
{
    public void Configure(EntityTypeBuilder<CashierCollection> b) =>
        b.HasIndex(x => new { x.CashierUserId, x.BusinessDate }).IsUnique();
}

internal sealed class BankReconciliationConfig : IEntityTypeConfiguration<BankReconciliation>
{
    public void Configure(EntityTypeBuilder<BankReconciliation> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Gateway, x.GatewayPaymentId, x.EntryType }).IsUnique();
        b.HasIndex(x => new { x.SchoolId, x.Status });
        b.Property(x => x.GatewayPaymentId).HasMaxLength(80);
        b.Property(x => x.SettlementId).HasMaxLength(80);
        b.Property(x => x.EntryType).HasMaxLength(10);
        b.Property(x => x.Notes).HasMaxLength(300);
    }
}

// ---------- Other modules ----------

internal sealed class NotificationConfig : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.HasIndex(x => new { x.UserId, x.ReadAt });
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
    }
}

internal sealed class NotificationLogConfig : IEntityTypeConfiguration<NotificationLog>
{
    public void Configure(EntityTypeBuilder<NotificationLog> b)
    {
        b.HasIndex(x => new { x.Status, x.NextAttemptAt });                 // the dispatcher's queue
        b.HasIndex(x => new { x.SchoolId, x.Channel, x.CreatedAt });         // delivery log and daily SMS count
        b.HasIndex(x => new { x.Status, x.ReceiptCheckAt });
        b.Property(x => x.Destination).HasMaxLength(200);
        b.Property(x => x.ProviderMessageId).HasMaxLength(1000);
        b.Property(x => x.Error).HasMaxLength(500);
    }
}

internal sealed class MessagingChannelConfigConfig : IEntityTypeConfiguration<MessagingChannelConfig>
{
    public void Configure(EntityTypeBuilder<MessagingChannelConfig> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Channel }).IsUnique();
        b.Property(x => x.Provider).HasMaxLength(30);
        b.Property(x => x.SenderId).HasMaxLength(200);
        b.Property(x => x.Username).HasMaxLength(200);
        b.Property(x => x.SecretHint).HasMaxLength(10);
        b.Property(x => x.SettingsJson).HasColumnType("jsonb");
        b.Property(x => x.LastTestResult).HasMaxLength(300);
    }
}

internal sealed class DeviceTokenConfig : IEntityTypeConfiguration<DeviceToken>
{
    public void Configure(EntityTypeBuilder<DeviceToken> b) => b.HasIndex(x => x.Token).IsUnique();
}

internal sealed class AnnouncementConfig : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> b)
    {
        b.Property(x => x.Body).HasColumnType("text");
        b.Property(x => x.Title).HasMaxLength(200);
        b.Property(x => x.AudienceGroups).HasMaxLength(60);
        b.Property(x => x.ExtraChannels).HasMaxLength(60);
        b.Property(x => x.WithdrawReason).HasMaxLength(300);
        b.HasIndex(x => new { x.SchoolId, x.Status, x.PublishAt });
    }
}

internal sealed class AnnouncementRecipientConfig : IEntityTypeConfiguration<AnnouncementRecipient>
{
    public void Configure(EntityTypeBuilder<AnnouncementRecipient> b)
    {
        b.HasIndex(x => new { x.AnnouncementId, x.UserId }).IsUnique();
        b.HasIndex(x => new { x.UserId, x.ReadAt });
        b.Property(x => x.Role).HasMaxLength(10);
    }
}

internal sealed class MessageThreadConfig : IEntityTypeConfiguration<MessageThread>
{
    public void Configure(EntityTypeBuilder<MessageThread> b)
    {
        b.Property(x => x.Subject).HasMaxLength(150);
        b.Property(x => x.Category).HasMaxLength(20);
        b.Property(x => x.LastMessagePreview).HasMaxLength(160);
        b.HasIndex(x => new { x.ParentUserId, x.LastMessageAt });
        b.HasIndex(x => new { x.StaffUserId, x.LastMessageAt });
    }
}

internal sealed class MessageConfig : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> b)
    {
        b.Property(x => x.Body).HasMaxLength(4000);
        b.HasIndex(x => new { x.ThreadId, x.CreatedAt });
        b.HasOne(x => x.Thread).WithMany().HasForeignKey(x => x.ThreadId);
    }
}

internal sealed class ParentTeacherMeetingConfig : IEntityTypeConfiguration<ParentTeacherMeeting>
{
    public void Configure(EntityTypeBuilder<ParentTeacherMeeting> b)
    {
        b.Property(x => x.Status).HasMaxLength(20);
        b.Property(x => x.Mode).HasMaxLength(20);
        b.Property(x => x.Agenda).HasMaxLength(500);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.Response).HasMaxLength(300);
        b.HasIndex(x => new { x.TeacherId, x.ScheduledAt });
        b.HasIndex(x => new { x.ParentId, x.ScheduledAt });
    }
}

internal sealed class LibraryBookConfig : IEntityTypeConfiguration<LibraryBook>
{
    public void Configure(EntityTypeBuilder<LibraryBook> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Isbn });
        b.HasIndex(x => new { x.SchoolId, x.Title });
        b.Property(x => x.Title).HasMaxLength(300);
        b.Property(x => x.Author).HasMaxLength(200);
        b.Property(x => x.Isbn).HasMaxLength(20);
        b.Property(x => x.Category).HasMaxLength(80);
        b.ToTable(t => t.HasCheckConstraint("ck_library_books_copies", "available_copies >= 0 AND available_copies <= total_copies"));
    }
}

internal sealed class LibraryBookCopyConfig : IEntityTypeConfiguration<LibraryBookCopy>
{
    public void Configure(EntityTypeBuilder<LibraryBookCopy> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.AccessionNumber }).IsUnique();
        b.Property(x => x.AccessionNumber).HasMaxLength(30);
        b.HasOne(x => x.LibraryBook).WithMany(x => x.Copies).HasForeignKey(x => x.LibraryBookId);
    }
}

internal sealed class BookIssueConfig : IEntityTypeConfiguration<BookIssue>
{
    public void Configure(EntityTypeBuilder<BookIssue> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Status, x.DueOn });
        b.HasIndex(x => new { x.StudentId, x.Status });
        b.HasIndex(x => new { x.EmployeeId, x.Status });
        // At most one open loan per copy, enforced by the database.
        b.HasIndex(x => x.LibraryBookCopyId).IsUnique().HasFilter("status IN (1, 4)");
        b.HasOne(x => x.Return).WithOne(r => r.BookIssue).HasForeignKey<BookReturn>(r => r.BookIssueId);
    }
}

internal sealed class BookReturnConfig : IEntityTypeConfiguration<BookReturn>
{
    public void Configure(EntityTypeBuilder<BookReturn> b)
    {
        b.HasIndex(x => x.BookIssueId).IsUnique();
        b.Property(x => x.FineNote).HasMaxLength(300);
        b.Property(x => x.Condition).HasMaxLength(200);
    }
}

internal sealed class LibraryReservationConfig : IEntityTypeConfiguration<LibraryReservation>
{
    public void Configure(EntityTypeBuilder<LibraryReservation> b) => b.HasIndex(x => new { x.LibraryBookId, x.Status, x.CreatedAt });
}

internal sealed class VehicleConfig : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.RegistrationNumber }).IsUnique();
        b.HasIndex(x => x.GpsDeviceId).IsUnique().HasFilter("gps_device_id IS NOT NULL");
        b.Property(x => x.RegistrationNumber).HasMaxLength(20);
        b.Property(x => x.VehicleType).HasMaxLength(20);
        b.Property(x => x.GpsDeviceId).HasMaxLength(64);
        b.Property(x => x.GpsKeyHash).HasMaxLength(64);
        b.Property(x => x.LastLatitude).HasPrecision(10, 7);
        b.Property(x => x.LastLongitude).HasPrecision(10, 7);
    }
}

internal sealed class TransportStopConfig : IEntityTypeConfiguration<TransportStop>
{
    public void Configure(EntityTypeBuilder<TransportStop> b)
    {
        b.HasIndex(x => new { x.TransportRouteId, x.Sequence });
        b.Property(x => x.Latitude).HasPrecision(10, 7);
        b.Property(x => x.Longitude).HasPrecision(10, 7);
        b.Property(x => x.Name).HasMaxLength(120);
    }
}

internal sealed class StudentTransportConfig : IEntityTypeConfiguration<StudentTransportMapping>
{
    public void Configure(EntityTypeBuilder<StudentTransportMapping> b)
    {
        b.HasIndex(x => new { x.StudentId, x.AcademicSessionId, x.FromDate }).IsUnique();
        b.HasIndex(x => new { x.TransportStopId, x.ToDate });
        b.Property(x => x.Notes).HasMaxLength(300);
    }
}

internal sealed class VehicleLocationConfig : IEntityTypeConfiguration<VehicleLocation>
{
    public void Configure(EntityTypeBuilder<VehicleLocation> b)
    {
        b.HasIndex(x => new { x.VehicleId, x.RecordedAt });
        b.Property(x => x.Latitude).HasPrecision(10, 7);
        b.Property(x => x.Longitude).HasPrecision(10, 7);
    }
}

internal sealed class AdmissionApplicationConfig : IEntityTypeConfiguration<AdmissionApplication>
{
    public void Configure(EntityTypeBuilder<AdmissionApplication> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.ApplicationNumber }).IsUnique();
        b.HasIndex(x => x.TrackingToken).IsUnique();
        b.HasIndex(x => new { x.SchoolId, x.AcademicSessionId, x.ClassId, x.Status });
        b.HasIndex(x => new { x.SchoolId, x.ApplicantMobile });
        b.Property(x => x.StudentDataJson).HasColumnType("jsonb");
        b.Property(x => x.StudentName).HasMaxLength(150);
        b.Property(x => x.ApplicantMobile).HasMaxLength(15);
        b.Property(x => x.ApplicantEmail).HasMaxLength(200);
        b.Property(x => x.Source).HasMaxLength(20);
        b.Property(x => x.TrackingToken).HasMaxLength(100);
        b.Property(x => x.RowVersion).IsRowVersion();
        b.HasOne<AcademicSession>().WithMany().HasForeignKey(x => x.AcademicSessionId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<SchoolClass>().WithMany().HasForeignKey(x => x.ClassId).OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class AdmissionEnquiryConfig : IEntityTypeConfiguration<AdmissionEnquiry>
{
    public void Configure(EntityTypeBuilder<AdmissionEnquiry> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.Status, x.NextFollowUpOn });
        b.Property(x => x.Status).HasMaxLength(20);
        b.Property(x => x.Source).HasMaxLength(30);
        b.Property(x => x.Notes).HasMaxLength(8000);
    }
}

internal sealed class AdmissionDocumentConfig : IEntityTypeConfiguration<AdmissionDocument>
{
    public void Configure(EntityTypeBuilder<AdmissionDocument> b)
    {
        b.HasIndex(x => x.AdmissionApplicationId);
        b.Property(x => x.DocumentType).HasMaxLength(40);
    }
}

internal sealed class AdmissionFeePaymentConfig : IEntityTypeConfiguration<AdmissionFeePayment>
{
    public void Configure(EntityTypeBuilder<AdmissionFeePayment> b)
    {
        b.HasIndex(x => x.AdmissionApplicationId);
        b.HasIndex(x => new { x.SchoolId, x.MerchantOrderRef }).IsUnique();
        b.HasIndex(x => new { x.Gateway, x.GatewayOrderId });
        b.HasIndex(x => x.CheckoutTokenHash).IsUnique().HasFilter("checkout_token_hash IS NOT NULL");
        b.HasOne<AdmissionApplication>().WithMany().HasForeignKey(x => x.AdmissionApplicationId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.RowVersion).IsRowVersion();
    }
}

internal sealed class AdmissionActivityConfig : IEntityTypeConfiguration<AdmissionActivity>
{
    public void Configure(EntityTypeBuilder<AdmissionActivity> b)
    {
        b.HasIndex(x => new { x.AdmissionApplicationId, x.At });
        b.HasOne<AdmissionApplication>().WithMany().HasForeignKey(x => x.AdmissionApplicationId).OnDelete(DeleteBehavior.Cascade);
        b.Property(x => x.Kind).HasMaxLength(20);
        b.Property(x => x.Text).HasMaxLength(2000);
    }
}

internal sealed class SavedReportConfig : IEntityTypeConfiguration<SavedReport>
{
    public void Configure(EntityTypeBuilder<SavedReport> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.UserId });
        b.Property(x => x.ReportKey).HasMaxLength(60);
        b.Property(x => x.Name).HasMaxLength(80);
        b.Property(x => x.FiltersJson).HasColumnType("jsonb");
    }
}

internal sealed class AuditLogConfig : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.HasIndex(x => new { x.SchoolId, x.EntityType, x.EntityId });
        b.HasIndex(x => x.CreatedAt);
        b.HasIndex(x => new { x.SchoolId, x.CreatedAt });          // Phase 16: the school's audit trail, newest first
        b.Property(x => x.ChangesJson).HasColumnType("jsonb");
    }
}

/// <summary>Phase 16: sign-in history per user (security page, lock-out counts) and OTP / two-step challenge lookups.</summary>
internal sealed class LoginHistoryConfig : IEntityTypeConfiguration<LoginHistory>
{
    public void Configure(EntityTypeBuilder<LoginHistory> b)
    {
        b.HasIndex(x => new { x.UserId, x.CreatedAt });
        b.HasIndex(x => x.CreatedAt);
    }
}

internal sealed class OtpCodeConfig : IEntityTypeConfiguration<OtpCode>
{
    public void Configure(EntityTypeBuilder<OtpCode> b)
    {
        b.HasIndex(x => new { x.UserId, x.Purpose, x.CreatedAt });
        b.HasIndex(x => x.CodeHash);
    }
}

internal sealed class FeeAuditLogConfig : IEntityTypeConfiguration<FeeAuditLog>
{
    public void Configure(EntityTypeBuilder<FeeAuditLog> b)
    {
        b.HasIndex(x => new { x.EntityType, x.EntityId });
        b.Property(x => x.BeforeJson).HasColumnType("jsonb");
        b.Property(x => x.AfterJson).HasColumnType("jsonb");
    }
}

internal sealed class SystemSettingConfig : IEntityTypeConfiguration<SystemSetting>
{
    public void Configure(EntityTypeBuilder<SystemSetting> b) => b.HasIndex(x => x.Key).IsUnique();
}

// ---------- Phase 9: fees & payroll ----------

internal sealed class FeeStructureConfig : IEntityTypeConfiguration<FeeStructure>
{
    public void Configure(EntityTypeBuilder<FeeStructure> b)
    {
        b.Property(x => x.Name).HasMaxLength(100);
        b.HasIndex(x => new { x.AcademicSessionId, x.ClassId, x.SectionId });
    }
}

internal sealed class FeeStructureItemConfig : IEntityTypeConfiguration<FeeStructureItem>
{
    public void Configure(EntityTypeBuilder<FeeStructureItem> b)
    {
        b.HasIndex(x => new { x.FeeStructureId, x.FeeCategoryId }).IsUnique();
        b.ToTable(t => t.HasCheckConstraint("ck_fee_structure_items_amount_positive", "amount > 0"));
    }
}

internal sealed class FeeInstallmentConfig : IEntityTypeConfiguration<FeeInstallment>
{
    public void Configure(EntityTypeBuilder<FeeInstallment> b)
    {
        b.Property(x => x.Name).HasMaxLength(60);
        b.Property(x => x.SharePercent).HasPrecision(7, 4);
        b.HasIndex(x => new { x.FeeStructureId, x.Sequence });
    }
}

internal sealed class StudentFeeAssignmentConfig : IEntityTypeConfiguration<StudentFeeAssignment>
{
    public void Configure(EntityTypeBuilder<StudentFeeAssignment> b)
    {
        b.HasIndex(x => new { x.StudentId, x.AcademicSessionId, x.FeeStructureId }).IsUnique();
        b.HasIndex(x => new { x.StudentId, x.AcademicSessionId }).IsUnique().HasFilter("is_active");
    }
}

internal sealed class FeeConcessionConfig : IEntityTypeConfiguration<FeeConcession>
{
    public void Configure(EntityTypeBuilder<FeeConcession> b)
    {
        b.Property(x => x.Reason).HasMaxLength(300);
        b.HasIndex(x => new { x.StudentId, x.AcademicSessionId });
    }
}

internal sealed class LateFeeExemptionConfig : IEntityTypeConfiguration<LateFeeExemption>
{
    public void Configure(EntityTypeBuilder<LateFeeExemption> b)
    {
        b.Property(x => x.Reason).HasMaxLength(300);
        b.HasIndex(x => new { x.StudentId, x.FeeDemandId });
    }
}

internal sealed class FeePaymentAllocationConfig : IEntityTypeConfiguration<FeePaymentAllocation>
{
    public void Configure(EntityTypeBuilder<FeePaymentAllocation> b) => b.HasIndex(x => x.FeeDemandId);
}

internal sealed class FeeAdjustmentConfig : IEntityTypeConfiguration<FeeAdjustment>
{
    public void Configure(EntityTypeBuilder<FeeAdjustment> b)
    {
        b.Property(x => x.Reason).HasMaxLength(300);
        b.HasIndex(x => x.StudentId);
    }
}

internal sealed class StudentFeeSettlementConfig : IEntityTypeConfiguration<StudentFeeSettlement>
{
    public void Configure(EntityTypeBuilder<StudentFeeSettlement> b)
    {
        b.Property(x => x.Notes).HasMaxLength(500);
        b.HasIndex(x => x.StudentId);
    }
}

internal sealed class EmployeeSalaryConfig : IEntityTypeConfiguration<EmployeeSalary>
{
    public void Configure(EntityTypeBuilder<EmployeeSalary> b)
    {
        b.Property(x => x.BreakdownJson).HasColumnType("jsonb");
        b.Property(x => x.PaymentReference).HasMaxLength(320);
        b.Property(x => x.EmployeeName).HasMaxLength(150);
        b.Property(x => x.EmployeeCode).HasMaxLength(30);
        b.Property(x => x.Designation).HasMaxLength(100);
        b.HasIndex(x => new { x.EmployeeId, x.EmployeeType, x.Year, x.Month });
        b.HasIndex(x => x.PayrollRunId);
    }
}

internal sealed class EmployeeSalaryStructureConfig : IEntityTypeConfiguration<EmployeeSalaryStructure>
{
    public void Configure(EntityTypeBuilder<EmployeeSalaryStructure> b)
    {
        b.Property(x => x.ComponentsJson).HasColumnType("jsonb");
        b.Property(x => x.Remarks).HasMaxLength(300);
        b.HasIndex(x => new { x.SchoolId, x.EmployeeId, x.EmployeeType, x.EffectiveFrom }).IsUnique();
        b.ToTable(t => t.HasCheckConstraint("ck_salary_structures_basic_positive", "basic > 0"));
    }
}

internal sealed class PayrollRunConfig : IEntityTypeConfiguration<PayrollRun>
{
    public void Configure(EntityTypeBuilder<PayrollRun> b)
    {
        b.Property(x => x.Notes).HasMaxLength(300);
        b.HasIndex(x => new { x.SchoolId, x.Year, x.Month }).IsUnique();
    }
}

internal sealed class PayrollAdjustmentConfig : IEntityTypeConfiguration<PayrollAdjustment>
{
    public void Configure(EntityTypeBuilder<PayrollAdjustment> b)
    {
        b.Property(x => x.Label).HasMaxLength(60);
        b.HasIndex(x => new { x.SchoolId, x.Year, x.Month });
    }
}

internal sealed class ReconciliationImportConfig : IEntityTypeConfiguration<ReconciliationImport>
{
    public void Configure(EntityTypeBuilder<ReconciliationImport> b) => b.Property(x => x.FileName).HasMaxLength(200);
}
