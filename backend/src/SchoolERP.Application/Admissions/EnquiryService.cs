using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Attendance;
using SchoolERP.Application.Common;
using SchoolERP.Application.People;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Admissions;

/// <summary>Admission enquiries (website form, calls, walk-ins) with follow-up dates, notes and conversion into an application.</summary>
public sealed class EnquiryService(IAppDbContext db, AdmissionAccess access, AttendanceCalendar calendar, IClock clock,
    ISpreadsheet sheets)
{
    public async Task<PagedResult<EnquiryView>> ListAsync(EnquiryQuery q, CancellationToken ct)
    {
        access.EnsureManage();
        var today = await calendar.TodayAsync(ct);
        var query = db.AdmissionEnquiries.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(q.Status)) query = q.Status == "Open" ? query.Where(e => e.Status == "New" || e.Status == "Contacted") : query.Where(e => e.Status == q.Status);
        if (q.DueOnly) query = query.Where(e => (e.Status == "New" || e.Status == "Contacted") && e.NextFollowUpOn != null && e.NextFollowUpOn <= today);
        if (!string.IsNullOrWhiteSpace(q.Search))
        {
            var t = q.Search.Trim().ToLower();
            query = query.Where(e => e.StudentName.ToLower().Contains(t) || e.ParentName.ToLower().Contains(t) || e.Mobile.Contains(t));
        }
        var ordered = q.DueOnly || q.Status is "Open" or "New" or "Contacted"
            ? query.OrderBy(e => e.NextFollowUpOn == null).ThenBy(e => e.NextFollowUpOn).ThenByDescending(e => e.CreatedAt)
            : query.OrderByDescending(e => e.CreatedAt);
        var total = await ordered.CountAsync(ct);
        var size = Math.Clamp(q.PageSize, 1, 200);
        var rows = await ordered.Skip(q.Skip).Take(size).ToListAsync(ct);
        return new PagedResult<EnquiryView>(await ViewsAsync(rows, today, ct), q.Page, size, total);
    }

    private async Task<List<EnquiryView>> ViewsAsync(List<AdmissionEnquiry> rows, DateOnly today, CancellationToken ct)
    {
        var appIds = rows.Where(r => r.ApplicationId != null).Select(r => r.ApplicationId!.Value).ToList();
        var numbers = await db.AdmissionApplications.AsNoTracking().Where(a => appIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.ApplicationNumber, ct);
        return rows.Select(e => new EnquiryView(e.Id, e.StudentName, e.ParentName, e.Mobile, e.Email, e.ClassSought, e.ClassId, e.Message, e.Status, e.Source,
            e.NextFollowUpOn, e.LastContactedAt, e.Notes, e.ClosedReason, e.ApplicationId, e.ApplicationId is { } a ? numbers.GetValueOrDefault(a) : null, e.CreatedAt,
            e.Status is "New" or "Contacted" && e.NextFollowUpOn is { } d && d < today)).ToList();
    }

    public async Task<EnquiryView> GetAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var e = await db.AdmissionEnquiries.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Enquiry");
        return (await ViewsAsync([e], await calendar.TodayAsync(ct), ct))[0];
    }

    public async Task<EnquiryView> CreateAsync(SaveEnquiryRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var e = new AdmissionEnquiry { Status = "New" };
        await ApplyAsync(e, req, ct);
        e.NextFollowUpOn ??= await calendar.TodayAsync(ct);
        db.AdmissionEnquiries.Add(e);
        await db.SaveChangesAsync(ct);
        return await GetAsync(e.Id, ct);
    }

    public async Task<EnquiryView> UpdateAsync(Guid id, SaveEnquiryRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var e = await db.AdmissionEnquiries.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Enquiry");
        await ApplyAsync(e, req, ct);
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private async Task ApplyAsync(AdmissionEnquiry e, SaveEnquiryRequest req, CancellationToken ct)
    {
        string? className = null;
        if (req.ClassId is { } cid) className = await db.Classes.Where(c => c.Id == cid).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Class");
        e.StudentName = req.StudentName.Trim();
        e.ParentName = req.ParentName.Trim();
        e.Mobile = AdmissionMath.Mobile(req.Mobile)!;
        e.Email = AdmissionCoreService.Blank(req.Email)?.ToLowerInvariant();
        e.ClassId = req.ClassId;
        e.ClassSought = className ?? req.ClassSought!.Trim();
        e.Message = AdmissionCoreService.Blank(req.Message);
        e.Source = req.Source ?? e.Source ?? "walk-in";
        if (req.NextFollowUpOn is not null) e.NextFollowUpOn = req.NextFollowUpOn;
    }

    /// <summary>Logs a call or visit: status, a dated note (newest first) and the next follow-up date.</summary>
    public async Task<EnquiryView> FollowUpAsync(Guid id, FollowUpRequest req, CancellationToken ct)
    {
        access.EnsureManage();
        var e = await db.AdmissionEnquiries.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Enquiry");
        if (e.Status == "Converted") throw new BusinessRuleException("This enquiry already has an application.");
        var local = TimeZoneInfo.ConvertTimeFromUtc(clock.UtcNow, await calendar.TimeZoneAsync(ct));
        var who = await db.Users.Where(u => u.Id == access.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct) ?? "Office";
        if (req.Status == "Contacted" || !string.IsNullOrWhiteSpace(req.Note)) e.LastContactedAt = clock.UtcNow;
        var line = $"{local:dd MMM yyyy HH:mm} · {who}: {(string.IsNullOrWhiteSpace(req.Note) ? req.Status == "Closed" ? $"Closed — {req.ClosedReason}" : $"Marked {req.Status.ToLower()}" : req.Note.Trim())}";
        var notes = string.IsNullOrEmpty(e.Notes) ? line : $"{line}\n{e.Notes}";
        e.Notes = notes.Length > 8000 ? notes[..8000] : notes;
        e.Status = req.Status;
        e.ClosedReason = req.Status == "Closed" ? req.ClosedReason!.Trim() : null;
        e.NextFollowUpOn = req.Status == "Closed" ? null : req.NextFollowUpOn;
        await db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        access.EnsureManage();
        var e = await db.AdmissionEnquiries.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Enquiry");
        if (e.ApplicationId is not null) throw new BusinessRuleException("This enquiry has an application and is kept with it.");
        db.AdmissionEnquiries.Remove(e);
        await db.SaveChangesAsync(ct);
    }

    public async Task<byte[]> ExportAsync(CancellationToken ct)
    {
        access.EnsureManage();
        var tz = await calendar.TimeZoneAsync(ct);
        var rows = await db.AdmissionEnquiries.AsNoTracking().OrderByDescending(e => e.CreatedAt).Take(5000).ToListAsync(ct);
        return sheets.Write([new Sheet("Enquiries", ["Received", "Student", "Parent", "Mobile", "Email", "Class", "Source", "Status", "Next follow-up", "Message", "Notes", "Closed because"],
            rows.Select(e => (IReadOnlyList<object?>)[TimeZoneInfo.ConvertTimeFromUtc(e.CreatedAt, tz).ToString("yyyy-MM-dd HH:mm"), e.StudentName, e.ParentName, e.Mobile, e.Email,
                e.ClassSought, e.Source, e.Status, e.NextFollowUpOn?.ToString("yyyy-MM-dd"), e.Message, e.Notes, e.ClosedReason]).ToList())]);
    }
}
