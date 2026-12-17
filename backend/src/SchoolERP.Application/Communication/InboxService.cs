using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Communication;

/// <summary>Who the caller is for communication: their user, teacher and parent records, and what they may do.</summary>
public sealed class CommunicationAccess(IAppDbContext db, ICurrentUser caller, StudentAccessService students)
{
    private (bool Loaded, Guid? Teacher, Guid? Parent, bool Staff) _me;

    public Guid UserId => caller.UserId ?? throw new UnauthorizedAppException("Not signed in.");
    public bool CanManageAnnouncements => caller.HasPermission(PermissionCatalog.Codes.AnnouncementsManage);
    public bool CanSend => caller.HasPermission(PermissionCatalog.Codes.CommunicationSend);
    public bool CanRead => caller.HasPermission(PermissionCatalog.Codes.CommunicationRead) || CanSend || CanManageAnnouncements;
    public bool CanManageSettings => caller.HasPermission(PermissionCatalog.Codes.SchoolManage);
    public bool CanSeeDeliveries => CanManageAnnouncements || CanManageSettings;

    private async Task LoadAsync(CancellationToken ct)
    {
        if (_me.Loaded) return;
        var uid = UserId;
        var teacher = await db.Teachers.Where(t => t.UserId == uid && t.IsActive).Select(t => (Guid?)t.Id).FirstOrDefaultAsync(ct);
        var parent = await db.Parents.Where(p => p.UserId == uid).Select(p => (Guid?)p.Id).FirstOrDefaultAsync(ct);
        var staff = await db.UserRoles.AnyAsync(r => r.UserId == uid && (r.Role.SystemRole == null || (r.Role.SystemRole != SystemRole.Parent && r.Role.SystemRole != SystemRole.Student)), ct);
        _me = (true, teacher, parent, staff);
    }

    public async Task<Guid?> TeacherIdAsync(CancellationToken ct) { await LoadAsync(ct); return _me.Teacher; }
    public async Task<Guid?> ParentIdAsync(CancellationToken ct) { await LoadAsync(ct); return _me.Parent; }
    public async Task<bool> IsStaffAsync(CancellationToken ct) { await LoadAsync(ct); return _me.Staff; }
    public async Task<bool> SchoolWideAsync(CancellationToken ct) => (await students.GetScopeAsync(ct)).AllInSchool;

    public void EnsureRead() { if (!CanRead) throw new ForbiddenException(); }
    public void EnsureSend() { if (!CanSend) throw new ForbiddenException(); }
}

/// <summary>The signed-in user's notifications (the in-app inbox) and the unread counts shown as badges.</summary>
public sealed class InboxService(IAppDbContext db, CommunicationAccess access, IClock clock)
{
    public async Task<PagedResult<InboxItem>> ListAsync(bool unreadOnly, int page, int pageSize, CancellationToken ct)
    {
        var uid = access.UserId;
        pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.Notifications.AsNoTracking().Where(n => n.UserId == uid);
        if (unreadOnly) q = q.Where(n => n.ReadAt == null);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(n => n.CreatedAt).Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize)
            .Select(n => new { n.Id, n.Type, n.Title, n.Body, n.DataJson, n.CreatedAt, n.ReadAt }).ToListAsync(ct);
        return new PagedResult<InboxItem>(rows.Select(n => new InboxItem(n.Id, n.Type, NotificationRouting.Category(n.Type), n.Title, n.Body, n.DataJson, n.CreatedAt, n.ReadAt)).ToList(),
            Math.Max(page, 1), pageSize, total);
    }

    public async Task<InboxSummary> SummaryAsync(CancellationToken ct)
    {
        var uid = access.UserId;
        var now = clock.UtcNow;
        var notifications = await db.Notifications.CountAsync(n => n.UserId == uid && n.ReadAt == null, ct);
        var notices = await db.AnnouncementRecipients.CountAsync(r => r.UserId == uid && r.ReadAt == null && r.Announcement.Status == AnnouncementStatus.Published
            && !r.Announcement.IsDeleted && (r.Announcement.ExpiresAt == null || r.Announcement.ExpiresAt > now), ct);
        var asParent = await db.MessageThreads.Where(t => t.ParentUserId == uid).SumAsync(t => (int?)t.ParentUnread, ct) ?? 0;
        var asStaff = await db.MessageThreads.Where(t => t.StaffUserId == uid).SumAsync(t => (int?)t.StaffUnread, ct) ?? 0;
        var meetings = await db.ParentTeacherMeetings.CountAsync(m => m.AwaitingUserId == uid && m.Status == "Requested" && m.ScheduledAt > now, ct);
        return new InboxSummary(notifications, notices, asParent + asStaff, meetings);
    }

    public async Task MarkReadAsync(Guid id, CancellationToken ct)
    {
        var uid = access.UserId;
        var now = clock.UtcNow;
        await db.Notifications.Where(n => n.Id == id && n.UserId == uid && n.ReadAt == null).ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now), ct);
    }

    public async Task<int> MarkAllReadAsync(CancellationToken ct)
    {
        var uid = access.UserId;
        var now = clock.UtcNow;
        return await db.Notifications.Where(n => n.UserId == uid && n.ReadAt == null).ExecuteUpdateAsync(u => u.SetProperty(n => n.ReadAt, now), ct);
    }
}
