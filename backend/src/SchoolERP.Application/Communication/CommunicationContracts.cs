using FluentValidation;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Communication;

// ---------------- Notification settings ----------------

/// <summary>Which channels a kind of notice goes out on, on top of the in-app inbox (always).</summary>
public sealed record ChannelRule(bool Push, bool Sms, bool Email, bool WhatsApp);

/// <summary>
/// Stored in school_settings ("notifications"). Quiet hours (school-local) hold back push, SMS and WhatsApp until the
/// morning unless a notice is urgent; email is not held. The daily SMS limit protects the school's SMS credit.
/// </summary>
public sealed record NotificationSettings(IReadOnlyDictionary<string, ChannelRule> Rules, string? QuietFrom, string? QuietTo, int SmsDailyLimit, string? SmsSignature)
{
    public static readonly string[] Categories = ["attendance", "fees", "homework", "exams", "announcements", "messages", "meetings", "library", "transport", "admissions", "reports", "staff", "general"];

    public static NotificationSettings Default => new(new Dictionary<string, ChannelRule>
    {
        ["attendance"] = new(true, true, false, false), ["fees"] = new(true, false, true, false), ["homework"] = new(true, false, false, false),
        ["exams"] = new(true, false, false, false), ["announcements"] = new(true, false, false, false), ["messages"] = new(true, false, false, false),
        ["meetings"] = new(true, false, true, false), ["library"] = new(true, false, false, false), ["transport"] = new(true, false, false, false), ["admissions"] = new(true, false, false, false), ["reports"] = new(true, false, true, false), ["staff"] = new(true, false, false, false), ["general"] = new(true, false, false, false),
    }, "21:00", "07:00", 500, null);

    public ChannelRule RuleFor(string category) => Rules.TryGetValue(category, out var r) ? r : Default.Rules.GetValueOrDefault(category) ?? new ChannelRule(true, false, false, false);
}

public sealed class NotificationSettingsValidator : AbstractValidator<NotificationSettings>
{
    public NotificationSettingsValidator()
    {
        RuleFor(x => x.QuietFrom).Matches("^([01]\\d|2[0-3]):[0-5]\\d$").When(x => !string.IsNullOrEmpty(x.QuietFrom)).WithMessage("Use HH:mm, e.g. 21:00.");
        RuleFor(x => x.QuietTo).Matches("^([01]\\d|2[0-3]):[0-5]\\d$").When(x => !string.IsNullOrEmpty(x.QuietTo)).WithMessage("Use HH:mm, e.g. 07:00.");
        RuleFor(x => x.SmsDailyLimit).InclusiveBetween(0, 100_000);
        RuleFor(x => x.SmsSignature).MaximumLength(40);
        RuleFor(x => x.Rules.Keys).Must(k => k.All(c => NotificationSettings.Categories.Contains(c))).WithMessage("Unknown notice category.");
    }
}

// ---------------- Channel (provider) configuration ----------------

public sealed record ChannelConfigView(NotificationChannel Channel, bool Configured, bool IsEnabled, string? Provider, string? SenderId, string? Username, string? SecretHint,
    IReadOnlyDictionary<string, string> Settings, DateTime? LastTestedAt, string? LastTestResult, bool IsSimulator, IReadOnlyList<string> Providers);

/// <summary>Secret blank = keep the stored one. Settings: SMTP host/port/tls/fromName; MSG91 templateId/otpTemplateId/variable; WhatsApp templateName/language.</summary>
public sealed record SaveChannelConfigRequest(bool IsEnabled, string Provider, string? SenderId, string? Username, string? Secret, IReadOnlyDictionary<string, string>? Settings);

public sealed class SaveChannelConfigValidator : AbstractValidator<SaveChannelConfigRequest>
{
    public SaveChannelConfigValidator()
    {
        RuleFor(x => x.Provider).NotEmpty().MaximumLength(30);
        RuleFor(x => x.SenderId).MaximumLength(200);
        RuleFor(x => x.Username).MaximumLength(200);
        RuleFor(x => x.Secret).MaximumLength(500);
        RuleFor(x => x.Settings!.Count).LessThanOrEqualTo(20).When(x => x.Settings is not null);
    }
}

public sealed record TestChannelRequest(string To);

// ---------------- Inbox ----------------

public sealed record InboxItem(Guid Id, string Type, string Category, string Title, string Body, string? DataJson, DateTime CreatedAt, DateTime? ReadAt);

public sealed record InboxSummary(int Notifications, int Notices, int Messages, int MeetingsAwaiting);

// ---------------- Announcements ----------------

/// <summary>
/// Audience: School (everyone in the chosen groups), Class/Section (ids; groups = parents, students, staff of those classes),
/// Role (role ids), Individual (user ids).
/// </summary>
public sealed record SaveAnnouncementRequest(string Title, string Body, AudienceType Audience, IReadOnlyList<Guid>? AudienceIds, IReadOnlyList<string> Groups,
    bool IsCircular, bool RequiresAcknowledgement, bool IsUrgent, IReadOnlyList<string>? ExtraChannels, DateTime? ExpiresAt);

public sealed class SaveAnnouncementValidator : AbstractValidator<SaveAnnouncementRequest>
{
    public static readonly string[] AllGroups = ["parents", "students", "staff"];
    public static readonly string[] AllChannels = ["sms", "email", "whatsapp"];
    public SaveAnnouncementValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Body).NotEmpty().MaximumLength(10_000);
        RuleFor(x => x.Groups).Must(g => g.Count > 0 && g.All(AllGroups.Contains)).When(x => x.Audience is AudienceType.School or AudienceType.Class or AudienceType.Section)
            .WithMessage("Choose who should receive it: parents, students and/or staff.");
        RuleFor(x => x.AudienceIds).Must(i => i is { Count: > 0 and <= 500 }).When(x => x.Audience is not AudienceType.School).WithMessage("Choose at least one recipient.");
        RuleFor(x => x.ExtraChannels).Must(c => c is null || c.All(AllChannels.Contains)).WithMessage("Unknown channel.");
    }
}

public sealed record ScheduleRequest(DateTime? PublishAt);

public sealed record WithdrawRequest(string Reason);

public sealed record AttachmentView(Guid FileId, string FileName, string ContentType, long SizeBytes);

public sealed record AnnouncementListItem(Guid Id, string Title, string Preview, AnnouncementStatus Status, AudienceType Audience, string AudienceLabel, bool IsCircular,
    bool RequiresAcknowledgement, bool IsUrgent, DateTime PublishAt, DateTime? PublishedAt, DateTime? ExpiresAt, string Author, int Recipients, int Read, int Acknowledged,
    int Attachments, bool CanEdit);

public sealed record AnnouncementDetail(Guid Id, string Title, string Body, AnnouncementStatus Status, AudienceType Audience, IReadOnlyList<Guid> AudienceIds,
    IReadOnlyList<string> Groups, string AudienceLabel, bool IsCircular, bool RequiresAcknowledgement, bool IsUrgent, IReadOnlyList<string> ExtraChannels,
    DateTime PublishAt, DateTime? PublishedAt, DateTime? ExpiresAt, string Author, Guid AuthorUserId, int Recipients, int Read, int Acknowledged,
    IReadOnlyList<AttachmentView> Attachments, bool CanEdit, string? WithdrawReason, int? EstimatedRecipients);

/// <summary>A notice as a recipient sees it.</summary>
public sealed record MyNotice(Guid Id, string Title, string Body, bool IsCircular, bool IsUrgent, bool RequiresAcknowledgement, DateTime PublishedAt, string Author,
    DateTime? ReadAt, DateTime? AcknowledgedAt, IReadOnlyList<AttachmentView> Attachments, string? ForStudent);

public sealed record RecipientRow(Guid UserId, string Name, string Role, string? Student, string? Section, DateTime? ReadAt, DateTime? AcknowledgedAt);

public sealed record AnnouncementStats(Guid Id, int Recipients, int Read, int Acknowledged, IReadOnlyList<SectionStat> BySection, IReadOnlyList<RecipientRow> Rows,
    IReadOnlyList<ChannelCount> Deliveries);

public sealed record SectionStat(Guid? SectionId, string Section, int Recipients, int Read, int Acknowledged);

public sealed record ChannelCount(NotificationChannel Channel, DeliveryStatus Status, int Count);

public sealed record AudienceOption(Guid Id, string Label, string? Group);

public sealed record AudienceOptions(IReadOnlyList<AudienceOption> Classes, IReadOnlyList<AudienceOption> Sections, IReadOnlyList<AudienceOption> Roles,
    bool CanTargetSchool, IReadOnlyList<string> EnabledChannels);

// ---------------- Messages ----------------

/// <summary>IsStaff: the contact is a member of staff (so the caller writes as a parent). TeacherId / ParentId: for meeting requests.</summary>
public sealed record ContactView(Guid UserId, string Name, string Role, Guid? StudentId, string? Student, string? Detail, bool IsStaff, Guid? TeacherId = null, Guid? ParentId = null);

public sealed record StartThreadRequest(Guid ToUserId, Guid? StudentId, string Subject, string Category, string Body);

public sealed class StartThreadValidator : AbstractValidator<StartThreadRequest>
{
    public StartThreadValidator()
    {
        RuleFor(x => x.Subject).NotEmpty().MaximumLength(150);
        RuleFor(x => x.Category).Must(c => c is "General" or "Complaint" or "Request").WithMessage("Choose General, Complaint or Request.");
        RuleFor(x => x.Body).NotEmpty().MaximumLength(4000);
    }
}

public sealed record SendMessageRequest(string Body);

public sealed class SendMessageValidator : AbstractValidator<SendMessageRequest>
{
    public SendMessageValidator() => RuleFor(x => x.Body).NotEmpty().MaximumLength(4000);
}

public sealed record ThreadListItem(Guid Id, string Subject, string Category, Guid OtherUserId, string OtherName, string OtherRole, Guid? StudentId, string? Student,
    DateTime LastMessageAt, string LastMessagePreview, int Unread, bool IsResolved, bool StartedByMe);

public sealed record MessageView(Guid Id, Guid SenderUserId, string SenderName, bool Mine, string Body, DateTime SentAt, DateTime? ReadAt, AttachmentView? Attachment);

public sealed record ThreadView(Guid Id, string Subject, string Category, Guid OtherUserId, string OtherName, string OtherRole, Guid? StudentId, string? Student,
    bool IsResolved, string? ResolvedBy, DateTime? ResolvedAt, bool CanResolve, IReadOnlyList<MessageView> Messages);

// ---------------- Meetings ----------------

public sealed record RequestMeetingRequest(Guid StudentId, Guid? TeacherId, Guid? ParentId, DateTime ScheduledAt, int DurationMinutes, string Mode, string? Agenda);

public sealed class RequestMeetingValidator : AbstractValidator<RequestMeetingRequest>
{
    public RequestMeetingValidator()
    {
        RuleFor(x => x.DurationMinutes).InclusiveBetween(5, 120);
        RuleFor(x => x.Mode).Must(m => m is "InPerson" or "Phone" or "Video").WithMessage("Choose in person, phone or video.");
        RuleFor(x => x.Agenda).MaximumLength(500);
    }
}

/// <summary>Action: confirm | propose | decline | cancel. Propose needs a new time; decline and cancel take a reason.</summary>
public sealed record RespondMeetingRequest(string Action, DateTime? NewTime, string? Note);

public sealed record CompleteMeetingRequest(string Notes);

public sealed record MeetingView(Guid Id, Guid StudentId, string Student, string? ClassLabel, Guid ParentId, string Parent, Guid TeacherId, string Teacher,
    DateTime ScheduledAt, int DurationMinutes, string Mode, string Status, string? Agenda, string? Notes, string? Response, string RequestedBy,
    bool AwaitingMe, bool CanCancel, bool CanComplete);

// ---------------- Delivery log & history ----------------

public sealed record DeliveryQuery
{
    public NotificationChannel? Channel { get; init; }
    public DeliveryStatus? Status { get; init; }
    public DateOnly? From { get; init; }
    public DateOnly? To { get; init; }
    public string? Search { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 50;
}

public sealed record DeliveryRow(Guid Id, DateTime CreatedAt, string Recipient, string Type, string Title, NotificationChannel Channel, string Destination, DeliveryStatus Status,
    int Attempts, DateTime? NextAttemptAt, DateTime? SentAt, DateTime? DeliveredAt, string? Error, string? ProviderMessageId);

public sealed record DeliverySummary(DateOnly Date, IReadOnlyList<ChannelCount> Today, int SmsToday, int SmsLimit, int SmsThisMonth, int Queued, int FailedToday,
    IReadOnlyList<ChannelConfigView> Channels, bool PushConfigured);

public sealed record HistoryNotice(DateTime At, string Type, string Title, string Body, DateTime? ReadAt, IReadOnlyList<ChannelCount> Deliveries);

public sealed record CommunicationHistory(Guid ParentId, string Parent, string? Mobile, string? Email, bool HasLogin, IReadOnlyList<HistoryNotice> Notices,
    IReadOnlyList<ThreadListItem> Threads, IReadOnlyList<MeetingView> Meetings, int AnnouncementsReceived, int AnnouncementsRead);
