using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SchoolERP.Application.Common;
using SchoolERP.Application.Configuration;
using SchoolERP.Domain.Authorization;
using SchoolERP.Domain.Entities;
using SchoolERP.Domain.Enums;

namespace SchoolERP.Application.Admissions;

/// <summary>
/// Shared application logic for the public portal and the office: creating applications (numbering, duplicate and
/// sibling checks, tracking code), document uploads, seats, the document checklist and the office notices.
/// </summary>
public sealed class AdmissionCoreService(
    IAppDbContext db, AdmissionSettingsService settings, AdmissionNumbering numbering, AdmissionTimeline timeline, ISecretHasher hasher,
    FileService files, NotificationQueue notices, IClock clock, AdmissionOptions options)
{
    public static ApplicationForm FormOf(AdmissionApplication a) =>
        JsonSerializer.Deserialize<ApplicationForm>(a.StudentDataJson, AdmissionSettingsService.Json) ?? throw new InvalidOperationException("Unreadable application form.");

    public static string NameOf(ApplicationForm f) => string.IsNullOrWhiteSpace(f.LastName) ? f.FirstName.Trim() : $"{f.FirstName.Trim()} {f.LastName.Trim()}";

    public static ApplicantParent Primary(ApplicationForm f) => f.Parents.FirstOrDefault(p => p.IsPrimary) ?? f.Parents[0];

    public static bool FeeSettled(AdmissionApplication a) => a.FeeDue <= 0 || a.FeeWaived || a.ApplicationFeePaymentId is not null;

    /// <summary>Trims the form and stores mobiles as 10 digits.</summary>
    public static ApplicationForm Clean(ApplicationForm f) => f with
    {
        FirstName = f.FirstName.Trim(), LastName = Blank(f.LastName), BloodGroup = Blank(f.BloodGroup), Religion = Blank(f.Religion), Category = Blank(f.Category),
        MotherTongue = Blank(f.MotherTongue), Address = Blank(f.Address), City = Blank(f.City), PostalCode = Blank(f.PostalCode), PreviousSchool = Blank(f.PreviousSchool),
        PreviousClass = Blank(f.PreviousClass), PreviousBoard = Blank(f.PreviousBoard), PenNumber = Blank(f.PenNumber), MedicalNotes = Blank(f.MedicalNotes),
        Language = f.Language == "hi" ? "hi" : "en",
        Parents = f.Parents.Select(p => p with
        {
            FullName = p.FullName.Trim(), Mobile = AdmissionMath.Mobile(p.Mobile), Email = Blank(p.Email)?.ToLowerInvariant(), Occupation = Blank(p.Occupation),
            Qualification = Blank(p.Qualification)
        }).ToList()
    };

    internal static string? Blank(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    public async Task<DateOnly> AgeDateAsync(AcademicSession session, CancellationToken ct) => (await settings.GetAsync(ct)).AgeAsOn ?? session.StartDate;

    public string TrackUrl(string schoolCode, string number) =>
        $"{options.PortalBaseUrl.TrimEnd('/')}/apply/{Uri.EscapeDataString(schoolCode.ToLowerInvariant())}/track?n={Uri.EscapeDataString(number)}";

    /// <summary>Creates a submitted application. Public submissions must pass the class's age rule; the office may override it.</summary>
    public async Task<(AdmissionApplication App, string Code)> CreateAsync(Guid classId, ApplicationForm raw, string source, Guid? enquiryId, bool waiveFee, Guid? userId, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var session = await settings.TargetSessionAsync(ct);
        if (session.IsLocked) throw new BusinessRuleException($"Session {session.Name} is locked.");
        var cls = await db.Classes.AsNoTracking().FirstOrDefaultAsync(c => c.Id == classId, ct) ?? throw new NotFoundException("Class");
        var rule = s.Classes.FirstOrDefault(r => r.ClassId == classId);
        var form = Clean(raw);
        if (source == "online")
        {
            if (rule is not { Open: true }) throw new BusinessRuleException($"Admissions to {cls.Name} are not open online.");
            if (AdmissionMath.AgeProblem(form.DateOfBirth, await AgeDateAsync(session, ct), rule.MinAgeYears, rule.MaxAgeYears, cls.Name) is { } why) throw new BusinessRuleException(why);
        }

        var name = NameOf(form);
        var primary = Primary(form);
        var mobile = primary.Mobile ?? throw new BusinessRuleException("The main contact needs a 10-digit mobile number.");
        var lower = name.ToLower();
        var duplicate = await db.AdmissionApplications.AsNoTracking()
            .Where(a => a.AcademicSessionId == session.Id && a.DateOfBirth == form.DateOfBirth && a.ApplicantMobile == mobile && a.StudentName.ToLower() == lower
                        && a.Status != AdmissionStatus.Rejected && a.Status != AdmissionStatus.Withdrawn)
            .Select(a => a.ApplicationNumber).FirstOrDefaultAsync(ct);
        if (duplicate is not null)
            throw new ConflictException(source == "online"
                ? $"An application for {name} is already registered with this mobile number ({duplicate}). Use “Find my application” to get its tracking code again."
                : $"An application for {name} with this mobile number already exists ({duplicate}).");

        var siblingId = await db.ParentStudentMappings.Where(m => m.Parent.Mobile.EndsWith(mobile) && m.Student.Status == StudentStatus.Active)
            .Select(m => (Guid?)m.StudentId).FirstOrDefaultAsync(ct);

        var code = AdmissionMath.NewTrackingCode();
        var app = new AdmissionApplication
        {
            AcademicSessionId = session.Id, ClassId = classId, EnquiryId = enquiryId, Status = AdmissionStatus.Submitted,
            StudentDataJson = JsonSerializer.Serialize(form, AdmissionSettingsService.Json), StudentName = name, DateOfBirth = form.DateOfBirth, Gender = form.Gender,
            ApplicantMobile = mobile, ApplicantEmail = form.Parents.Where(p => p.Email is not null).OrderByDescending(p => p.IsPrimary).Select(p => p.Email).FirstOrDefault(),
            Source = source, SubmittedAt = clock.UtcNow, FeeDue = s.ApplicationFee, FeeWaived = waiveFee && s.ApplicationFee > 0, SiblingStudentId = siblingId,
            TrackingToken = hasher.Hash(AdmissionMath.NormaliseCode(code)), ApplicationNumber = "pending"
        };
        if (enquiryId is { } eid)
        {
            var enquiry = await db.AdmissionEnquiries.FirstOrDefaultAsync(e => e.Id == eid, ct) ?? throw new NotFoundException("Enquiry");
            if (enquiry.ApplicationId is not null) throw new BusinessRuleException("This enquiry already has an application.");
            enquiry.Status = "Converted";
            enquiry.ApplicationId = app.Id;
            enquiry.NextFollowUpOn = null;
        }

        // Numbers are per session; a clash with a submission at the same moment is retried with the next number.
        for (var attempt = 0; ; attempt++)
        {
            app.ApplicationNumber = await numbering.NextAsync(s.NumberPrefix, session, ct);
            if (attempt == 0)
            {
                db.AdmissionApplications.Add(app);
                timeline.Add(app.Id, "submitted", source == "online" ? "Application submitted online." : "Application entered by the school office.", true, userId);
                if (app.FeeWaived) timeline.Add(app.Id, "payment", "Application fee waived by the school.", true, userId);
            }
            try { await db.SaveChangesAsync(ct); break; }
            catch (DbUpdateException) when (attempt < 4) { /* try the next number */ }
        }
        return (app, code);
    }

    /// <summary>Upload or replace one document type (one file per type). Verified documents can't be replaced.</summary>
    public async Task<AdmissionDocument> UploadAsync(AdmissionApplication app, string documentType, Stream content, string fileName, string contentType, long length, Guid? userId, CancellationToken ct)
    {
        if (app.Status is AdmissionStatus.Enrolled or AdmissionStatus.Rejected or AdmissionStatus.Withdrawn)
            throw new BusinessRuleException("Documents can't be changed on this application any more.");
        var s = await settings.GetAsync(ct);
        if (s.Documents.All(d => d.Code != documentType)) throw new BusinessRuleException("This document isn't on the school's list.");
        var existing = await db.AdmissionDocuments.FirstOrDefaultAsync(d => d.AdmissionApplicationId == app.Id && d.DocumentType == documentType, ct);
        if (existing is { IsVerified: true }) throw new BusinessRuleException("This document has already been checked by the school.");
        var file = await files.UploadDocumentAsync(content, fileName, contentType, length, "AdmissionDocument", app.Id, ct);
        if (existing is not null)
        {
            var old = await db.FileAttachments.FirstOrDefaultAsync(f => f.Id == existing.FileAttachmentId, ct);
            if (old is not null) db.FileAttachments.Remove(old);
            existing.FileAttachmentId = file.Id;
            existing.IsRejected = false;
            existing.ReviewNote = null;
            existing.ReviewedBy = null;
        }
        else
        {
            existing = new AdmissionDocument { AdmissionApplicationId = app.Id, DocumentType = documentType, FileAttachmentId = file.Id };
            db.AdmissionDocuments.Add(existing);
        }
        timeline.Add(app.Id, "document", $"{AdmissionSettingsService.Label(s, documentType)} uploaded.", true, userId);
        await db.SaveChangesAsync(ct);
        return existing;
    }

    public async Task<List<DocumentNeed>> NeedsAsync(Guid appId, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var docs = await db.AdmissionDocuments.AsNoTracking().Where(d => d.AdmissionApplicationId == appId).Select(d => new { d.DocumentType, d.IsRejected }).ToListAsync(ct);
        return s.Documents.Select(d => new DocumentNeed(d.Code, d.Label, d.Required, docs.Any(x => x.DocumentType == d.Code && !x.IsRejected),
            docs.Any(x => x.DocumentType == d.Code && x.IsRejected))).ToList();
    }

    public async Task<SeatInfo> SeatsAsync(Guid sessionId, Guid classId, CancellationToken ct)
    {
        var rule = (await settings.GetAsync(ct)).Classes.FirstOrDefault(r => r.ClassId == classId);
        var counts = await db.AdmissionApplications.AsNoTracking().Where(a => a.AcademicSessionId == sessionId && a.ClassId == classId
                && (a.Status == AdmissionStatus.Approved || a.Status == AdmissionStatus.Enrolled || a.Status == AdmissionStatus.Waitlisted))
            .GroupBy(a => a.Status).Select(g => new { g.Key, N = g.Count() }).ToListAsync(ct);
        int N(AdmissionStatus st) => counts.FirstOrDefault(c => c.Key == st)?.N ?? 0;
        return new SeatInfo(rule?.Seats, N(AdmissionStatus.Approved), N(AdmissionStatus.Enrolled),
            AdmissionMath.SeatsLeft(rule?.Seats, N(AdmissionStatus.Approved), N(AdmissionStatus.Enrolled)), N(AdmissionStatus.Waitlisted));
    }

    /// <summary>Waitlist positions 1..n in the current order (after someone leaves the list).</summary>
    public async Task RenumberWaitlistAsync(Guid sessionId, Guid classId, CancellationToken ct)
    {
        var list = await db.AdmissionApplications.Where(a => a.AcademicSessionId == sessionId && a.ClassId == classId && a.Status == AdmissionStatus.Waitlisted)
            .OrderBy(a => a.WaitlistPosition ?? int.MaxValue).ThenBy(a => a.SubmittedAt).ToListAsync(ct);
        var n = 1;
        foreach (var a in list) a.WaitlistPosition = n++;
    }

    public async Task<List<Guid>> ManagersAsync(CancellationToken ct) =>
        await db.UserRoles.Where(r => r.User.IsActive && r.Role.RolePermissions.Any(p => p.Permission.Code == PermissionCatalog.Codes.AdmissionsManage))
            .Select(r => r.UserId).Distinct().ToListAsync(ct);

    /// <summary>In-app notice to everyone who processes admissions (caller saves).</summary>
    public async Task NotifyOfficeAsync(string type, string titleEn, string bodyEn, string titleHi, string bodyHi, object data, CancellationToken ct) =>
        await notices.AddAsync(await ManagersAsync(ct), new Notice(type, titleEn, bodyEn, titleHi, bodyHi, data), NoticeOptions.Default, ct);

    /// <summary>Constant-time check of a tracking code against the stored hash.</summary>
    public bool CodeMatches(AdmissionApplication app, string code) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(hasher.Hash(AdmissionMath.NormaliseCode(code))), Encoding.UTF8.GetBytes(app.TrackingToken));

    /// <summary>Issues a new tracking code (the old one stops working) and clears the lock.</summary>
    public string NewCode(AdmissionApplication app)
    {
        var code = AdmissionMath.NewTrackingCode();
        app.TrackingToken = hasher.Hash(AdmissionMath.NormaliseCode(code));
        app.TrackingFailures = 0;
        return code;
    }

    public async Task<string> SchoolCodeAsync(CancellationToken ct) => await db.Schools.Select(s => s.Code).FirstAsync(ct);
    public async Task<string> SchoolNameAsync(CancellationToken ct) => await db.Schools.Select(s => s.Name).FirstAsync(ct);
}
