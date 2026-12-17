using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Domain.Entities;

namespace SchoolERP.Application.Configuration;

public sealed class SchoolProfileService(IAppDbContext db, ICurrentTenant tenant, IClock clock, FileService files)
{
    public const string TimingsKey = "timings";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<SchoolProfile> GetAsync(CancellationToken ct) => ToProfile(await CurrentSchoolAsync(ct));

    public async Task<SchoolProfile> UpdateAsync(UpdateSchoolProfileRequest req, CancellationToken ct)
    {
        var s = await CurrentSchoolAsync(ct);
        s.Name = req.Name.Trim();
        s.Board = req.Board;
        s.AffiliationNumber = Blank(req.AffiliationNumber);
        s.AddressLine1 = req.AddressLine1.Trim();
        s.AddressLine2 = Blank(req.AddressLine2);
        s.City = req.City.Trim();
        s.State = req.State.Trim();
        s.PostalCode = req.PostalCode.Trim();
        s.Phone = req.Phone.Trim();
        s.Email = req.Email.Trim();
        s.Website = Blank(req.Website);
        s.Gstin = Blank(req.Gstin)?.ToUpperInvariant();
        s.TimeZone = req.TimeZone;
        s.DefaultLanguage = req.DefaultLanguage;
        await db.SaveChangesAsync(ct);
        return ToProfile(s);
    }

    public async Task<SchoolProfile> SetLogoAsync(Stream content, string fileName, string contentType, long length, CancellationToken ct)
    {
        var s = await CurrentSchoolAsync(ct);
        var file = await files.UploadImageAsync(content, fileName, contentType, length, "SchoolLogo", s.Id, ct);
        var previous = s.LogoFileId;
        s.LogoFileId = file.Id.ToString();
        await db.SaveChangesAsync(ct);
        if (Guid.TryParse(previous, out var oldId)) await files.DeleteAsync(oldId, ct);
        return ToProfile(s);
    }

    public async Task<SchoolOverview> OverviewAsync(CancellationToken ct)
    {
        var s = await CurrentSchoolAsync(ct);
        var session = await db.AcademicSessions.AsNoTracking().FirstOrDefaultAsync(x => x.IsCurrent, ct);
        var now = clock.UtcNow;
        return new SchoolOverview(
            s.Name, session?.Name,
            await db.Branches.CountAsync(ct),
            await db.Classes.CountAsync(ct),
            session is null ? 0 : await db.Sections.CountAsync(x => x.AcademicSessionId == session.Id, ct),
            await db.Subjects.CountAsync(ct),
            await db.Users.CountAsync(u => u.IsActive, ct),
            session is null ? 0 : await db.Holidays.CountAsync(h => h.AcademicSessionId == session.Id, ct),
            await db.Events.CountAsync(e => e.StartsAt >= now, ct),
            await db.GradeConfigurations.AnyAsync(ct),
            await db.SchoolSettings.AnyAsync(x => x.Key == TimingsKey, ct));
    }

    // ---------- Timings ----------

    public async Task<SchoolTimings> GetTimingsAsync(CancellationToken ct)
    {
        var row = await db.SchoolSettings.AsNoTracking().FirstOrDefaultAsync(x => x.Key == TimingsKey, ct);
        return row is null ? SchoolTimings.Default : JsonSerializer.Deserialize<SchoolTimings>(row.Value, Json) ?? SchoolTimings.Default;
    }

    public async Task<SchoolTimings> SaveTimingsAsync(SchoolTimings timings, CancellationToken ct)
    {
        var normalized = timings with
        {
            WorkingDays = timings.WorkingDays.Distinct().OrderBy(d => ((int)d + 6) % 7).ToList(),
            HalfDays = timings.HalfDays.Distinct().OrderBy(d => ((int)d + 6) % 7).ToList()
        };
        var row = await db.SchoolSettings.FirstOrDefaultAsync(x => x.Key == TimingsKey, ct);
        var json = JsonSerializer.Serialize(normalized, Json);
        if (row is null) db.SchoolSettings.Add(new SchoolSetting { Key = TimingsKey, Value = json });
        else row.Value = json;
        await db.SaveChangesAsync(ct);
        return normalized;
    }

    private async Task<School> CurrentSchoolAsync(CancellationToken ct)
    {
        var id = tenant.SchoolId ?? throw new ForbiddenException("No school context.");
        return await db.Schools.FirstOrDefaultAsync(s => s.Id == id, ct) ?? throw new NotFoundException("School");
    }

    private static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    private static SchoolProfile ToProfile(School s) => new(s.Id, s.Code, s.Name, s.Board, s.AffiliationNumber, s.AddressLine1,
        s.AddressLine2, s.City, s.State, s.PostalCode, s.Phone, s.Email, s.Website, s.Gstin, s.TimeZone, s.CurrencyCode,
        s.DefaultLanguage, Guid.TryParse(s.LogoFileId, out var logo) ? logo : null);
}

/// <summary>Validated uploads to private storage. Content type is decided from the file's bytes, not the client's claim.</summary>
public sealed class FileService(IAppDbContext db, IFileStorage storage, ICurrentTenant tenant, IClock clock, ICurrentUser caller)
{
    public const long MaxImageBytes = 2 * 1024 * 1024;

    public sealed record StoredFile(Stream Content, string ContentType, string FileName);

    public const long MaxDocumentBytes = 5 * 1024 * 1024;

    public Task<FileAttachment> UploadImageAsync(Stream content, string fileName, string claimedType, long length,
        string ownerType, Guid ownerId, CancellationToken ct) =>
        UploadAsync(content, fileName, length, ownerType, ownerId, MaxImageBytes, allowPdf: false,
            "Images must be 2 MB or smaller.", "Upload a PNG, JPEG or WebP image.", ct);

    /// <summary>PDF or image, up to 5 MB.</summary>
    public Task<FileAttachment> UploadDocumentAsync(Stream content, string fileName, string claimedType, long length,
        string ownerType, Guid ownerId, CancellationToken ct) =>
        UploadAsync(content, fileName, length, ownerType, ownerId, MaxDocumentBytes, allowPdf: true,
            "Documents must be 5 MB or smaller.", "Upload a PDF, PNG, JPEG or WebP file.", ct);

    private async Task<FileAttachment> UploadAsync(Stream content, string fileName, long length, string ownerType, Guid ownerId,
        long maxBytes, bool allowPdf, string tooBig, string wrongType, CancellationToken ct)
    {
        if (length <= 0) throw new BusinessRuleException("The file is empty.");
        if (length > maxBytes) throw new BusinessRuleException(tooBig);

        using var buffer = new MemoryStream();
        await content.CopyToAsync(buffer, ct);
        if (buffer.Length > maxBytes) throw new BusinessRuleException(tooBig);
        var bytes = buffer.ToArray();

        var detected = DetectImage(bytes) ?? (allowPdf && bytes.Length > 5 && bytes[0] == '%' && bytes[1] == 'P' && bytes[2] == 'D' && bytes[3] == 'F' && bytes[4] == '-'
            ? ("application/pdf", ".pdf") : null);
        var (type, ext) = detected ?? throw new BusinessRuleException(wrongType);
        var schoolId = tenant.SchoolId ?? throw new ForbiddenException("No school context.");
        var id = Guid.CreateVersion7();
        var key = $"{schoolId:N}/{clock.UtcNow:yyyy/MM}/{id:N}{ext}";

        await storage.SaveAsync(key, new MemoryStream(bytes), type, ct);
        var safeName = Path.GetFileName(fileName);
        var file = new FileAttachment
        {
            Id = id, StorageKey = key, FileName = safeName.Length > 200 ? safeName[^200..] : safeName, ContentType = type,
            SizeBytes = bytes.Length, Sha256 = Convert.ToHexString(SHA256.HashData(bytes)),
            OwnerEntityType = ownerType, OwnerEntityId = ownerId, MalwareScanned = false
        };
        db.FileAttachments.Add(file);
        return file;
    }

    /// <summary>
    /// Tenant-filtered: a file of another school is simply not found. Files owned by a student (documents, photo)
    /// additionally require access to that student, so a parent can't open another child's documents.
    /// </summary>
    public async Task<StoredFile> OpenAsync(Guid id, StudentAccessService access, CancellationToken ct)
    {
        var file = await db.FileAttachments.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id, ct) ?? throw new NotFoundException("File");
        if (file.OwnerEntityType is "StudentDocument" or "StudentPhoto" && file.OwnerEntityId is { } studentId)
            await access.EnsureCanAccessStudentAsync(studentId, ct);
        if (file.OwnerEntityType is "EmployeeDocument" && !access.CanSeeEmployeeDocuments)
            throw new NotFoundException("File");
        // Admission documents: only the admission desk (families upload them but never download them back).
        if (file.OwnerEntityType is "AdmissionDocument" && !caller.HasPermission(SchoolERP.Domain.Authorization.PermissionCatalog.Codes.AdmissionsManage))
            throw new NotFoundException("File");
        // Homework answers: the student, their parents, their teachers and the office (same rule as the student's records).
        if (file.OwnerEntityType is "SubmissionFile" && file.OwnerEntityId is { } submissionId)
        {
            var ownerStudent = await db.AssignmentSubmissions.Where(s => s.Id == submissionId).Select(s => (Guid?)s.StudentId).FirstOrDefaultAsync(ct)
                            ?? throw new NotFoundException("File");
            await access.EnsureCanAccessStudentAsync(ownerStudent, ct);
        }
        // Notice attachments: recipients, the author and the office. Message attachments: the two people in the conversation.
        if (file.OwnerEntityType is "Announcement" && file.OwnerEntityId is { } announcementId
            && !await Communication.AnnouncementService.CanOpenAttachmentAsync(db, announcementId, caller.UserId ?? Guid.Empty,
                caller.HasPermission(SchoolERP.Domain.Authorization.PermissionCatalog.Codes.AnnouncementsManage), ct))
            throw new NotFoundException("File");
        if (file.OwnerEntityType is "MessageFile" && file.OwnerEntityId is { } messageId
            && !await Communication.MessagingService.CanOpenAttachmentAsync(db, messageId, caller.UserId ?? Guid.Empty, ct))
            throw new NotFoundException("File");
        var stream = await storage.OpenReadAsync(file.StorageKey, ct) ?? throw new NotFoundException("File");
        return new StoredFile(stream, file.ContentType, file.FileName);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var file = await db.FileAttachments.FirstOrDefaultAsync(f => f.Id == id, ct);
        if (file is null) return;
        db.FileAttachments.Remove(file);          // soft delete; bytes kept for the retention period
        await db.SaveChangesAsync(ct);
    }

    private static (string type, string ext)? DetectImage(byte[] b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ("image/png", ".png");
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return ("image/jpeg", ".jpg");
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P')
            return ("image/webp", ".webp");
        return null;
    }
}
