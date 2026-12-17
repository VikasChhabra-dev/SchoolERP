using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Communication;

/// <summary>
/// One-to-one conversations between parents and staff. A parent can write to their child's class teacher, subject
/// teachers and the principal; a teacher to the parents of students they teach; the office (school-wide access) to any
/// parent. Students don't send messages. The other side is told in the app when a conversation gets its first unread message.
/// </summary>
public sealed class MessagingService(IAppDbContext db, CommunicationAccess access, NotificationQueue notices, FileService files, IClock clock)
{
    public const string FileOwner = "MessageFile";

    // ---------------- contacts ----------------

    public async Task<IReadOnlyList<ContactView>> ContactsAsync(string? search, CancellationToken ct)
    {
        access.EnsureSend();
        var list = new List<ContactView>();
        var session = await db.AcademicSessions.AsNoTracking().Where(s => s.IsCurrent).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        var uid = access.UserId;

        // As a parent: the people who teach each child, and the principal.
        if (await access.ParentIdAsync(ct) is { } parentId)
        {
            var kids = await db.ParentStudentMappings.AsNoTracking().Where(m => m.ParentId == parentId)
                .Select(m => new { m.StudentId, m.Student.FirstName, m.Student.LastName,
                    Section = db.StudentEnrollments.Where(e => e.StudentId == m.StudentId && e.IsCurrent && e.AcademicSessionId == session)
                        .Select(e => new { e.SectionId, Label = e.Section.Class.Name + " " + e.Section.Name, e.Section.ClassTeacherId }).FirstOrDefault() }).ToListAsync(ct);
            var principals = await db.UserRoles.AsNoTracking().Where(r => r.Role.SystemRole == SystemRole.Principal && r.User.IsActive)
                .Select(r => new { r.UserId, r.User.FullName }).Distinct().ToListAsync(ct);
            foreach (var k in kids.Where(k => k.Section is not null))
            {
                var child = string.IsNullOrWhiteSpace(k.LastName) ? k.FirstName : $"{k.FirstName} {k.LastName}";
                if (k.Section!.ClassTeacherId is { } ctId && await db.Teachers.Where(t => t.Id == ctId && t.UserId != null && t.IsActive).Select(t => new { t.Id, t.UserId, t.FullName }).FirstOrDefaultAsync(ct) is { } ctUser)
                    list.Add(new ContactView(ctUser.UserId!.Value, ctUser.FullName, "Class teacher", k.StudentId, child, k.Section.Label, true, ctUser.Id));
                var subjectTeachers = await db.TeacherAssignments.AsNoTracking().Where(a => a.SectionId == k.Section.SectionId && a.Teacher.UserId != null && a.Teacher.IsActive)
                    .Select(a => new { a.TeacherId, a.Teacher.UserId, a.Teacher.FullName, Subject = a.Subject.Name }).ToListAsync(ct);
                foreach (var g in subjectTeachers.GroupBy(t => t.UserId))
                    list.Add(new ContactView(g.Key!.Value, g.First().FullName, string.Join(", ", g.Select(t => t.Subject)) + " teacher", k.StudentId, child, k.Section.Label, true, g.First().TeacherId));
                list.AddRange(principals.Select(p => new ContactView(p.UserId, p.FullName, "Principal", k.StudentId, child, k.Section.Label, true)));
            }
        }

        // As staff: parents of students they teach (or every parent, for the office).
        if (await access.IsStaffAsync(ct))
        {
            var schoolWide = await access.SchoolWideAsync(ct);
            var teacher = await access.TeacherIdAsync(ct);
            if (schoolWide || teacher is not null)
            {
                var enrol = db.StudentEnrollments.AsNoTracking().Where(e => e.IsCurrent && e.AcademicSessionId == session && e.Student.Status == StudentStatus.Active);
                if (!schoolWide)
                {
                    var sections = db.TeacherAssignments.Where(a => a.TeacherId == teacher && a.AcademicSessionId == session).Select(a => a.SectionId)
                        .Union(db.Sections.Where(s => s.ClassTeacherId == teacher && s.AcademicSessionId == session).Select(s => s.Id));
                    enrol = enrol.Where(e => sections.Contains(e.SectionId));
                }
                if (!string.IsNullOrWhiteSpace(search))
                {
                    var term = search.Trim().ToLower();
                    enrol = enrol.Where(e => (e.Student.FirstName + " " + (e.Student.LastName ?? "")).ToLower().Contains(term) || e.Student.AdmissionNumber.ToLower().Contains(term)
                        || db.ParentStudentMappings.Any(m => m.StudentId == e.StudentId && m.Parent.FullName.ToLower().Contains(term)));
                }
                else if (schoolWide && teacher is null) enrol = enrol.Where(_ => false);   // the office searches; it doesn't list the whole school
                var rows = await db.ParentStudentMappings.AsNoTracking().Where(m => m.Parent.UserId != null && enrol.Any(e => e.StudentId == m.StudentId))
                    .Select(m => new { m.ParentId, m.Parent.UserId, m.Parent.FullName, m.Relationship, m.StudentId, m.Student.FirstName, m.Student.LastName,
                        Label = enrol.Where(e => e.StudentId == m.StudentId).Select(e => e.Section.Class.Name + " " + e.Section.Name).First(),
                        Order = enrol.Where(e => e.StudentId == m.StudentId).Select(e => e.Section.Class.DisplayOrder).First() })
                    .OrderBy(m => m.Order).ThenBy(m => m.FirstName).Take(300).ToListAsync(ct);
                list.AddRange(rows.Where(r => r.UserId != uid).Select(r => new ContactView(r.UserId!.Value, r.FullName, $"{r.Relationship} of {r.FirstName}", r.StudentId,
                    string.IsNullOrWhiteSpace(r.LastName) ? r.FirstName : $"{r.FirstName} {r.LastName}", r.Label, false, null, r.ParentId)));
            }
        }
        return list.Where(c => c.UserId != uid).GroupBy(c => (c.UserId, c.StudentId)).Select(g => g.First()).ToList();
    }

    // ---------------- threads ----------------

    public async Task<ThreadView> StartAsync(StartThreadRequest req, CancellationToken ct)
    {
        access.EnsureSend();
        var me = access.UserId;
        var contacts = await ContactsAsync(null, ct);
        var contact = contacts.FirstOrDefault(c => c.UserId == req.ToUserId && (req.StudentId == null || c.StudentId == req.StudentId));
        if (contact is null && await access.IsStaffAsync(ct) && await access.SchoolWideAsync(ct))
        {
            // The office can write to any parent of the given student.
            var ok = req.StudentId is { } sid && await db.ParentStudentMappings.AnyAsync(m => m.StudentId == sid && m.Parent.UserId == req.ToUserId, ct);
            if (ok) contact = new ContactView(req.ToUserId, "", "Parent", req.StudentId, null, null, false);
        }
        if (contact is null) throw new BusinessRuleException("You can't start a conversation with this person.");
        var iAmParentSide = contact.IsStaff;   // writing to staff → I am the parent
        var now = clock.UtcNow;
        var t = new MessageThread
        {
            Subject = req.Subject.Trim(), Category = req.Category, StudentId = contact.StudentId, StartedByUserId = me, LastMessageAt = now,
            ParentUserId = iAmParentSide ? me : req.ToUserId, StaffUserId = iAmParentSide ? req.ToUserId : me
        };
        db.MessageThreads.Add(t);
        await AppendAsync(t, req.Body, null, ct);
        await db.SaveChangesAsync(ct);
        return await ViewAsync(t.Id, ct);
    }

    public async Task<ThreadView> SendAsync(Guid threadId, string body, (Stream Content, string Name, string Type, long Length)? file, CancellationToken ct)
    {
        access.EnsureSend();
        var t = await ParticipantThreadAsync(threadId, ct);
        if (string.IsNullOrWhiteSpace(body) && file is null) throw new BusinessRuleException("Write a message or attach a file.");
        if (body.Length > 4000) throw new BusinessRuleException("Messages are at most 4,000 characters.");
        var message = await AppendAsync(t, body, null, ct);
        if (file is { } f)
        {
            var att = await files.UploadDocumentAsync(f.Content, f.Name, f.Type, f.Length, FileOwner, message.Id, ct);
            message.AttachmentFileId = att.Id;
            if (string.IsNullOrWhiteSpace(message.Body)) { message.Body = $"📎 {att.FileName}"; t.LastMessagePreview = message.Body; }
        }
        await db.SaveChangesAsync(ct);
        return await ViewAsync(threadId, ct);
    }

    private async Task<Message> AppendAsync(MessageThread t, string body, Guid? attachment, CancellationToken ct)
    {
        var me = access.UserId;
        var toParent = me == t.StaffUserId;
        var recipient = toParent ? t.ParentUserId : t.StaffUserId;
        var now = clock.UtcNow;
        var m = new Message { ThreadId = t.Id, SenderUserId = me, RecipientUserId = recipient, StudentContextId = t.StudentId, Category = t.Category, Body = body.Trim(), AttachmentFileId = attachment };
        db.Messages.Add(m);
        var firstUnread = toParent ? t.ParentUnread == 0 : t.StaffUnread == 0;
        if (toParent) t.ParentUnread++; else t.StaffUnread++;
        t.LastMessageAt = now;
        t.LastMessagePreview = AnnouncementService.Preview(string.IsNullOrWhiteSpace(body) ? "📎 Attachment" : body, 150);
        if (t.IsResolved) { t.IsResolved = false; t.ResolvedAt = null; t.ResolvedByUserId = null; }
        if (firstUnread)
        {
            var sender = await db.Users.IgnoreQueryFilters().Where(u => u.Id == me).Select(u => u.FullName).FirstAsync(ct);
            await notices.AddAsync([recipient], new Notice("MESSAGE_NEW", $"Message from {sender}", $"{t.Subject}: {t.LastMessagePreview}",
                $"{sender} का संदेश", $"{t.Subject}: {t.LastMessagePreview}", new { threadId = t.Id, at = now.Ticks }), ct);
        }
        return m;
    }

    public async Task<PagedResult<ThreadListItem>> ListAsync(bool unreadOnly, bool? resolved, string? search, int page, int pageSize, CancellationToken ct)
    {
        access.EnsureRead();
        var me = access.UserId;
        pageSize = Math.Clamp(pageSize, 1, 100);
        var q = db.MessageThreads.AsNoTracking().Where(t => t.ParentUserId == me || t.StaffUserId == me);
        if (unreadOnly) q = q.Where(t => (t.ParentUserId == me && t.ParentUnread > 0) || (t.StaffUserId == me && t.StaffUnread > 0));
        if (resolved is { } r) q = q.Where(t => t.IsResolved == r);
        if (!string.IsNullOrWhiteSpace(search)) { var term = search.Trim().ToLower(); q = q.Where(t => t.Subject.ToLower().Contains(term) || t.LastMessagePreview.ToLower().Contains(term)); }
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(t => t.LastMessageAt).Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PagedResult<ThreadListItem>(await ItemsAsync(rows, me, ct), Math.Max(page, 1), pageSize, total);
    }

    internal async Task<List<ThreadListItem>> ItemsAsync(IReadOnlyList<MessageThread> rows, Guid me, CancellationToken ct)
    {
        var others = rows.Select(t => t.ParentUserId == me ? t.StaffUserId : t.ParentUserId).Distinct().ToList();
        var names = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => others.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var studentIds = rows.Where(t => t.StudentId != null).Select(t => t.StudentId!.Value).Distinct().ToList();
        var students = await db.Students.AsNoTracking().Where(s => studentIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => StudentService.FullName(s), ct);
        return rows.Select(t =>
        {
            var parentSide = t.ParentUserId == me;
            var other = parentSide ? t.StaffUserId : t.ParentUserId;
            return new ThreadListItem(t.Id, t.Subject, t.Category, other, names.GetValueOrDefault(other) ?? "—", parentSide ? "Staff" : "Parent", t.StudentId,
                t.StudentId is { } s ? students.GetValueOrDefault(s) : null, t.LastMessageAt, t.LastMessagePreview, parentSide ? t.ParentUnread : t.StaffUnread, t.IsResolved, t.StartedByUserId == me);
        }).ToList();
    }

    /// <summary>The conversation; opening it marks messages to the caller as read.</summary>
    public async Task<ThreadView> OpenAsync(Guid threadId, CancellationToken ct)
    {
        access.EnsureRead();
        var t = await ParticipantThreadAsync(threadId, ct);
        var me = access.UserId;
        var now = clock.UtcNow;
        await db.Messages.Where(m => m.ThreadId == threadId && m.RecipientUserId == me && m.ReadAt == null).ExecuteUpdateAsync(u => u.SetProperty(m => m.ReadAt, now), ct);
        if (t.ParentUserId == me) t.ParentUnread = 0; else t.StaffUnread = 0;
        await db.SaveChangesAsync(ct);
        return await ViewAsync(threadId, ct);
    }

    public async Task<ThreadView> ResolveAsync(Guid threadId, bool resolved, CancellationToken ct)
    {
        access.EnsureSend();
        var t = await ParticipantThreadAsync(threadId, ct);
        if (t.StaffUserId != access.UserId) throw new BusinessRuleException("Only the staff member in the conversation can mark it resolved.");
        t.IsResolved = resolved; t.ResolvedAt = resolved ? clock.UtcNow : null; t.ResolvedByUserId = resolved ? access.UserId : null;
        await db.SaveChangesAsync(ct);
        return await ViewAsync(threadId, ct);
    }

    private async Task<MessageThread> ParticipantThreadAsync(Guid id, CancellationToken ct)
    {
        var me = access.UserId;
        return await db.MessageThreads.FirstOrDefaultAsync(t => t.Id == id && (t.ParentUserId == me || t.StaffUserId == me), ct) ?? throw new NotFoundException("Conversation");
    }

    private async Task<ThreadView> ViewAsync(Guid id, CancellationToken ct)
    {
        var me = access.UserId;
        var t = await db.MessageThreads.AsNoTracking().FirstAsync(x => x.Id == id, ct);
        var item = (await ItemsAsync([t], me, ct))[0];
        var messages = await db.Messages.AsNoTracking().Where(m => m.ThreadId == id).OrderBy(m => m.CreatedAt)
            .Select(m => new { m.Id, m.SenderUserId, m.Body, m.CreatedAt, m.ReadAt, m.AttachmentFileId }).ToListAsync(ct);
        var fileIds = messages.Where(m => m.AttachmentFileId != null).Select(m => m.AttachmentFileId!.Value).ToList();
        var fileRows = await db.FileAttachments.AsNoTracking().Where(f => fileIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, f => new AttachmentView(f.Id, f.FileName, f.ContentType, f.SizeBytes), ct);
        var names = await db.Users.IgnoreQueryFilters().AsNoTracking().Where(u => u.Id == t.ParentUserId || u.Id == t.StaffUserId || u.Id == t.ResolvedByUserId)
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        return new ThreadView(t.Id, t.Subject, t.Category, item.OtherUserId, item.OtherName, item.OtherRole, t.StudentId, item.Student, t.IsResolved,
            t.ResolvedByUserId is { } r ? names.GetValueOrDefault(r) : null, t.ResolvedAt, t.StaffUserId == me,
            messages.Select(m => new MessageView(m.Id, m.SenderUserId, names.GetValueOrDefault(m.SenderUserId) ?? "—", m.SenderUserId == me, m.Body, m.CreatedAt, m.ReadAt,
                m.AttachmentFileId is { } f ? fileRows.GetValueOrDefault(f) : null)).ToList());
    }

    /// <summary>Message attachments open only for the two people in the conversation.</summary>
    public static async Task<bool> CanOpenAttachmentAsync(IAppDbContext db, Guid messageId, Guid userId, CancellationToken ct) =>
        await db.Messages.AnyAsync(m => m.Id == messageId && (m.Thread.ParentUserId == userId || m.Thread.StaffUserId == userId), ct);
}
