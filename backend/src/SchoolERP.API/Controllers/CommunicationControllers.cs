using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SchoolERP.API.Security;
using SchoolERP.Application.Common;
using SchoolERP.Application.Communication;
using SchoolERP.Domain.Enums;
using P = SchoolERP.Domain.Authorization.PermissionCatalog.Codes;

namespace SchoolERP.API.Controllers;

file static class Mime
{
    public const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
}

/// <summary>The signed-in user's in-app notifications and unread counts. Everyone in a school.</summary>
[ApiController]
[Route("api/v1/inbox")]
[Authorize(Policies.SchoolMember)]
public class InboxController(InboxService inbox) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<InboxItem>> List([FromQuery] bool unreadOnly = false, [FromQuery] int page = 1, [FromQuery] int pageSize = 30, CancellationToken ct = default) =>
        inbox.ListAsync(unreadOnly, page, pageSize, ct);

    [HttpGet("summary")]
    public Task<InboxSummary> Summary(CancellationToken ct) => inbox.SummaryAsync(ct);

    [HttpPost("{id:guid}/read")]
    public async Task<IActionResult> Read(Guid id, CancellationToken ct) { await inbox.MarkReadAsync(id, ct); return NoContent(); }

    [HttpPost("read-all")]
    public async Task<IActionResult> ReadAll(CancellationToken ct) => Ok(new { marked = await inbox.MarkAllReadAsync(ct) });
}

/// <summary>Notices and circulars addressed to the signed-in user (communication.read).</summary>
[ApiController]
[Route("api/v1/notices")]
public class NoticesController(AnnouncementService announcements) : ControllerBase
{
    [HttpGet, HasPermission(P.CommunicationRead)]
    public Task<PagedResult<MyNotice>> Mine([FromQuery] int page = 1, [FromQuery] int pageSize = 30, CancellationToken ct = default) => announcements.MineAsync(page, pageSize, ct);

    [HttpPost("{id:guid}/open"), HasPermission(P.CommunicationRead)]
    public Task<MyNotice> Open(Guid id, CancellationToken ct) => announcements.OpenAsync(id, false, ct);

    [HttpPost("{id:guid}/acknowledge"), HasPermission(P.CommunicationRead)]
    public Task<MyNotice> Acknowledge(Guid id, CancellationToken ct) => announcements.OpenAsync(id, true, ct);
}

/// <summary>Writing and publishing notices: announcements.manage (anyone) or communication.send (teachers, their sections).</summary>
[ApiController]
[Route("api/v1/announcements")]
[Authorize(Policies.SchoolMember)]
public class AnnouncementsController(AnnouncementService announcements) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<AnnouncementListItem>> List([FromQuery] AnnouncementStatus? status, [FromQuery] string? search, [FromQuery] int page = 1, [FromQuery] int pageSize = 30,
        CancellationToken ct = default) => announcements.ListAsync(status, search, page, pageSize, ct);

    [HttpGet("audience-options")]
    public Task<AudienceOptions> Audience(CancellationToken ct) => announcements.AudienceOptionsAsync(ct);

    [HttpPost]
    public Task<AnnouncementDetail> Create(SaveAnnouncementRequest req, CancellationToken ct) => announcements.CreateAsync(req, ct);

    [HttpGet("{id:guid}")]
    public Task<AnnouncementDetail> Get(Guid id, CancellationToken ct) => announcements.DetailAsync(id, ct);

    [HttpPut("{id:guid}")]
    public Task<AnnouncementDetail> Update(Guid id, SaveAnnouncementRequest req, CancellationToken ct) => announcements.UpdateAsync(id, req, ct);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) { await announcements.DeleteAsync(id, ct); return NoContent(); }

    [HttpPost("{id:guid}/attachments"), RequestSizeLimit(6_000_000)]
    public async Task<AnnouncementDetail> Attach(Guid id, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await announcements.AttachAsync(id, s, file.FileName, file.ContentType, file.Length, ct);
    }

    [HttpDelete("{id:guid}/attachments/{fileId:guid}")]
    public Task<AnnouncementDetail> Detach(Guid id, Guid fileId, CancellationToken ct) => announcements.DetachAsync(id, fileId, ct);

    /// <summary>Publishes now, or schedules when publishAt is in the future.</summary>
    [HttpPost("{id:guid}/publish")]
    public Task<AnnouncementDetail> Publish(Guid id, ScheduleRequest req, CancellationToken ct) => announcements.PublishAsync(id, req, ct);

    [HttpPost("{id:guid}/withdraw")]
    public Task<AnnouncementDetail> Withdraw(Guid id, WithdrawRequest req, CancellationToken ct) => announcements.WithdrawAsync(id, req, ct);

    [HttpPost("{id:guid}/remind")]
    public async Task<IActionResult> Remind(Guid id, CancellationToken ct) => Ok(new { reminded = await announcements.RemindAsync(id, ct) });

    [HttpGet("{id:guid}/stats")]
    public Task<AnnouncementStats> Stats(Guid id, CancellationToken ct) => announcements.StatsAsync(id, ct);

    [HttpGet("{id:guid}/stats/export")]
    public async Task<IActionResult> StatsExport(Guid id, CancellationToken ct)
    {
        var (c, n) = await announcements.StatsExcelAsync(id, ct);
        return File(c, Mime.Xlsx, n);
    }
}

/// <summary>Parent ↔ staff conversations. Reading needs communication.read, writing communication.send.</summary>
[ApiController]
[Route("api/v1/messages")]
[Authorize(Policies.SchoolMember)]
public class MessagesController(MessagingService messages) : ControllerBase
{
    [HttpGet("contacts")]
    public Task<IReadOnlyList<ContactView>> Contacts([FromQuery] string? search, CancellationToken ct) => messages.ContactsAsync(search, ct);

    [HttpGet("threads")]
    public Task<PagedResult<ThreadListItem>> Threads([FromQuery] bool unreadOnly = false, [FromQuery] bool? resolved = null, [FromQuery] string? search = null,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 30, CancellationToken ct = default) => messages.ListAsync(unreadOnly, resolved, search, page, pageSize, ct);

    [HttpPost("threads")]
    public Task<ThreadView> Start(StartThreadRequest req, CancellationToken ct) => messages.StartAsync(req, ct);

    [HttpGet("threads/{id:guid}")]
    public Task<ThreadView> Open(Guid id, CancellationToken ct) => messages.OpenAsync(id, ct);

    [HttpPost("threads/{id:guid}/messages")]
    public Task<ThreadView> Send(Guid id, SendMessageRequest req, CancellationToken ct) => messages.SendAsync(id, req.Body, null, ct);

    /// <summary>A message with a photo or PDF (multipart: body, file).</summary>
    [HttpPost("threads/{id:guid}/messages/file"), RequestSizeLimit(6_000_000)]
    public async Task<ThreadView> SendFile(Guid id, [FromForm] string? body, IFormFile file, CancellationToken ct)
    {
        await using var s = file.OpenReadStream();
        return await messages.SendAsync(id, body ?? "", (s, file.FileName, file.ContentType, file.Length), ct);
    }

    [HttpPost("threads/{id:guid}/resolve")]
    public Task<ThreadView> Resolve(Guid id, [FromQuery] bool resolved = true, CancellationToken ct = default) => messages.ResolveAsync(id, resolved, ct);
}

/// <summary>Parent-teacher meetings.</summary>
[ApiController]
[Route("api/v1/meetings")]
[Authorize(Policies.SchoolMember)]
public class MeetingsController(MeetingService meetings) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<MeetingView>> List([FromQuery] bool upcoming = true, [FromQuery] bool all = false, CancellationToken ct = default) => meetings.ListAsync(upcoming, all, ct);

    [HttpPost]
    public Task<MeetingView> Request(RequestMeetingRequest req, CancellationToken ct) => meetings.RequestAsync(req, ct);

    [HttpPost("{id:guid}/respond")]
    public Task<MeetingView> Respond(Guid id, RespondMeetingRequest req, CancellationToken ct) => meetings.RespondAsync(id, req, ct);

    [HttpPost("{id:guid}/complete")]
    public Task<MeetingView> Complete(Guid id, CompleteMeetingRequest req, CancellationToken ct) => meetings.CompleteAsync(id, req, ct);
}

/// <summary>Notification rules, SMS/email/WhatsApp providers (school.manage) and the delivery log (office).</summary>
[ApiController]
[Route("api/v1/notifications")]
[Authorize(Policies.SchoolMember)]
public class NotificationAdminController(NotificationSettingsService settings, ChannelConfigService channels, DeliveryReportService deliveries, CommunicationAccess access,
    CommunicationHistoryService history) : ControllerBase
{
    [HttpGet("settings")]
    public async Task<NotificationSettings> Settings(CancellationToken ct)
    {
        if (!access.CanSeeDeliveries) throw new ForbiddenException();
        return await settings.GetAsync(ct);
    }

    [HttpPut("settings"), HasPermission(P.SchoolManage)]
    public Task<NotificationSettings> SaveSettings(NotificationSettings req, CancellationToken ct) => settings.SaveAsync(req, ct);

    [HttpGet("channels")]
    public async Task<IReadOnlyList<ChannelConfigView>> Channels(CancellationToken ct)
    {
        if (!access.CanSeeDeliveries) throw new ForbiddenException();
        return await channels.ListAsync(ct);
    }

    [HttpPut("channels/{channel}"), HasPermission(P.SchoolManage)]
    public Task<IReadOnlyList<ChannelConfigView>> SaveChannel(NotificationChannel channel, SaveChannelConfigRequest req, CancellationToken ct) => channels.SaveAsync(channel, req, ct);

    [HttpPost("channels/{channel}/test"), HasPermission(P.SchoolManage)]
    public Task<IReadOnlyList<ChannelConfigView>> Test(NotificationChannel channel, TestChannelRequest req, CancellationToken ct) => channels.TestAsync(channel, req.To, ct);

    [HttpGet("deliveries")]
    public Task<PagedResult<DeliveryRow>> Deliveries([FromQuery] DeliveryQuery q, CancellationToken ct) => deliveries.ListAsync(q, ct);

    [HttpGet("deliveries/summary")]
    public Task<DeliverySummary> Summary(CancellationToken ct) => deliveries.SummaryAsync(ct);

    [HttpPost("deliveries/retry")]
    public async Task<IActionResult> Retry([FromBody] RetryRequest? req, CancellationToken ct) => Ok(new { requeued = await deliveries.RetryAsync(req?.Ids, ct) });

    /// <summary>A parent's notices, conversations and meetings (office with school-wide access).</summary>
    [HttpGet("parents/{id:guid}/history")]
    public Task<CommunicationHistory> ParentHistory(Guid id, CancellationToken ct) => history.ForParentAsync(id, ct);
}

public sealed record RetryRequest(IReadOnlyList<Guid>? Ids);
